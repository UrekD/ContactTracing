using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ContactTracing.Testing;

// -tracing-demo: from the main menu through the whole demonstration and back, as a player would,
// then a saved demonstration and a normal game after it.
// With -tracing-demo-count=40000 as well: only the meal and slider checks, then so many tries of three scenes and what really happened in each.
[HarmonyPatch]
internal static class DemoTest
{
    // Nobody else's save has this name, so only our own is ever written over or deleted.
    private static readonly string Save = "ContactTracing-demo-" + Guid.NewGuid().ToString("N");
    private const int Rounds = 10, Times = 200;

    private static IEnumerator<bool> plan;
    private static bool ended, ordinary;
    private static Settings original;
    private static float spread;
    private static List<string> files;
    private static int counts, outside;
    // One run shows everything that is wrong, not only the first thing.
    private static readonly List<string> failures = new(), errors = new();
    private static readonly System.Diagnostics.Stopwatch quiet = System.Diagnostics.Stopwatch.StartNew();

    [HarmonyPrepare]
    private static bool Enabled() => GenCommandLine.CommandLineArgPassed("tracing-demo");

    [HarmonyPostfix, HarmonyPatch(typeof(Root_Entry), nameof(Root_Entry.Update))]
    private static void Menu() => Step();

    [HarmonyPostfix, HarmonyPatch(typeof(Root_Play), nameof(Root_Play.Update))]
    private static void Play() => Step();

    // One try as the game and the dice report it, kept apart from the list of the demonstration.
    private sealed class Tally
    {
        internal int Deeds, Rolls;
        internal bool Caught;
    }

    // By their number in the list. Null while nobody counts.
    private static List<Tally> tallies;
    private static float smallest, largest;

    private static Tally Tallied(Pawn a, Pawn b)
    {
        if (tallies == null || Demo.Running?.Runner is not { } runner) return null;
        if (!runner.Station.People.Contains(a) || !runner.Station.People.Contains(b)) return null;
        while (tallies.Count <= runner.Tries.Count) tallies.Add(new Tally());
        return tallies[runner.Tries.Count];
    }

