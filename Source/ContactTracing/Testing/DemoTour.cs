using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace ContactTracing.Testing;

// Pictures of the demonstration: -tracing-tour without -quicktest. The script outside reads the same
// lines in the log as for the hospital of PictureTour.
[HarmonyPatch]
internal static class DemoTour
{
    private const float Settle = 4f, Hold = 40f, Patience = 300f;

    private static readonly (string name, Action<Demo> stage)[] steps =
    {
        ("demo-room", demo => demo.Choose(Scene(demo, "Night"))),
        ("demo-infection", demo => { demo.Choose(Scene(demo, "Care")); demo.Runner.Skip(); }),
        ("demo-count", demo => { demo.Choose(Scene(demo, "Talking")); demo.Runner.Repeat(200); }),
        ("demo-own-test", demo => demo.Choose(Scene(demo, "Free"))),
    };

    private static Station Scene(Demo demo, string key) => demo.Stations.Find(s => s.Key == key);

    private static int step = -1;
    private static bool started, staged, ready, ended;
    private static float since;

    [HarmonyPrepare]
    private static bool Enabled() => GenCommandLine.CommandLineArgPassed("tracing-tour")
        && !GenCommandLine.CommandLineArgPassed("quicktest");

    [HarmonyPostfix, HarmonyPatch(typeof(Root_Entry), nameof(Root_Entry.Update))]
    private static void Menu()
    {
        if (started || LongEventHandler.AnyEventNowOrWaiting) return;
        started = true;
        Demo.Start();
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Root_Play), nameof(Root_Play.Update))]
    private static void Advance()
    {
        if (ended || LongEventHandler.AnyEventNowOrWaiting || Demo.Running?.Runner is not { } runner) return;
        try
        {
            float waited = Time.realtimeSinceStartup - since;
            if (step < 0)
            {
                if (!Shots.Ready()) return;
                if (Shots.On) Current.Root_Play.StartCoroutine(Shots.Write());
                Log.Message("[ContactTracing:tour] manifest " + string.Join(" ", steps.Select((s, i) => i + 1 + ":" + s.name)));
                Next();
            }
            else if (ready)
            {
                if (Shots.On ? !Shots.Written : waited < Hold) return;
                if (Shots.Fault != null) throw new InvalidOperationException(Shots.Fault);
                Next();
            }
            // Not in the frame that asked for it, and not while it still counts.
            else if (runner.State != Runner.Mode.Idle || !staged)
            {
                staged = true;
                if (waited > Patience) throw new InvalidOperationException(steps[step].name + " never came to rest");
                since = runner.State == Runner.Mode.Idle ? Time.realtimeSinceStartup : since;
            }
            else if (waited >= Settle)
            {
                if (Shots.On) Shots.Take(steps[step].name);
                ready = true;
                since = Time.realtimeSinceStartup;
                Log.Message($"[ContactTracing:tour] ready {step + 1} {steps[step].name}");
            }
        }
        catch (Exception ex)
        {
            Log.Error("[ContactTracing:test] FAIL plan=demo-tour " + ex);
            Finish();
        }
    }

    private static void Next()
    {
        if (++step == steps.Length)
        {
            Log.Message("[ContactTracing:tour] done");
            Log.Message("[ContactTracing:test] PASS plan=demo-tour");
            Finish();
            return;
        }
        Log.Message($"[ContactTracing:tour] step {step + 1} {steps[step].name}");
        ready = staged = false;
        since = Time.realtimeSinceStartup;
        Find.Selector.ClearSelection();
        // Off the buttons below, which show their tooltip.
        UnityEngine.InputSystem.InputSystem.QueueMouseMove(new Vector2(Screen.width * 0.5f, Screen.height * 0.75f));
        var demo = Demo.Running;
        demo.Do(() => steps[step].stage(demo));
    }

    private static void Finish()
    {
        ended = true;
        Root.Shutdown();
    }
}
