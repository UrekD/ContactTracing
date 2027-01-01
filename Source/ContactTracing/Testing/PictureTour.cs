using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ContactTracing.Testing;

// Pictures for the README and the Steam page, on a disposable quick game. The tour builds a small
// hospital and holds each scene while a script outside grabs the screen. No tick runs after the first
// frame, so people, lamps and plants stay as they were placed.
[HarmonyPatch]
internal static class PictureTour
{
    // The camera is in cells from the southwest corner of the building. Size is half the height of the view.
    private sealed record Step(string Name, System.Action Stage, float X, float Z, float Size,
        bool Bare = false, System.Func<string> Tip = null, int Frames = 1);

    private const float Settle = 6f, Hold = 40f, Patience = 600f, Glow = 0.66f;
    private const int Repaints = 8, Width = 28, Depth = 18, Garden = 16;
    private const string Title = "Contact Tracing", Subtitle = "Find out who was exposed";

    private static Step[] steps =
    {
        new("outbreak-letter", OutbreakLetter, 14f, 8.7f, 11f),
        new("contacts-selected", ContactsSelected, 14f, 8.7f, 11f),
        new("who-passed-it-on", WhoPassedItOn, 5.2f, 12.5f, 8f, Tip: Source),
        new("ward", Work, 8.5f, 13.3f, 6f, Bare: true),
        new("isolation", Work, 13.5f, 4.5f, 8.5f, Bare: true),
        new("masks-switch", MasksSwitch, 14f, 8.7f, 11f, Tip: () => "ContactTracing_WearMasks".Translate()),
        new("settings", OpenSettings, 14f, 8.7f, 11f),
        new("dinner", Dinner, 21f, 4f, 5.5f, Bare: true),
        new("preview", Work, 8.5f, 12.8f, 4.8f, Bare: true),
        new("guest-menu", GuestMenu, 17f, 9f, 8f),
        new("guest-buttons", GuestButtons, 17f, 9f, 8f),
        new("guest-policy", GuestButtons, 17f, 9f, 8f, Tip: () => "ContactTracing_AlsoGuests".Translate()),
        new("guest-departure", GuestDeparture, 17f, 9f, 8f),
        new("lines-two-sick", LinesTwoSick, 14f, 8.7f, 11f),
        new("lines-dinner", LinesDinner, 20.5f, 3.2f, 6.5f),
        new("lines-signs", LinesSigns, 8f, 12.8f, 6f),
        // Adds a line for the first patient, which the ones above count.
        new("guest-lines", GuestLines, 14f, 8.7f, 11f),
        // For the eye and the clock, not for the page. They change the colony, so they come last.
        new("lines-walk", LinesWalk, 7f, 7f, 5f, Frames: 10),
        new("lines-night", LinesNight, 8f, 12.8f, 6f),
        new("lines-many", LinesMany, 14f, 8f, 15f),
    };

    // Doctors first, then the cook, the first patient, the ward and the people who are well.
    private static readonly string[] names =
    {
        "Mara Lind", "Tobin Ashe", "Nell Orchard", "Anton Reyes", "Berta Holm", "Juno Park", "Pavel Dorn", "Ilse Brandt",
        "Owen Hale", "Rhea Castell", "Sami Oduya", "Vera Quill", "Luka Marsh", "Hana Mori", "Felix Tarn", "Noor Vance", "Greta Sund"
    };
    private const int Doctor = 0, Pharmacist = 1, Cook = 2, First = 3, Berta = 4, Juno = 5, Pavel = 6, Ilse = 7,
        Owen = 8, Rhea = 9, Sami = 10, Vera = 11, Luka = 12, Hana = 13, Felix = 14, Noor = 15, Greta = 16;
    private static readonly int[] exposed = { Doctor, Pharmacist, Cook, Owen, Rhea, Sami, Luka, Felix };

    private static readonly List<Pawn> cast = new();
    private static readonly Dictionary<Pawn, Apparel> masks = new();
    private static readonly List<Building_Bed> beds = new();
    private static readonly List<CompPowerTrader> powered = new();
    private static readonly List<Thing> meals = new();
    private static Building_Bed isolation;
    private static Map map;
    private static IntVec3 origin;
    private static HediffDef flu;
    private static ChoiceLetter letter;
    private static Window shown;

    private static bool armed, ready, tipPainted, oldDev, oldTraining, oldScroll, oldBackground;
    private static int step = -1, repaints, moving;
    private static float since, oldSpread, oldZoom;
    private static string wanted;

    private static bool Bare => armed && step >= 0 && steps[step].Bare;

    [HarmonyPrepare]
    private static bool Enabled() => GenCommandLine.CommandLineArgPassed("quicktest")
        && GenCommandLine.CommandLineArgPassed("tracing-tour");

    [HarmonyPostfix, HarmonyPatch(typeof(Game), nameof(Game.InitNewGame))]
    private static void Start() => armed = true;

