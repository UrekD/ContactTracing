using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace ContactTracing;

// So many repetitions, how many of them ended in an infection, and the range in which an
// honest coin with the promised chance ends 99 times out of 100. Open ones came to no end,
// so they say neither yes nor no.
internal sealed class Count
{
    internal readonly int Times, Low, High;
    internal readonly float Promised;
    internal int Done, Got, Open;

    internal bool Finished => Done >= Times;
    internal bool Fits => Got >= Low - Open && Got <= High;

    internal Count(int times, float promised, double outside = 0.01)
    {
        Times = times;
        Promised = promised;
        (Low, High) = Range(times, promised, outside);
    }

    internal static (int low, int high) Range(int n, double p, double outside)
    {
        if (p <= 0.0) return (0, 0);
        if (p >= 1.0) return (n, n);
        int low = -1;
        double sum = 0.0, log = n * Math.Log(1.0 - p);
        for (int k = 0; k <= n; k++)
        {
            sum += Math.Exp(log);
            if (low < 0 && sum > outside / 2.0) low = k;
            if (sum >= 1.0 - outside / 2.0) return (low, k);
            log += Math.Log((double)(n - k) / (k + 1)) + Math.Log(p / (1.0 - p));
        }
        return (Math.Max(low, 0), n);
    }
}

internal sealed class Runner
{
    internal enum Mode { Idle, Watching, Counting, Skipping }

    private const int SkipLimit = 5000;

    internal readonly Station Station;
    internal Mode State;
    internal int Attempt;
    internal string Line;
    internal bool Fault;
    internal Pawn Found;
    // Every try since the last press of a button, finished ones only.
    internal readonly List<Try> Tries = new();
    private Try open;
    // What this try or count began with, and the best chance the try has had since.
    private float spread, promised, most;

    internal Runner(Station station) => Station = station;

    // While hours pass in a moment there is nothing to see: no bubbles and no letters.
    internal bool Fast { get; private set; }
    internal bool Silent => Fast || State != Mode.Watching || Attempt != 1 || !Station.Letters;

    private void Reset()
    {
        Drop();
        open = null;
        Tries.Clear();
        State = Mode.Idle;
        Attempt = 0;
        Line = null;
        Fault = false;
        Found = null;
        foreach (var letter in Find.LetterStack.LettersListForReading.ToList()) Find.LetterStack.RemoveLetter(letter);
    }

    // A count that did not get to its end says nothing.
    private void Drop()
    {
        if (Station.Now.Count is { Finished: false }) Station.Now.Count = null;
    }

    internal void Choose(Situation situation)
    {
        Reset();
        Station.Now = situation;
        Find.TickManager.Pause();
        Stage();
    }

    // Every roll of the mod, as it falls.
    internal void Heard(HediffDef def, Pawn from, Pawn to, Act act, float chance, bool caught)
    {
        if (def != Station.Def) return;
        if (to == Station.Well && caught) Station.By = (from, act);
        // Who has it already cannot catch it: that roll says nothing.
        if (caught || chance > 0f || !to.health.hediffSet.HasHediff(def)) open?.Add(from, to, act, chance);
    }

    private void Open() => open = new Try(Tries.Count + 1, promised);

    private void Close(string ending)
    {
        if (open == null) return;
        bool counts = ending != "None";
        // The very line of the Health tab.
        string said = counts && Station.Caught
            ? Case.For(Station.Well.health.hediffSet.GetFirstHediffOfDef(Station.Def)).CompTipStringExtra?.Split('\n')[0] : null;
        open.Close(ending, counts && Station.Success, said);
        Tries.Add(open);
        open = null;
    }

    private void Stage()
    {
        Fast = true;
        try { Station.Stage(); }
        finally { Fast = false; }
        Fix();
    }

    private void Fix()
    {
        spread = ContactTracingMod.Options.spread;
        promised = most = Station.Now.Mod;
    }

    // Follow what is there: a mask taken off, a door opened, a person moved. Someone in a doorway
    // is in no room for a moment, so a scene that runs shows the best chance it has had.
    internal void Look()
    {
        if (State is Mode.Counting or Mode.Skipping || Station.Caught) return;
        float now = Station.Promise();
        if (spread != ContactTracingMod.Options.spread) most = now;
        spread = ContactTracingMod.Options.spread;
        most = Mathf.Max(most, now);
        Station.Now.Mod = State == Mode.Watching && Station.Guided ? most : now;
    }

    internal void Watch()
    {
        if (Station.Closed != null) return;
        Reset();
        Stage();
        Open();
        Attempt = 1;
        State = Mode.Watching;
        if (Find.TickManager.CurTimeSpeed < TimeSpeed.Superfast) Find.TickManager.CurTimeSpeed = TimeSpeed.Superfast;
    }

    internal void Repeat(int times)
    {
        if (Station.Closed != null) return;
        Begin(Mode.Counting);
        Station.Now.Count = new Count(times, Station.Now.Mod);
    }

