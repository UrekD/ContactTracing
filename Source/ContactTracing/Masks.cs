using System.Collections.Generic;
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
        internal HashSet<Pawn> patients;
    }

    private static readonly ConditionalWeakTable<Map, Policy> policies = new();
    private static readonly ThingDef cloth = DefDatabase<ThingDef>.GetNamed("Apparel_ClothMask");

    internal static bool Automatic(Map map) => policies.TryGetValue(map, out var policy) && policy.enabled;

    internal static void SetAutomatic(Map map, bool enabled)
    {
        policies.GetOrCreateValue(map).enabled = enabled;
        Reconsider(map);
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

    private static bool Doctor(Pawn pawn) => pawn.workSettings is { Initialized: true } settings
        && settings.WorkIsActive(WorkTypeDefOf.Doctor);

    internal static void Reconsider(Map map)
    {
        if (!policies.TryGetValue(map, out var policy)) return;
        var outbreaks = policy.enabled ? Surveillance.On(map) : null;
        var previous = policy.patients;
        HashSet<Pawn> current = null;
        if (outbreaks is { Count: > 0 })
        {
            current = new();
            foreach (var o in outbreaks) current.UnionWith(o.Cases.Keys);
        }
        policy.patients = current;

        // Check doctors when the first outbreak starts or the last ends.
        // Keep carried patients in both sets so a pickup changes neither role.
        if (previous == null && current == null) return;
        if ((previous == null) != (current == null))
            foreach (var p in map.mapPawns.FreeColonistsSpawned)
                if (p.IsFreeNonSlaveColonist && Doctor(p)) p.mindState.nextApparelOptimizeTick = 0;
        if (previous != null && current != null) previous.SymmetricExceptWith(current);
        foreach (var p in previous ?? current)
            if (p.Map == map && p.IsFreeNonSlaveColonist) p.mindState.nextApparelOptimizeTick = 0;
    }

    private static bool SafeSwap(Pawn pawn, ThingDef candidate)
    {
        foreach (var requirement in pawn.apparel.ActiveRequirementsForReading)
        {
            if (!requirement.IsMet(pawn) || requirement.ApparelMeetsRequirement(candidate, allowUnmatched: false)) continue;
            if (!pawn.apparel.WornApparel.Exists(a => requirement.ApparelMeetsRequirement(a.def, allowUnmatched: false)
                && ApparelUtility.CanWearTogether(a.def, candidate, pawn.RaceProps.body))) return false;
        }
        foreach (var worn in pawn.apparel.WornApparel)
        {
            if (ApparelUtility.CanWearTogether(worn.def, candidate, pawn.RaceProps.body)) continue;
            if (pawn.Map.Biome.inVacuum && worn.def.equippedStatOffsets.GetStatOffsetFromList(StatDefOf.VacuumResistance)
                > candidate.equippedStatOffsets.GetStatOffsetFromList(StatDefOf.VacuumResistance)) return false;
            if (candidate == cloth && worn.def.IsWithinCategory(ThingCategoryDefOf.ArmorHeadgear)
                && (pawn.Drafted || GenHostility.AnyHostileActiveThreatToPlayer(pawn.Map,
                    countDormantPawnsAsHostile: true, canBeFogged: true))) return false;
        }
        return true;
    }

    private static float Preference(Pawn pawn, Apparel ap)
    {
        if (!Surveillance.Enabled || pawn?.Map is not Map map
            || !pawn.IsFreeNonSlaveColonist || !Automatic(map)) return 0f;
        var outbreaks = Surveillance.On(map);
        if (outbreaks == null) return 0f;
        bool patient = false;
        foreach (var o in outbreaks)
            if (o.Cases.ContainsKey(pawn)) { patient = true; break; }
        if (!patient && !Doctor(pawn)) return 0f;
        return Reduction(ap.def, patient);
    }

    // Score worn masks too, but veto unsafe replacements even if the old gear is damaged.
    [HarmonyPostfix, HarmonyPatch(typeof(JobGiver_OptimizeApparel), nameof(JobGiver_OptimizeApparel.ApparelScoreRaw))]
    private static void PreferMask(Pawn pawn, Apparel ap, ref float __result)
    {
        if (__result < 0f) return;
        float rating = Preference(pawn, ap);
        if (rating <= 0f) return;
        if (ap.Wearer != pawn && !SafeSwap(pawn, ap.def)) __result = -1000f;
        else __result += 20f * rating;
    }

    // A threat can appear on the way to storage, before the wear job drops the helmet.
    [HarmonyPostfix, HarmonyPatch(typeof(JobDriver_Wear), "MakeNewToils")]
    private static void WatchSwap(JobDriver_Wear __instance)
    {
        if (__instance.job.playerForced || __instance.job.targetA.Thing is not Apparel ap
            || (Reduction(ap.def, false) <= 0f && Reduction(ap.def, true) <= 0f)) return;
        // Jobs are also rebuilt on load, before the pawn has a map.
        __instance.AddFailCondition(() => Preference(__instance.pawn, ap) > 0f && !SafeSwap(__instance.pawn, ap.def));
    }
}
