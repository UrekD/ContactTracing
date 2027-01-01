using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ContactTracing;

[HarmonyPatch]
internal sealed class Trace
{
    private static readonly ConditionalWeakTable<Letter, Trace> traces = new();
    private int mapId;
    private Dictionary<int, int> lastContact = new();
    // Who was near whom while ill, and how closely. Lines on the map need the pair, the letter only the people.
    internal readonly Dictionary<(int source, int other), (int tick, Act act)> Met = new();

    internal Trace(int mapId) => this.mapId = mapId;

    internal static Trace Restore(Map map, int id)
    {
        if (id >= 0)
            foreach (var item in Find.Archive.ArchivablesListForReading)
                if (item is Letter l && l.ID == id && traces.TryGetValue(l, out var saved)
                    && saved.mapId == map.uniqueID) return saved;
        return null;
    }

    // Archive checks this separately from player pins. Keep the trace through a
    // temporary despawn or a pause in spread, until the outbreak is retired.
    [HarmonyPostfix, HarmonyPatch(typeof(Letter), "RimWorld.IArchivable.get_CanCullArchivedNow")]
    private static void KeepActive(Letter __instance, ref bool __result)
    {
        if (__result && traces.TryGetValue(__instance, out var trace) && Surveillance.Tracking(trace))
            __result = false;
    }

    internal void Record(Pawn p) => lastContact[p.thingIDNumber] = Find.TickManager.TicksGame;
    internal void Record(Pawn source, Pawn p, Act act)
    {
        Record(p);
        var pair = (source.thingIDNumber, p.thingIDNumber);
        int now = Find.TickManager.TicksGame;
        // The closest contact counts as long as the two keep meeting.
        if (Met.TryGetValue(pair, out var old) && Counts(old.tick, now)
            && Rules.Tuning.Weight(old.act) > Rules.Tuning.Weight(act)) act = old.act;
        Met[pair] = (now, act);
    }

    internal void Attach(Letter letter) => traces.Add(letter, this);

    internal static Trace Pending(Map map, HediffDef def, Trace trace)
    {
        var dates = trace?.lastContact;
        if (Scribe.mode == LoadSaveMode.Saving && dates is not { Count: > 0 }) return null;
        Scribe_Collections.Look(ref dates, "ContactTracingPending_" + def.defName, LookMode.Value, LookMode.Value);
        if (Scribe.mode == LoadSaveMode.LoadingVars)
            trace = dates is { Count: > 0 } ? new Trace(map.uniqueID) { lastContact = dates } : null;
        trace?.SavePairs("ContactTracingPendingPairs_" + def.defName);
        return Scribe.mode == LoadSaveMode.LoadingVars ? trace : null;
    }

