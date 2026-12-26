using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ContactTracing;

[HarmonyPatch]
internal sealed class Trace
{
    private static readonly ConditionalWeakTable<Letter, Trace> traces = new();
    private int mapId;
    private Dictionary<int, int> lastContact = new();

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
    internal void Attach(Letter letter) => traces.Add(letter, this);

    internal static Trace Pending(Map map, HediffDef def, Trace trace)
    {
        var dates = trace?.lastContact;
        if (Scribe.mode == LoadSaveMode.Saving && dates is not { Count: > 0 }) return null;
        Scribe_Collections.Look(ref dates, "ContactTracingPending_" + def.defName, LookMode.Value, LookMode.Value);
        return Scribe.mode == LoadSaveMode.LoadingVars && dates is { Count: > 0 }
            ? new Trace(map.uniqueID) { lastContact = dates } : null;
    }

    internal bool Recent(int id, int now) => lastContact.TryGetValue(id, out int tick)
        && now - tick <= Rules.Tuning.traceDays * GenDate.TicksPerDay;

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
        if (LetterId >= 0) return;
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
