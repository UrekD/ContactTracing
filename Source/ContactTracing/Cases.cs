using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ContactTracing;

// A case follows the vanilla hediff through a rescue, a caravan and a save.
// Only the fields below are saved. The game recreates the comp from the def.
internal sealed class Case : HediffComp
{
    private static readonly ConditionalWeakTable<Pawn, Dictionary<string, int>> protectedUntil = new();

    internal Hediff Illness => parent;
    internal Pawn Patient => Illness.pawn;
    internal int Passed, LetterId = -1, MapId = -1, FromId = -1;
    internal string From, Activity;
    internal int Day;

    internal static Case For(Hediff h) => h.TryGetComp<Case>();

    public override void CompPostPostAdd(DamageInfo? dinfo) => Surveillance.Register(this);
    public override void Notify_Spawned() => Surveillance.Register(this);
    public override void CompPostPostRemoved()
    {
        RememberImmunity();
        Surveillance.Forget(Patient.MapHeld, Patient, Def);
    }

    public override string CompTipStringExtra => Trace.Tooltip(this);

    internal bool Infectious(Transmission rule) =>
        !Patient.Dead && Illness.ageTicks < rule.days * GenDate.TicksPerDay
        && (rule.beforeSymptoms || Illness.Visible) && !Illness.FullyImmune();

    internal static bool Protected(Pawn p, HediffDef def) =>
        protectedUntil.TryGetValue(p, out var dates) && dates.TryGetValue(def.defName, out int end)
        && Find.TickManager.TicksGame < end;

    internal void RememberImmunity()
    {
        if (!Illness.FullyImmune()) return;
        var dates = protectedUntil.GetOrCreateValue(Patient);
        if (!Protected(Patient, Illness.def))
            dates[Illness.def.defName] = Find.TickManager.TicksGame + Rules.Tuning.immuneDays * GenDate.TicksPerDay;
    }

    // Only the demonstration lets days go by for one person.
    internal static void Pass(Pawn p, int ticks)
    {
        if (!protectedUntil.TryGetValue(p, out var dates)) return;
        foreach (string def in new List<string>(dates.Keys)) dates[def] -= ticks;
    }

    internal static void Unprotect(Pawn p) => protectedUntil.Remove(p);

    public override void CompExposeData()
    {
        Scribe_Values.Look(ref Passed, "ContactTracingPassed");
        Scribe_Values.Look(ref LetterId, "ContactTracingLetter", -1);
        Scribe_Values.Look(ref MapId, "ContactTracingMap", -1);
        Scribe_Values.Look(ref From, "ContactTracingFrom");
        Scribe_Values.Look(ref FromId, "ContactTracingFromId", -1);
        Scribe_Values.Look(ref Activity, "ContactTracingAct");
        Scribe_Values.Look(ref Day, "ContactTracingDay");
    }

    internal static void SaveProtection(Pawn p)
    {
        if (!protectedUntil.TryGetValue(p, out var dates) && Scribe.mode != LoadSaveMode.LoadingVars) return;
        Scribe_Collections.Look(ref dates, "ContactTracingUntil", LookMode.Value, LookMode.Value);
        if (Scribe.mode == LoadSaveMode.LoadingVars && dates != null) protectedUntil.Add(p, dates);
    }
}

internal sealed partial class Outbreak
{
    internal readonly Map Map;
    internal readonly HediffDef Def;
    internal readonly Transmission Rule;
    internal readonly Dictionary<Pawn, Case> Cases = new();
    internal readonly Dictionary<int, Case> ById = new();
    internal readonly HashSet<Pawn> SickColonists = new();
    internal int Population = -1;
    internal Trace Contacts;
    internal int LetterId = -1;

    internal Outbreak(Map map, HediffDef def, Case first, Trace pending = null)
    {
        Map = map;
        Def = def;
        Rule = Rules.Diseases[def];
        if (first?.MapId == map.uniqueID) LetterId = first.LetterId;
        Contacts = Trace.Restore(map, LetterId);
        if (Contacts == null)
        {
            LetterId = -1;
            Contacts = pending ?? new Trace(map.uniqueID);
        }
    }

    internal void Add(Case c)
    {
        Cases[c.Patient] = c;
        ById[c.Illness.loadID] = c;
        if (c.Patient.IsColonist) SickColonists.Add(c.Patient);
        c.MapId = Map.uniqueID;
        c.LetterId = LetterId;
    }

    internal static bool Person(Pawn p) => p != null && !p.Dead && p.RaceProps.Humanlike
        && p.RaceProps.IsFlesh && !p.RaceProps.Dryad;

    internal static bool Indoors(Room room) =>
        room != null && room.ProperRoom && !room.IsDoorway && !room.UsesOutdoorTemperature;

    internal bool Eligible(Pawn target) => Eligible(target, Rule.incident);

