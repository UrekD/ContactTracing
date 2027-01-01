using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace ContactTracing;

// One try as it went: every roll of the mod in it, the chance it began with and how it ended.
internal sealed class Try
{
    private sealed class Contact
    {
        internal string From, To;
        internal Act Act;
        internal int Times;
        internal float Low, High;
    }

    private readonly List<Contact> contacts = new();
    private readonly int number;
    private readonly float chance;
    private string said;

    internal string Ending { get; private set; }
    internal bool Got { get; private set; }
    // How easily illness spread meanwhile: the slider can move while a scene is watched.
    internal float Weakest { get; private set; } = float.MaxValue;
    internal float Strongest { get; private set; }

    internal Try(int number, float chance)
    {
        this.number = number;
        this.chance = chance;
        Feel();
    }

    private void Feel()
    {
        Weakest = Mathf.Min(Weakest, ContactTracingMod.Options.spread);
        Strongest = Mathf.Max(Strongest, ContactTracingMod.Options.spread);
    }

    internal void Add(Pawn from, Pawn to, Act act, float chance)
    {
        Feel();
        var same = contacts.Find(c => c.Act == act && c.From == from.LabelShort && c.To == to.LabelShort);
        if (same == null) contacts.Add(same = new Contact { From = from.LabelShort, To = to.LabelShort, Act = act, Low = chance });
        same.Times++;
        same.Low = Mathf.Min(same.Low, chance);
        same.High = Mathf.Max(same.High, chance);
    }

    internal void Close(string ending, bool got, string said)
    {
        Feel();
        Ending = ending;
        Got = got;
        this.said = said;
    }

    private static string Percent(float chance) => chance.ToStringPercent("0.##");

    internal string Line(Station station)
    {
        string who = contacts.Count == 0 ? DemoWindow.Say("TryNone") : string.Join("; ", contacts.Select(c =>
            DemoWindow.Say("TryContact", c.From, c.To, DemoWindow.Say("By" + c.Act), c.Times,
                c.Low == c.High ? Percent(c.Low) : Percent(c.Low) + " - " + Percent(c.High))));
        string line = number + " | " + who;
        // A chain has no chance of its own: it goes on until it is over.
        if (station.Key != "Chain") line += " | " + DemoWindow.Say("TryChance", Percent(chance));
        line += " | " + DemoWindow.Say("Ended" + Ending, station.Well.LabelShort);
        return said == null ? line : line + " | " + said;
    }
}

// Nobody has to trust the counter: these are the tries it counted.
internal sealed class TriesWindow : Window
{
    private const float Row = 22f;

    private readonly Demo demo;
    private Vector2 scroll;
    private int shown;

    internal TriesWindow(Demo demo)
    {
        this.demo = demo;
        layer = WindowLayer.GameUI;
        closeOnAccept = preventCameraMotion = absorbInputAroundWindow = false;
        draggable = resizeable = doCloseX = true;
    }

    protected override float Margin => 12f;
    public override Vector2 InitialSize => new(Mathf.Clamp(UI.screenWidth - 460f, 400f, 940f), Mathf.Clamp(UI.screenHeight * 0.4f, 260f, 460f));

    protected override void SetInitialSizeAndPosition() =>
        windowRect = new Rect(20f, 60f, InitialSize.x, InitialSize.y).Rounded();

    // What the tries were made with. The slider may stand elsewhere by now.
    private static string Strength(List<Try> tries)
    {
        if (tries.Count == 0) return ContactTracingMod.Options.spread.ToStringPercent();
        string low = tries.Min(t => t.Weakest).ToStringPercent(), high = tries.Max(t => t.Strongest).ToStringPercent();
        return low == high ? low : low + " - " + high;
    }

    internal static string Header(Runner runner)
    {
        var station = runner.Station;
        string endings = string.Join(", ", runner.Tries.GroupBy(t => t.Ending)
            .Select(g => DemoWindow.Say("Ended" + g.Key, station.Well.LabelShort) + ": " + g.Count()));
        return DemoWindow.Say("TryHeader", LoadedModManager.GetMod<ContactTracingMod>().Content.ModMetaData.ModVersion,
                DemoWindow.Say(station.Key), DemoWindow.Say(station.Key + "_" + station.Now.Key), station.Def.label)
            + "\n" + DemoWindow.Say("TryTotals", Strength(runner.Tries), runner.Tries.Count, endings);
    }

    internal static string Whole(Runner runner) =>
        Header(runner) + "\n" + string.Join("\n", runner.Tries.Select(t => t.Line(runner.Station)));

    public override void DoWindowContents(Rect inRect)
    {
        var runner = demo.Runner;
        if (runner == null) return;
        var tries = runner.Tries;

        Text.Font = GameFont.Small;
        string header = Header(runner);
        float top = Text.CalcHeight(header, inRect.width - 30f);
        Widgets.Label(new Rect(0f, 0f, inRect.width - 30f, top), header);
        if (Widgets.ButtonText(new Rect(0f, top + 4f, 140f, 26f), DemoWindow.Say("Copy"), active: tries.Count > 0) && tries.Count > 0)
        {
            GUIUtility.systemCopyBuffer = Whole(runner);
            Messages.Message(DemoWindow.Say("Copied", tries.Count), MessageTypeDefOf.SilentInput, historical: false);
        }

        var outer = new Rect(0f, top + 36f, inRect.width, inRect.height - top - 36f);
        // Who looks at the newest line goes on doing so.
        if (shown != tries.Count && scroll.y >= shown * Row - outer.height - 1f) scroll.y = Mathf.Max(0f, tries.Count * Row - outer.height);
        shown = tries.Count;
        var view = new Rect(0f, 0f, outer.width - 18f, tries.Count * Row);
        Widgets.BeginScrollView(outer, ref scroll, view);
        Text.WordWrap = false;
        int last = Mathf.Min(tries.Count - 1, (int)((scroll.y + outer.height) / Row));
        for (int i = Mathf.Max(0, (int)(scroll.y / Row)); i <= last; i++)
        {
            var row = new Rect(0f, i * Row, view.width, Row);
            string line = tries[i].Line(runner.Station);
            if (tries[i].Got) Widgets.DrawHighlight(row);
            Widgets.Label(row, line);
            TooltipHandler.TipRegion(row, line);
        }
        Text.WordWrap = true;
        Widgets.EndScrollView();
    }
}
