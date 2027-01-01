using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ContactTracing;

public sealed class Mask : DefModExtension
{
    public float wearer, others;
    public bool returnAfterOutbreak = true;
}

[HarmonyPatch]
internal static class Masks
{
    private sealed class Policy
    {
        internal bool enabled, guests;
        internal HashSet<Pawn> patients;
    }

    private static readonly ConditionalWeakTable<Map, Policy> policies = new();
    internal static readonly ThingDef cloth = DefDatabase<ThingDef>.GetNamed("Apparel_ClothMask");

    internal static bool Automatic(Map map) => policies.TryGetValue(map, out var policy) && policy.enabled;

    internal static bool Guests(Map map) => policies.TryGetValue(map, out var policy) && policy.enabled && policy.guests;

    internal static void SetGuests(Map map, bool enabled) => policies.GetOrCreateValue(map).guests = enabled;

    internal static void SetAutomatic(Map map, bool enabled)
    {
        policies.GetOrCreateValue(map).enabled = enabled;
        Reconsider(map);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Map), nameof(Map.ExposeData))]
    private static void Save(Map __instance)
    {
        if (Scribe.mode is not (LoadSaveMode.Saving or LoadSaveMode.LoadingVars)) return;
        var policy = policies.GetOrCreateValue(__instance);
        Scribe_Values.Look(ref policy.enabled, "ContactTracingWearMasks");
        Scribe_Values.Look(ref policy.guests, "ContactTracingMaskGuests");
    }

    [HarmonyPostfix, HarmonyPatch(typeof(PlaySettings), nameof(PlaySettings.DoPlaySettingsGlobalControls))]
    private static void Toggle(WidgetRow row, bool worldView)
    {
        if (worldView || Find.CurrentMap is not Map map) return;
        bool enabled = Automatic(map);
        row.ToggleableIcon(ref enabled, cloth.uiIcon, "ContactTracing_WearMasks".Translate(), SoundDefOf.Mouseover_ButtonToggle);
        if (enabled != Automatic(map)) SetAutomatic(map, enabled);
        if (enabled)
            row.ToggleableIcon(ref policies.GetOrCreateValue(map).guests, FactionDefOf.OutlanderCivil.FactionIcon,
                "ContactTracing_AlsoGuests".Translate(), SoundDefOf.Mouseover_ButtonToggle);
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

        // Include former patients and doctors whose work assignment changed.
        // On load there may be no previous patient list to compare with.
        if (current == null)
            foreach (var p in map.mapPawns.FreeColonistsSpawned)
                if (p.IsFreeNonSlaveColonist && p.apparel.WornApparel.Exists(a => temporary.TryGetValue(a, out _)))
                    p.mindState.nextApparelOptimizeTick = 0;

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

    // The optimizer's choice only exists on the wear job. Carry that one bit
    // through a save mid-walk, then transfer it to the actual mask on success.
    // A helmet with a fallback protection score is never a temporary mask.
    private static readonly ConditionalWeakTable<object, Mark> temporary = new();

    private sealed class Mark
    {
        internal int until; // nobody takes the mask out of storage again before this tick
    }

    [HarmonyPostfix, HarmonyPatch(typeof(JobDriver_Wear), nameof(JobDriver_Wear.Notify_Starting))]
    private static void Fetch(JobDriver_Wear __instance)
    {
        var job = __instance.job;
        if (!job.playerForced && job.jobGiver is JobGiver_OptimizeApparel && job.targetA.Thing is Apparel mask
            && mask.def.GetModExtension<Mask>() is { returnAfterOutbreak: true }
            && Preference(__instance.pawn, mask) > 0f)
            temporary.GetOrCreateValue(__instance);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Pawn_ApparelTracker), nameof(Pawn_ApparelTracker.Wear))]
    private static void Worn(Pawn_ApparelTracker __instance, Apparel newApparel)
    {
        var pawn = __instance.pawn;
        if (newApparel.Wearer != pawn) return;
        if (pawn.jobs?.curDriver is JobDriver_Wear wear && !wear.job.playerForced
            && wear.job.targetA.Thing == newApparel && temporary.Remove(wear))
            temporary.GetOrCreateValue(newApparel);
        else temporary.Remove(newApparel);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Pawn_ApparelTracker), nameof(Pawn_ApparelTracker.Notify_ApparelRemoved))]
    private static void TakenOff(Apparel apparel)
    {
        if (temporary.TryGetValue(apparel, out var mark)) mark.until = Find.TickManager.TicksGame + GenDate.TicksPerDay;
    }

    private static void SaveMark(object owner)
    {
        if (Scribe.mode is not (LoadSaveMode.Saving or LoadSaveMode.LoadingVars)) return;
        bool marked = temporary.TryGetValue(owner, out _);
        Scribe_Values.Look(ref marked, "ContactTracingOutbreakMask");
        if (marked) Scribe_Values.Look(ref temporary.GetOrCreateValue(owner).until, "ContactTracingOutbreakMaskUntil");
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Apparel), nameof(Apparel.ExposeData))]
    private static void SaveMask(Apparel __instance)
    {
        if (__instance.def?.GetModExtension<Mask>() is { returnAfterOutbreak: true }) SaveMark(__instance);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(JobDriver_Wear), nameof(JobDriver_Wear.ExposeData))]
    private static void SaveFetch(JobDriver_Wear __instance) => SaveMark(__instance);

    private static bool Needed(Pawn p, ThingDef mask)
    {
        var map = p.Map;
        if ((map.Biome.inVacuum || p.Position.GetVacuum(map) > 0f)
            && mask.equippedStatOffsets.GetStatOffsetFromList(StatDefOf.VacuumResistance) > 0f) return true;
        if (map.gameConditionManager.ConditionIsActive(GameConditionDefOf.ToxicFallout)
            || (ModsConfig.BiotechActive && (p.Position.GasDensity(map, GasType.ToxGas) > 0
                || p.Position.IsPolluted(map)))) return true;
        foreach (var requirement in p.apparel.ActiveRequirementsForReading)
            if (requirement.ApparelMeetsRequirement(mask, allowUnmatched: false)) return true;
        if (p.Ideo != null)
            foreach (var precept in p.Ideo.PreceptsListForReading)
                if (precept is Precept_Apparel wanted && wanted.apparelDef == mask
                    && (wanted.TargetGender == Gender.None || wanted.TargetGender == p.gender)) return true;
        return false;
    }

    // An outfit that bans the mask takes it off in an outbreak too, or vanilla would reissue the
    // job each time and never come to the other clothes. It overrules nothing else here.
    private static bool CanReturn(Pawn p, Apparel mask) =>
        p.Spawned && p.IsFreeNonSlaveColonist && !p.IsQuestLodger() && !p.Drafted
        && (!Automatic(p.Map) || Surveillance.On(p.Map) is not { Count: > 0 }
            || !p.outfits.CurrentApparelPolicy.filter.Allows(mask))
        && p.outfits.forcedHandler.AllowedToAutomaticallyDrop(mask) && !p.apparel.IsLocked(mask)
        && p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)
        && !Needed(p, mask.def) && !GenHostility.AnyHostileActiveThreatToPlayer(p.Map,
            countDormantPawnsAsHostile: true, canBeFogged: true);

    // Check before vanilla can issue a conflicting Wear job, which would drop
    // the mask at the helmet instead of carrying it back to a stockpile.
    [HarmonyPrefix, HarmonyPatch(typeof(JobGiver_OptimizeApparel), "TryGiveJob")]
    private static bool ReturnMask(Pawn pawn, ref Job __result)
    {
        if (pawn.outfits == null || pawn.apparel == null
            || Find.TickManager.TicksGame < pawn.mindState.nextApparelOptimizeTick) return true;
        foreach (var item in pawn.apparel.WornApparel)
        {
            if (!temporary.TryGetValue(item, out _) || !CanReturn(pawn, item)) continue;
            __result = JobMaker.MakeJob(JobDefOf.RemoveApparel, item);
            __result.haulDroppedApparel = true;
            return false;
        }
        return true;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(JobDriver_RemoveApparel), "MakeNewToils")]
    private static void WatchReturn(JobDriver_RemoveApparel __instance)
    {
        var job = __instance.job;
        if (job.playerForced || !job.haulDroppedApparel || job.targetA.Thing is not Apparel mask
            || !temporary.TryGetValue(mask, out _)) return;
        // The situation can change during the equip delay. Once it is off,
        // always let the driver finish hauling.
        __instance.AddFailCondition(() =>
        {
            var pawn = __instance.pawn;
            if (mask.Wearer != pawn || CanReturn(pawn, mask)) return false;
            pawn.mindState.nextApparelOptimizeTick = Find.TickManager.TicksGame + GenDate.TicksPerHour;
            return true;
        });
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
            if (!candidate.IsWithinCategory(ThingCategoryDefOf.ArmorHeadgear) && worn.def.IsWithinCategory(ThingCategoryDefOf.ArmorHeadgear)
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
        float rating = Preference(pawn, ap);
        if (rating <= 0f && temporary.TryGetValue(ap, out var mark) && pawn?.Map != null && pawn.IsFreeNonSlaveColonist)
        {
            // While waiting, prevent an ordinary swap from dropping the mask.
            // In storage it would otherwise win again against an empty slot. After a day
            // it is an ordinary piece of clothing.
            if (ap.Wearer == pawn) __result = 1000f;
            else if (Find.TickManager.TicksGame < mark.until && !Needed(pawn, ap.def)) __result = -1000f;
            return;
        }
        if (__result < 0f || rating <= 0f) return;
        if (ap.Wearer != pawn && !SafeSwap(pawn, ap.def)) __result = -1000f;
        else __result += 20f * rating;
    }

    // A threat can appear on the way to storage, before the wear job drops the helmet. A mask
    // for the outbreak must also still be wanted there: the switch, the work and the outfit can change.
    [HarmonyPostfix, HarmonyPatch(typeof(JobDriver_Wear), "MakeNewToils")]
    private static void WatchSwap(JobDriver_Wear __instance)
    {
        if (__instance.job.playerForced || __instance.job.targetA.Thing is not Apparel ap
            || (Reduction(ap.def, false) <= 0f && Reduction(ap.def, true) <= 0f)) return;
        // Jobs are also rebuilt on load, before the pawn has a map.
        __instance.AddFailCondition(() =>
        {
            var pawn = __instance.pawn;
            bool wanted = Preference(pawn, ap) > 0f;
            return wanted && !SafeSwap(pawn, ap.def) || temporary.TryGetValue(__instance, out _)
                && (!wanted || !pawn.outfits.CurrentApparelPolicy.filter.Allows(ap));
        });
    }
}