    internal static bool Eligible(Pawn target, IncidentDef incident) =>
        Person(target) && incident.diseaseDevelopmentStage.Has(target.DevelopmentalStage)
        && !(target.ageTracker.CurLifeStage == LifeStageDefOf.HumanlikeBaby && Find.Storyteller.difficulty.babiesAreHealthy)
        && !target.health.hediffSet.HasHediff(incident.diseaseIncident) && !Case.Protected(target, incident.diseaseIncident);

    internal bool AtCap(Pawn target)
    {
        if (!target.IsColonist) return false;
        if (Population < 0)
        {
            Population = Map.mapPawns.ColonistsSpawnedCount;
            foreach (var carrier in Map.mapPawns.AllPawnsSpawned)
                if (carrier.carryTracker?.CarriedThing is Pawn { IsColonist: true }) Population++;
        }
        return SickColonists.Count >= Rules.Tuning.Cap(Population);
    }

    // The chance of one contact. The demonstration shows this very number.
    internal float Chance(Case source, Pawn target, Act act, Room room, int skill = 0, float? cookProtection = null)
    {
        if (source.Passed >= Rules.Tuning.secondaryLimit || !Eligible(target)) return 0f;
        float factor = target.health.immunity.DiseaseContractChanceFactor(Def);
        if (factor <= 0f) return 0f;
        float chance = Rules.Tuning.Risk(Rule, act, ContactTracingMod.Options.spread, Cases.Count,
            room.GetStat(RoomStatDefOf.Cleanliness), skill, Masks.Protection(target, false),
            cookProtection ?? Masks.Protection(source.Patient, true));
        // Apply vanilla protection after the clamp. Even a high slider cannot cancel it.
        return chance * factor;
    }

    // The demonstration keeps its own list of every roll: who, whom, how, the chance and what came of it.
    internal static System.Action<HediffDef, Pawn, Pawn, Act, float, bool> Rolled;

    internal bool RecordContact(Case source, Pawn target, Act act)
    {
        if (source.Patient == target || !source.Infectious(Rule) || !Person(target)) return false;
        // Whoever is known to be ill already is not exposed once more.
        if (Cases.TryGetValue(target, out var own) && own.Illness.Visible) Contacts.Record(target);
        else Contacts.Record(source.Patient, target, act);
        return true;
    }

    internal void Expose(Case source, Pawn target, Act act, Room room, int skill = 0, float? cookProtection = null)
    {
        if (RecordContact(source, target, act))
            Roll(source, target, act, Chance(source, target, act, room, skill, cookProtection));
    }

    internal void Roll(Case source, Pawn target, Act act, float chance)
    {
        float shown = Rolled == null || AtCap(target) ? 0f : chance;
        bool caught = Rand.Chance(chance) && !AtCap(target) && Infect(source, target, act);
        Rolled?.Invoke(Def, source.Patient, target, act, shown, caught);
    }

    private bool Infect(Case source, Pawn target, Act act)
    {
        if (!HediffGiverUtility.TryApply(target, Def, partsToAffect: null)) return false;
        var h = target.health.hediffSet.GetFirstHediffOfDef(Def);
        if (h == null) return false;
        source.Passed++;
        var caught = Case.For(h);
        caught.From = source.Patient.LabelShort;
        caught.FromId = source.Patient.thingIDNumber;
        caught.Activity = act.ToString();
        caught.Day = GenDate.DaysPassed + 1;
        return true;
    }
}

[HarmonyPatch]
internal static class Surveillance
{
    // Keep an empty outbreak until the end of the tick. Carrying briefly despawns
    // the patient before the successful pickup reports the contact.
    private static readonly Dictionary<Map, List<Outbreak>> active = new();
    private static readonly HashSet<Map> changed = new();
    internal static bool Enabled => active.Count != 0 && ContactTracingMod.Options.spread > 0f;

    internal static List<Outbreak> On(Map map) =>
        Enabled && map != null && active.TryGetValue(map, out var list) ? list : null;

    // What is known stays known while the spread is paused.
    internal static List<Outbreak> Known(Map map) =>
        map != null && active.TryGetValue(map, out var list) ? list : null;

    internal static bool Tracking(Trace trace)
    {
        foreach (var list in active.Values)
            foreach (var outbreak in list)
                if (outbreak.Contacts == trace) return true;
        return false;
    }

    internal static void Register(Case c)
    {
        var h = c.Illness;
        if (!Outbreak.Person(h.pawn)) return;
        var map = h.pawn.MapHeld;
        if (map == null || (!h.pawn.Spawned && h.pawn.CarriedBy == null)) return;
        if (!active.TryGetValue(map, out var list)) active.Add(map, list = new());
        var outbreak = list.Find(o => o.Def == h.def);
        if (outbreak == null)
            list.Add(outbreak = new Outbreak(map, h.def, c));
        changed.Add(map);
        outbreak.Add(c);
    }

