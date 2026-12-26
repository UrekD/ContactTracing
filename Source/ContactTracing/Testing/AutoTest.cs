using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ContactTracing.Testing;

// Only a disposable quick game. Loading a save never arms this plan.
[HarmonyPatch]
internal static class AutoTest
{
    private enum Phase { Off, Create, Loading, Verify }
    private static Phase phase;
    private static string saveName;
    // Keep only identifiers across the scene change. No old map, letter or pawn
    // may supply the state we are trying to read from disk.
    private static int firstId, cookId, recoveredId, eaterId, mealId, letterId, caseCount, day;
    private static int[] contactIds;

    [HarmonyPrepare]
    private static bool Enabled() => GenCommandLine.CommandLineArgPassed("quicktest")
        && GenCommandLine.CommandLineArgPassed("tracing-test");

    [HarmonyPostfix, HarmonyPatch(typeof(Game), nameof(Game.InitNewGame))]
    private static void Start()
    {
        if (phase == Phase.Off) phase = Phase.Create;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Game), nameof(Game.LoadGame))]
    private static void Loaded()
    {
        if (phase == Phase.Loading) phase = Phase.Verify;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Game), nameof(Game.UpdatePlay))]
    private static void Check()
    {
        if (phase is not (Phase.Create or Phase.Verify)) return;
        bool creating = phase == Phase.Create;
        phase = Phase.Off;
        try
        {
            var map = Find.CurrentMap;
            Expect(map != null, "missing map");
            float old = ContactTracingMod.Options.spread;
            Rand.PushState(179);
            try
            {
                ContactTracingMod.Options.spread = 1f;
                if (creating)
                {
                    Numbers();
                    Ward(map);
                }
                else VerifyReload(map);
            }
            finally
            {
                Rand.PopState();
                ContactTracingMod.Options.spread = old;
            }

            if (creating)
            {
                saveName = "ContactTracing-" + System.Guid.NewGuid().ToString("N");
                GameDataSaveLoader.SaveGame(saveName);
                Expect(System.IO.File.Exists(GenFilePaths.FilePathForSavedGame(saveName)), "save missing");
                phase = Phase.Loading;
                GameDataSaveLoader.LoadGame(saveName);
                return;
            }

            string save = GenFilePaths.FilePathForSavedGame(saveName);
            // Keep an outbreak in progress for the check of a save without the mod.
            if (GenCommandLine.TryGetCommandLineArg("tracing-keep", out string keep)) System.IO.File.Copy(save, keep, true);
            System.IO.File.Delete(save);
            Log.Message("[ContactTracing:test] PASS");
        }
        catch (System.Exception ex)
        {
            phase = Phase.Off;
            Log.Error("[ContactTracing:test] FAIL " + saveName + " " + ex);
        }
        Root.Shutdown();
    }

    private static void Expect(bool ok, string detail)
    {
        if (!ok) throw new System.InvalidOperationException(detail);
    }

    private static void Numbers()
    {
        var t = Rules.Tuning;
        var flu = Rules.Diseases[DefDatabase<HediffDef>.GetNamed("Flu")];
        Expect(Rules.Diseases.ContainsKey(HediffDefOf.Plague), "plague missing");
        foreach (var name in new[] { "Malaria", "SleepingSickness", "GutWorms", "MuscleParasites", "WoundInfection" })
            Expect(!Rules.Diseases.ContainsKey(DefDatabase<HediffDef>.GetNamed(name)), name);
        Expect(t.Cap(2) == 0 && t.Cap(3) == 2 && t.Cap(5) == 2 && t.Cap(8) == 2 && t.Cap(15) == 5 && t.Cap(30) == 10, "colony caps");
        Expect(t.secondaryLimit == 2 && t.roomCells == 80 && t.immuneDays == 15 && t.traceDays == 2, "limits");
        float Risk(float spread, int cases, float clean, int skill, float gear) =>
            t.Risk(flu, Act.Tend, spread, cases, clean, skill, gear);
        Expect(Risk(0, 1, 0, 0, 0) == 0 && Risk(2, 1, 0, 0, 0) == 0.16f, "slider");
        Expect(System.Math.Abs(Risk(1, 3, 1, 20, 0.5f) - 0.005f) < 0.00001f, "combined protection");
        var left = new List<int> { 0, 71, 0, 2, 72, 1 };
        var right = new List<int>();
        Meals.Transfer(left, right, 2, 4);
        Expect(left.SequenceEqual(new[] { 0, 72, 1 }) && right.SequenceEqual(new[] { 4, 71, 0 }), "partial merge");
    }

    private static void CheckMasks(Outbreak outbreak, Pawn source, Pawn helper)
    {
        var cloth = DefDatabase<ThingDef>.GetNamed("Apparel_ClothMask");
        var rating = cloth.GetModExtension<Mask>();
        Expect(cloth.equippedStatOffsets.GetStatOffsetFromList(StatDefOf.ToxicEnvironmentResistance) > 0f,
            "cloth has a competing toxic offset");
        source.apparel.Wear((Apparel)ThingMaker.MakeThing(cloth, ThingDefOf.Cloth));
        helper.apparel.Wear((Apparel)ThingMaker.MakeThing(cloth, ThingDefOf.Cloth));
        Expect(Masks.Protection(source, true) == 0.5f && Masks.Protection(helper, false) == 0.5f,
            "cloth counted once per side");
        float chance = Rules.Tuning.Risk(outbreak.Rule, Act.Tend, 1f, 1, 0f, 0,
            Masks.Protection(helper, false), Masks.Protection(source, true));
        Expect(System.Math.Abs(chance - 0.0125f) < 0.00001f, "two masks quarter plague risk");
        foreach (var name in new[] { "Apparel_WarMask", "Apparel_VisageMask", "Apparel_CultistMask",
                     "Apparel_CeremonialCultistMask", "Apparel_GasMask", "Apparel_VacsuitHelmet" })
        {
            var def = DefDatabase<ThingDef>.GetNamedSilentFail(name);
            if (def == null) continue;
            float expected = name is "Apparel_GasMask" or "Apparel_VacsuitHelmet" ? 0.8f : 0f;
            Expect(Masks.Reduction(def, true) == expected && Masks.Reduction(def, false) == expected, name);
        }

        // Give just one side complete protection at a time. Leave the opposite
        // person bare so a reversed lookup cannot also pass.
        var mask = helper.apparel.WornApparel.Single(item => item.def == cloth);
        helper.apparel.Remove(mask);
        try
        {
            outbreak.Rule.chance = 1000f;
            rating.wearer = 0f;
            rating.others = 1f;
            Expect(Masks.Protection(source, false) == 0f, "zero overrides cloth toxic resistance");
            Acts.Contact(helper, source, Act.Tend);
            Expect(!outbreak.Cases.ContainsKey(helper), "source mask");
            var other = source.apparel.WornApparel.Single(item => item.def == cloth);
            source.apparel.Remove(other);
            helper.apparel.Wear(mask);
            rating.wearer = 1f;
            rating.others = 0f;
            Acts.Contact(helper, source, Act.Tend);
            Expect(!outbreak.Cases.ContainsKey(helper), "helper mask");
            source.apparel.Wear(other);
        }
        finally { rating.wearer = rating.others = 0.5f; }
    }

    private static void Ward(Map map)
    {
        var center = GenRadial.RadialCellsAround(map.Center, 60f, true).First(c =>
            CellRect.CenteredOn(c, 2).Cells.All(x => x.Standable(map) && !x.Roofed(map)
                && x.GetThingList(map).All(t => t is Plant || t is Filth)));
        var area = CellRect.CenteredOn(center, 2);
        foreach (var cell in area.EdgeCells)
            GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel), cell, map);
        var cells = area.ContractedBy(1).Cells.ToArray();
        foreach (var cell in cells) map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
        map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
        Expect(Outbreak.Indoors(center.GetRoom(map)), "ward enclosure");
        var people = new List<Pawn>();
        foreach (var cell in cells)
        {
            var p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist,
                Faction.OfPlayer, forceGenerateNewPawn: true, canGeneratePawnRelations: false,
                forceBaselinerChance: 1f, forceNoGear: true));
            GenSpawn.Spawn(p, cell, map);
            people.Add(p);
        }

        Pawn first = people[0], second = people[1], third = people[2], fourth = people[3];
        var def = HediffDefOf.Plague;
        var h = first.health.AddHediff(def);
        var o = Surveillance.On(map).Single(x => x.Def == def);
        int letters = Find.LetterStack.LettersListForReading.Count;
        IncidentWorker.SendIncidentLetter("Plague", "Ward", LetterDefOf.NegativeEvent,
            new IncidentParms { target = map }, new LookTargets(first), o.Rule.incident);
        o.Announce();
        Expect(Find.LetterStack.LettersListForReading.Count == letters + 1 && o.LetterId >= 0, "letter reuse");
        var letter = (StandardLetter)Find.LetterStack.LettersListForReading.Single(l => l.ID == o.LetterId);
        Expect(letter.Choices.First().disabled, "empty contacts first");
        Expect(!Masks.Automatic(map), "masks start off");
        Masks.SetAutomatic(map, true);
        int now = Find.TickManager.TicksGame;
        float oldChance = o.Rule.chance;
        try
        {
            // Force successful rolls in this game only. Keep the actual immunity and cap gates.
            CheckMasks(o, first, second);
            var drug = second.health.AddHediff(DefDatabase<HediffDef>.GetNamed("PenoxycylineHigh"));
            Acts.Contact(second, first, Act.Tend);
            Expect(!o.Cases.ContainsKey(second) && Case.For(h).Passed == 0, "penoxycyline");
            Expect(o.Contacts.Recent(second.thingIDNumber, now + 2 * GenDate.TicksPerDay)
                && !o.Contacts.Recent(second.thingIDNumber, now + 2 * GenDate.TicksPerDay + 1), "trace expiry");
            second.health.RemoveHediff(drug);
            ContactTracingMod.Options.spread = 0f;
            Acts.Contact(first, third, Act.Talk);
            Expect(!o.Contacts.Recent(third.thingIDNumber, now), "off");
            ContactTracingMod.Options.spread = 1f;
            o.Population = 3;
            Acts.Contact(second, first, Act.Tend);
            Expect(o.Cases[second].Activity == "Tend" && o.Cases[second].From == first.LabelShort, "reverse tend");
            Acts.Contact(first, third, Act.Bed);
            Expect(o.Cases.Count == 2 && !o.Cases.ContainsKey(third), "one secondary case in a trio");
            o.Population = -1;
            Acts.Contact(first, third, Act.Bed);
            Acts.Contact(first, fourth, Act.Feed);
            Expect(Case.For(h).Passed == 2 && !o.Cases.ContainsKey(fourth), "secondary limit");
            o.SampleRooms(now);
            Expect(o.Cases.Count == 3, "first room sample");
            o.SampleRooms(now + 2 * GenDate.TicksPerHour);
            Expect(o.Cases.Count == 3, "a missed hour breaks exposure");
            o.SampleRooms(now + 3 * GenDate.TicksPerHour);
            Expect(o.Cases.Count == System.Math.Min(4, Rules.Tuning.Cap(map.mapPawns.ColonistsSpawnedCount)),
                "one room roll within cap");
            int before = o.Cases.Count;
            foreach (var p in people.Skip(3))
                if (!o.Cases.ContainsKey(p)) Acts.Contact(second, p, Act.Talk);
            Expect(o.Cases.Count == before && o.SickColonists.Count == before, "cap after another source acts");
            var immunity = third.health.immunity;
            immunity.TryAddImmunityRecord(def, def);
            immunity.GetImmunityRecord(def).immunity = 1f;
            Expect(!o.Cases[third].Infectious(o.Rule), "immune source");
            third.health.RemoveHediff(o.Cases[third].Illness);
            immunity.GetImmunityRecord(def).immunity = 0f;
            Expect(!o.Eligible(third) && !o.Cases.ContainsKey(third), "season after recovery");

            var stack = ThingMaker.MakeThing(ThingDefOf.MealSimple);
            var marked = ThingMaker.MakeThing(ThingDefOf.MealSimple);
            marked.Notify_RecipeProduced(second);
            Expect(stack.TryAbsorbStack(marked, true) && stack.stackCount == 2, "clean then marked meal");
            GenSpawn.Spawn(stack, center, map);
            mealId = stack.thingIDNumber;
            firstId = first.thingIDNumber;
            cookId = second.thingIDNumber;
            day = o.Cases[second].Day;
            recoveredId = third.thingIDNumber;
            eaterId = people.Skip(3).First(o.Eligible).thingIDNumber;
            caseCount = o.Cases.Count;
            letterId = o.LetterId;
            contactIds = people.Where(p => o.Contacts.Recent(p.thingIDNumber, now))
                .Select(p => p.thingIDNumber).OrderBy(id => id).ToArray();
            Expect(contactIds.Contains(cookId) && contactIds.Contains(eaterId), "case and healthy contacts");
            Find.LetterStack.RemoveLetter(letter);
        }
        finally { o.Rule.chance = oldChance; }
    }

    private static void VerifyReload(Map map)
    {
        Pawn Person(int id) => map.mapPawns.AllPawnsSpawned.Single(p => p.thingIDNumber == id);
        var first = Person(firstId);
        var cook = Person(cookId);
        var recovered = Person(recoveredId);
        var eater = Person(eaterId);
        var o = Surveillance.On(map).Single(x => x.Def == HediffDefOf.Plague);
        Expect(o.Cases.Count == caseCount && o.SickColonists.Count == caseCount
            && o.Cases[first].Passed == 2, "saved cases and source limit");
        var caught = o.Cases[cook];
        Expect(caught.From == first.LabelShort && caught.Activity == "Tend" && caught.Day == day
            && caught.Illness.GetTooltip(cook, false).Contains(first.LabelShort), "saved source and tooltip");
        Expect(Case.Protected(recovered, o.Def) && !o.Eligible(recovered), "saved protection");
        Expect(Masks.Automatic(map) && Masks.Protection(first, true) == 0.5f
            && Masks.Protection(cook, false) == 0.5f, "saved mask policy and clothing");

        var letter = Find.Archive.ArchivablesListForReading.OfType<StandardLetter>().Single(l => l.ID == letterId);
        Expect(letter.ArchivedOnly && o.LetterId == letterId && caught.LetterId == letterId
            && Trace.Restore(map, letterId) == o.Contacts, "same archived trace");
        var select = letter.Choices.First();
        Expect(!select.disabled && select.action != null, "contacts enabled");
        select.action();
        Expect(Find.Selector.SelectedPawns.Select(p => p.thingIDNumber).OrderBy(id => id).SequenceEqual(contactIds),
            "archived button selects saved contacts");

        var stack = map.listerThings.ThingsOfDef(ThingDefOf.MealSimple).Single(t => t.thingIDNumber == mealId);
        float oldChance = o.Rule.chance;
        try
        {
            o.Rule.chance = 1000f;
            Acts.Contact(first, eater, Act.Talk);
            Expect(!o.Cases.ContainsKey(eater), "source still limited");
            stack.Ingested(eater, 0.1f);
            Expect(stack.stackCount == 1 && !o.Cases.ContainsKey(eater), "first portion clean");
            stack.Ingested(eater, 0.1f);
            Expect(o.Cases[eater].Activity == "Meal" && o.Cases[eater].From == cook.LabelShort,
                "second portion retained its cook");
        }
        finally { o.Rule.chance = oldChance; }
    }
}