    [HarmonyPostfix, HarmonyPatch(typeof(Game), nameof(Game.UpdatePlay))]
    private static void Advance()
    {
        if (!armed) return;
        try
        {
            if (step < 0)
            {
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                if (!Shots.Ready()) return;
                Remember();
                // Only some of the pictures: -tracing-tour-only=ward,dinner
                if (GenCommandLine.TryGetCommandLineArg("tracing-tour-only", out string only))
                    steps = steps.Where(s => only.Split(',').Contains(s.Name)).ToArray();
                Build();
                if (Shots.On) Current.Root_Play.StartCoroutine(Shots.Write());
                Log.Message("[ContactTracing:tour] manifest " + string.Join(" ", steps.Select((s, i) => i + 1 + ":" + s.Name)));
                Next();
                return;
            }
            KeepStill();
            if (steps[step].Name == "lines-many") Measure();
            float waited = Time.realtimeSinceStartup - since;
            if (ready)
            {
                if (Shots.On ? !Shots.Written : waited < Hold) return;
                Expect(Shots.Fault == null, Shots.Fault);
                Next();
                return;
            }
            if (waited >= Settle && repaints >= Repaints && (wanted == null || tipPainted))
            {
                // People who walk need a moment to get going.
                if (steps[step].Frames > 1 && moving++ < 30) return;
                if (steps[step].Name == "lines-many") Report();
                if (Shots.On) Shots.Take(steps[step].Name, steps[step].Frames);
                ready = true;
                since = Time.realtimeSinceStartup;
                Log.Message($"[ContactTracing:tour] ready {step + 1} {steps[step].Name}");
            }
            else Expect(waited < Patience, $"step {step + 1} {steps[step].Name} never came to rest: "
                + $"{repaints} repaints, tooltip {(wanted == null ? "not needed" : tipPainted ? "seen" : "missing")}");
        }
        catch (System.Exception ex)
        {
            Finish("[ContactTracing:test] FAIL plan=tour " + ex, failed: true);
        }
    }

    private static void Next()
    {
        if (++step == steps.Length)
        {
            Log.Message("[ContactTracing:tour] done");
            Finish("[ContactTracing:test] PASS plan=tour", failed: false);
            return;
        }
        var now = steps[step];
        Log.Message($"[ContactTracing:tour] step {step + 1} {now.Name}");
        shown = null;
        CloseWindows();
        Find.Selector.ClearSelection();
        Find.MainTabsRoot.EscapeCurrentTab(playSound: false);
        now.Stage();
        wanted = now.Tip?.Invoke();
        // Out of every window, or in the corner when the picture is of people only.
        // Not on the very edge: the window stopped answering there.
        UnityEngine.InputSystem.InputSystem.QueueMouseMove(now.Bare
            ? new Vector2(Screen.width - 12f, 12f) : new Vector2(Screen.width * 0.5f, Screen.height * 0.75f));
        Find.UIRoot.screenshotMode.Active = now.Bare;
        ready = tipPainted = false;
        repaints = moving = 0;
        since = Time.realtimeSinceStartup;
        KeepStill();
    }

    private static void KeepStill()
    {
        Find.TickManager.CurTimeSpeed = moving > 0 ? TimeSpeed.Normal : TimeSpeed.Paused;
        if (moving > 0) Log.Message($"[ContactTracing:tour] walker at {cast[Luka].DrawPos - origin.ToVector3()}");
        // The colony has no wires. Without them the game may switch a lamp off again.
        foreach (var power in powered)
            if (power.PowerOn == dark) power.PowerOn = !dark;
        CloseWindows();
        var now = steps[step];
        Find.CameraDriver.SetRootPosAndSize(new Vector3(origin.x + now.X, 0f, origin.z + now.Z), now.Size);
        if (now.Name == "who-passed-it-on"
            && ((MainTabWindow_Inspect)MainButtonDefOf.Inspect.TabWindow).OpenTabType != typeof(ITab_Pawn_Health))
            InspectPaneUtility.OpenTab(typeof(ITab_Pawn_Health));
    }

    // Closing the settings writes them to disk, so the player's own number has to be back by then.
    private static void CloseWindows()
    {
        float now = ContactTracingMod.Options.spread;
        ContactTracingMod.Options.spread = oldSpread;
        try
        {
            foreach (var window in Find.WindowStack.Windows.ToList())
                if (window != shown && window is not (MainTabWindow or ImmediateWindow))
                    Find.WindowStack.TryRemove(window, doCloseSound: false);
        }
        finally { ContactTracingMod.Options.spread = now; }
    }

    private static void Remember()
    {
        oldSpread = ContactTracingMod.Options.spread;
        oldZoom = Find.CameraDriver.config.sizeRange.min;
        oldDev = Prefs.DevMode;
        oldTraining = Prefs.AdaptiveTrainingEnabled;
        oldScroll = Prefs.EdgeScreenScroll;
        oldBackground = Prefs.RunInBackground;
        ContactTracingMod.Options.spread = 1f;
        // The close scenes are nearer than the game's own zoom allows.
        Find.CameraDriver.config.sizeRange.min = 4f;
        Prefs.DevMode = false;
        Prefs.AdaptiveTrainingEnabled = false;
        Prefs.EdgeScreenScroll = false;
        Prefs.RunInBackground = true;
    }

