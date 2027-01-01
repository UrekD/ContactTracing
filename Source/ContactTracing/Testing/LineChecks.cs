using System.Collections.Generic;
using System.Linq;
using Verse;

namespace ContactTracing.Testing;

internal static partial class AutoTest
{
    // After the ward, when nobody is ill. Afterwards nobody is ill again.
    // Somebody walks away a little at a time. No dash may move further than they did.
    private static void CheckDashes()
    {
        const float step = 0.05f;
        foreach (float scale in new[] { 1f, 2.5f })
            for (float length = 0.2f; length < 60f; length += step)
                for (int i = 0; i < Lines.Dashes; i++)
                {
                    var (start, end) = Lines.Dash(i, length, scale);
                    var (nextStart, nextEnd) = Lines.Dash(i, length + step, scale);
                    float moved = end <= start ? nextEnd - nextStart
                        : System.Math.Max(System.Math.Abs(nextStart - start), System.Math.Abs(nextEnd - end));
                    Expect(moved < step + 0.001f, $"dash {i} jumps by {moved} at {length} cells, scale {scale}");
                }
    }

    private static void CheckLines(Map map)
    {
        CheckDashes();
        var def = DefDatabase<HediffDef>.GetNamed("Flu");
        var people = map.mapPawns.FreeColonistsSpawned.Take(12).ToArray();
        Expect(people.Length == 12 && Surveillance.Known(map) == null, "twelve people and no outbreak");
        Pawn a = people[0], b = people[1], c = people[2];
        int now = Find.TickManager.TicksGame, old = now - Rules.Tuning.traceDays * RimWorld.GenDate.TicksPerDay;
        var options = ContactTracingMod.Options;
        var stages = def.stages.Where(s => s.becomeVisible).ToArray();

        Hediff Ill(Pawn p, Pawn from = null)
        {
            var h = p.health.AddHediff(def);
            if (from != null) Case.For(h).FromId = from.thingIDNumber;
            return h;
        }
        List<Lines.Line> Seen(params Pawn[] selected) => Lines.Around(map, selected.ToList<object>());
        bool One(Pawn from, Pawn to, bool ill, params Pawn[] selected) =>
            Seen(selected) is [var l] && l.From == from && l.To == to && l.Ill == ill;

        Rand.PushState(40);
        try
        {
            var first = Ill(a);
            var o = Surveillance.Known(map).Single();
            var met = o.Contacts.Met;
            Expect(Seen(a, b).Count == 0, "no contact, no line");
            Expect(o.RecordContact(Case.For(first), b, Act.Talk) && One(a, b, false, a), "ill person to contact");
            Expect(One(a, b, false, b) && One(a, b, false, a, b), "the way back, and one line for both");
            Expect(Seen().Count == 0 && Seen(c).Count == 0, "nobody or somebody else selected");

            options.spread = 0f;
            Expect(One(a, b, false, a), "a pause in spread hides nothing");
            options.spread = 1f;

            var key = (a.thingIDNumber, b.thingIDNumber);
            met[key] = (old, Act.Talk);
            Expect(One(a, b, false, a), "the last moment that counts");
            met[key] = (old - 1, Act.Talk);
            Expect(Seen(a).Count == 0, "too long ago");

            o.Contacts.Record(a, b, Act.Tend);
            o.Contacts.Record(a, b, Act.Talk);
            Expect(met[key] == (now, Act.Tend), "the closest contact counts");

            // Nobody sees the illness yet, first of the one who passes it on, then of the one who caught it.
            foreach (var s in stages) s.becomeVisible = false;
            Expect(!first.Visible && Seen(a).Count == 0 && Seen(b).Count == 0, "a hidden illness draws nothing");
            first.SetVisible();
            var second = Ill(b, a);
            Expect(!second.Visible && One(a, b, false, a) && One(a, b, false, b), "a hidden infection looks like a contact");
            second.SetVisible();
            Expect(One(a, b, true, a) && One(a, b, true, b), "ill through the other");
            foreach (var s in stages) s.becomeVisible = true;
            met[key] = (old - 1, Act.Talk);
            Expect(One(a, b, true, a), "who made whom ill stays known");

            Expect(o.RecordContact(Case.For(second), a, Act.Talk) && !met.ContainsKey((b.thingIDNumber, a.thingIDNumber)),
                "no exposure of somebody known to be ill");

            var (cell, rotation) = (b.Position, b.Rotation);
            b.DeSpawn();
            Expect(Seen(a).Count == 0, "gone from the map");
            GenSpawn.Spawn(b, cell, map, rotation);
            Expect(One(a, b, true, a), "back on the map");

            // Six patients who met everybody: 51 pairs, and the closest of them go first.
            foreach (var p in people.Skip(2).Take(4)) Ill(p);
            foreach (var p in people.Take(6))
                foreach (var q in people)
                    if (p != q) o.Contacts.Record(p, q, q == people[11] ? Act.Bed : Act.Room);
            var all = Seen(people);
            Expect(all.Count == Lines.Most && all[0].Ill && all.Count(l => l.Ill) == 1, "at most 40, the infection first");
            Expect(all.Skip(1).Take(6).All(l => l.To == people[11]) && all.Skip(7).All(l => l.To != people[11]), "the closest next");
            Expect(all.Select(l => (System.Math.Min(l.From.thingIDNumber, l.To.thingIDNumber),
                System.Math.Max(l.From.thingIDNumber, l.To.thingIDNumber))).Distinct().Count() == all.Count, "one line for two people");
            Expect(all.ToArray().SequenceEqual(Seen(people)), "the same order at every picture");

            Find.Selector.ClearSelection();
            Expect(options.lines && !Lines.Wanted, "nothing selected");
            Find.Selector.Select(a, playSound: false);
            Expect(Lines.Wanted, "on by default");
            RimWorld.SelectionDrawer.DrawSelectionOverlays();
            options.lines = false;
            Expect(!Lines.Wanted, "switched off");
        }
        finally
        {
            options.lines = true;
            options.spread = 1f;
            foreach (var s in stages) s.becomeVisible = true;
            Find.Selector.ClearSelection();
            foreach (var p in people)
                if (p.health.hediffSet.GetFirstHediffOfDef(def) is { } h) p.health.RemoveHediff(h);
            Surveillance.Tick(map);
            Rand.PopState();
        }
        Expect(Surveillance.Known(map) == null, "lines left an outbreak behind");
    }
}