    internal void Skip()
    {
        if (Station.Closed == null) Begin(Mode.Skipping);
    }

    private void Begin(Mode mode)
    {
        Reset();
        Find.TickManager.Pause();
        Stage();
        State = mode;
    }

    internal void Stop()
    {
        Drop();
        Close("None");
        State = Mode.Idle;
        Find.TickManager.Pause();
    }

    internal void Tick()
    {
        if (State != Mode.Watching) return;
        if (!Station.Whole)
        {
            Choose(Station.Now);
            Line = "ContactTracing_Demo_Missing".Translate();
            return;
        }
        if (most <= 0f) Look();
        bool over = !Station.Caught && !Station.Meddled && Station.Play();
        if (Station.Meddled)
        {
            End("ContactTracing_Demo_Meddled".Translate());
            return;
        }
        // The last contact of a try counts like the others.
        if (Station.Caught)
        {
            Close(Station.Ending);
            Show();
            return;
        }
        if (Station.Stuck)
        {
            var drafted = Station.People.FirstOrDefault(p => p.Drafted);
            End(drafted == null ? "ContactTracing_Demo_Stuck".Translate() : "ContactTracing_Demo_Drafted".Translate(drafted.LabelShort));
            return;
        }
        if (!over) return;
        Close(Station.Ending);
        if (most <= 0f || !Surveillance.Enabled)
        {
            End("ContactTracing_Demo_Nobody".Translate(Station.Well.LabelShort));
            return;
        }
        Attempt++;
        Station.Fresh();
        Station.Now.Mod = Station.Promise();
        Fix();
        Open();
    }

    internal void Break()
    {
        Drop();
        Fault = false;
        Found = null;
        End("ContactTracing_Demo_Broken".Translate());
    }

    private void End(string line)
    {
        Close("None");
        State = Mode.Idle;
        Find.TickManager.Pause();
        Line = line;
    }

    internal void Update()
    {
        switch (State)
        {
            // The fastest speed goes as fast as the computer can.
            case Mode.Watching when Find.TickManager.CurTimeSpeed >= TimeSpeed.Superfast && !Find.TickManager.Paused:
                var spent = Stopwatch.StartNew();
                while (State == Mode.Watching && spent.ElapsedMilliseconds < 10) Find.TickManager.DoSingleTick();
                break;
            case Mode.Counting:
            case Mode.Skipping:
                // The player may look round meanwhile, but nothing moves.
                Find.TickManager.Pause();
                Slice(25);
                break;
        }
    }

    // Nothing is thrown away here: each repetition counts, whatever came of it. New dice each time.
    internal void Slice(int milliseconds)
    {
        var spent = Stopwatch.StartNew();
        Rand.PushState(Guid.NewGuid().GetHashCode());
        Fast = true;
        try
        {
            while (State is Mode.Counting or Mode.Skipping && spent.ElapsedMilliseconds < milliseconds)
            {
                bool whole = Station.Whole;
                if (whole) Station.Fresh();
                // Every repetition has to be the same scene with the same chance.
                if (!whole || ContactTracingMod.Options.spread != spread || Mathf.Abs(Station.Promise() - promised) > 0.00001f)
                {
                    Drop();
                    State = Mode.Idle;
                    Line = "ContactTracing_Demo_Changed".Translate();
                    break;
                }
                if (Station.Caught || !Station.Ill.health.hediffSet.HasHediff(Station.Def))
                    throw new InvalidOperationException("Station " + Station.Key + " did not start with one ill person");
                Open();
                Station.Act();
                Close(Station.Ending);
                // Nobody can step in here, so whatever is odd is the mod's own mistake.
                if (Station.Odd)
                {
                    Show();
                    break;
                }
                if (State == Mode.Skipping)
                {
                    Attempt++;
                    if (Station.Caught) Show();
                    else if (Attempt >= SkipLimit)
                    {
                        State = Mode.Idle;
                        Line = "ContactTracing_Demo_Nobody".Translate(Station.Well.LabelShort);
                    }
                    continue;
                }
                var count = Station.Now.Count;
                count.Done++;
                if (Station.Success) count.Got++;
                else if (Station.Open) count.Open++;
                if (count.Finished) State = Mode.Idle;
            }
        }
        finally
        {
            Fast = false;
            Rand.PopState();
        }
        if (State == Mode.Idle && Found == null) Stage();
    }

    private void Show()
    {
        Drop();
        State = Mode.Idle;
        Found = Station.Well;
        Fault = most <= 0f || !Station.Success;
        Find.TickManager.Pause();
        var illness = Found.health.hediffSet.GetFirstHediffOfDef(Station.Def);
        Line = "ContactTracing_Demo_Found".Translate(Found.LabelShort, illness.LabelCap, Attempt,
            Case.For(illness).CompTipStringExtra ?? "-");
        Find.Selector.ClearSelection();
        Find.Selector.Select(Found, playSound: false);
        InspectPaneUtility.OpenTab(typeof(ITab_Pawn_Health));
    }
}