    private static void Finish(string result, bool failed)
    {
        armed = false;
        if (oldZoom > 0f)
        {
            ContactTracingMod.Options.spread = oldSpread;
            Find.CameraDriver.config.sizeRange.min = oldZoom;
            Prefs.DevMode = oldDev;
            Prefs.AdaptiveTrainingEnabled = oldTraining;
            Prefs.EdgeScreenScroll = oldScroll;
            Prefs.RunInBackground = oldBackground;
        }
        Find.UIRoot.screenshotMode.Active = false;
        if (failed) Log.Error(result);
        else Log.Message(result);
        Root.Shutdown();
    }

    private static void Expect(bool ok, string detail)
    {
        if (!ok) throw new System.InvalidOperationException(detail);
    }

    // The scenes.

    private static void OutbreakLetter()
    {
        Work();
        var outbreak = Surveillance.On(map)?.Find(o => o.Def == flu);
        Expect(outbreak != null, "no outbreak");
        foreach (int i in exposed) outbreak.Contacts.Record(cast[i]);
        outbreak.Announce();
        letter = Find.LetterStack.LettersListForReading.Find(l => l.ID == outbreak.LetterId) as ChoiceLetter;
        Expect(letter != null, "no letter");
        letter.OpenLetter();
        shown = Find.WindowStack.Windows.LastOrDefault(w => w is Dialog_NodeTree);
        Expect(shown != null, "the letter did not open");
    }

    private static void ContactsSelected()
    {
        letter.Choices.First().action();
        Expect(Find.Selector.NumSelected == exposed.Length, $"{Find.Selector.NumSelected} people selected");
        Find.LetterStack.RemoveLetter(letter);
    }

    private static void WhoPassedItOn()
    {
        Find.Selector.Select(cast[Ilse], playSound: false);
        InspectPaneUtility.OpenTab(typeof(ITab_Pawn_Health));
    }

    private static string Source()
    {
        var c = Case.For(cast[Ilse].health.hediffSet.GetFirstHediffOfDef(flu));
        return ("ContactTracing_" + c.Activity).Translate(c.From, c.Day);
    }

    private static void MasksSwitch()
    {
        Work();
        Masks.SetAutomatic(map, true);
    }

    private static Pawn guest, companion;

    private static void Guests()
    {
        if (guest != null) return;
        Work();
        Masks.SetAutomatic(map, true);
        AutoTest.Stock(map, At(18, 12));
        guest = AutoTest.Visitor(map, At(16, 8));
        companion = AutoTest.Visitor(map, At(17, 9));
        Dress(guest, "Apparel_Pants", cloth[0]);
        Dress(guest, "Apparel_BasicShirt", cloth[2]);
        Dress(companion, "Apparel_Pants", cloth[3]);
        Dress(companion, "Apparel_Jacket", cloth[4]);
        AutoTest.Visit(map, new() { guest, companion }, ModsConfig.IsActive("Orion.Hospitality"));
        companion.health.AddHediff(flu).Severity = 0.2f;
        Surveillance.On(map).Single(o => o.Def == flu).Contacts.Record(guest);
    }

    private static void GuestMenu()
    {
        Guests();
        Find.Selector.Select(cast[Cook], playSound: false);
        var options = FloatMenuMakerMap.GetOptions(new() { cast[Cook] }, guest.DrawPos, out _);
        Expect(options.Any(o => !o.Disabled && o.Label.Contains("ContactTracing_Give".Translate())),
            "no enabled mask option");
        shown = new FloatMenu(options) { vanishIfMouseDistant = false };
        Find.WindowStack.Add(shown);
    }

    private static void GuestButtons()
    {
        Guests();
        Find.Selector.Select(guest, playSound: false);
        Expect(guest.GetGizmos().OfType<Command_Action>().Any(g => g.defaultLabel == "ContactTracing_Leave".Translate()),
            "no group command");
    }

    private static void GuestDeparture()
    {
        GuestButtons();
        shown = Visits.Question(guest);
        Find.WindowStack.Add(shown);
    }

    // A visitor who got a mask, and the two who may have given them the flu.
    private static void GuestLines()
    {
        Guests();
        if (!guest.apparel.WornApparel.Any(a => a.def == Masks.cloth)) Dress(guest, "Apparel_ClothMask", maskBlue);
        guest.Rotation = Rot4.South;
        var contacts = Surveillance.On(map).Single(o => o.Def == flu).Contacts;
        contacts.Record(companion, guest, Act.Talk);
        contacts.Record(cast[First], guest, Act.Meal);
        GuestButtons();
        int lines = Lines.Around(map, Find.Selector.SelectedObjects).Count;
        Expect(Lines.Wanted && lines == 2, $"{lines} lines, not 2");
    }

    private static void OpenSettings()
    {
        shown = new Dialog_ModSettings(LoadedModManager.GetMod<ContactTracingMod>());
        Find.WindowStack.Add(shown);
    }

