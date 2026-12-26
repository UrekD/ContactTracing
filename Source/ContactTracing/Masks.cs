using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ContactTracing;

public sealed class Mask : DefModExtension
{
    public float wearer, others;
}

[HarmonyPatch]
internal static class Masks
{
    private sealed class Policy
    {
        internal bool enabled;
    }

    private static readonly ConditionalWeakTable<Map, Policy> policies = new();
    private static readonly ThingDef cloth = DefDatabase<ThingDef>.GetNamed("Apparel_ClothMask");

    internal static bool Automatic(Map map) => policies.TryGetValue(map, out var policy) && policy.enabled;

    internal static void SetAutomatic(Map map, bool enabled)
    {
        policies.GetOrCreateValue(map).enabled = enabled;
        if (Surveillance.On(map) != null) Reconsider(map);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Map), nameof(Map.ExposeData))]
    private static void Save(Map __instance)
    {
        if (Scribe.mode is not (LoadSaveMode.Saving or LoadSaveMode.LoadingVars)) return;
        Scribe_Values.Look(ref policies.GetOrCreateValue(__instance).enabled, "ContactTracingWearMasks");
    }

    [HarmonyPostfix, HarmonyPatch(typeof(PlaySettings), nameof(PlaySettings.DoPlaySettingsGlobalControls))]
    private static void Toggle(WidgetRow row, bool worldView)
    {
        if (worldView || Find.CurrentMap is not Map map) return;
        bool enabled = Automatic(map);
        row.ToggleableIcon(ref enabled, cloth.uiIcon, "ContactTracing_WearMasks".Translate(), SoundDefOf.Mouseover_ButtonToggle);
        if (enabled != Automatic(map)) SetAutomatic(map, enabled);
    }

    internal static float Reduction(ThingDef def, bool source)
    {
        // An explicit rating replaces every fallback, even when it is zero.
        var mask = def.GetModExtension<Mask>();
        if (mask != null) return Mathf.Clamp01(source ? mask.others : mask.wearer);
        if (!def.IsWithinCategory(ThingCategoryDefOf.ArmorHeadgear)
            || !def.apparel.bodyPartGroups.Contains(BodyPartGroupDefOf.FullHead)) return 0f;
        foreach (var stat in Rules.Tuning.gearStats)
            if (def.equippedStatOffsets.GetStatOffsetFromList(stat) > 0f) return Rules.Tuning.helmetProtection;
        return 0f;
    }

    internal static float Protection(Pawn pawn, bool source)
    {
        float best = 0f;
        if (pawn.apparel != null)
            foreach (var item in pawn.apparel.WornApparel)
                best = Mathf.Max(best, Reduction(item.def, source));
        return best;
    }

    internal static void Reconsider(Map map)
    {
        foreach (var pawn in map.mapPawns.FreeColonistsSpawned)
            if (pawn.mindState != null) pawn.mindState.nextApparelOptimizeTick = 0;
    }

    // Score both stored and worn apparel so the normal outfit job keeps the mask.
    // Vanilla handles policy, locked clothing, reservations, reachability and fitting.
    [HarmonyPostfix, HarmonyPatch(typeof(JobGiver_OptimizeApparel), nameof(JobGiver_OptimizeApparel.ApparelScoreRaw))]
    private static void PreferMask(Pawn pawn, Apparel ap, ref float __result)
    {
        if (!Surveillance.Enabled || __result < 0f || pawn?.Map is not Map map
            || !pawn.IsFreeNonSlaveColonist || !Automatic(map)) return;
        var outbreaks = Surveillance.On(map);
        if (outbreaks == null) return;
        bool patient = false;
        foreach (var o in outbreaks)
            if (o.Cases.ContainsKey(pawn)) { patient = true; break; }
        if (!patient && pawn.workSettings?.WorkIsActive(WorkTypeDefOf.Doctor) != true) return;
        __result += 20f * Reduction(ap.def, patient);
    }
}
