using System;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace ContactTracing;

// A narrow strip at the right side. What the buttons do is done between two frames, not here.
internal sealed class DemoWindow : Window
{
    private const string Source = "https://github.com/UrekD/ContactTracing";

    private readonly Demo demo;
    private Vector2 scroll;
    private float height = 1000f;

    internal DemoWindow(Demo demo)
    {
        this.demo = demo;
        layer = WindowLayer.GameUI;
        closeOnAccept = closeOnCancel = preventCameraMotion = absorbInputAroundWindow = focusWhenOpened = false;
        draggable = true;
        soundAppear = soundClose = null;
    }

    protected override float Margin => 12f;
    public override Vector2 InitialSize => new(370f, Mathf.Max(360f, UI.screenHeight - 270f));

    protected override void SetInitialSizeAndPosition() =>
        windowRect = new Rect(UI.screenWidth - InitialSize.x - 50f, 40f, InitialSize.x, InitialSize.y).Rounded();

    internal static string Say(string key, params NamedArgument[] args) => ("ContactTracing_Demo_" + key).Translate(args);

    private static void Red(Listing_Standard list, string text)
    {
        GUI.color = ColorLibrary.RedReadable;
        list.Label(text);
        GUI.color = Color.white;
    }

    private void Button(Rect row, int index, int of, string label, bool active, Action action)
    {
        float width = (row.width - 4f * (of - 1)) / of;
        var rect = new Rect(row.x + index * (width + 4f), row.y, width, row.height);
        if (!active) GUI.color = Color.gray;
        if (Widgets.ButtonText(rect, label, active: active) && active) demo.Do(action);
        GUI.color = Color.white;
    }

    public override void DoWindowContents(Rect inRect)
    {
        var runner = demo.Runner;
        if (runner == null) return;
        var station = runner.Station;

        Text.Font = GameFont.Small;
        var view = new Rect(0f, 0f, inRect.width - 18f, height);
        Widgets.BeginScrollView(inRect, ref scroll, view);
        var list = new Listing_Standard { maxOneColumn = true };
        list.Begin(new Rect(0f, 0f, view.width, 9999f));

        Text.Font = GameFont.Medium;
        list.Label(Say("Title"));
        Text.Font = GameFont.Small;
        list.Label(Say("Welcome"));
        list.Gap(4f);
        foreach (var other in demo.Stations)
            if (list.RadioButton(Say(other.Key), other == station) && other != station)
                demo.Do(() => demo.Choose(other));
        list.GapLine();

        list.Label(Say(station.Key + "_Text"));
        list.Gap(4f);
        foreach (var situation in station.Situations) Row(list, runner, situation);
        if (station is FreeRoom free) Controls(list, free, runner);
        if (station.Facts is { } facts) list.Label(facts);

        bool idle = runner.State == Runner.Mode.Idle, open = station.Closed == null;
        if (!open) list.Label(station.Closed);
        var row = list.GetRect(30f);
        if (idle) Button(row, 0, 3, Say("Start"), open, runner.Watch);
        else Button(row, 0, 3, Say("Stop"), true, runner.Stop);
        Button(row, 1, 3, Say("Again"), runner.State == Runner.Mode.Watching || (idle && open && runner.Attempt > 0), runner.Watch);
        Button(row, 2, 3, Say("Many"), idle && open, () => runner.Repeat(200));
        list.Gap(4f);
        Button(list.GetRect(26f), 0, 1, Say("Skip"), idle && open && station.Now.Mod > 0f, runner.Skip);
        list.Gap(4f);
        Button(list.GetRect(26f), 0, 1, Say("Tries", runner.Tries.Count), true, demo.List);
        list.Gap(6f);

        if (runner.State == Runner.Mode.Watching) list.Label(Say("Watching", runner.Attempt));
        else if (runner.State == Runner.Mode.Skipping) list.Label(Say("Skipping", runner.Attempt));
        if (runner.Line != null)
        {
            if (runner.Fault) Red(list, runner.Line + "\n" + Say("Fault"));
            else list.Label(runner.Line);
        }
        else if (idle && station.Caught) list.Label(Say("Meanwhile", station.Well.LabelShort));
        list.GapLine();

        float spread = ContactTracingMod.Options.spread;
        if (spread != 1f && station is not FreeRoom { Plain: true }) list.Label(Say("Strength", spread.ToStringPercent()));
        list.Label(Say("Notes"));
        list.Gap(4f);
        list.Label(Say("Check", Source));
        list.Gap(6f);
        if (list.ButtonText(Say("Menu"))) GenScene.GoToMainMenu();

        height = list.CurHeight + 10f;
        list.End();
        Widgets.EndScrollView();
    }