    // An ordinary evening in the middle of the outbreak.
    private static void Work()
    {
        ClearHands();
        Sick(First, null, null);
        Sick(Ilse, names[First], Act.Tend);
        Sick(Juno, names[First], Act.Talk);
        Sick(Pavel, names[Juno], Act.Room);
        Sick(Berta, names[Ilse], Act.Room);
        Lay(First, isolation);
        Lay(Berta, beds[0]);
        Lay(Juno, beds[1]);
        Lay(Pavel, beds[2]);
        Lay(Ilse, beds[3]);

        Stand(Doctor, 9, 15, Rot4.West);
        Stand(Pharmacist, 19, 13, Rot4.South);
        foreach (int i in new[] { Doctor, Pharmacist })
        {
            Wear(cast[i], masks[cast[i]]);
            cast[i].carryTracker.innerContainer.TryAdd(Make("MedicineIndustrial"));
        }
        Stand(Cook, 10, 2, Rot4.South);
        Stand(Owen, 3, 15, Rot4.West);
        Stand(Luka, 12, 8, Rot4.East);
        Stand(Hana, 13, 8, Rot4.West);
        Stand(Felix, 24, 13, Rot4.South);
        Stand(Noor, -3, 8, Rot4.East);
        Stand(Greta, 30, 8, Rot4.West);
        Seat(Rhea, 19, 5, Rot4.South);
        Seat(Sami, 20, 5, Rot4.South);
        Seat(Vera, 21, 2, Rot4.North);
    }

    // The day before the outbreak: only the first patient is ill, and nobody knows.
    private static void Dinner()
    {
        ClearHands();
        foreach (var p in cast)
        {
            if (p != cast[First] && p.health.hediffSet.GetFirstHediffOfDef(flu) is Hediff h) p.health.RemoveHediff(h);
            if (masks.TryGetValue(p, out var mask) && p.apparel.Contains(mask)) p.apparel.Remove(mask);
        }
        Stand(Cook, 10, 2, Rot4.South);
        int[] north = { Rhea, Sami, Owen, First, Ilse, Doctor, Luka, Hana };
        int[] south = { Berta, Pavel, Noor, Greta, Juno, Vera };
        for (int i = 0; i < north.Length; i++) Seat(north[i], 17 + i, 5, Rot4.South);
        for (int i = 0; i < south.Length; i++) Seat(south[i], 18 + i, 2, Rot4.North);
        Seat(Pharmacist, 16, 3, Rot4.East);
        Seat(Felix, 25, 3, Rot4.West);
    }

    private static void Met(int who, Act act, params int[] others)
    {
        var outbreak = Surveillance.On(map).Single(o => o.Def == flu);
        foreach (int i in others) outbreak.Contacts.Record(cast[who], cast[i], act);
    }

    private static void SelectWithLines(int expected, params int[] people)
    {
        foreach (int i in people) Find.Selector.Select(cast[i], playSound: false);
        int lines = Lines.Around(map, Find.Selector.SelectedObjects).Count;
        Expect(Lines.Wanted && lines == expected, $"{lines} lines, not {expected}");
    }

    private static void LinesTwoSick()
    {
        Work();
        Met(First, Act.Tend, Doctor, Pharmacist);
        Met(First, Act.Meal, Cook, Owen, Luka);
        Met(Ilse, Act.Talk, Doctor, Rhea, Sami, Felix);
        SelectWithLines(12, First, Ilse);
    }

    private static void LinesDinner()
    {
        Dinner();
        Sick(Ilse, names[First], Act.Tend);
        Sick(Juno, names[First], Act.Talk);
        Met(First, Act.Room, Enumerable.Range(0, names.Length).Where(i => i != First).ToArray());
        SelectWithLines(names.Length - 1, First);
    }

    // Somebody who caught it and passed it on, and somebody who only met people who are ill.
    private static void LinesSigns()
    {
        Work();
        Met(First, Act.Meal, Owen);
        Met(Juno, Act.Talk, Owen, Doctor);
        Met(Ilse, Act.Talk, Owen);
        SelectWithLines(6, Juno, Owen);
    }

    // Time runs while the pictures are taken. Ring and line have to go along with the walker.
    private static void LinesWalk()
    {
        Work();
        Stand(Luka, 5, 8, Rot4.East);
        Met(First, Act.Meal, Luka, Owen);
        cast[Luka].jobs.StartJob(JobMaker.MakeJob(JobDefOf.Goto, At(12, 8)), JobCondition.InterruptForced);
        Find.Selector.Select(cast[First], playSound: false);
    }

    // The most there can be: 30 people and 40 lines. Measures what they cost at every picture.
    private static void LinesMany()
    {
        dark = false;
        Work();
        for (int i = names.Length; i < 30; i++) AutoTest.Visitor(map, At(i - names.Length, -2));
        var people = map.mapPawns.AllHumanlikeSpawned.ToList();
        var outbreak = Surveillance.On(map).Single(o => o.Def == flu);
        int[] ill = { First, Ilse, Juno };
        foreach (int i in ill)
            foreach (var p in people)
                if (p != cast[i]) outbreak.Contacts.Record(cast[i], p, Act.Room);
        SelectWithLines(Lines.Most, ill);
        draw = AccessTools.MethodDelegate<System.Action>(AccessTools.Method(typeof(Lines), "Draw"));
        costs.Clear();
    }

    private static System.Action draw;
    private static readonly List<(double ms, long bytes)> costs = new();

    private static void Measure()
    {
        long bytes = System.GC.GetAllocatedBytesForCurrentThread(), start = System.Diagnostics.Stopwatch.GetTimestamp();
        draw();
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        costs.Add((ms, System.GC.GetAllocatedBytesForCurrentThread() - bytes));
    }

