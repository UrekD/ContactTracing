using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ContactTracing;

// "Show me how it works": a game of its own on a small map, started from the main menu.
// Its patches are put on at the start and taken off at the end, so a normal game never has them.
internal sealed class Demo
{
    internal const string Id = "urekd.contacttracing.demo";
    private static readonly Harmony harmony = new(Id);
    private static bool patched;

    internal static Demo Running { get; private set; }

    private static bool Here => Running?.game != null && Running.game == Current.Game;

    // No letters now. In every other game this is false.
    internal static bool Silent => Here && Running.Runner?.Silent != false;

    private readonly Queue<Action> actions = new();
    private Game game;
    private bool failed;
    private float nextLook;
    internal House House { get; private set; }
    internal List<Station> Stations { get; private set; }
    internal Runner Runner { get; private set; }

    internal static void Start()
    {
        if (Current.ProgramState != ProgramState.Entry || LongEventHandler.AnyEventNowOrWaiting) return;
        Running?.End();
        Running = new Demo();
        if (!patched)
        {
            harmony.PatchCategory(typeof(Demo).Assembly, Id);
            patched = true;
        }
        Find.WindowStack.TryRemove(typeof(Dialog_ModSettings), doCloseSound: false);
        Find.WindowStack.TryRemove(typeof(Dialog_Options), doCloseSound: false);
        LongEventHandler.QueueLongEvent(Running.Prepare, "GeneratingMap", doAsynchronously: true, e =>
        {
            Log.Error("[ContactTracing] The demonstration could not start: " + e);
            Running?.End();
            GameAndMapInitExceptionHandlers.ErrorWhileGeneratingMap(e);
        });
    }

    // The game's own quick test, with a small flat map, no storyteller and no colonists of its own.
    private void Prepare()
    {
        Root_Play.SetupForQuickTestPlay();
        game = Current.Game;
        StartingPawnUtility.ClearAllStartingPawns();
        var teller = (StorytellerDef)AccessTools.Method(typeof(object), "MemberwiseClone").Invoke(game.storyteller.def, null);
        teller.comps = new();
        teller.disableAlerts = teller.disableAdaptiveTraining = true;
        game.storyteller = new Storyteller(teller, DefDatabase<DifficultyDef>.GetNamed("Peaceful"));
        game.InitData.mapSize = 100;
        game.InitData.startingTile = Tile() ?? game.InitData.startingTile;
        game.InitData.mapGeneratorDef = new MapGeneratorDef
        {
            defName = "ContactTracingDemo",
            genSteps = new[] { "ElevationFertility", "Terrain", "FindPlayerStartSpot", "Plants" }
                .Select(DefDatabase<GenStepDef>.GetNamedSilentFail).Where(s => s != null).ToList()
        };
        PageUtility.InitGameStart();
    }

    private static PlanetTile? Tile()
    {
        for (int tries = 0; tries < 20000; tries++)
        {
            int id = Rand.Range(0, Find.WorldGrid.TilesCount);
            var tile = Find.WorldGrid[id];
            if (tile.hilliness == Hilliness.Flat && tile.Mutators.Count == 0 && !tile.IsCoastal && tile.Rivers.NullOrEmpty()
                && tile.temperature is > 5f and < 25f && (tile.PrimaryBiome == BiomeDefOf.TemperateForest || tries > 10000)
                && tile.PrimaryBiome.canAutoChoose && TileFinder.IsValidTileForNewSettlement(id)) return id;
        }
        return null;
    }

    // Before the first tick. The game is over for a colony without colonists.
    private void Build()
    {
        var map = Find.CurrentMap;
        map.generatorDef = map.Parent.MapGeneratorDef;
        string name = "ContactTracing_Demo_Name".Translate();
        Faction.OfPlayer.Name = name;
        if (map.Parent is Settlement settlement)
        {
            settlement.Name = name;
            settlement.namedByPlayer = true;
        }
        ContactTracingMod.Use(new Settings { lines = ContactTracingMod.Options.lines });
        House = new House(map);
        // Let the lamps come on before the first picture.
        for (int i = 0; i < 5; i++) Find.TickManager.DoSingleTick();
        Stations = Station.All(House);
        Outbreak.Rolled = (def, from, to, act, chance, caught) => Runner?.Heard(def, from, to, act, chance, caught);
        Guard(() => Choose(Stations[0]));
    }

    internal void List()
    {
        if (!Find.WindowStack.TryRemove(typeof(TriesWindow))) Find.WindowStack.Add(new TriesWindow(this));
    }

    internal void Do(Action action) => actions.Enqueue(action);

    internal void Choose(Station station)
    {
        Runner?.Stop();
        if (Runner?.Station is FreeRoom { Plain: true } free) free.Plain = false;
        Runner = new Runner(station);
        Runner.Choose(station.Now);
        // The window covers the right side, so the room goes a little to the left.
        Find.CameraDriver.SetRootPosAndSize(station.Look.ToVector3Shifted() + new Vector3(4f, 0f, 0f), 15f);
    }