    // Four numbers for each pair. A version without the lines skips the whole list.
    private void SavePairs(string label)
    {
        if (Scribe.mode is not (LoadSaveMode.Saving or LoadSaveMode.LoadingVars)) return;
        var saved = new List<int>();
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            int now = Find.TickManager.TicksGame;
            foreach (var (pair, last) in Met)
                if (Counts(last.tick, now)) saved.AddRange(new[] { pair.source, pair.other, last.tick, (int)last.act });
            if (saved.Count == 0) return;
        }
        Scribe_Collections.Look(ref saved, label, LookMode.Value);
        if (Scribe.mode == LoadSaveMode.Saving || saved == null) return;
        for (int i = 0; i + 3 < saved.Count; i += 4) Met[(saved[i], saved[i + 1])] = (saved[i + 2], (Act)saved[i + 3]);
    }

    internal static bool Counts(int tick, int now) => now - tick <= Rules.Tuning.traceDays * GenDate.TicksPerDay;

    internal bool Recent(int id, int now) => lastContact.TryGetValue(id, out int tick) && Counts(tick, now);

    private List<Pawn> Contacts()
    {
        var result = new List<Pawn>();
        var map = Find.Maps.Find(m => m.uniqueID == mapId);
        if (map != null)
            foreach (var p in map.mapPawns.AllPawnsSpawned)
                if (!p.Dead && Recent(p.thingIDNumber, Find.TickManager.TicksGame)) result.Add(p);
        return result;
    }

    private void Select()
    {
        var people = Contacts();
        if (people.Count == 0) return;
        CameraJumper.TryJump(people[0].Position, people[0].Map);
        Find.Selector.ClearSelection();
        foreach (var p in people) Find.Selector.Select(p, playSound: false);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(StandardLetter), nameof(StandardLetter.Choices), MethodType.Getter)]
    private static void Choices(StandardLetter __instance, ref IEnumerable<DiaOption> __result)
    {
        if (!traces.TryGetValue(__instance, out var trace)) return;
        int count = trace.Contacts().Count;
        var option = new DiaOption("ContactTracing_Select".Translate(count))
        {
            resolveTree = true, action = trace.Select
        };
        if (count == 0) option.Disable("ContactTracing_Empty".Translate());
        var choices = new List<DiaOption> { option };
        choices.AddRange(__result);
        __result = choices;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Letter), nameof(Letter.ExposeData))]
    private static void Save(Letter __instance)
    {
        if (!traces.TryGetValue(__instance, out var trace))
        {
            if (Scribe.mode != LoadSaveMode.LoadingVars) return;
            int id = -1;
            Scribe_Values.Look(ref id, "ContactTracingTraceMap", -1);
            if (id < 0) return;
            trace = new Trace(id);
            trace.Attach(__instance);
        }
        else Scribe_Values.Look(ref trace.mapId, "ContactTracingTraceMap", -1);
        Scribe_Collections.Look(ref trace.lastContact, "ContactTracingContacts", LookMode.Value, LookMode.Value);
        trace.lastContact ??= new();
        trace.SavePairs("ContactTracingPairs");
    }

    // Keep the worker's first pick. Vanilla still checks immunity and builds
    // the letter and look targets from the people it actually made sick.
    [HarmonyPostfix, HarmonyPatch(typeof(IncidentWorker_DiseaseHuman), "ActualVictims")]
    private static void FirstPatients(IncidentWorker_DiseaseHuman __instance, IncidentParms parms,
        ref IEnumerable<Pawn> __result)
    {
        if (!LimitIncident(__instance, parms.target)) return;
        __result = ContactTracingMod.Options.Start == FirstCases.One ? __result.Take(1)
            : Together(__instance, (Map)parms.target, __result);
    }

    private static readonly System.Func<IncidentWorker_Disease, IIncidentTarget, IEnumerable<Pawn>> candidates =
        AccessTools.MethodDelegate<System.Func<IncidentWorker_Disease, IIncidentTarget, IEnumerable<Pawn>>>(
            AccessTools.Method(typeof(IncidentWorker_Disease), "PotentialVictims"));

    // 70% one, 22% two, 8% three, within a third of the colony. The others were near the first
    // and have no protection, so that all of them fall ill and the letter names nobody else.
    private static IEnumerable<Pawn> Together(IncidentWorker_Disease worker, Map map, IEnumerable<Pawn> picks)
    {
        if (picks.FirstOrDefault() is not { } first) yield break;
        yield return first;
        float roll = Rand.Value;
        int others = Mathf.Min(roll < 0.7f ? 0 : roll < 0.92f ? 1 : 2,
            map.mapPawns.ColonistsSpawnedCount / Mathf.Max(1, Rules.Tuning.colonistsPerCase) - 1);
        if (others <= 0 || !Unprotected(first, worker.def)) yield break;
        foreach (var p in candidates(worker, map).Where(p => p != first && Near(first, p) && Unprotected(p, worker.def))
                     .InRandomOrder().Take(others)) yield return p;
    }

    internal static bool Unprotected(Pawn p, IncidentDef def) => Outbreak.Eligible(p, def)
        && p.health.immunity.DiseaseContractChanceFactor(def.diseaseIncident) >= 1f;

    // Their beds share a small room, or the game's own social log has them talking in the last day.
    // The audience of a speech stands in one entry too, but its members only listened.
    internal static bool Near(Pawn a, Pawn b)
    {
        var room = a.ownership?.OwnedBed?.GetRoom();
        return Outbreak.Shared(room) && room == b.ownership?.OwnedBed?.GetRoom()
            || Find.PlayLog.AllEntries.Any(e => e is PlayLogEntry_Interaction and not PlayLogEntry_InteractionWithMany
                && e.Age <= GenDate.TicksPerDay && e.Concerns(a) && e.Concerns(b));
    }

    internal static bool LimitIncident(IncidentWorker worker, IIncidentTarget target)
    {
        var settings = ContactTracingMod.Options;
        if (settings.Start == FirstCases.Game || settings.spread <= 0f || target is not Map { IsPlayerHome: true }) return false;
        var def = worker.def;
        return worker.GetType() == typeof(IncidentWorker_DiseaseHuman) && def?.modContentPack?.IsCoreMod == true
            && def.defName is "Disease_Flu" or "Disease_Plague" && def.diseaseIncident != null
            && Rules.Diseases.TryGetValue(def.diseaseIncident, out var rule) && rule.incident == def;
    }

    // The disease worker passes the same LookTargets object to LetterMaker.
    // Reuse that letter even for an incident which seeded several cases.
    [HarmonyPostfix, HarmonyPatch(typeof(IncidentWorker), nameof(IncidentWorker.SendIncidentLetter))]
    private static void Incident(IncidentDef def, IncidentParms parms, LookTargets lookTargets)
    {
        if (def?.diseaseIncident == null || parms.target is not Map map || lookTargets == null) return;
        var outbreak = Surveillance.On(map)?.Find(o => o.Def == def.diseaseIncident);
        if (outbreak == null || outbreak.LetterId >= 0 || outbreak.Cases.Count == 0) return;
        var letter = Find.LetterStack.LettersListForReading.FindLast(l => l.lookTargets == lookTargets);
        if (letter is StandardLetter standard) outbreak.Bind(standard);
    }

    internal static string Tooltip(Case c)
    {
        if (!Outbreak.Person(c.Patient)) return null;
        TaggedString text = string.IsNullOrEmpty(c.From)
            ? "ContactTracing_Unknown".Translate()
            : ("ContactTracing_" + c.Activity).Translate(c.From, c.Day);
        if (ContactTracingMod.Options.spread > 0f && c.Infectious(Rules.Diseases[c.Def]))
            text += "\n" + "ContactTracing_Isolate".Translate();
        return text;
    }
}

internal sealed partial class Outbreak
{
    internal void Bind(StandardLetter letter)
    {
        letter.Text += "\n\n" + "ContactTracing_Next".Translate(Rules.Tuning.traceDays);
        LetterId = letter.ID;
        Contacts.Attach(letter);
        foreach (var c in Cases.Values) c.LetterId = LetterId;
    }

    internal void Announce()
    {
        // A letter nobody receives would take the contacts with it. Until one may come, the map keeps them.
        if (LetterId >= 0 || Demo.Silent) return;
        foreach (var c in Cases.Values)
        {
            if (!c.Illness.Visible) continue;
            var letter = (StandardLetter)LetterMaker.MakeLetter("ContactTracing_Outbreak".Translate(Def.LabelCap),
                "ContactTracing_First".Translate(c.Patient.LabelShort, Def.label),
                LetterDefOf.NegativeEvent, new LookTargets(c.Patient));
            Bind(letter);
            Find.LetterStack.ReceiveLetter(letter);
            break;
        }
    }
}