    private void Row(Listing_Standard list, Runner runner, Situation situation)
    {
        var station = runner.Station;
        bool now = station.Now == situation;
        if (station.Situations.Length == 1) list.Label(Say(station.Key + "_" + situation.Key));
        else if (list.RadioButton(Say(station.Key + "_" + situation.Key), now, 6f) && !now)
            demo.Do(() => runner.Choose(situation));

        if (station.Key != "Chain")
        {
            string promised = now ? Say("Mod", situation.Mod.ToStringPercent("F1")) : null;
            if (station.Guided) promised = Say("Guide", situation.Guide.ToStringPercent("F1")) + " " + promised;
            // The guide speaks of the strength the mod comes with, and of the moment before anybody caught it.
            if (now && station.Guided && ContactTracingMod.Options.spread == 1f && runner.State == Runner.Mode.Idle
                && !station.Caught && Mathf.Abs(situation.Mod - situation.Guide) > 0.001f)
                Red(list, promised + " " + Say("Differs"));
            else if (promised != null) list.Label(promised);
        }

        if (situation.Count is not { } count) return;
        if (!count.Finished)
        {
            Widgets.FillableBar(list.GetRect(16f), (float)count.Done / count.Times);
            list.Label(Say(station.Key == "Chain" ? "CountingChain" : "Counting", count.Got, count.Done, count.Times));
            return;
        }
        string got = station.Key == "Chain" ? Say("Right", count.Got, count.Done - count.Got - count.Open, count.Open, count.Times)
            : Say("Got", count.Got, count.Times, ((float)count.Got / count.Times).ToStringPercent("F1"),
                count.Promised.ToStringPercent("F1"), count.Low, count.High);
        if (count.Fits) list.Label(got);
        else Red(list, got + " " + Say(station.Key == "Chain" ? "Wrong" : "Outside"));
    }

    private void Controls(Listing_Standard list, FreeRoom room, Runner runner)
    {
        bool idle = runner.State == Runner.Mode.Idle;
        var row = list.GetRect(28f);
        int index = 0;
        foreach (var def in Rules.Diseases.Keys)
        {
            if (index > 2) break;
            Button(row, index++, Mathf.Min(3, Rules.Diseases.Count), (room.Illness == def ? "> " : "") + def.LabelCap, idle,
                () => Change(runner, () => room.Illness = def));
        }
        list.Gap(4f);

        int apart = room.Apart, wanted = Mathf.RoundToInt(list.SliderLabeled(Say("Apart", apart), Mathf.Clamp(apart, 1, 12), 1f, 12f));
        if (idle && wanted != Mathf.Clamp(apart, 1, 12)) demo.Do(() => Change(runner, () => room.Apart = wanted));
        int hours = Mathf.RoundToInt(list.SliderLabeled(Say("Hours", room.Hours), room.Hours, 1f, 24f));
        if (idle && hours != room.Hours) demo.Do(() => Change(runner, () => room.Hours = hours));

        Tick(list, runner, "Door", demo.House.FreeDoor.Open, open => demo.House.Door(open));
        Tick(list, runner, "MaskIll", House.Masked(room.Ill), wear => House.Mask(room.Ill, wear));
        Tick(list, runner, "MaskWell", House.Masked(room.Well), wear => House.Mask(room.Well, wear));
        Tick(list, runner, "Chat", room.Chatting, chat => room.Chatting = chat);
        Tick(list, runner, "Plain", room.Plain, plain => room.Plain = plain);
        list.Gap(4f);
    }

    private void Tick(Listing_Standard list, Runner runner, string key, bool value, Action<bool> set)
    {
        bool wanted = value;
        list.CheckboxLabeled(Say(key), ref wanted, Say(key + "_Tip"));
        if (wanted != value && runner.State == Runner.Mode.Idle) demo.Do(() => Change(runner, () => set(wanted)));
    }

    // A count belongs to the room it was made in.
    internal void Change(Runner runner, Action action)
    {
        // The door or the person this is about may be gone.
        demo.House.Repair();
        action();
        runner.Station.Now.Count = null;
        runner.Choose(runner.Station.Now);
    }

    public override void ExtraOnGUI()
    {
        if (demo.House == null || Find.CurrentMap != demo.House.Map || WorldRendererUtility.WorldRendered) return;
        foreach (var (key, cell) in demo.House.Rooms)
            GenMapUI.DrawThingLabel(GenMapUI.LabelDrawPosFor(cell), Say("Room" + key), Color.white);
        var station = demo.Runner?.Station;
        if (station == null) return;
        Mark(station.Ill, station.Def);
        Mark(demo.Runner.Found, station.Def);
    }

    private static void Mark(Pawn p, HediffDef def)
    {
        if (p is { Spawned: true } && p.health.hediffSet.HasHediff(def))
            GenMapUI.DrawThingLabel(GenMapUI.LabelDrawPosFor(p, 0.9f), Say("Ill", def.label), ColorLibrary.RedReadable);
    }
}