    private bool Update()
    {
        if (failed) return false;
        try
        {
            if (House == null) Build();
            if (!Find.WindowStack.IsOpen<DemoWindow>()) Find.WindowStack.Add(new DemoWindow(this));
        }
        catch (Exception e)
        {
            Fail(e);
            return false;
        }
        while (actions.Count > 0) Guard(actions.Dequeue());
        Guard(Runner.Update);
        if (Time.realtimeSinceStartup > nextLook)
        {
            nextLook = Time.realtimeSinceStartup + 0.25f;
            Guard(Runner.Look);
        }
        if (Runner.Found is { Spawned: true } found)
            TargetHighlighter.Highlight(found, arrow: true, colonistBar: true, circleOverlay: true);
        return true;
    }

    private void Tick()
    {
        if (House == null || Runner == null || failed) return;
        Guard(House.Keep);
        Guard(Runner.Tick);
    }

    // An error ends the scene it happened in, not the demonstration.
    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception e)
        {
            Log.ErrorOnce("[ContactTracing] A scene ended with an error: " + e, e.StackTrace?.GetHashCode() ?? 0);
            Runner.Break();
        }
    }

    private void Fail(Exception e)
    {
        failed = true;
        Log.Error("[ContactTracing] The demonstration stopped: " + e);
        Find.WindowStack.Add(new Dialog_MessageBox("ContactTracing_Demo_Stopped".Translate(),
            "ContactTracing_Demo_Menu".Translate(), GenScene.GoToMainMenu) { closeOnCancel = false });
    }

    private void End()
    {
        if (Running != this) return;
        Running = null;
        ContactTracingMod.Use(null);
        Outbreak.Rolled = null;
        Find.WindowStack?.TryRemove(typeof(DemoWindow), doCloseSound: false);
        Find.WindowStack?.TryRemove(typeof(TriesWindow), doCloseSound: false);
        LongEventHandler.ExecuteWhenFinished(() =>
        {
            if (Running != null || !patched) return;
            harmony.UnpatchAll(Id);
            patched = false;
        });
    }

    [HarmonyPatch, HarmonyPatchCategory(Id)]
    private static class Patches
    {
        [HarmonyPrefix, HarmonyPatch(typeof(Game), nameof(Game.UpdatePlay))]
        private static bool Update() => !Here || Running.Update();

        [HarmonyPostfix, HarmonyPatch(typeof(TickManager), nameof(TickManager.DoSingleTick))]
        private static void Tick()
        {
            if (Here) Running.Tick();
        }

        [HarmonyPostfix, HarmonyPatch(typeof(Game), nameof(Game.Dispose))]
        private static void Dispose(Game __instance)
        {
            if (Running != null && __instance == Running.game) Running.End();
        }

        [HarmonyPrefix, HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.CheckForJobOverride))]
        private static bool Stay(Pawn ___pawn) => !Here || Running.House?.Holds(___pawn) != true;

        // A scene hears from the game itself what was cooked and who ate it.
        [HarmonyPostfix, HarmonyPatch(typeof(RecordsUtility), nameof(RecordsUtility.Notify_BillDone))]
        private static void Made(Pawn billDoer, List<Thing> products)
        {
            if (Here) Running.Runner?.Station.Made(billDoer, products);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(Thing), nameof(Thing.Ingested))]
        private static void Eaten(Thing __instance, Pawn ingester, float __result)
        {
            if (Here && __result > 0f) Running.Runner?.Station.Eaten(ingester, __instance);
        }

        // No save the player did not ask for.
        [HarmonyPrefix, HarmonyPatch(typeof(Autosaver), nameof(Autosaver.AutosaverTick))]
        private static bool Autosave() => !Here;

        [HarmonyPrefix, HarmonyPatch(typeof(WildAnimalSpawner), nameof(WildAnimalSpawner.WildAnimalSpawnerTick))]
        private static bool Animals() => !Here;

        [HarmonyPrefix, HarmonyPatch(typeof(WeatherDecider), nameof(WeatherDecider.WeatherDeciderTick))]
        private static bool Weather() => !Here;

        [HarmonyPrefix, HarmonyPatch(typeof(LetterStack), nameof(LetterStack.ReceiveLetter),
            typeof(Letter), typeof(string), typeof(int), typeof(bool))]
        private static bool Letters() => !Silent;

        [HarmonyPrefix, HarmonyPatch(typeof(MoteMaker), nameof(MoteMaker.MakeInteractionBubble))]
        private static bool Bubble() => Shown;

        [HarmonyPrefix, HarmonyPatch(typeof(MoteMaker), nameof(MoteMaker.ThrowText),
            typeof(Vector3), typeof(Map), typeof(string), typeof(Color), typeof(float))]
        private static bool Words() => Shown;

        private static bool Shown => !Here || Running.Runner?.Fast != true;
    }
}
