using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace ContactTracing;

[HarmonyPatch]
internal static class Acts
{
    internal static void Contact(Pawn actor, Pawn other, Act act)
    {
        if (!Surveillance.Enabled || actor == other || actor == null || other == null) return;
        var list = Surveillance.On(actor.Map);
        if (list == null || actor.Map != other.MapHeld || !Outbreak.Person(actor) || !Outbreak.Person(other)) return;
        foreach (var o in list)
        {
            bool first = o.Cases.TryGetValue(actor, out var a);
            bool second = o.Cases.TryGetValue(other, out var b);
            if (!first && !second) continue;
            var room = other.GetRoom();
            if (!Outbreak.Indoors(room) || !Outbreak.Indoors(actor.GetRoom())) return;
            int skill = act == Act.Tend ? actor.skills?.GetSkill(SkillDefOf.Medicine)?.Level ?? 0 : 0;
            if (first) o.Expose(a, other, act, room, skill);
            if (second) o.Expose(b, actor, act, room, skill);
        }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Pawn_InteractionsTracker), nameof(Pawn_InteractionsTracker.TryInteractWith))]
    private static void Talk(bool __result, Pawn ___pawn, Pawn recipient)
    {
        if (__result) Contact(___pawn, recipient, Act.Talk);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(TendUtility), nameof(TendUtility.DoTend))]
    private static void BeforeTend(Pawn patient, out bool __state) =>
        __state = Surveillance.On(patient.Map) != null && patient.health.HasHediffsNeedingTend();

    [HarmonyPostfix, HarmonyPatch(typeof(TendUtility), nameof(TendUtility.DoTend))]
    private static void Tended(Pawn doctor, Pawn patient, bool __state)
    {
        if (__state) Contact(doctor, patient, Act.Tend);
    }

    // Unique ingredients are already consumed. Vanilla checks the bill again
    // after marking it complete and counts the operation only if it was applied.
    [HarmonyPrefix, HarmonyPatch(typeof(Bill_Medical), nameof(Bill_Medical.Notify_IterationCompleted))]
    private static void BeforeOperation(Bill_Medical __instance, Pawn billDoer, out (Pawn patient, int count) __state) =>
        __state = Surveillance.On(billDoer?.Map) == null ? default
            : (__instance.GiverPawn, billDoer.records.GetAsInt(RecordDefOf.OperationsPerformed));

    [HarmonyPostfix, HarmonyPatch(typeof(Bill_Medical), nameof(Bill_Medical.Notify_IterationCompleted))]
    private static void Operated(Pawn billDoer, (Pawn patient, int count) __state)
    {
        if (__state.patient != null && billDoer.records.GetAsInt(RecordDefOf.OperationsPerformed) > __state.count)
            Contact(billDoer, __state.patient, Act.Surgery);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Toils_LayDown), nameof(Toils_LayDown.LayDown))]
    private static void Resting(Toil __result, bool hasBed)
    {
        if (hasBed) WatchRest(__result);
    }

    private static void WatchRest(Toil toil)
    {
        toil.initAction += () =>
        {
            if (!Surveillance.Enabled || toil.actor?.CurrentBed() is not Building_Bed bed) return;
            foreach (var other in bed.CurOccupants) Contact(toil.actor, other, Act.Bed);
        };
    }
}

internal sealed partial class Outbreak
{
    // One room sample per disease. Require the same infectious person and
    // exposed occupants at both ends of an hour.
    private Dictionary<Room, HashSet<int>> previous = new();

    private int lastSample;

    private static bool OpenDoor(Room room)
    {
        foreach (var region in room.Regions)
            foreach (var neighbor in region.Neighbors)
                if (neighbor.door?.Open == true) return true;
        return false;
    }

    internal static bool Shared(Room room) =>
        room != null && room.CellCount <= Rules.Tuning.roomCells && Indoors(room) && room.OpenRoofCount == 0;

    private bool Healthy(Pawn p, Room room, ref bool sleeper)
    {
        if (!Person(p) || p.GetRoom() != room || Cases.ContainsKey(p)) return false;
        if (p.InBed() || !p.Awake()) sleeper = true;
        return true;
    }

    private static bool Isolated(Case c, bool healthySleeper) =>
        !healthySleeper && c.Patient.CurrentBed()?.Medical == true;

    // The chance of one person in the next full hour if nobody moves. The
    // demonstration shows it. SampleRooms below does the rolling.
    internal float Hourly(Pawn target)
    {
        var room = target.GetRoom();
        if (!Shared(room) || OpenDoor(room)) return 0f;
        int people = 0;
        bool sleeper = false, present = false;
        foreach (var p in room.ContainedThings<Pawn>())
        {
            if (!Healthy(p, room, ref sleeper)) continue;
            people++;
            present |= p == target;
        }
        Case source = null;
        foreach (var c in Cases.Values)
            if (c.Patient.Spawned && c.Infectious(Rule) && c.Patient.GetRoom() == room && !Isolated(c, sleeper)
                && (source == null || c.Passed < source.Passed)) source = c;
        return source == null || !present || AtCap(target) ? 0f : Chance(source, target, Act.Room, room) / people;
    }

    internal void SampleRooms(int now)
    {
        if (now - lastSample != GenDate.TicksPerHour) previous.Clear();
        lastSample = now;
        var rooms = new Dictionary<Room, List<Case>>();
        foreach (var c in Cases.Values)
        {
            c.RememberImmunity();
            if (!c.Patient.Spawned || !c.Infectious(Rule)) continue;
            var room = c.Patient.GetRoom();
            if (!Shared(room)) continue;
            if (!rooms.TryGetValue(room, out var sources)) rooms.Add(room, sources = new());
            sources.Add(c);
        }
        var current = new Dictionary<Room, HashSet<int>>();
        foreach (var (room, sources) in rooms)
        {
            if (OpenDoor(room)) continue;
            previous.TryGetValue(room, out var last);
            var present = new HashSet<int>();
            var targets = new List<Pawn>();
            bool healthySleeper = false;
            foreach (var p in room.ContainedThings<Pawn>())
            {
                if (!Healthy(p, room, ref healthySleeper)) continue;
                present.Add(p.thingIDNumber);
                if (last != null && last.Contains(p.thingIDNumber)) targets.Add(p);
            }
            current.Add(room, present);
            Case source = null;
            foreach (var c in sources)
            {
                if (Isolated(c, healthySleeper)) continue;
                // Hediff IDs distinguish a new case from a previously healthy occupant.
                present.Add(~c.Illness.loadID);
                if (last == null || !last.Contains(~c.Illness.loadID)) continue;
                // They spent the hour with every patient here, though only one may pass it on below.
                foreach (var p in targets) Contacts.Record(c.Patient, p, Act.Room);
                if (source == null || c.Passed < source.Passed) source = c;
            }
            if (source == null || targets.Count == 0) continue;
            Expose(source, targets.RandomElement(), Act.Room, room);
        }
        previous = current;
    }
}
