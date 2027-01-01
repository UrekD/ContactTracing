using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace ContactTracing.Testing;

// Only a disposable quick game. Loading a save never arms this plan.
[HarmonyPatch]
internal static partial class AutoTest
{
    private enum Phase { Off, Create, Loading, Verify }
    private static Phase phase;
    private static string saveName;
    // Keep only identifiers across the scene change. No old map, letter or pawn
    // may supply the state we are trying to read from disk.
    private static int firstId, cookId, recoveredId, eaterId, mealId, letterId, pendingId, caseCount, metCount, day;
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
        if (phase != Phase.Loading) return;
        // UpdatePlay runs the tick manager before the assertions. Keep
        // bystanders from claiming the ward's helmet or the courier's stock.
        Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
        phase = Phase.Verify;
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
                    StartGift(map);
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
            if (GenCommandLine.TryGetCommandLineArg("tracing-keep", out string keep)
                || GenCommandLine.TryGetCommandLineArg("tracing-keep-order", out keep))
                System.IO.File.Copy(save, keep, true);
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

    private static void CheckHelmet(Pawn patient, Apparel mask)
    {
        var helmet = (Apparel)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("Apparel_PowerArmorHelmet"));
        patient.apparel.Wear(helmet);
        float Gain() => JobGiver_OptimizeApparel.ApparelScoreGain(patient, mask,
            patient.apparel.WornApparel.Select(a => JobGiver_OptimizeApparel.ApparelScoreRaw(patient, a)).ToList());
        var biome = patient.Map.Biome;
        bool vacuum = biome.inVacuum;
        try
        {
            var wear = new JobDriver_Wear { pawn = patient, job = JobMaker.MakeJob(JobDefOf.Wear, mask) };
            AccessTools.Method(typeof(JobDriver_Wear), "MakeNewToils").Invoke(wear, null);
            patient.drafter.Drafted = true;
            Expect(Gain() < 0f, "keep armor while drafted");
            Expect(wear.globalFailConditions.Any(check => check() == Verse.AI.JobCondition.Incompletable),
                "recheck the helmet on the way to storage");
            wear.globalFailConditions.Clear();
            wear.job.playerForced = true;
            AccessTools.Method(typeof(JobDriver_Wear), "MakeNewToils").Invoke(wear, null);
            Expect(wear.globalFailConditions.Count == 0, "manual clothing orders stay free");
            patient.drafter.Drafted = false;
            if (ModsConfig.OdysseyActive)
            {
                biome.inVacuum = true;
                Expect(Gain() < 0f, "keep vacuum protection even indoors");
                biome.inVacuum = vacuum;
            }
            // Exercise a role-style requirement with Core clothing and no DLC.
            var required = new ApparelRequirement
            {
                bodyPartGroupsMatchAny = new() { BodyPartGroupDefOf.FullHead },
                requiredDefs = new() { helmet.def }
            };
            var active = patient.apparel.ActiveRequirementsForReading;
            active.Add(required);
            try
            {
                Expect(required.IsMet(patient) && Gain() < 0f, "keep required clothing");
                required.requiredDefs.Add(mask.def);
                required.bodyPartGroupsMatchAny.AddRange(mask.def.apparel.bodyPartGroups);
                if (!vacuum && !GenHostility.AnyHostileActiveThreatToPlayer(patient.Map,
                    countDormantPawnsAsHostile: true, canBeFogged: true))
                    Expect(Gain() > 0f, "allow a replacement that meets the same requirement");
            }
            finally { active.Remove(required); }
        }
        finally
        {
            biome.inVacuum = vacuum;
            patient.drafter.Drafted = false;
            patient.apparel.Remove(helmet);
        }
        Expect(Gain() >= 100f, "prefer a mask with a bare head");
    }

    private static void CheckMasks(Outbreak outbreak, Pawn source, Pawn helper)
    {
        var cloth = DefDatabase<ThingDef>.GetNamed("Apparel_ClothMask");
        var rating = cloth.GetModExtension<Mask>();
        Expect(cloth.equippedStatOffsets.GetStatOffsetFromList(StatDefOf.ToxicEnvironmentResistance) > 0f,
            "cloth has a competing toxic offset");
        var faceMask = (Apparel)ThingMaker.MakeThing(cloth, ThingDefOf.Cloth);
        CheckHelmet(source, faceMask);
        source.apparel.Wear(faceMask);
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
        // Clothing of other mods, only when it is there (Patches).
        foreach (var (name, wearer, others) in new[] { ("VAE_Headgear_SurgicalMask", 0.6f, 0.7f), ("VAE_Headgear_Scarf", 0.2f, 0.2f) })
            if (DefDatabase<ThingDef>.GetNamedSilentFail(name) is { } def)
            {
                Log.Message($"[ContactTracing:test] {name} wearer={Masks.Reduction(def, false)} others={Masks.Reduction(def, true)}");
                Expect(Masks.Reduction(def, false) == wearer && Masks.Reduction(def, true) == others, name);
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

    private static void CheckPickup(Outbreak outbreak, Pawn patient, Pawn carrier, Pawn bystander)
    {
        outbreak.Rule.chance = 0f;
        var cell = patient.Position;
        int next = Find.TickManager.TicksGame + 6000;
        bystander.mindState.nextApparelOptimizeTick = next;
        Expect(carrier.carryTracker.TryStartCarry(patient, 1, reserve: false) == 1, "carry sole patient");
        Surveillance.Tick(outbreak.Map);
        Expect(bystander.mindState.nextApparelOptimizeTick == next, "pickup leaves apparel searches alone");
        Expect(carrier.carryTracker.TryDropCarriedThing(cell, ThingPlaceMode.Direct, out _), "put patient down");
        Surveillance.Tick(outbreak.Map);
        Expect(bystander.mindState.nextApparelOptimizeTick == next, "put-down leaves apparel searches alone");
    }

    private static readonly JobGiver_OptimizeApparel optimizer = new();

    private static Job Choose(Pawn p)
    {
        p.mindState.nextApparelOptimizeTick = 0;
        return optimizer.TryIssueJobPackage(p, default).Job;
    }

    // Run the game's actual wear/remove drivers. Skip the walk to the chosen
    // store cell, leaving the pickup, reservations and placement to the driver.
    private static void Dress(Pawn p, Job job, System.Action midway = null)
    {
        p.jobs.StartJob(job, JobCondition.InterruptForced, optimizer);
        var driver = p.jobs.curDriver;
        Expect(p.CurJob == job, "started requested clothing job");
        if (driver is JobDriver_Wear && driver.CurToilIndex == 0)
        {
            p.pather.StopDead();
            driver.Notify_PatherArrived();
        }
        for (int i = 0; i < 1000 && p.jobs.curDriver == driver; i++)
        {
            if (i == 5) midway?.Invoke();
            if (p.pather.Moving)
            {
                // ClosestTouch lets the pawn stay beside the stockpile.
                if (p.carryTracker.CarriedThing != null) p.Position = p.pather.Destination.Cell;
                p.pather.StopDead();
                driver.Notify_PatherArrived();
            }
            if (p.jobs.curDriver == driver) driver.DriverTickInterval(1);
            if (p.jobs.curDriver == driver) driver.DriverTick();
        }
        Expect(p.jobs.curDriver != driver, $"clothing job stalled at {driver.CurToilIndex} {driver.CurToilString}");
    }

    private static void FetchMask(Pawn p, IntVec3 shelf)
    {
        var map = p.Map;
        var store = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, map.zoneManager);
        map.zoneManager.RegisterZone(store);
        store.AddCell(p.Position);
        store.AddCell(shelf);
        var helmet = (Apparel)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("Apparel_PowerArmorHelmet"));
        // A hat of their own would be dropped here and take the helmet's place in the stockpile.
        p.apparel.Wear(helmet, dropReplacedApparel: false);
        var mask = (Apparel)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("Apparel_ClothMask"), ThingDefOf.Cloth);
        GenSpawn.Spawn(mask, shelf, map);
        var job = Choose(p);
        Expect(job?.def == JobDefOf.Wear && job.targetA.Thing == mask, "outbreak mask beats helmet");
        Dress(p, job);
        Expect(mask.Wearer == p && helmet.IsInValidStorage(), "patient exchanged helmet for mask, " +
            $"mask on {mask.Wearer}, helmet at {helmet.PositionHeld}, patient at {p.Position} with " +
            p.Position.GetThingList(map).ToStringSafeEnumerable());
    }

    private static void ReturnMask(Pawn p, Pawn other, Outbreak flu, Outbreak plague)
    {
        var map = p.Map;
        var mask = p.apparel.WornApparel.Single(a => a.def.defName == "Apparel_ClothMask");
        var helmet = (Apparel)map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamed("Apparel_PowerArmorHelmet"))
            .Single(t => t.IsInValidStorage());
        // In the ticks since the reload a bare-headed colonist may have set out for the helmet, or
        // a hauler for the one free cell of this stockpile. Vanilla leaves both to them, so free them.
        var reserved = map.reservationManager;
        var stock = helmet.Position.GetZone(map).Cells;
        foreach (var claim in reserved.ReservationsReadOnly)
            if (claim.Target.Thing == helmet || stock.Contains(claim.Target.Cell))
                Log.Message($"[ContactTracing:test] {claim.Claimant} had reserved {claim.Target} for {claim.Job}");
        foreach (var colonist in map.mapPawns.FreeColonistsSpawned) reserved.ReleaseAllClaimedBy(colonist);
        Surveillance.Tick(map);
        Masks.SetAutomatic(map, false);
        bool Haul(Job j) => j?.def == JobDefOf.RemoveApparel && j.targetA.Thing == mask && j.haulDroppedApparel;
        Expect(Haul(Choose(p)), "switch off after reload must haul the automatic mask");
        Expect(Choose(other)?.def != JobDefOf.RemoveApparel, "leave a mask worn independently alone");
        Masks.SetAutomatic(map, true);
        // The operation and shared bed can have infected another colonist.
        Log.Message($"[ContactTracing:test] ending {flu.Cases.Count} flu and {plague.Cases.Count} plague cases");
        foreach (var c in flu.Cases.Values.ToList()) c.Patient.health.RemoveHediff(c.Illness);
        Surveillance.Tick(map);
        Expect(Surveillance.On(map).Single() == plague && Choose(p) == null,
            "wait for plague too, even with helmet in storage");
        foreach (var c in plague.Cases.Values.ToList()) c.Patient.health.RemoveHediff(c.Illness);
        Surveillance.Tick(map);
        Expect(Surveillance.On(map) == null, "ward has no more cases");
        Expect(p.mindState.nextApparelOptimizeTick == 0, "last outbreak wakes recovered patient");
        p.outfits.forcedHandler.SetForced(mask, true);
        Expect(Choose(p) == null, "keep forced mask");
        p.outfits.forcedHandler.SetForced(mask, false);
        p.drafter.Drafted = true;
        Expect(Choose(p) == null, "wait while drafted");
        p.drafter.Drafted = false;
        var required = new ApparelRequirement { bodyPartGroupsMatchAny = mask.def.apparel.bodyPartGroups,
            requiredDefs = new() { mask.def } };
        p.apparel.ActiveRequirementsForReading.Add(required);
        Expect(Choose(p) == null, "keep required mask");
        p.apparel.ActiveRequirementsForReading.Remove(required);
        if (ModsConfig.BiotechActive)
        {
            map.gasGrid.SetDirect(p.Position, 0, 100, 0, 0);
            Expect(Choose(p) == null, "keep mask in tox gas");
            map.gasGrid.SetDirect(p.Position, 0, 0, 0, 0);
        }
        var pending = new JobDriver_RemoveApparel { pawn = p, job = Choose(p) };
        Expect(Haul(pending.job), "safe to start removal");
        AccessTools.Method(typeof(JobDriver_RemoveApparel), "MakeNewToils").Invoke(pending, null);
        p.outfits.forcedHandler.SetForced(mask, true);
        Expect(pending.globalFailConditions.Any(check => check() == JobCondition.Incompletable),
            "respect a force order during removal");
        p.outfits.forcedHandler.SetForced(mask, false);
        p.Position = other.Position;
        var remove = Choose(p);
        Expect(Haul(remove), "last outbreak ends with a hauling job");
        // Forbidden first, or the patient sets out for the helmet as soon as the mask is stored.
        helmet.SetForbidden(true);
        Dress(p, remove);
        Expect(mask.IsInValidStorage(), $"mask carried back to storage, mask at {mask.PositionHeld} on {mask.Wearer}, " +
            string.Join("; ", stock.Select(c => $"{c} holds {c.GetThingList(map).ToStringSafeEnumerable()}")));
        Expect(Choose(p) == null, "do not immediately put the stored mask back on");
        helmet.SetForbidden(false);
        p.Position = mask.Position;
        // The stored helmet is free for everyone. Vanilla looks again some hours later.
        Expect(reserved.Reserve(other, JobMaker.MakeJob(JobDefOf.Wear, helmet), helmet) && Choose(p) == null,
            "leave a helmet someone else has reserved");
        int pause = p.mindState.nextApparelOptimizeTick - Find.TickManager.TicksGame;
        Expect(pause is >= 6000 and <= 9000, "look for the helmet again within hours, not " + pause);
        reserved.ReleaseAllForTarget(helmet);
        var wear = Choose(p);
        Expect(wear?.def == JobDefOf.Wear && wear.targetA.Thing == helmet,
            $"vanilla wants the helmet back, got {wear}, current {p.CurJob}, stored {helmet.IsInValidStorage()}, " +
            $"allowed {p.outfits.CurrentApparelPolicy.filter.Allows(helmet)}, forbidden {helmet.IsForbidden(p)}, " +
            $"reachable {p.CanReserveAndReach(helmet, PathEndMode.OnCell, p.NormalMaxDanger())}, " +
            $"gain {JobGiver_OptimizeApparel.ApparelScoreGain(p, helmet, p.apparel.WornApparel.Select(a => JobGiver_OptimizeApparel.ApparelScoreRaw(p, a)).ToList())}");
        Dress(p, wear);
        Expect(helmet.Wearer == p, "helmet back on");
        Log.Message("[ContactTracing:test] mask returned to storage and helmet back on");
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
        foreach (var cell in cells)
        {
            map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
            // Vanilla drops clothing beside a bush rather than on it, here outside the stockpile.
            cell.GetPlant(map)?.Destroy();
        }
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
        people[7].workSettings.EnableAndInitializeIfNotAlreadyInitialized();
        people[7].workSettings.Disable(WorkTypeDefOf.Doctor);
        people[7].mindState.nextApparelOptimizeTick = 12345;
        first.mindState.nextApparelOptimizeTick = 12345;
        Masks.SetAutomatic(map, true);
        Expect(first.mindState.nextApparelOptimizeTick == 0 && people[7].mindState.nextApparelOptimizeTick == 12345,
            "only patients and doctors reconsider clothing");
        int now = Find.TickManager.TicksGame;
        float oldChance = o.Rule.chance;
        try
        {
            CheckPickup(o, first, people[6], people[7]);
            o.Rule.chance = oldChance;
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
            var parts = o.Rule.incident.diseasePartsToAffect;
            try
            {
                o.Rule.incident.diseasePartsToAffect = new();
                Acts.Contact(second, first, Act.Tend);
                Expect(o.Cases.TryGetValue(second, out var infection) && infection.Illness.Part == null,
                    "empty parts list applies a whole-body disease");
            }
            finally { o.Rule.incident.diseasePartsToAffect = parts; }
            Expect(o.Cases[second].Activity == "Tend" && o.Cases[second].From == first.LabelShort, "reverse tend");
            Acts.Contact(first, third, Act.Bed);
            Expect(o.Cases.Count == 2 && !o.Cases.ContainsKey(third), "one secondary case in a trio");
            int population = map.mapPawns.ColonistsSpawnedCount;
            var hands = people[4].carryTracker;
            var drop = people[5].Position;
            Expect(hands.TryStartCarry(people[5], 1, reserve: false) == 1 && o.Population == -1,
                "pickup invalidates the cached population");
            Acts.Contact(first, third, Act.Bed);
            Expect(o.Population == population && o.Cases.ContainsKey(third), "unrelated carried colonist counts");
            Expect(hands.TryDropCarriedThing(drop, ThingPlaceMode.Direct, out _) && o.Population == -1,
                "put-down invalidates the cached population");
            Acts.Contact(first, fourth, Act.Feed);
            Expect(Case.For(h).Passed == 2 && !o.Cases.ContainsKey(fourth), "secondary limit");
            o.SampleRooms(now);
            Expect(o.Cases.Count == 3, "first room sample");
            o.SampleRooms(now + 2 * GenDate.TicksPerHour);
            Expect(o.Cases.Count == 3, "a missed hour breaks exposure");
            o.SampleRooms(now + 3 * GenDate.TicksPerHour);
            Expect(o.Cases.Count == System.Math.Min(4, Rules.Tuning.Cap(map.mapPawns.ColonistsSpawnedCount)),
                "one room roll within cap");
            Expect(people.Skip(4).Any(p => !o.Cases.ContainsKey(p)
                && o.Contacts.Met.ContainsKey((first.thingIDNumber, p.thingIDNumber))
                && o.Contacts.Met.ContainsKey((second.thingIDNumber, p.thingIDNumber))), "an hour with every patient in the room");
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
            metCount = o.Contacts.Met.Count;
            letterId = o.LetterId;
            contactIds = people.Where(p => o.Contacts.Recent(p.thingIDNumber, now))
                .Select(p => p.thingIDNumber).OrderBy(id => id).ToArray();
            Expect(contactIds.Contains(cookId) && contactIds.Contains(eaterId), "case and healthy contacts");
            Find.LetterStack.RemoveLetter(letter);
            Expect(!Find.Archive.IsPinned(letter) && !((IArchivable)letter).CanCullArchivedNow,
                "dismissed outbreak survives cleanup without a pin");

            // Save a second disease between first exposure and announcement.
            var illness = HediffMaker.MakeHediff(DefDatabase<HediffDef>.GetNamed("Flu"), third);
            var orphan = Case.For(illness);
            orphan.MapId = map.uniqueID;
            orphan.LetterId = int.MaxValue;
            third.health.AddHediff(illness);
            Expect(orphan.LetterId == -1, "discard a missing letter ID");
            Surveillance.On(map).Single(x => x.Def == illness.def).Contacts.Record(third, fourth, Act.Talk);
            pendingId = fourth.thingIDNumber;
            FetchMask(third, cells[1]);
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
        Expect(caught.FromId == firstId && metCount > 0 && o.Contacts.Met.Count == metCount
            && Lines.Around(map, new() { cook }).Any(l => l.From == first && l.To == cook && l.Ill), "saved lines");
        Expect(Case.Protected(recovered, o.Def) && !o.Eligible(recovered), "saved protection");
        Expect(Masks.Automatic(map) && Masks.Protection(first, true) == 0.5f
            && Masks.Protection(cook, false) == 0.5f, "saved mask policy and clothing");

        var letter = Find.Archive.ArchivablesListForReading.OfType<StandardLetter>().Single(l => l.ID == letterId);
        Expect(letter.ArchivedOnly && o.LetterId == letterId && caught.LetterId == letterId
            && Trace.Restore(map, letterId) == o.Contacts, "same archived trace");
        Expect(!((IArchivable)letter).CanCullArchivedNow, "active letter protected after reload");
        var select = letter.Choices.First();
        Expect(!select.disabled && select.action != null, "contacts enabled");
        select.action();
        Expect(Find.Selector.SelectedPawns.Select(p => p.thingIDNumber).OrderBy(id => id).SequenceEqual(contactIds),
            "archived button selects saved contacts");

        var stack = map.listerThings.ThingsOfDef(ThingDefOf.MealSimple).Single(t => t.thingIDNumber == mealId);
        var center = stack.Position;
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

        var flu = Surveillance.On(map).Single(x => x.Def.defName == "Flu");
        flu.Announce();
        Expect(Find.LetterStack.LettersListForReading.Any(l => l.ID == flu.Cases[recovered].LetterId),
            "visible case replaces a missing letter");
        Expect(Trace.Restore(map, flu.LetterId).Recent(pendingId, Find.TickManager.TicksGame),
            "first letter includes contacts from before the save");
        Expect(flu.Contacts.Met.ContainsKey((recoveredId, pendingId)), "first letter includes the pair from before the save");
        CheckGift(map);
        CheckOperation(flu, recovered, first);
        CheckBed(flu, center, recovered, cook);
        CheckWardrobe(recovered, eater);
        ReturnMask(recovered, first, flu, o);
        Try("8 returned mask", () => CheckShelf(recovered));
        Try("5 speech", () => CheckSpeech(first, recovered, eater));
        Try("7 two illnesses in one meal", () => CheckPlate(cook, eater));
        Expect(wrong.Count == 0, string.Join(" / ", wrong));
        CheckLines(map);
        CheckIncidents(map);
        CheckVisit(map);
    }

    private static void CheckBed(Outbreak flu, IntVec3 center, Pawn occupant, Pawn walker)
    {
        var bed = (Building_Bed)GenSpawn.Spawn(ThingMaker.MakeThing(
            DefDatabase<ThingDef>.GetNamed("DoubleBed"), ThingDefOf.WoodLog), center, flu.Map);
        ContactTracingMod.Options.spread = 0f;
        var rest = Toils_LayDown.LayDown(TargetIndex.A, hasBed: true, lookForOtherJobs: false);
        ContactTracingMod.Options.spread = 1f;
        var oldOccupant = (occupant.Position, occupant.jobs.curJob, occupant.jobs.posture);
        var oldWalker = (walker.Position, walker.jobs.curJob, walker.jobs.posture);
        try
        {
            occupant.Position = bed.GetSleepingSlotPos(0);
            walker.Position = bed.GetSleepingSlotPos(1);
            occupant.jobs.curJob = JobMaker.MakeJob(JobDefOf.LayDown, bed);
            walker.jobs.curJob = JobMaker.MakeJob(JobDefOf.LayDown, bed);
            occupant.jobs.posture = PawnPosture.LayingInBed;
            rest.actor = walker;
            rest.initAction();
            Expect(flu.Contacts.Recent(walker.thingIDNumber, Find.TickManager.TicksGame),
                "spread enabled during the walk to an occupied bed");
        }
        finally
        {
            (occupant.Position, occupant.jobs.curJob, occupant.jobs.posture) = oldOccupant;
            (walker.Position, walker.jobs.curJob, walker.jobs.posture) = oldWalker;
            rest.ReturnToPool();
            bed.Destroy();
        }
    }

    private static void CheckOperation(Outbreak flu, Pawn surgeon, Pawn patient)
    {
        // The default worker has no target parts. Only the whole-body bill can finish.
        foreach (bool needsPart in new[] { true, false })
        {
            var ingredient = ThingMaker.MakeThing(ThingDefOf.Steel);
            var bill = new Bill_Medical
            {
                recipe = new RecipeDef { targetsBodyPart = needsPart },
                uniqueRequiredIngredients = new() { ingredient }
            };
            patient.BillStack.AddBill(bill);
            ingredient.Destroy();
            bill.Notify_IterationCompleted(surgeon, bill.uniqueRequiredIngredients);
            Expect(flu.Contacts.Recent(patient.thingIDNumber, Find.TickManager.TicksGame) == !needsPart,
                "only an applied operation counts after the unique ingredient is consumed");
        }
    }
}