    private static void Report()
    {
        // The first pictures also pay for the compiler.
        var late = costs.Skip(costs.Count / 2).ToList();
        var ms = late.Select(c => c.ms).OrderBy(t => t).ToList();
        Log.Message($"[ContactTracing:tour] cost of {Lines.Most} lines with {map.mapPawns.AllHumanlikeSpawned.Count} people, {ms.Count} pictures: "
            + $"median {ms[ms.Count / 2]:0.000} ms, 95% {ms[ms.Count * 95 / 100]:0.000} ms, most {ms[^1]:0.000} ms, {late.Average(c => c.bytes):0} bytes");
    }

    private static bool dark;

    // The lamps are out and the sun is down.
    private static void LinesNight()
    {
        var clock = Find.TickManager;
        int later = 0;
        while (later < GenDate.TicksPerDay && GenCelestial.CelestialSunGlow(map, clock.TicksAbs + later) > 0f) later += GenDate.TicksPerHour / 10;
        clock.DebugSetTicksGame(clock.TicksGame + later);
        dark = true;
        LinesSigns();
    }

    private static void ClearHands()
    {
        // Somebody may have eaten one while time ran.
        foreach (var meal in meals)
            if (!meal.Destroyed) meal.Destroy();
        meals.Clear();
        foreach (var p in cast) p.carryTracker.innerContainer.ClearAndDestroyContents();
    }

    private static void Sick(int who, string from, Act? act)
    {
        var p = cast[who];
        if (p.health.hediffSet.HasHediff(flu)) return;
        var h = p.health.AddHediff(flu);
        h.Severity = 0.45f;
        h.ageTicks = GenDate.TicksPerDay;
        if (from == null) return;
        var c = Case.For(h);
        c.From = from.Split(' ')[0];
        c.FromId = cast[System.Array.IndexOf(names, from)].thingIDNumber;
        c.Activity = act.ToString();
        c.Day = GenDate.DaysPassed;
    }

    private static void Lay(int who, Building_Bed bed)
    {
        var p = cast[who];
        if (p.CurrentBed() == bed) return;
        Stand(who, bed.Position.x - origin.x, bed.Position.z - origin.z, Rot4.South);
        p.jobs.Notify_TuckedIntoBed(bed);
    }

    // Someone on the cell of a chair is drawn sitting on it.
    private static void Stand(int who, int x, int z, Rot4 facing)
    {
        var p = cast[who];
        p.jobs.StopAll();
        p.jobs.posture = PawnPosture.Standing;
        p.Position = At(x, z);
        p.Notify_Teleported();
        p.Rotation = facing;
        p.Drawer.renderer.SetAllGraphicsDirty();
    }

    private static void Seat(int who, int x, int z, Rot4 facing)
    {
        Stand(who, x, z, facing);
        var plate = At(x, z) + facing.FacingCell;
        meals.Add(GenSpawn.Spawn(Make("MealFine"), plate, map));
    }

    // The colony.

    private static IntVec3 At(int x, int z) => origin + new IntVec3(x, 0, z);

    private static void Build()
    {
        map = Find.CurrentMap;
        Expect(map != null, "missing map");
        flu = DefDatabase<HediffDef>.GetNamed("Flu");
        origin = map.Center - new IntVec3(Width / 2, 0, Depth / 2);
        var before = map.mapPawns.AllPawns.ToList();
        Rand.PushState(27);
        try
        {
            Evening();
            Clear();
            Walls();
            Furnish();
            Plants();
            map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
            // The new people come first, so the colony is never empty.
            for (int i = 0; i < names.Length; i++) cast.Add(Person(i));
            foreach (var p in before)
                if (!p.Destroyed) p.Destroy();
        }
        finally { Rand.PopState(); }
        map.fogGrid.ClearAllFog();
        foreach (var l in Find.LetterStack.LettersListForReading.ToList()) Find.LetterStack.RemoveLetter(l);
    }

    // The sixth day, when the sun is low and the light turns warm.
    private static void Evening()
    {
        var clock = Find.TickManager;
        int noon = (36 - GenLocalDate.HourInteger(map)) % 24 * GenDate.TicksPerHour + 5 * GenDate.TicksPerDay;
        int later = 6 * GenDate.TicksPerHour;
        for (int t = 0; t < GenDate.TicksPerDay / 2; t += GenDate.TicksPerHour / 10)
        {
            if (GenCelestial.CelestialSunGlow(map, clock.TicksAbs + noon + t) > Glow) continue;
            later = t;
            break;
        }
        clock.DebugSetTicksGame(clock.TicksGame + noon + later);
        map.weatherManager.curWeather = map.weatherManager.lastWeather = WeatherDefOf.Clear;
        map.gameConditionManager.ActiveConditions.Clear();
    }

    private static CellRect Site() => new CellRect(origin.x, origin.z, Width, Depth).ExpandedBy(Garden).ClipInsideMap(map);

    private static void Clear()
    {
        var soil = DefDatabase<TerrainDef>.GetNamed("Soil");
        foreach (var cell in Site())
        {
            map.roofGrid.SetRoof(cell, null);
            foreach (var thing in cell.GetThingList(map).ToList())
            {
                if (thing is Pawn || !thing.Spawned) continue;
                if (thing.def.destroyable) thing.Destroy();
                else thing.DeSpawn();
            }
            map.terrainGrid.SetTerrain(cell, soil);
            map.snowGrid.SetDepth(cell, 0f);
            map.sandGrid?.SetDepth(cell, 0f);
        }
    }

