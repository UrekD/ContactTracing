using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ContactTracing;

// Lines on the map from whoever is selected to the people they met while one of them was infectious.
// They show what the Health tab and the letter already tell: an illness nobody has noticed draws nothing.
[HarmonyPatch, StaticConstructorOnStartup]
internal static class Lines
{
    internal const int Most = 40;
    private const float Width = 0.2f, Radius = 0.58f;
    internal const int Dashes = 24;

    internal readonly record struct Line(Pawn From, Pawn To, bool Ill, float Weight, int Tick);

    private static readonly Color ill = new(0.93f, 0.24f, 0.22f), exposed = new(1f, 0.85f, 0.25f);
    private static readonly Material illLine = Get("Line", ill), exposedLine = Get("Line", exposed),
        illRing = Get("Ring", ill), exposedRing = Get("Ring", exposed);

    // Filled anew at every picture with somebody selected, so they are kept.
    private static readonly HashSet<int> chosen = new();
    private static readonly Dictionary<int, Pawn> here = new();
    private static readonly Dictionary<(int, int), Line> found = new();
    private static readonly List<Line> lines = new();
    private static readonly Dictionary<Pawn, bool> rings = new();
    private static readonly System.Comparison<Line> order = Compare;

    private static Material Get(string name, Color color) =>
        MaterialPool.MatFrom("ContactTracing/" + name, ShaderDatabase.Transparent, color);

    // Who fell ill comes first, then the closest and the latest contact. The ids keep the order from flickering.
    private static int Compare(Line a, Line b)
    {
        int by = b.Ill.CompareTo(a.Ill);
        if (by == 0) by = b.Weight.CompareTo(a.Weight);
        if (by == 0) by = b.Tick.CompareTo(a.Tick);
        if (by == 0) by = a.From.thingIDNumber.CompareTo(b.From.thingIDNumber);
        return by != 0 ? by : a.To.thingIDNumber.CompareTo(b.To.thingIDNumber);
    }

    internal static List<Line> Around(Map map, List<object> selected)
    {
        lines.Clear();
        if (Surveillance.Known(map) is not { } outbreaks) return lines;
        chosen.Clear();
        foreach (var thing in selected)
            if (thing is Pawn p) chosen.Add(p.thingIDNumber);
        if (chosen.Count == 0) return lines;
        foreach (var p in map.mapPawns.AllPawnsSpawned)
            if (Outbreak.Person(p) && !p.Fogged() && !p.IsHiddenFromPlayer()) here[p.thingIDNumber] = p;
        int now = Find.TickManager.TicksGame;
        foreach (var o in outbreaks)
        {
            foreach (var c in o.Cases.Values)
                if (c.Illness.Visible) Add(c.FromId, c.Patient.thingIDNumber, true, 0f, 0);
            foreach (var (pair, last) in o.Contacts.Met)
                if (Trace.Counts(last.tick, now) && here.TryGetValue(pair.source, out var source)
                    && o.Cases.TryGetValue(source, out var c) && c.Illness.Visible)
                    Add(pair.source, pair.other, false, Rules.Tuning.Weight(last.act), last.tick);
        }
        lines.AddRange(found.Values);
        found.Clear();
        here.Clear();
        lines.Sort(order);
        if (lines.Count > Most) lines.RemoveRange(Most, lines.Count - Most);
        return lines;
    }

    // One line for two people, whatever they gave each other.
    private static void Add(int from, int to, bool ill, float weight, int tick)
    {
        if (!chosen.Contains(from) && !chosen.Contains(to)
            || !here.TryGetValue(from, out var a) || !here.TryGetValue(to, out var b)) return;
        var line = new Line(a, b, ill, weight, tick);
        var pair = from < to ? (from, to) : (to, from);
        if (!found.TryGetValue(pair, out var old) || Compare(line, old) < 0) found[pair] = line;
    }

    // Everybody has one ring. Red wins: a red line, or an illness the player can see.
    private static void Ring(Pawn p, bool red)
    {
        foreach (var o in Surveillance.Known(p.Map))
            red |= o.Cases.TryGetValue(p, out var c) && c.Illness.Visible;
        rings[p] = red || rings.GetValueOrDefault(p);
    }

    internal static bool Wanted => ContactTracingMod.Options.lines && Find.Selector.NumSelected != 0
        && !Find.ScreenshotModeHandler.Active;

    [HarmonyPostfix, HarmonyPatch(typeof(SelectionDrawer), nameof(SelectionDrawer.DrawSelectionOverlays))]
    private static void Draw()
    {
        if (!Wanted || Around(Find.CurrentMap, Find.Selector.SelectedObjects).Count == 0) return;
        // From far away a thin line would vanish.
        float scale = Mathf.Clamp(Find.CameraDriver.ZoomRootSize / 24f, 1f, 2.5f);
        // Lines run below people, like the game's own paths, so that no dash crosses a face. Rings lie on top.
        float low = AltitudeLayer.ItemImportant.AltitudeFor(), top = AltitudeLayer.MetaOverlays.AltitudeFor();
        float radius = Radius * Mathf.Sqrt(scale);
        foreach (var line in lines)
        {
            Stroke(line.From.DrawPos.WithY(low), line.To.DrawPos.WithY(low), line.Ill, radius, scale);
            Ring(line.From, line.Ill);
            Ring(line.To, line.Ill);
        }
        // A line as wide as it is long is a square, and the ring is drawn on it.
        var half = new Vector3(0f, 0f, radius);
        foreach (var (p, red) in rings)
        {
            var at = p.DrawPos.WithY(top);
            GenDraw.DrawLineBetween(at - half, at + half, red ? illRing : exposedRing, 2f * radius);
        }
        rings.Clear();
        lines.Clear();
    }

    // Solid with an arrowhead or dashed, so that nobody has to tell red from yellow.
    private static void Stroke(Vector3 from, Vector3 to, bool ill, float radius, float scale)
    {
        float length = (to - from).magnitude;
        if (length < 0.1f) return;
        var along = (to - from) / length;
        float gap = Mathf.Min(radius, length * 0.4f), width = Width * scale;
        from += along * gap;
        to -= along * gap;
        length -= 2f * gap;
        if (ill)
        {
            GenDraw.DrawLineBetween(from, to, illLine, width);
            float barb = Mathf.Min(0.6f * scale, length);
            GenDraw.DrawLineBetween(to, to - along.RotatedBy(32f) * barb, illLine, width);
            GenDraw.DrawLineBetween(to, to - along.RotatedBy(-32f) * barb, illLine, width);
            return;
        }
        for (int i = 0; i < Dashes; i++)
            if (Dash(i, length, scale) is var (start, end) && end > start)
                GenDraw.DrawLineBetween(from + along * start, from + along * end, exposedLine, width);
    }

    // Dashes keep their length and the last one is cut off. Fitting a whole number of them into the line
    // made all of them jump each time somebody had walked another cell.
    internal static (float start, float end) Dash(int i, float length, float scale)
    {
        float each = Mathf.Max(0.8f * scale, length / Dashes);
        return (each * i, Mathf.Min(each * (i + 0.6f), length));
    }
}