    internal static void Forget(Map map, Pawn p, HediffDef def = null)
    {
        if (map == null || !active.TryGetValue(map, out var list)) return;
        foreach (var o in list)
        {
            if ((def != null && o.Def != def) || !o.Cases.Remove(p, out var c)) continue;
            o.ById.Remove(c.Illness.loadID);
            o.SickColonists.Remove(p);
            changed.Add(map);
        }
    }

    // Conversion, release and enslavement can change who counts as a colonist
    // without changing their disease. Avoid recounting patients on each roll.
    [HarmonyPostfix, HarmonyPatch(typeof(MapPawns), nameof(MapPawns.RegisterPawn))]
    private static void Joined(Map ___map, Pawn p)
    {
        // Carried patients don't receive their own spawn notification on load.
        if (p.carryTracker?.CarriedThing is Pawn carried) RegisterCarried(carried);
        if (active.Count == 0 || !active.TryGetValue(___map, out var list)) return;
        foreach (var o in list)
        {
            o.Population = -1;
            if (o.Cases.ContainsKey(p) && p.IsColonist) o.SickColonists.Add(p);
        }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(MapPawns), nameof(MapPawns.DeRegisterPawn))]
    private static void Left(Map ___map, Pawn p)
    {
        if (active.Count == 0 || !active.TryGetValue(___map, out var list)) return;
        foreach (var o in list)
        {
            o.Population = -1;
            o.SickColonists.Remove(p);
        }
        // Faction changes also update the registry, but leave the pawn spawned.
        if (p.Spawned) return;
        Forget(___map, p);
        if (p.carryTracker?.CarriedThing is Pawn carried) Forget(___map, carried);
    }

    private static void RegisterCarried(Pawn carried)
    {
        foreach (var h in carried.health.hediffSet.hediffs)
            if (Rules.Diseases.ContainsKey(h.def) && Case.For(h) is Case c) Register(c);
    }

    private static void CarryChanged(Map map)
    {
        if (map != null && active.TryGetValue(map, out var list))
            foreach (var o in list) o.Population = -1;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ThingOwner), "NotifyAdded")]
    private static void PickedUp(ThingOwner __instance, Thing item)
    {
        if (active.Count == 0 || item is not Pawn carried || __instance.Owner is not Pawn_CarryTracker hands) return;
        CarryChanged(hands.pawn.Map);
        RegisterCarried(carried);
        Acts.Contact(hands.pawn, carried, Act.Carry);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ThingOwner), "NotifyRemoved")]
    private static void PutDown(ThingOwner __instance, Thing item)
    {
        if (active.Count == 0 || item is not Pawn carried || __instance.Owner is not Pawn_CarryTracker hands) return;
        CarryChanged(hands.pawn.Map);
        Forget(hands.pawn.Map, carried);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Map), nameof(Map.Dispose))]
    private static void Clear(Map __instance)
    {
        active.Remove(__instance);
        changed.Remove(__instance);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Map), nameof(Map.MapPostTick))]
    internal static void Tick(Map __instance)
    {
        if (active.Count == 0 || !active.TryGetValue(__instance, out var list)) return;
        if (changed.Remove(__instance))
        {
            list.RemoveAll(o => o.Cases.Count == 0);
            if (Masks.Automatic(__instance)) Masks.Reconsider(__instance);
            if (list.Count == 0) { active.Remove(__instance); return; }
            if (Enabled) foreach (var o in list) o.Announce();
        }
        if (__instance.IsHashIntervalTick(GenDate.TicksPerHour)) Hour(__instance, Find.TickManager.TicksGame);
    }

    internal static void Hour(Map map, int now)
    {
        if (On(map) is not { } list) return;
        foreach (var o in list)
        {
            o.Announce();
            o.SampleRooms(now);
        }
    }

    // Maps load before pawns spawn. Seed the same index that Register fills,
    // even if spread is paused. Once bound, only the letter saves the trace.
    [HarmonyPostfix, HarmonyPatch(typeof(Map), nameof(Map.ExposeData))]
    private static void PendingContacts(Map __instance)
    {
        if (Scribe.mode is not (LoadSaveMode.Saving or LoadSaveMode.LoadingVars)) return;
        active.TryGetValue(__instance, out var list);
        foreach (var def in Rules.Diseases.Keys)
        {
            var o = list?.Find(x => x.Def == def && x.LetterId < 0 && x.Cases.Count > 0);
            var pending = Trace.Pending(__instance, def, o?.Contacts);
            if (pending == null) continue;
            if (list == null) active.Add(__instance, list = new());
            list.Add(new Outbreak(__instance, def, null, pending));
            changed.Add(__instance);
        }
    }

    // Protection outlives the last active case, including on world pawns.
    [HarmonyPostfix, HarmonyPatch(typeof(ImmunityHandler), nameof(ImmunityHandler.ExposeData))]
    private static void SaveProtection(ImmunityHandler __instance)
    {
        if (Scribe.mode is LoadSaveMode.Saving or LoadSaveMode.LoadingVars)
            Case.SaveProtection(__instance.pawn);
    }
}