    private static bool Door(int x, int z) => (x, z) is (0, 8) or (27, 8) or (8, 10) or (18, 10) or (24, 10)
        or (4, 7) or (10, 7) or (21, 7) or (14, 3);

    private static bool Wall(int x, int z) => x is 0 or Width - 1 || z is 0 or 7 or 10 or Depth - 1
        || (z < 7 && x is 6 or 14) || (z > 10 && x is 16 or 21);

    // The corridor runs from west to east. The ward, the pharmacy and a bedroom lie north of it,
    // the isolation room, the kitchen and the dining room south.
    private static string Floor(int x, int z) => z switch
    {
        > 10 => x < 16 ? "TileMarble" : "WoodPlankFloor",
        > 6 => "TileSandstone",
        _ => x < 6 ? "TileMarble" : x < 14 ? "TileSlate" : "WoodPlankFloor"
    };

    private static void Walls()
    {
        for (int x = 0; x < Width; x++)
            for (int z = 0; z < Depth; z++)
            {
                map.terrainGrid.SetTerrain(At(x, z), DefDatabase<TerrainDef>.GetNamed(Floor(x, z)));
                if (Door(x, z)) Put("Door", x, z, Rot4.North, "WoodLog");
                else if (Wall(x, z)) Put("Wall", x, z, Rot4.North, "BlocksSandstone");
                map.roofGrid.SetRoof(At(x, z), RoofDefOf.RoofConstructed);
            }
    }

    private static void Furnish()
    {
        // Ward: heads to the north, a monitor on one side of each bed and flowers or a table on the other.
        for (int i = 0; i < 5; i++)
        {
            int x = 2 + 3 * i;
            beds.Add(Bed(x, 15));
            Put("VitalsMonitor", x - 1, 16, Rot4.South);
            if (i % 2 == 0) Pot(x + 1, 16, i == 2 ? "Plant_Daylily" : "Plant_Rose");
            else Put("EndTable", x + 1, 16, Rot4.South, "WoodLog");
        }
        Put("DiningChair", 3, 15, Rot4.West, "WoodLog");
        Put("DiningChair", 7, 11, Rot4.North, "WoodLog");
        Put("DiningChair", 10, 11, Rot4.North, "WoodLog");
        Pot(4, 11, "Plant_Daylily");
        Pot(13, 11, "Plant_Rose");
        Lamps((1, 11), (6, 11), (11, 11), (15, 11));

        // Pharmacy.
        Shelf(17, 16, "MedicineIndustrial", "MedicineHerbal");
        Shelf(19, 16, "MedicineHerbal", "MedicineIndustrial");
        Pot(17, 11, "Plant_Daylily");
        Lamps((20, 11));

        // Bedroom.
        Put("DoubleBed", 23, 15, Rot4.South, "WoodLog");
        Put("EndTable", 22, 16, Rot4.South, "WoodLog");
        Put("EndTable", 25, 16, Rot4.South, "WoodLog");
        Put("Dresser", 26, 13, Rot4.West, "WoodLog");
        Pot(26, 11, "Plant_Rose");
        Lamps((22, 11));

        // Corridor.
        Pot(6, 9, "Plant_Daylily");
        Pot(14, 9, "Plant_Rose");
        Pot(21, 9, "Plant_Daylily");
        Lamps((1, 9), (12, 9), (26, 9));

        // Isolation room.
        isolation = Bed(2, 5);
        Put("VitalsMonitor", 1, 6, Rot4.South);
        Pot(3, 6, "Plant_Rose");
        Lamps((5, 1));

        // Kitchen.
        Put("ElectricStove", 9, 1, Rot4.South);
        Shelf(12, 6, "RawCorn", "RawPotatoes");
        Shelf(7, 6, "RawBerries", "RawPotatoes");
        Lamps((7, 1), (13, 1));

        // Dining room: two tables end to end.
        Put("Table2x4c", 17, 3, Rot4.East, "WoodLog");
        Put("Table2x4c", 21, 3, Rot4.East, "WoodLog");
        for (int x = 17; x < 25; x++) Put("DiningChair", x, 5, Rot4.South, "WoodLog");
        for (int x = 18; x < 24; x++) Put("DiningChair", x, 2, Rot4.North, "WoodLog");
        Put("DiningChair", 16, 3, Rot4.East, "WoodLog");
        Put("DiningChair", 25, 3, Rot4.West, "WoodLog");
        Pot(18, 6, "Plant_Rose");
        Pot(24, 6, "Plant_Rose");
        Pot(20, 1, "Plant_Daylily");
        Pot(22, 1, "Plant_Daylily");
        Lamps((15, 1), (26, 1), (15, 6), (26, 6));

        // Beside the outer doors.
        Lamps((-1, 10), (28, 10));
    }

    private static bool Path(int x, int z) => (z is 8 or 9 && (x < 0 || x >= Width))
        || (z is -2 or -3 && x is >= -4 and < Width + 4)
        || (z is >= -3 and <= 9 && x is -4 or -3 or Width + 2 or Width + 3);