    private static void Deed(Pawn a, Pawn b)
    {
        if (Tallied(a, b) is { } now) now.Deeds++;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Pawn_InteractionsTracker), nameof(Pawn_InteractionsTracker.TryInteractWith))]
    private static void Talked(bool __result, Pawn ___pawn, Pawn recipient)
    {
        if (__result) Deed(___pawn, recipient);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Thing), nameof(Thing.Ingested))]
    private static void Ate(Pawn ingester, float __result)
    {
        // The cook may be hungry too: that is no contact.
        if (__result > 0f && ingester == Demo.Running?.Runner.Station.Well) Deed(ingester, ingester);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(TendUtility), nameof(TendUtility.DoTend))]
    private static void Tended(Pawn doctor, Pawn patient) => Deed(doctor, patient);

    // A contact with somebody who has it already is no roll. One that could pass nothing to a healthy person shows as the smallest chance.
    private static void Rolled(HediffDef def, Pawn from, Pawn to, Act act, float chance, bool caught)
    {
        if ((!caught && to.health.hediffSet.HasHediff(def)) || Tallied(from, to) is not { } now) return;
        now.Rolls++;
        now.Caught |= caught;
        smallest = Mathf.Min(smallest, chance);
        largest = Mathf.Max(largest, chance);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Log), nameof(Log.Error), typeof(string))]
    private static void Heard(string text)
    {
        if (plan != null && !text.StartsWith("[ContactTracing:test]")) errors.Add(text);
    }

    private static void Step()
    {
        if (ended || LongEventHandler.AnyEventNowOrWaiting) return;
        try
        {
            plan ??= Plan();
            // The log goes silent after too many lines, the verdict with it.
            Log.ResetMessageCount();
            string stopped = errors.Find(e => e.Contains("The demonstration"));
            if (stopped != null || errors.Count > 50 || quiet.Elapsed.TotalMinutes > 10)
                throw new InvalidOperationException(stopped ?? errors.Count + " errors, or no progress, " + errors.FirstOrDefault());
            if (plan.MoveNext()) return;
            if (failures.Count == 0) Log.Message("[ContactTracing:test] PASS");
            else Log.Error("[ContactTracing:test] FAIL " + failures.Count + ": " + string.Join(" / ", failures));
        }
        catch (Exception ex) { Log.Error("[ContactTracing:test] FAIL " + string.Join(" / ", failures) + " / " + ex); }
        ended = true;
        string own = GenFilePaths.FilePathForSavedGame(Save);
        if (File.Exists(own)) File.Delete(own);
        Root.Shutdown();
    }

    private static void Expect(bool ok, string detail)
    {
        if (ok) return;
        failures.Add(detail);
        Say("WRONG: " + detail);
    }

    private static void Say(string text)
    {
        quiet.Restart();
        Log.Message("[ContactTracing:demo] " + text);
    }

    // Names and contents of what the demonstration must leave alone: everything but this test's own save.
    private static List<string> Files()
    {
        var lines = new List<string>();
        foreach (string folder in new[] { GenFilePaths.SavedGamesFolderPath, GenFilePaths.ConfigFolderPath })
            foreach (string file in Directory.GetFiles(folder).OrderBy(f => f))
                if (folder == GenFilePaths.SavedGamesFolderPath ? !file.Contains(Save) : file.Contains("ContactTracing"))
                    lines.Add(file + " " + File.ReadAllText(file).GetHashCode());
        return lines;
    }

    // An ordinary game may save by itself. The demonstration may not.
    private static string Told(List<string> lines) =>
        string.Join("\n", lines.Where(l => !ordinary || !Path.GetFileName(l).StartsWith("Autosave")));

    private static void Clean(string when)
    {
        Expect(Demo.Running == null, when + ": still running");
        Expect(ContactTracingMod.Options == original && original.spread == spread, when + ": settings");
        string old = Told(files), now = Told(Files());
        Expect(now == old, when + ": files\n" + old + "\n->\n" + now);
        foreach (var method in Harmony.GetAllPatchedMethods())
            Expect(!Harmony.GetPatchInfo(method).Owners.Contains(Demo.Id), when + ": patch left on " + method.Name);
        Expect(!Find.WindowStack.IsOpen<DemoWindow>(), when + ": window");
        Expect(errors.Count == 0, when + ": errors in the log: " + errors.FirstOrDefault());
        errors.Clear();
        Say("clean " + when);
    }

    private static IEnumerator<bool> Plan()
    {
        for (int i = 0; i < 30; i++) yield return true;
        original = ContactTracingMod.Options;
        spread = original.spread;
        files = Files();
        Clean("before");

        // The settings window is open when the button is pressed.
        Find.WindowStack.Add(new Dialog_ModSettings(LoadedModManager.GetMod<ContactTracingMod>()));
        Demo.Start();
        while (Demo.Running?.Runner == null) yield return true;
        var demo = Demo.Running;
        Expect(!Find.WindowStack.IsOpen<Dialog_ModSettings>(), "settings window still open");
        Expect(Find.CurrentMap.Size.x == 100 && Find.CurrentMap.mapPawns.FreeColonistsSpawnedCount == 14
            && Find.CurrentMap.mapPawns.AllPawnsSpawnedCount == 14, "map and people");
        Expect(Find.Storyteller.storytellerComps.Count == 0, "storyteller");
        Expect(ContactTracingMod.Options != original, "own settings");
        foreach (var (key, cell) in demo.House.Rooms)
            Expect(cell.GetRoom(demo.House.Map) is { ProperRoom: true, OpenRoofCount: 0 }, "room " + key);

        demo.Do(() => OneMeal(demo));
        yield return true;
        foreach (bool more in Strength(demo)) yield return more;
        if (GenCommandLine.TryGetCommandLineArg("tracing-demo-count", out string many))
        {
            foreach (bool more in Exposure(demo, int.Parse(many), 2000)) yield return more;
            Expect(errors.Count == 0, "errors in the log: " + errors.FirstOrDefault());
            yield break;
        }

        // Open all the time, so that every kind of line is drawn too.
        demo.Do(demo.List);
        yield return true;
        Expect(Find.WindowStack.IsOpen<TriesWindow>(), "the list of tries does not open");
        foreach (var station in demo.Stations)
        {
            if (station is FreeRoom) continue;
            demo.Do(() => demo.Choose(station));
            yield return true;
            foreach (var situation in station.Situations)
            {
                demo.Do(() => demo.Runner.Choose(situation));
                yield return true;
                Expect(demo.Runner.Station == station && station.Now == situation, "choice");
                Expect(Mathf.Abs(situation.Mod - situation.Guide) < 0.0001f,
                    station.Key + " " + situation.Key + ": the mod says " + situation.Mod + ", the guide " + situation.Guide);
                foreach (bool more in Many(demo, station.Key + " " + situation.Key, situation.Guide)) yield return more;
                foreach (bool more in Watch(demo)) yield return more;
            }
        }

        foreach (bool more in LastChat(demo)) yield return more;
        foreach (bool more in Exposure(demo, Times * Rounds, 100)) yield return more;

        foreach (bool more in Weak(demo)) yield return more;
        foreach (bool more in Changed(demo)) yield return more;
        foreach (bool more in Meddled(demo)) yield return more;
        foreach (bool more in Stuck(demo)) yield return more;
        foreach (bool more in Accidents(demo, 80)) yield return more;
        foreach (bool more in Broken(demo)) yield return more;

        var free = (FreeRoom)demo.Stations.Last();
        demo.Do(() => demo.Choose(free));
        yield return true;
        foreach (bool more in Free(demo, free)) yield return more;
        foreach (bool more in ByHand(demo, free)) yield return more;
        foreach (bool more in Damage(demo)) yield return more;

        // One count in a hundred may lie outside. With fair dice, more than this happens once in 1000 tests.
        int most = Count.Range(counts, 0.01, 0.002).high;
        Say("single counts of " + Times + ": " + counts + ", outside their range " + outside + ", at most " + most);
        Expect(outside <= most, "too many single counts outside");

        // Saved with an infection that came without a letter.
        var night = demo.Stations.Find(s => s is Night);
        demo.Do(() => { demo.Choose(night); demo.Runner.Skip(); });
        yield return true;
        while (demo.Runner.State == Runner.Mode.Skipping) yield return true;
        int ben = night.Well.thingIDNumber;
        Expect(night.Caught, "no infection to save");
        Say("letters now " + Find.LetterStack.LettersListForReading.Count + ", in history " + Find.Archive.ArchivablesListForReading.Count);
        GameDataSaveLoader.SaveGame(Save);
        string saved = GenFilePaths.FilePathForSavedGame(Save);
        Expect(File.Exists(saved), "save missing");
        // The free room without the rules is where a player may well leave from.
        demo.Do(() => demo.Choose(free));
        yield return true;
        free.Plain = true;
        GenScene.GoToMainMenu();
        while (Current.ProgramState != ProgramState.Entry) yield return true;
        for (int i = 0; i < 30; i++) yield return true;
        Clean("in the menu");

        // Again, and straight from there into the saved game.
        Demo.Start();
        while (Demo.Running?.Runner == null) yield return true;
        var again = Demo.Running;
        Expect(again != demo, "second demonstration");
        for (int i = 0; i < 60; i++) yield return true;
        var second = Current.Game;
        GameDataSaveLoader.LoadGame(Save);
        while (Current.Game == null || Current.Game == second || Current.ProgramState != ProgramState.Playing) yield return true;
        ordinary = true;
        Clean("in the saved game");
        Expect(Find.Storyteller.def.comps.Count > 0 && Find.CurrentMap.generatorDef == Find.CurrentMap.Parent.MapGeneratorDef,
            "the saved game is an ordinary one");
        Expect(Surveillance.On(Find.CurrentMap)?[0].Contacts.Recent(ben, Find.TickManager.TicksGame) == true,
            "the contact of an infection without a letter is lost in the save");
        var places = Find.CurrentMap.mapPawns.FreeColonistsSpawned.ToDictionary(p => p, p => p.Position);
        foreach (bool more in Ticks(6000)) yield return more;
        int moved = places.Count(p => p.Key.Position != p.Value);
        Say("in the saved game " + moved + " of " + places.Count + " people went about their day");
        Expect(moved > places.Count / 2, "people stand still in the saved game");
        Clean("later in the saved game");
        // As in AutoTest: for the check of a save without the mod.
        if (GenCommandLine.TryGetCommandLineArg("tracing-keep", out string keep)) File.Copy(saved, keep, true);
        File.Delete(saved);
        GenScene.GoToMainMenu();
        while (Current.ProgramState != ProgramState.Entry) yield return true;
        for (int i = 0; i < 30; i++) yield return true;

        LongEventHandler.QueueLongEvent(() => { Root_Play.SetupForQuickTestPlay(); PageUtility.InitGameStart(); },
            "GeneratingMap", doAsynchronously: true, GameAndMapInitExceptionHandlers.ErrorWhileGeneratingMap);
        while (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null) yield return true;
        Clean("in a normal game");
        Expect(Find.Storyteller.storytellerComps.Count > 0 && Find.CurrentMap.Size.x == 250, "normal game");
        var one = Find.CurrentMap.mapPawns.FreeColonistsSpawned[0];
        one.health.AddHediff(Station.Flu);
        foreach (bool more in Ticks(6000)) yield return more;
        Expect(Surveillance.On(Find.CurrentMap)?.Count == 1, "the mod works in the normal game");
        Clean("later in a normal game");

        // What the player does change is still written.
        var mod = LoadedModManager.GetMod<ContactTracingMod>();
        original.spread = spread + 0.5f;
        mod.WriteSettings();
        Expect(Told(Files()) != Told(files), "a changed setting is not written");
        original.spread = spread;
        mod.WriteSettings();
    }

    private static IEnumerable<bool> Ticks(int ticks)
    {
        for (int end = Find.TickManager.TicksGame + ticks; Find.TickManager.TicksGame < end;)
        {
            for (int i = 0; i < 100; i++) Find.TickManager.DoSingleTick();
            yield return true;
        }
    }

    // Against the number of the guide, not against what the mod says.
    private static IEnumerable<bool> Many(Demo demo, string name, float guide)
    {
        int got = 0, off = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int round = 0; round < Rounds; round++)
        {
            demo.Do(() => demo.Runner.Repeat(Times));
            yield return true;
            while (demo.Runner.State == Runner.Mode.Counting) yield return true;
            var count = demo.Runner.Station.Now.Count;
            Expect(count is { Finished: true } && count.Done == Times, name + ": count");
            var (low, high) = Count.Range(Times, guide, 0.01);
            Expect(guide <= 0f || guide >= 1f || (count.Low == low && count.High == high), name + ": range");
            var tries = demo.Runner.Tries;
            Expect(tries.Count == Times && tries.Count(t => t.Got) == count.Got
                && tries.Count(t => t.Ending == "Open") == count.Open, name + ": the list does not fit the count");
            got += count.Got;
            counts++;
            if (!count.Fits) off++;
        }
        outside += off;
        int all = Rounds * Times;
        var (least, most) = Count.Range(all, guide, 0.001);
        Say("list: " + TriesWindow.Whole(demo.Runner).Split('\n').Take(5).ToCommaList());
        Say(name + " | promised " + (guide * 100f).ToString("F2") + " % | got " + got + " of " + all + " = "
            + (100f * got / all).ToString("F2") + " % | chance alone " + least + " to " + most + " | single counts outside " + off
            + " | " + clock.ElapsedMilliseconds + " ms");
        Expect(got >= least && got <= most, name + ": outside the range");
    }

    private static IEnumerable<bool> Watch(Demo demo)
    {
        var runner = demo.Runner;
        string name = runner.Station.Key + " " + runner.Station.Now.Key;
        int start = Find.TickManager.TicksGame;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        demo.Do(runner.Watch);
        yield return true;
        bool letter = false;
        while (runner.State == Runner.Mode.Watching)
        {
            letter |= Find.LetterStack.LettersListForReading.Count > 0;
            if (clock.Elapsed.TotalSeconds > 240)
            {
                // Bad luck may take that long with a small chance. Anything beyond it is wrong.
                float chance = runner.Station.Now.Mod;
                Say(name + " watched, no end yet | tries " + runner.Attempt + " | ticks " + (Find.TickManager.TicksGame - start));
                Expect(chance > 0f && Count.Range(runner.Attempt - 1, chance, 0.001).low == 0
                    && Find.TickManager.TicksGame - start <= Longest(runner.Station) * runner.Attempt + 2500,
                    name + ": watched for too long, try " + runner.Attempt);
                demo.Do(runner.Stop);
                yield return true;
                yield break;
            }
            yield return true;
        }
        bool none = runner.Station.Now.Mod <= 0f;
        Say(name + " watched | tries " + runner.Attempt + " | hours " + (Find.TickManager.TicksGame - start) / 2500
            + " | seconds " + (int)clock.Elapsed.TotalSeconds + " | letter " + letter + " | " + runner.Line?.Replace("\n", " "));
        Expect(none == (runner.Found == null) && !runner.Fault, name + ": watched");
        Expect(runner.Tries.Count == runner.Attempt && runner.Tries.Count(t => t.Got) == (none ? 0 : 1), name + ": list of the watched tries");
        Say("list: " + runner.Tries.Last().Line(runner.Station));
        Expect(Find.TickManager.TicksGame - start <= Longest(runner.Station) * runner.Attempt + 2500, name + ": too long for " + runner.Attempt + " tries");
        foreach (var p in Find.CurrentMap.mapPawns.FreeColonistsSpawned)
            Expect(p.Drafted || p.CurJobDef == null || p.CurJobDef == JobDefOf.Wait || p.CurJobDef == JobDefOf.LayDown || p.CurJobDef == JobDefOf.Goto
                || p == runner.Station.Ill || p == runner.Station.Well, name + ": " + p.LabelShort + " does " + p.CurJob);
        Expect(Find.TickManager.Paused, name + ": not paused");
        Expect(letter == false || runner.Station.Letters, name + ": letter");
        if (none) yield break;
        Expect(Find.Selector.IsSelected(runner.Found) && runner.Station.Caught, name + ": shown");
        if (runner.Station is not FreeRoom && runner.Station.Now.Guide > 0.05f)
            foreach (bool more in Often(demo, name)) yield return more;
        demo.Do(runner.Skip);
        yield return true;
        while (runner.State == Runner.Mode.Skipping) yield return true;
        Expect(runner.Found != null && !runner.Fault, name + ": skipped to the first infection");
    }

    // Nine hours for a night, two or three for a meal or a visit. More means that nobody does anything.
    private static int Longest(Station station) =>
        2500 * station switch { Night => 9, Sharing => 1, FreeRoom free => free.Hours + 1, Chain => 1000, _ => 3 };

    // What a player sees must come as often as what the button counts.
    private static IEnumerable<bool> Often(Demo demo, string name)
    {
        var runner = demo.Runner;
        float chance = runner.Station.Now.Mod;
        if (chance >= 1f) yield break;
        int infections = 0, tries = 0, start = Find.TickManager.TicksGame;
        // One try of a care scene is one tending. The game itself keeps count of those.
        int Tended() => runner.Station is Bedside ? runner.Station.Well.records.GetAsInt(RecordDefOf.TimesTendedOther) : 0;
        int before = Tended(), unfinished = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (infections < 25 && clock.Elapsed.TotalSeconds < 45)
        {
            demo.Do(runner.Watch);
            yield return true;
            for (int attempt = 0; runner.State == Runner.Mode.Watching && clock.Elapsed.TotalSeconds < 60;)
            {
                if (attempt != runner.Attempt && Mathf.Abs(runner.Station.Promise() - chance) > 0.0001f)
                    Expect(false, name + ": try " + runner.Attempt + " begins with " + runner.Station.Promise());
                attempt = runner.Attempt;
                yield return true;
            }
            if (runner.State == Runner.Mode.Watching)
            {
                tries += runner.Attempt - 1;
                unfinished = 1;
                demo.Do(runner.Stop);
                yield return true;
                break;
            }
            Expect(runner.Found != null, name + ": watched often, stopped without an infection: " + runner.Line);
            if (runner.Found == null) break;
            tries += runner.Attempt;
            infections++;
        }
        var (low, high) = Count.Range(tries, chance, 0.001);
        int each = (Find.TickManager.TicksGame - start) / Mathf.Max(1, tries);
        Say(name + " watched often | infections " + infections + " in " + tries + " tries | chance alone " + low + " to " + high
            + " | ticks for each " + each + (runner.Station is Bedside ? " | tended " + (Tended() - before) : ""));
        if (runner.Station is Bedside)
            Expect(Tended() - before >= tries && Tended() - before <= tries + unfinished, name + ": a try is not one tending");
        Expect(each <= Longest(runner.Station), name + ": watched often, too long");
        // The last try always is an infection, so the lower end holds for the others.
        Expect(infections >= low && infections - 1 <= high, name + ": watched often");
    }

    // Seed zero misses all sixteen times even under the old rule. Multiply the
    // chances of missing along that path, so an early infection cannot hide a roll.
    private static void OneMeal(Demo demo)
    {
        var supper = demo.Stations.Find(s => s is Supper);
        demo.Choose(supper);
        var cook = supper.Ill;
        var diner = supper.Well;

        Thing Made(ThingDef def, int pieces, Pawn by)
        {
            var food = ThingMaker.MakeThing(def);
            food.stackCount = pieces;
            food.Notify_RecipeProduced(by);
            return food;
        }

        void Eat(Thing food, Pawn expectedCook, float expected)
        {
            string name = food.def.defName + " x " + food.stackCount;
            int rolls = 0;
            double miss = 1;
            void Roll(HediffDef def, Pawn from, Pawn to, Act act, float chance, bool caught)
            {
                if (act != Act.Meal || to != diner) return;
                rolls++;
                miss *= 1 - (double)chance;
                Expect(def == Station.Flu && from == expectedCook && !caught, name + " source or unexpected infection");
            }

            Outbreak.Rolled += Roll;
            Rand.PushState(0);
            try
            {
                Expect(food.Ingested(diner, 1f) > 0f && food.Destroyed, name + " not eaten in full");
                int next = Rand.Int;
                Say(name + " | rolls " + rolls + " | total " + ((1 - miss) * 100).ToString("F2") + " % | next draw " + next);
                Expect(rolls == 1 && Math.Abs(1 - miss - expected) < 0.00001, name + " should count as one meal");
                Rand.Seed = 0;
                Rand.Chance(expected);
                Expect(next == Rand.Int, name + " should use exactly one random draw");
            }
            finally
            {
                Rand.PopState();
                Outbreak.Rolled -= Roll;
            }
        }

        Eat(Made(ThingDefOf.MealSimple, 1, cook), cook, 0.06f);
        Eat(Made(ThingDefOf.Pemmican, 1, cook), cook, 0.06f);
        Eat(Made(ThingDefOf.Pemmican, 16, cook), cook, 0.06f);

        // A masked cook first, then a bare one. Two cases reduce the bare chance to 4%.
        var other = demo.House["Ann"];
        House.Infect(other, Station.Flu);
        House.Mask(cook, true);
        var mixed = Made(ThingDefOf.Pemmican, 1, cook);
        House.Mask(cook, false);
        Expect(mixed.TryAbsorbStack(Made(ThingDefOf.Pemmican, 1, other), true), "mixing two cooks' pemmican");
        Eat(mixed, other, 0.04f);
    }

    // A try in which nobody caught anything counts only if everything did happen: ten chats, a meal eaten, a patient tended.
    private static IEnumerable<bool> Exposure(Demo demo, int counted, int watched)
    {
        Outbreak.Rolled += Rolled;
        foreach (var (key, each, chance) in new[] { ("Talking", 10, 0.02f), ("Supper", 1, 0.06f), ("Care", 1, 0.08f) })
        foreach (bool live in new[] { false, true })
        {
            var station = demo.Stations.Find(s => s.Key == key);
            demo.Do(() => { demo.Choose(station); demo.Runner.Choose(station.Situations[0]); });
            yield return true;
            var runner = demo.Runner;
            string name = "exposure " + key + (live ? " watched" : " counted");
            int tries = 0, deeds = 0, rolls = 0, got = 0, lacking = 0, unlike = 0, left = 0;
            (smallest, largest) = (1f, 0f);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool late = false;
            while (!late && tries < (live ? watched : counted))
            {
                demo.Do(() =>
                {
                    tallies = new List<Tally>();
                    if (live) runner.Watch();
                    else runner.Repeat(counted);
                });
                yield return true;
                while (runner.State != Runner.Mode.Idle)
                {
                    late = clock.Elapsed.TotalSeconds > 400;
                    if (late) demo.Do(runner.Stop);
                    yield return true;
                }
                for (int i = 0; i < runner.Tries.Count; i++)
                {
                    // Stopped or disturbed: the demonstration itself says that this one does not count.
                    if (runner.Tries[i].Ending == "None") { left++; continue; }
                    var one = i < tallies.Count ? tallies[i] : new Tally();
                    tries++;
                    deeds += one.Deeds;
                    rolls += one.Rolls;
                    if (one.Caught) got++;
                    if (one.Caught != runner.Tries[i].Got) unlike++;
                    // A watched scene ends with the infection, a counted one goes on to its end.
                    if ((one.Deeds != each && !(live && one.Caught)) || (one.Rolls != each && !one.Caught)) lacking++;
                }
                Expect(live ? late || runner.Found != null : station.Now.Count is { Finished: true } c && c.Got == got && c.Done == tries,
                    name + ": no result, " + runner.Line);
                if (live ? runner.Found == null : tries < counted) break;
            }
            tallies = null;
            var (low, high) = Count.Range(tries, station.Now.Guide, 0.001);
            Say(name + " | tries " + tries + " | done " + deeds + " | rolls " + rolls + ", each " + (smallest * 100f).ToString("F3") + " to "
                + (largest * 100f).ToString("F3") + " % | without the full exposure " + lacking + " | left out " + left + " | unlike the list " + unlike
                + " | got " + got + " = " + (100f * got / Mathf.Max(1, tries)).ToString("F2") + " %, promised " + (station.Now.Guide * 100f).ToString("F2")
                + " %, chance alone " + low + " to " + high + " | seconds " + (int)clock.Elapsed.TotalSeconds);
            Expect(lacking == 0 && unlike == 0 && left == (late ? 1 : 0), name + ": tries that are none");
            Expect(Mathf.Abs(smallest - chance) < 0.00001f && Mathf.Abs(largest - chance) < 0.00001f, name + ": another chance");
            // The last watched try always is an infection, so the lower end holds for the others.
            Expect(got >= low && got - (live ? 1 : 0) <= high, name + ": outside the range");
        }
        Outbreak.Rolled -= Rolled;
    }

    // Nine chats that cannot pass anything on, and a tenth that must.
    private static IEnumerable<bool> LastChat(Demo demo)
    {
        var talking = demo.Stations.Find(s => s is Talking);
        demo.Do(() =>
        {
            demo.Choose(talking);
            demo.Runner.Choose(talking.Situations[0]);
            demo.Runner.Watch();
            float weight = Rules.Tuning.talk;
            try
            {
                Rules.Tuning.talk = 0f;
                for (int i = 0; i < 1999; i++) Find.TickManager.DoSingleTick();
                Expect(demo.Runner.State == Runner.Mode.Watching && demo.Runner.Attempt == 1, "nine chats without a chance");
                Rules.Tuning.talk = 1000f;
                Find.TickManager.DoSingleTick();
            }
            finally { Rules.Tuning.talk = weight; }
            Expect(demo.Runner.Found == talking.Well && demo.Runner.Attempt == 1, "the infection of the last chat is lost");
        });
        yield return true;
        Say("the last chat counts");
    }

    // With a weak illness many chains come to no end. That is not the mod naming the wrong person.
    private static IEnumerable<bool> Weak(Demo demo)
    {
        var chain = demo.Stations.Find(s => s is Chain);
        demo.Do(() =>
        {
            demo.Choose(chain);
            ContactTracingMod.Options.spread = 0.01f;
            demo.Runner.Repeat(20);
        });
        yield return true;
        while (demo.Runner.State == Runner.Mode.Counting) yield return true;
        var count = chain.Now.Count;
        Say("chains at 1 % | right " + count.Got + " | wrong " + (count.Done - count.Got - count.Open) + " | without an end " + count.Open);
        Expect(count.Finished && count.Open > 0 && count.Got + count.Open == count.Done && count.Fits, "chains without an end");
        demo.Do(() =>
        {
            ContactTracingMod.Options.spread = 0.001f;
            demo.Runner.Watch();
        });
        yield return true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (demo.Runner.State == Runner.Mode.Watching && demo.Runner.Attempt == 1 && clock.Elapsed.TotalSeconds < 120) yield return true;
        Expect(demo.Runner.State == Runner.Mode.Watching && demo.Runner.Attempt > 1, "a chain without an end goes on for ever");
        demo.Do(() =>
        {
            demo.Runner.Stop();
            ContactTracingMod.Options.spread = 0f;
            demo.Runner.Choose(chain.Now);
            demo.Runner.Repeat(200);
        });
        yield return true;
        Expect(chain.Closed != null && demo.Runner.State == Runner.Mode.Idle && chain.Now.Count is not { Finished: false },
            "a chain that cannot pass anything on");
        demo.Do(() =>
        {
            ContactTracingMod.Options.spread = 1f;
            demo.Choose(chain);
        });
        yield return true;
        Expect(chain.Closed == null && chain.Now.Mod == 1f, "the chain again");
    }

    // The slider is the player's: only the switch of the free room takes back what it did, and a list keeps the strength it was made with.
    private static IEnumerable<bool> Strength(Demo demo)
    {
        var free = (FreeRoom)demo.Stations.Last();
        var care = demo.Stations.Find(s => s is Care);
        void Bare() { demo.Choose(care); demo.Runner.Choose(care.Situations[0]); }
        string Left() => "spread " + ContactTracingMod.Options.spread + ", the mod says " + care.Now.Mod;

        demo.Do(() => { ContactTracingMod.Options.spread = 0f; demo.Choose(free); });
        yield return true;
        Expect(!free.Plain, "the slider at zero shows as the switch");
        demo.Do(Bare);
        yield return true;
        Expect(ContactTracingMod.Options.spread == 0f && care.Now.Mod == 0f, "leaving the free room moves the slider from zero: " + Left());

        demo.Do(() => { ContactTracingMod.Options.spread = 0.5f; demo.Choose(free); free.Plain = true; });
        yield return true;
        Expect(free.Plain && ContactTracingMod.Options.spread == 0f, "the switch does not turn the rules off");
        demo.Do(Bare);
        yield return true;
        Expect(ContactTracingMod.Options.spread == 0.5f && care.Now.Mod > 0f, "the switch does not give back the strength it found: " + Left());

        demo.Do(() => { demo.Choose(free); free.Plain = true; ContactTracingMod.Options.spread = 0.3f; });
        yield return true;
        Expect(!free.Plain, "the switch stays on although the slider was moved");
        demo.Do(() => { ContactTracingMod.Options.spread = 0f; Bare(); });
        yield return true;
        Expect(ContactTracingMod.Options.spread == 0f, "the switch takes back what the slider did after it: " + Left());

        foreach (var (strength, next) in new[] { (1f, 0f), (0f, 1f) })
        {
            demo.Do(() => { ContactTracingMod.Options.spread = strength; demo.Runner.Repeat(Times); });
            yield return true;
            while (demo.Runner.State == Runner.Mode.Counting) yield return true;
            string made = TriesWindow.Whole(demo.Runner);
            Expect(demo.Runner.Tries.Count == Times && made.Contains(" " + strength.ToStringPercent() + " "), "the list at " + strength + ": " + TriesWindow.Header(demo.Runner));
            ContactTracingMod.Options.spread = next;
            Expect(TriesWindow.Whole(demo.Runner) == made, "the list made at " + strength + " now says: " + TriesWindow.Header(demo.Runner));
        }

        // A scene that is watched goes on when the slider moves, so its list may hold both. So weak that it does not end first.
        demo.Do(() => { ContactTracingMod.Options.spread = 0.001f; demo.Runner.Watch(); });
        yield return true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool Until(int attempt) => demo.Runner.State != Runner.Mode.Watching || demo.Runner.Attempt >= attempt || clock.Elapsed.TotalSeconds > 240;
        while (!Until(2)) yield return true;
        ContactTracingMod.Options.spread = 0.002f;
        while (!Until(4)) yield return true;
        string both = TriesWindow.Header(demo.Runner);
        Expect(demo.Runner.Tries.Count >= 3 && both.Contains(" " + 0.001f.ToStringPercent() + " - " + 0.002f.ToStringPercent() + " "),
            "the list of a watched scene with two strengths: " + both);
        demo.Do(() => { demo.Runner.Stop(); ContactTracingMod.Options.spread = 1f; demo.Choose(demo.Stations[0]); });
        yield return true;
        Say("the slider stays where the player put it, and a list says what it was made with");
    }

    // Two hundred times the same scene, or no result at all.
    private static IEnumerable<bool> Changed(Demo demo)
    {
        var night = demo.Stations.Find(s => s is Night);
        var talking = demo.Stations.Find(s => s is Talking);
        var (first, other) = (night.Situations[0], night.Situations[1]);
        foreach (var (name, change) in new (string, Action)[]
        {
            ("the strength", () => ContactTracingMod.Options.spread = 2f),
            ("a mask", () => House.Mask(night.Ill, true)),
            ("a lost bed", () => demo.House.BedBen.Destroy()),
            ("another situation", () => demo.Runner.Choose(other)),
            ("another scene", () => demo.Choose(talking))
        })
        {
            demo.Do(() =>
            {
                demo.Choose(night);
                demo.Runner.Choose(first);
                demo.Runner.Repeat(100000);
            });
            for (int i = 0; i < 3; i++) yield return true;
            Expect(demo.Runner.State == Runner.Mode.Counting && first.Count.Done > 0, "changed " + name + ": no count to change");
            demo.Do(change);
            for (int i = 0; i < 3; i++) yield return true;
            Expect(demo.Runner.State == Runner.Mode.Idle && first.Count == null && other.Count is not { Finished: false },
                "changed " + name + ": the count went on");
            Expect((demo.Runner.Line == null) == name.StartsWith("another"), "changed " + name + ": " + demo.Runner.Line);
            ContactTracingMod.Options.spread = 1f;
            House.Mask(night.Ill, false);
        }
        demo.Do(() => { demo.Choose(night); demo.Runner.Choose(first); });
        yield return true;
        Expect(Mathf.Abs(first.Mod - first.Guide) < 0.0001f, "after the changes: the mod says " + first.Mod);
        // A cleaner floor lowers the chance, dirt leaves it alone. Both are gone at the next start.
        var care = demo.Stations.Find(s => s is Care);
        demo.Do(() =>
        {
            demo.Choose(care);
            demo.Runner.Choose(care.Situations[0]);
            var map = demo.House.Map;
            var room = care.Ill.GetRoom();
            var cells = room.Cells.ToList();
            foreach (var cell in cells) FilthMaker.TryMakeFilth(cell, map, ThingDefOf.Filth_Dirt);
            room.Notify_TerrainChanged();
            Expect(room.GetStat(RoomStatDefOf.Cleanliness) < -0.1f && Mathf.Abs(care.Promise() - care.Now.Guide) < 0.0001f,
                "a dirty sickroom: " + care.Promise());
            foreach (var cell in cells) map.terrainGrid.SetTerrain(cell, DefDatabase<TerrainDef>.GetNamed("SterileTile"));
            foreach (var filth in cells.SelectMany(c => c.GetThingList(map)).OfType<Filth>().ToList()) filth.Destroy();
            room.Notify_TerrainChanged();
            Expect(care.Promise() < care.Now.Guide - 0.001f, "a sterile sickroom: " + care.Promise());
            demo.Runner.Choose(care.Now);
            Expect(Mathf.Abs(care.Now.Mod - care.Now.Guide) < 0.0001f, "the sickroom is not put back: " + care.Now.Mod);
        });
        yield return true;
        Say("a changed count is dropped");
    }

    // Somebody made ill by hand did not catch it in the scene. That is neither a try nor a mistake of the mod.
    private static IEnumerable<bool> Meddled(Demo demo)
    {
        foreach (var station in demo.Stations.Where(s => s is not FreeRoom).ToList())
        foreach (string what in new[] { "made ill", "cured", "ill through a third" })
        {
            if (station is Chain && what == "cured") continue;
            demo.Do(() =>
            {
                demo.Choose(station);
                demo.Runner.Choose(station.Situations[0]);
                demo.Runner.Watch();
                var third = demo.House[station is Night or Sharing ? "Eve" : "Ben"];
                if (what == "made ill") House.Infect(station.Well, station.Def);
                else if (what == "cured") station.Ill.health.RemoveHediff(station.Ill.health.hediffSet.GetFirstHediffOfDef(station.Def));
                else
                {
                    House.Infect(third, station.Def);
                    var outbreak = Surveillance.On(demo.House.Map)[0];
                    // Until it takes. Kept away from the lot of the scene, so only the third can be the one.
                    for (int i = 0; i < 5000 && !station.Caught; i++)
                        outbreak.Expose(outbreak.Cases[third], station.Well, Act.Surgery, station.Well.GetRoom());
                }
                Find.TickManager.DoSingleTick();
                string name = station.Key + " " + what;
                bool barred = what == "ill through a third" && !station.Caught && station is Recovered;
                Expect(barred || demo.Runner.State == Runner.Mode.Idle && demo.Runner.Found == null && !demo.Runner.Fault
                    && demo.Runner.Line == "ContactTracing_Demo_Meddled".Translate().ToString(), name + ": " + demo.Runner.Line);
                demo.Runner.Stop();
                Expect(demo.Runner.Tries.Count == 1 && demo.Runner.Tries[0].Ending == "None", name + ": counts in the list");
            });
            yield return true;
        }
        // Nor is a supper without the cook's own meal, or with somebody else at the table.
        var supper = demo.Stations.Find(s => s is Supper);
        foreach (string what in new[] { "destroyed", "eaten by Ben" })
        {
            demo.Do(() =>
            {
                demo.Choose(supper);
                demo.Runner.Choose(supper.Situations[0]);
                demo.Runner.Watch();
                for (int i = 0; i < 12000 && demo.House.Meal() == null; i++) Find.TickManager.DoSingleTick();
                var meal = demo.House.Meal();
                Expect(meal != null, "no meal to lose");
                if (what == "destroyed") meal?.Destroy();
                else meal?.Ingested(demo.House["Ben"], 0.9f);
                for (int i = 0; i < 3; i++) Find.TickManager.DoSingleTick();
                Expect(demo.Runner.State == Runner.Mode.Idle && demo.Runner.Attempt == 1 && demo.Runner.Found == null
                    && demo.Runner.Line != null && !demo.Runner.Fault, "a meal " + what + ": " + demo.Runner.Line);
                demo.Runner.Stop();
            });
            yield return true;
        }
        // Yet a wrong name in the Health tab is the mod's own mistake.
        var talking = demo.Stations.Find(s => s is Talking);
        demo.Do(() =>
        {
            demo.Choose(talking);
            demo.Runner.Choose(talking.Situations[0]);
            demo.Runner.Watch();
            for (int i = 0; i < 5000 && !talking.Caught; i++) demo.House.Talk(talking.Ill, talking.Well);
            Case.For(talking.Well.health.hediffSet.GetFirstHediffOfDef(Station.Flu)).From = "Ivo";
            Find.TickManager.DoSingleTick();
            Expect(demo.Runner.Found == talking.Well && demo.Runner.Fault, "a wrong name in the Health tab passes");
        });
        yield return true;
        Say("illness from outside is no try");
    }

    // In a long evening the stove breaks down some day, at any moment, and rice does not keep for ever. The supper goes on.
    private static IEnumerable<bool> Accidents(Demo demo, int step)
    {
        var supper = demo.Stations.Find(s => s is Supper);
        var rice = DefDatabase<ThingDef>.GetNamed("RawRice");
        var map = demo.House.Map;
        IEnumerable<Thing> Kept() => map.listerThings.ThingsOfDef(rice).ToList();
        foreach (var (name, what) in new (string, Action)[]
        {
            ("a broken stove", () => demo.House.Stove.GetComp<CompBreakdownable>().DoBreakdown()),
            ("spoiled rice", () => { foreach (var kept in Kept()) kept.Destroy(); }),
            ("forbidden rice", () => { foreach (var kept in Kept()) kept.SetForbidden(true, warnOnFail: false); })
        })
        {
            int done = 0, longest = 0;
            var lost = new List<string>();
            for (int at = 1; at < 1600; at += step)
            {
                demo.Do(() =>
                {
                    demo.Choose(supper);
                    demo.Runner.Choose(supper.Situations[0]);
                    demo.Runner.Watch();
                    bool First() => demo.Runner.State == Runner.Mode.Watching && demo.Runner.Attempt == 1;
                    int ticks = 0;
                    for (; ticks < at && First(); ticks++) Find.TickManager.DoSingleTick();
                    if (First()) what();
                    for (; ticks < 12000 && First(); ticks++) Find.TickManager.DoSingleTick();
                    done++;
                    longest = Mathf.Max(longest, ticks);
                    if (demo.Runner.Attempt != 2 && !supper.Caught) lost.Add(at.ToString());
                    demo.Runner.Stop();
                });
                yield return true;
            }
            Say("supper with " + name + " | moments " + done + " | longest " + longest + " ticks | stuck at " + lost.ToCommaList());
            Expect(lost.Count == 0, name + " ends the supper at tick " + lost.ToCommaList());
        }
    }

    // A scene that cannot go on says so and stops. Nothing is done in the people's place.
    private static IEnumerable<bool> Stuck(Demo demo)
    {
        Station Scene<T>() => demo.Stations.Find(s => s is T);
        foreach (var (station, name, what) in new (Station, string, Action<Station>)[]
        {
            (Scene<Care>(), "drafted", s => s.Well.drafter.Drafted = true),
            (Scene<Care>(), "no care", s => s.Ill.playerSettings.medCare = MedicalCareCategory.NoCare),
            (Scene<Talking>(), "gone", s => demo.House.Stand(s.Well, demo.House.At(30, 10), Rot4.South)),
            (Scene<Supper>(), "drafted", s => s.Ill.drafter.Drafted = true),
            (Scene<Chain>(), "gone", s => demo.House.Stand(s.Ill, demo.House.At(30, 10), Rot4.South))
        })
        {
            demo.Do(() =>
            {
                demo.Choose(station);
                demo.Runner.Choose(station.Situations[0]);
                demo.Runner.Watch();
                what(station);
                int ticks = 0, tended = station.Well.records.GetAsInt(RecordDefOf.TimesTendedOther);
                while (ticks < 13000 && demo.Runner.State == Runner.Mode.Watching)
                {
                    Find.TickManager.DoSingleTick();
                    ticks++;
                }
                var line = name == "drafted" ? "ContactTracing_Demo_Drafted".Translate((station is Care ? station.Well : station.Ill).LabelShort)
                    : "ContactTracing_Demo_Stuck".Translate();
                Say("stuck " + station.Key + " " + name + " | ticks " + ticks + " | " + demo.Runner.Line);
                Expect(demo.Runner.State == Runner.Mode.Idle && demo.Runner.Attempt == 1 && demo.Runner.Line == line.ToString()
                    && station.Well.records.GetAsInt(RecordDefOf.TimesTendedOther) == tended, "stuck " + station.Key + " " + name);
                demo.Runner.Choose(station.Now);
                Expect(Mathf.Abs(station.Now.Mod - station.Now.Guide) < 0.0001f, "stuck " + station.Key + " " + name + ": not put back");
            });
            yield return true;
        }
    }

    // A scene with a mistake in it. It uses the texts of the first one.
    private sealed class Faulty : Station
    {
        internal Faulty(House house) : base(house, "Night", house.At(7, 15), new Situation("Same", 0f)) { }
        protected override ContactTracing.Act[] Ways => new[] { ContactTracing.Act.Room };
        internal override Pawn Ill => House["Ann"];
        internal override Pawn Well => House["Ben"];
        internal override float Promise() => 0.5f;
        internal override void Act() => throw new InvalidOperationException("broken count, on purpose");
        internal override bool Play() => throw new InvalidOperationException("broken scene, on purpose");
    }

    private static IEnumerable<bool> Broken(Demo demo)
    {
        Expect(errors.Count == 0, "errors before the broken scene: " + errors.FirstOrDefault());
        errors.Clear();
        var faulty = new Faulty(demo.House);
        foreach (var (what, start) in new (string, Action)[] { ("scene", () => demo.Runner.Watch()), ("count", () => demo.Runner.Repeat(200)) })
        {
            demo.Do(() => demo.Choose(faulty));
            demo.Do(start);
            for (int i = 0; i < 5; i++) yield return true;
            Expect(demo.Runner.State == Runner.Mode.Idle && faulty.Now.Count == null && !demo.Runner.Fault
                && demo.Runner.Line == "ContactTracing_Demo_Broken".Translate().ToString(), "broken " + what + ": " + demo.Runner.Line);
            Expect(errors.Count == 1 && errors[0].Contains("broken " + what + ", on purpose"), "broken " + what + ": errors " + errors.Count);
            errors.Clear();
        }
        var night = demo.Stations.Find(s => s is Night);
        demo.Do(() => { demo.Choose(night); demo.Runner.Choose(night.Situations[0]); demo.Runner.Repeat(200); });
        yield return true;
        while (demo.Runner.State == Runner.Mode.Counting) yield return true;
        Expect(night.Now.Count is { Finished: true }, "no count after a broken scene");
        Say("a broken scene ends alone");
    }

    private static IEnumerable<bool> Free(Demo demo, FreeRoom free)
    {
        // Illness, steps, hours, chat, door open, both masked, without the rules, and the number worked out from the guide.
        float Any(float each, int times) => 1f - Mathf.Pow(1f - each, times);
        foreach (var (name, def, apart, hours, chat, open, masks, plain, guide) in new[]
        {
            ("flu, 3 steps, 8 hours, chat", Station.Flu, 3, 8, true, false, false, false, Any(1f - 0.99f * 0.98f, 8)),
            ("plague, 10 steps, door closed, 24 hours, chat", HediffDefOf.Plague, 10, 24, true, false, false, false, 0f),
            ("flu, 3 steps, door open, 12 hours, chat", Station.Flu, 3, 12, true, true, false, false, Any(0.02f, 12)),
            ("plague, 2 steps, both masked, 24 hours, silent", HediffDefOf.Plague, 2, 24, false, false, true, false, Any(0.00625f / 4f, 24)),
            ("flu, 3 steps, 24 hours, chat, without the rules", Station.Flu, 3, 24, true, false, false, true, 0f)
        })
        {
            demo.Do(() =>
            {
                free.Illness = def;
                free.Apart = apart;
                free.Hours = hours;
                free.Chatting = chat;
                demo.House.Door(open);
                House.Mask(free.Ill, masks);
                House.Mask(free.Well, masks);
                free.Plain = plain;
                demo.Runner.Choose(free.Now);
            });
            yield return true;
            Expect(demo.House.FreeDoor.Open == open, "Free " + name + ": door");
            Expect(Mathf.Abs(free.Now.Mod - guide) < 0.0001f, "Free " + name + ": the mod says " + free.Now.Mod + ", the guide " + guide);
            foreach (bool more in Many(demo, "Free " + name, guide)) yield return more;
            foreach (bool more in Watch(demo)) yield return more;
        }
        demo.Do(() => { free.Plain = false; free.Illness = Station.Flu; free.Hours = 8; free.Chatting = true; free.Apart = 3; demo.Runner.Choose(free.Now); });
        yield return true;
    }

    // The same with the game's own orders: a mask from the shelf, off again, a walk to the other side.
    private static IEnumerable<bool> ByHand(Demo demo, FreeRoom free)
    {
        var nora = free.Well;
        var map = demo.House.Map;
        float bare = free.Promise();
        var mask = map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamed("Apparel_ClothMask")).First(t => t.Spawned);

        Job Order(Job job) { job.playerForced = true; nora.jobs.StartJob(job, JobCondition.InterruptForced); return job; }
        IEnumerable<bool> Until(Func<bool> done, string what)
        {
            for (int i = 0; i < 5000 && !done(); i++)
            {
                Find.TickManager.DoSingleTick();
                if (i % 50 == 0) yield return true;
            }
            Expect(done(), "by hand: " + what);
        }

        Order(JobMaker.MakeJob(JobDefOf.Wear, mask));
        foreach (bool more in Until(() => House.Masked(nora), "put on a mask")) yield return more;
        demo.Do(() => demo.Runner.Choose(free.Now));
        yield return true;
        float masked = free.Promise();
        Order(JobMaker.MakeJob(JobDefOf.RemoveApparel, mask));
        foreach (bool more in Until(() => !House.Masked(nora), "take it off")) yield return more;
        var far = demo.House.At(36, 4);
        Order(JobMaker.MakeJob(JobDefOf.Goto, far));
        foreach (bool more in Until(() => nora.Position == far, "walk away")) yield return more;
        for (int i = 0; i < 400; i++) Find.TickManager.DoSingleTick();
        demo.Do(() => demo.Runner.Choose(free.Now));
        yield return true;
        float away = free.Promise();
        Say("by hand | bare " + bare.ToString("F4") + " | mask from the shelf " + masked.ToString("F4") + " | on the other side " + away.ToString("F4"));
        Expect(nora.Position == far && Mathf.Abs(bare - (1f - Mathf.Pow(0.99f * 0.98f, 8))) < 0.0001f
            && Mathf.Abs(masked - (1f - Mathf.Pow(0.995f * 0.99f, 8))) < 0.0001f && away == 0f, "by hand: the chance follows");
    }

    // What a player breaks in the first five minutes.
    private static IEnumerable<bool> Damage(Demo demo)
    {
        Station Scene(string key) => demo.Stations.Find(s => s.Key == key);
        var night = Scene("Night");
        var house = demo.House;
        house.BedBen.Destroy();
        house.At(7, 14).GetEdifice(house.Map).Destroy();
        house["Ben"].Kill(null);
        house["Eve"].Destroy();
        house["Dan"].drafter.Drafted = true;
        for (int i = 0; i < 300; i++) Find.TickManager.DoSingleTick();
        yield return true;
        demo.Do(() => demo.Choose(night));
        yield return true;
        Expect(Mathf.Abs(night.Now.Mod - night.Now.Guide) < 0.0001f && house.Map.mapPawns.FreeColonistsSpawnedCount == 14,
            "after the damage: the mod says " + night.Now.Mod + ", people " + house.Map.mapPawns.FreeColonistsSpawnedCount);
        foreach (bool more in Watch(demo)) yield return more;

        // Someone and something goes missing while the scene runs.
        foreach (string key in new[] { "Night", "Bed", "Care", "Supper" })
        {
            var scene = Scene(key);
            demo.Do(() => { demo.Choose(scene); demo.Runner.Watch(); });
            for (int i = 0; i < 3; i++) yield return true;
            if (key == "Supper") house.Stove.Destroy();
            else if (key == "Bed") house.BedTwo.Destroy();
            else if (key == "Care") scene.Ill.Kill(null);
            else scene.Well.DeSpawn();
            for (int i = 0; i < 3; i++) yield return true;
            Expect(demo.Runner.State == Runner.Mode.Idle && (demo.Runner.Found != null || (demo.Runner.Line != null && scene.Whole)),
                scene.Key + ": not put back in place");
        }

        // The door or a person of the free room is gone, and the player uses the controls.
        var free = (FreeRoom)demo.Stations.Find(s => s is FreeRoom);
        var window = Find.WindowStack.WindowOfType<DemoWindow>();
        demo.Do(() => demo.Choose(free));
        yield return true;
        house.FreeDoor.Destroy();
        demo.Do(() => window.Change(demo.Runner, () => house.Door(true)));
        yield return true;
        Expect(house.FreeDoor is { Spawned: true, Open: true }, "a lost door does not open");
        demo.Do(() => window.Change(demo.Runner, () => house.Door(false)));
        yield return true;
        free.Well.Kill(null);
        demo.Do(() => window.Change(demo.Runner, () => free.Apart = 4));
        yield return true;
        Expect(free.Whole && free.Apart == 4 && !house.FreeDoor.Open, "a lost person does not come back to the slider");
        free.Well.Destroy();
        demo.Do(() => demo.Choose(free));
        yield return true;
        Expect(free.Whole && free.Well.GetRoom() == free.Ill.GetRoom(), "somebody new does not come to the free room");

        // Choosing another room while the scene runs, and stopping a count half way.
        demo.Do(demo.Runner.Watch);
        for (int i = 0; i < 5; i++) yield return true;
        demo.Do(() => demo.Choose(Scene("Supper")));
        demo.Do(demo.Runner.Stop);
        yield return true;
        demo.Do(() => demo.Runner.Repeat(100000));
        for (int i = 0; i < 5; i++) yield return true;
        demo.Do(demo.Runner.Stop);
        yield return true;
        Expect(demo.Runner.State == Runner.Mode.Idle && demo.Runner.Station.Now.Count == null, "a stopped count shows no result");
        Say("damage repaired");
    }
}