    private static void Plants()
    {
        var stone = DefDatabase<TerrainDef>.GetNamed("FlagstoneSandstone");
        string[] bed = { "Plant_Rose", "Plant_Daylily", "Plant_Bush", "Plant_Daylily" };
        string[] trees = { "Plant_TreeOak", "Plant_TreeBirch", "Plant_TreePoplar" };
        (int x, int z)[] spots = { (-7, 3), (-9, 13), (-6, 17), (-12, 5), (33, 4), (35, 14), (32, 18), (6, 23), (20, 24) };
        for (int i = 0; i < spots.Length; i++) Grow(trees[i % trees.Length], At(spots[i].x, spots[i].z));
        foreach (var cell in Site())
        {
            int x = cell.x - origin.x, z = cell.z - origin.z;
            if (x is >= 0 and < Width && z is >= 0 and < Depth) continue;
            if (Path(x, z)) map.terrainGrid.SetTerrain(cell, stone);
            else if (cell.GetEdifice(map) != null || cell.GetPlant(map) != null) continue;
            else if (z is -1 or Depth && x is >= 0 and < Width || x is -1 or Width && z is >= 0 and < Depth)
                Grow(bed[GenMath.PositiveMod(x + z, bed.Length)], cell);
            else if (Rand.Chance(0.55f)) Grow("Plant_Grass", cell);
            else if (Rand.Chance(0.12f)) Grow(Rand.Bool ? "Plant_Dandelion" : "Plant_Bush", cell);
        }
    }

    private static void Grow(string name, IntVec3 cell)
    {
        if (!cell.InBounds(map)) return;
        var plant = (Plant)Make(name);
        plant.Growth = 1f;
        GenSpawn.Spawn(plant, cell, map);
    }

    private static void Pot(int x, int z, string flower)
    {
        Put("PlantPot", x, z, Rot4.North, "WoodLog");
        Grow(flower, At(x, z));
    }

    private static void Lamps(params (int x, int z)[] cells)
    {
        foreach (var (x, z) in cells) Put("StandingLamp", x, z, Rot4.North);
    }

    private static void Shelf(int x, int z, string left, string right)
    {
        Put("Shelf", x, z, Rot4.South, "WoodLog");
        string[] goods = { left, right };
        for (int i = 0; i < goods.Length; i++)
        {
            var item = Make(goods[i]);
            item.stackCount = item.def.stackLimit;
            GenSpawn.Spawn(item, At(x + i, z), map);
        }
    }

    private static Building_Bed Bed(int x, int z)
    {
        var bed = (Building_Bed)Put("HospitalBed", x, z, Rot4.South, "Steel");
        bed.Medical = true;
        return bed;
    }

    private static Thing Make(string name, string stuff = null)
    {
        var def = DefDatabase<ThingDef>.GetNamed(name);
        return ThingMaker.MakeThing(def, !def.MadeFromStuff ? null
            : stuff == null ? GenStuff.DefaultStuffFor(def) : DefDatabase<ThingDef>.GetNamed(stuff));
    }

    // The cell is the southwest corner, whichever way the thing is turned.
    private static Thing Put(string name, int x, int z, Rot4 rot, string stuff = null)
    {
        var thing = Make(name, stuff);
        var cell = At(x, z);
        thing.SetFactionDirect(Faction.OfPlayer);
        GenSpawn.Spawn(thing, cell + (cell - GenAdj.OccupiedRect(cell, rot, thing.def.size).Min), map, rot);
        if (thing.TryGetComp<CompPowerTrader>() is CompPowerTrader power) powered.Add(power);
        return thing;
    }

    private static readonly Color[] cloth =
    {
        new(0.36f, 0.45f, 0.55f), new(0.62f, 0.36f, 0.28f), new(0.45f, 0.52f, 0.36f), new(0.76f, 0.64f, 0.42f),
        new(0.50f, 0.38f, 0.48f), new(0.72f, 0.70f, 0.64f), new(0.30f, 0.42f, 0.42f)
    };
    private static readonly Color white = new(0.92f, 0.93f, 0.94f), maskBlue = new(0.68f, 0.82f, 0.88f);

    private static readonly int[] men = { Pharmacist, First, Pavel, Owen, Sami, Luka, Felix };

    private static Pawn Person(int i)
    {
        float age = 26f + i * 7 % 31;
        var p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
            forceGenerateNewPawn: true, canGeneratePawnRelations: false, allowAddictions: false,
            fixedBiologicalAge: age, fixedChronologicalAge: age, fixedGender: men.Contains(i) ? Gender.Male : Gender.Female, forceBaselinerChance: 1f, forceNoGear: true));
        string[] name = names[i].Split(' ');
        p.Name = new NameTriple(name[0], name[0], name[1]);
        // No scars, missing limbs or bandages from an earlier life.
        p.health.Reset();
        GenSpawn.Spawn(p, At(2 + i, 8), map);

        bool medic = i is Doctor or Pharmacist;
        Dress(p, "Apparel_Pants", cloth[(i + 3) % cloth.Length] * 0.7f);
        Dress(p, i % 2 == 0 ? "Apparel_CollarShirt" : "Apparel_BasicShirt", cloth[i % cloth.Length]);
        if (medic)
        {
            Dress(p, DefDatabase<ThingDef>.GetNamedSilentFail("Apparel_LabCoat") != null ? "Apparel_LabCoat" : "Apparel_Duster", white);
            masks[p] = Dress(p, "Apparel_ClothMask", maskBlue);
        }
        else if (i % 3 == 0) Dress(p, "Apparel_Jacket", cloth[(i + 5) % cloth.Length]);
        return p;
    }

    private static Apparel Dress(Pawn p, string name, Color color)
    {
        var worn = (Apparel)Make(name, "Cloth");
        color.a = 1f;
        worn.SetColor(color, reportFailure: false);
        Wear(p, worn);
        return worn;
    }

    private static void Wear(Pawn p, Apparel worn)
    {
        if (!p.apparel.Contains(worn)) p.apparel.Wear(worn, dropReplacedApparel: false);
    }

    // The screen.

    [HarmonyPostfix, HarmonyPatch(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootOnGUI))]
    private static void Painted()
    {
        if (!armed || step < 0 || Event.current.type != EventType.Repaint) return;
        repaints++;
        if (steps[step].Name == "preview") Band();
    }

    // Large enough to read when Steam shows the picture 200 pixels wide.
    private static void Band()
    {
        float width = UI.screenWidth, height = UI.screenHeight;
        var band = new Rect(0f, height * 0.57f, width, height * 0.43f);
        Widgets.DrawBoxSolid(band, new Color(0.05f, 0.06f, 0.08f, 0.88f));
        Widgets.DrawBoxSolid(new Rect(0f, band.y, width, height * 0.006f), new Color(0.84f, 0.58f, 0.37f));
        var (font, color) = (Text.Font, GUI.color);
        Text.Font = GameFont.Medium;
        GUI.color = Color.white;
        Line(Title, new Rect(0f, band.y + band.height * 0.03f, width, band.height * 0.60f), width * 0.86f);
        GUI.color = new Color(0.95f, 0.84f, 0.70f);
        Line(Subtitle, new Rect(0f, band.y + band.height * 0.61f, width, band.height * 0.34f), width * 0.80f);
        (Text.Font, GUI.color) = (font, color);
    }

    private static void Line(string text, Rect rect, float width)
    {
        var style = new GUIStyle(Text.CurFontStyle)
        {
            alignment = TextAnchor.MiddleCenter, wordWrap = false, fontStyle = FontStyle.Bold, fontSize = 100
        };
        var size = style.CalcSize(new GUIContent(text));
        style.fontSize = Mathf.FloorToInt(100f * Mathf.Min(width / size.x, rect.height / size.y));
        GUI.Label(rect, text, style);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(AlertsReadout), nameof(AlertsReadout.AlertsReadoutOnGUI))]
    private static bool NoAlerts() => !armed;

    [HarmonyPrefix, HarmonyPatch(typeof(LearningReadout), nameof(LearningReadout.LearningReadoutOnGUI))]
    private static bool NoLessons() => !armed;

    [HarmonyPrefix, HarmonyPatch(typeof(Messages), nameof(Messages.MessagesDoGUI))]
    private static bool NoMessages() => !armed;

    // Screenshot mode leaves the names of people on the map.
    [HarmonyPrefix, HarmonyPatch(typeof(ThingOverlays), nameof(ThingOverlays.ThingOverlaysOnGUI))]
    private static bool NoNames() => !Bare;

    // Counts and qualities of things. People keep their names.
    [HarmonyPrefix, HarmonyPatch(typeof(GenMapUI), nameof(GenMapUI.DrawThingLabel), typeof(Vector2), typeof(string), typeof(Color))]
    private static bool NoCounts() => !armed;

    [HarmonyPostfix, HarmonyPatch(typeof(TooltipHandler), nameof(TooltipHandler.TipRegion), typeof(Rect), typeof(TipSignal))]
    private static void Switch(Rect rect, TipSignal tip)
    {
        if (armed && wanted != null && tip.text == wanted) Hover(rect);
    }

    // The row registers its tooltip only under the mouse, so the mouse has to come first.
    [HarmonyPostfix, HarmonyPatch(typeof(HealthCardUtility), "DrawHediffRow")]
    private static void Row(Rect rect, Pawn pawn, IEnumerable<Hediff> diffs, float __state)
    {
        if (armed && wanted != null && pawn == cast[Ilse] && diffs.Any(h => h.def == flu))
            Hover(new Rect(rect.width * 0.375f, __state, 60f, 20f));
    }

    [HarmonyPrefix, HarmonyPatch(typeof(HealthCardUtility), "DrawHediffRow")]
    private static void RowTop(ref float curY, out float __state) => __state = curY;

    private static void Hover(Rect rect)
    {
        if (Event.current.type != EventType.Repaint || Verse.Mouse.IsOver(rect)) return;
        var at = GUIUtility.GUIToScreenPoint(rect.center);
        UnityEngine.InputSystem.InputSystem.QueueMouseMove(new Vector2(at.x, Screen.height - at.y));
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ActiveTip), "DrawInner")]
    private static void TipDrawn(string label)
    {
        if (armed && wanted != null && Event.current.type == EventType.Repaint && label.Contains(wanted)) tipPainted = true;
    }
}
