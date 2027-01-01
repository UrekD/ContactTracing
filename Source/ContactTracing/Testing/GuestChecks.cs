using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace ContactTracing.Testing;

internal static partial class AutoTest
{
    private static int courierId, visitorId, giftId;
    private static IntVec3 visitCell;

    internal static Pawn Visitor(Map map, IntVec3 cell)
    {
        var faction = Find.FactionManager.FirstFactionOfDef(FactionDefOf.OutlanderCivil);
        var p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Villager,
            faction, forceGenerateNewPawn: true, canGeneratePawnRelations: false,
            fixedBiologicalAge: 29, forceBaselinerChance: 1f, forceNoGear: true));
        GenSpawn.Spawn(p, cell, map);
        return p;
    }

    internal static Lord Visit(Map map, List<Pawn> party, bool hospitality)
    {
        var leader = party[0];
        if (hospitality)
        {
            var create = AccessTools.Method("Hospitality.IncidentWorker_VisitorGroup:CreateLord");
            create.Invoke(null, new object[] { leader.Faction, leader.Position, party, map, false, false, 60000 });
        }
        else LordMaker.MakeNewLord(leader.Faction, new LordJob_VisitColony(leader.Faction, leader.Position), map, party);
        var lord = leader.GetLord();
        lord.ReceiveMemo("TravelArrived");
        return lord;
    }

    internal static Apparel Stock(Map map, IntVec3 cell)
    {
        if (map.zoneManager.ZoneAt(cell) == null)
        {
            var store = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, map.zoneManager);
            map.zoneManager.RegisterZone(store);
            store.AddCell(cell);
        }
        var item = (Apparel)ThingMaker.MakeThing(Masks.cloth, ThingDefOf.Cloth);
        GenSpawn.Spawn(item, cell, map);
        return item;
    }

    private static void StartGift(Map map)
    {
        var cell = GenRadial.RadialCellsAround(map.Center, 70f, true).First(c =>
            CellRect.CenteredOn(c, 4).Cells.All(x => x.Standable(map) && !x.Roofed(map)
                && x.GetThingList(map).All(t => t is Plant || t is Filth)));
        visitCell = cell;
        var courier = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist,
            Faction.OfPlayer, forceGenerateNewPawn: true, canGeneratePawnRelations: false,
            validatorPreGear: p => !p.WorkTypeIsDisabled(WorkTypeDefOf.Doctor) && !p.WorkTypeIsDisabled(WorkTypeDefOf.Warden),
            fixedBiologicalAge: 30, forceBaselinerChance: 1f, forceNoGear: true));
        GenSpawn.Spawn(courier, cell + IntVec3.West * 4, map);
        var visitor = Visitor(map, cell + IntVec3.East * 4);
        visitor.guest.SetGuestStatus(Faction.OfPlayer);
        var item = Stock(map, cell);
        (courierId, visitorId, giftId) = (courier.thingIDNumber, visitor.thingIDNumber, item.thingIDNumber);
        Expect(!Masks.Guests(map), "guest deliveries default off even with colonist masks on");
        courier.workSettings.EnableAndInitializeIfNotAlreadyInitialized();
        courier.workSettings.SetPriority(WorkTypeDefOf.Doctor, 1);
        courier.workSettings.Disable(WorkTypeDefOf.Warden);
        item.SetForbidden(true);
        Expect(GiveMask.Option(courier, visitor).Disabled, "forbidden stock");
        item.SetForbidden(false);
        var helmet = (Apparel)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("Apparel_PowerArmorHelmet"));
        visitor.apparel.Wear(helmet);
        Expect(GiveMask.FindMask(courier, visitor) == null && helmet.Wearer == visitor, "never strip a helmet");
        visitor.apparel.Remove(helmet);
        helmet.Destroy();
        Expect(!GiveMask.Option(courier, visitor).Disabled, "guest right-click");
        Masks.SetGuests(map, true);
        var work = new JobGiver_Work();
        var job = work.TryIssueJobPackage(courier, default).Job;
        Expect(job?.def == JobDefOf.HaulToCell && job.targetA.Thing == item && job.targetC.Thing == visitor,
            "doctor picked a single stored mask");
        courier.jobs.StartJob(job, JobCondition.InterruptForced);
        Expect(courier.CurJob == job && GiveMask.FindMask(courier, visitor) == null, "one pending delivery");
    }

    // Advance only this real driver, standing in for pathfinding on each leg.
    private static void FinishGift(Pawn giver)
    {
        var driver = giver.jobs.curDriver;
        Expect(driver is JobDriver_HaulToCell, "gift driver");
        for (int i = 0; i < 40 && giver.jobs.curDriver == driver; i++)
        {
            if (giver.pather.Moving)
            {
                giver.Position = giver.pather.Destination.Cell;
                giver.pather.StopDead();
                driver.Notify_PatherArrived();
            }
            if (giver.jobs.curDriver == driver) driver.DriverTickInterval(1);
            if (giver.jobs.curDriver == driver) driver.DriverTick();
        }
        Expect(giver.jobs.curDriver != driver, "delivery finished");
    }

    private static void CheckGift(Map map)
    {
        var giver = map.mapPawns.AllPawnsSpawned.Single(p => p.thingIDNumber == courierId);
        var visitor = map.mapPawns.AllPawnsSpawned.Single(p => p.thingIDNumber == visitorId);
        Expect(Masks.Guests(map) && giver.CurJob?.targetA.Thing?.thingIDNumber == giftId, "policy and fetch saved");
        var cell = giver.CurJob.targetA.Cell;
        FinishGift(giver);
        Expect(visitor.apparel.WornApparel.Any(a => a.thingIDNumber == giftId) && Masks.Protection(visitor, true) == 0.5f,
            "same mask worn after reload");
        giver.jobs.StopAll();
        var prisoner = Visitor(map, cell + IntVec3.North * 3);
        prisoner.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Prisoner);
        Expect(GiveMask.FindMask(giver, prisoner) == null, "no stock");
        var item = Stock(map, cell);
        giver.workSettings.Disable(WorkTypeDefOf.Doctor);
        giver.workSettings.SetPriority(WorkTypeDefOf.Warden, 1);
        var job = new JobGiver_Work().TryIssueJobPackage(giver, default).Job;
        Expect(job?.targetC.Thing == prisoner && job.targetA.Thing == item,
            $"warden selected prisoner, got {job}, active={giver.workSettings.WorkIsActive(WorkTypeDefOf.Warden)} " +
            $"secure={GiveMask.Guest(prisoner)} stock={item.IsInAnyStorage()} reserved={map.reservationManager.IsReserved(item)} " +
            $"canWear={item.PawnCanWear(prisoner)} canReach={giver.CanReach(prisoner, PathEndMode.Touch, Danger.Some)}");
        giver.jobs.StartJob(job, JobCondition.InterruptForced);
        Masks.SetGuests(map, false);
        giver.jobs.curDriver.DriverTick();
        Expect(giver.CurJob?.targetC.Thing != prisoner && item.Wearer == null && item.Spawned && item.IsInAnyStorage(),
            "policy change stops a fetch before pickup");
        // A failed job immediately starts unrelated work, which can claim
        // the only mask. Finish that work before testing the player's order.
        Log.Message($"[ContactTracing:test] after cancellation job={giver.CurJob} reserved={map.reservationManager.IsReserved(item)}");
        giver.jobs.StopAll();
        Expect(!map.reservationManager.IsReserved(item), "cancelled delivery released stock");
        var menu = GiveMask.Option(giver, prisoner);
        Expect(!menu.Disabled, "manual delivery independent of policy");
        menu.action();
        FinishGift(giver);
        Expect(item.Wearer == prisoner, "manual delivery to prisoner");
        if (ModsConfig.IdeologyActive)
        {
            giver.jobs.StopAll();
            var slave = Visitor(map, cell + IntVec3.South * 3);
            slave.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Slave);
            var spare = Stock(map, cell);
            Expect(!GiveMask.Option(giver, slave).Disabled, "slave menu");
            GiveMask.Option(giver, slave).action();
            FinishGift(giver);
            Expect(spare.Wearer == slave, "delivered to slave");
            slave.DeSpawn();
        }
        prisoner.DeSpawn();
        visitor.DeSpawn();
        giver.DeSpawn();
        // Leave the sealed ward's original storage layout for ReturnMask.
        map.zoneManager.ZoneAt(cell).Delete(playSound: false);
        Log.Message($"[ContactTracing:test] doctor, warden, prisoner, guest, empty stock, cancel, reload, slave={ModsConfig.IdeologyActive}");
    }

    private static void CheckVisit(Map map)
    {
        bool hospitality = ModsConfig.IsActive("Orion.Hospitality");
        var leader = Visitor(map, visitCell + IntVec3.West);
        var companion = Visitor(map, visitCell + IntVec3.North);
        var group = Visit(map, new() { leader, companion }, hospitality);
        Expect(Visits.Hospitality(group.LordJob) == hospitality && Visits.Command(leader) == null,
            "no departure command outside outbreak");
        var illness = leader.health.AddHediff(HediffDefOf.Plague);
        illness.Severity = 0.2f;
        var outbreaks = Surveillance.On(map);
        var o = outbreaks.Single();
        o.Contacts.Record(leader);
        o.Contacts.Record(companion);
        Expect(Visits.Count(group, outbreaks) == (1, 1), "ill member counted only once");
        Find.Selector.ClearSelection();
        foreach (var p in group.ownedPawns) Find.Selector.Select(p, playSound: false);
        Expect(group.ownedPawns.SelectMany(p => p.GetGizmos()).OfType<Command_Action>()
            .Count(g => g.defaultLabel == "ContactTracing_Give".Translate()) == 1, "one mask button");
        // A downed visitor can already be missing from the roster. The
        // confirmation must fail closed even when opened before the downing.
        var stale = Visits.Question(leader);
        var patient = Visitor(map, visitCell + IntVec3.South);
        patient.health.AddHediff(HediffDefOf.Plague).Severity = 0.2f;
        Expect(HealthUtility.TryAnesthetize(patient) && patient.Downed, "downed visitor");
        var beforeRescue = group.CurLordToil;
        Expect(!Visits.Together(group) && Visits.Question(leader).buttonAAction == null, "wait for the downed");
        stale.buttonAAction();
        Expect(group.CurLordToil == beforeRescue, "changed party cancels departure");
        var rescuer = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist,
            Faction.OfPlayer, forceGenerateNewPawn: true, canGeneratePawnRelations: false,
            fixedBiologicalAge: 32, forceBaselinerChance: 1f, forceNoGear: true));
        GenSpawn.Spawn(rescuer, visitCell + IntVec3.East, map);
        var bed = (Building_Bed)GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Bed, ThingDefOf.WoodLog),
            visitCell + IntVec3.South * 3, map);
        bed.SetFaction(Faction.OfPlayer);
        bed.Medical = true;
        Expect(HealthAIUtility.CanRescueNow(rescuer, patient, forced: true)
            && RestUtility.FindBedFor(patient, rescuer, false)?.Medical == true, "rescue to ordinary medical bed");
        patient.guest.SetGuestStatus(Faction.OfPlayer);
        patient.playerSettings.medCare = MedicalCareCategory.NoMeds;
        patient.jobs.Notify_TuckedIntoBed(bed);
        Expect(new WorkGiver_Tend().HasJobOnThing(rescuer, patient), "can tend a rescued guest");
        patient.DeSpawn();
        var selected = Find.Selector.SelectedPawns.ToList();
        Stock(map, visitCell);
        Stock(map, visitCell + IntVec3.East * 2);
        Expect(selected.Count == 2 && GiveMask.OrderSelected(selected) == 2, "order for both visitors");
        Stock(map, visitCell + IntVec3.West * 2);
        Expect(GiveMask.OrderSelected(selected) == 0, "do not duplicate pending orders");
        var dialog = Visits.Question(leader);
        Expect(dialog != null && dialog.buttonBText == "ContactTracing_Keep".Translate(), "stay available");
        var before = group.CurLordToil;
        dialog.buttonBAction?.Invoke();
        Expect(group.CurLordToil == before && group.ownedPawns.Count == 2, "keep visit");
        dialog.buttonAAction();
        if (hospitality)
            Expect(group.ownedPawns.All(p => p.AllComps.Any(c => c.GetType().FullName == "Hospitality.CompGuest"
                && (bool)c.GetType().GetField("sentAway").GetValue(c))), "Hospitality marked both guests");
        else Expect(group.CurLordToil == ((LordJob_VisitColony)group.LordJob).exitSubgraph.StartingToil,
            "native end-of-visit transition");
        Expect(group.ownedPawns.Count == 2 && companion.GetLord() == group, "whole group retained");

        // A guest with a mask has lines like everybody else, until they are gone.
        List<Lines.Line> Seen(Pawn p) => Lines.Around(map, new() { p });
        o.Contacts.Record(leader, companion, Act.Room);
        companion.apparel.Wear((Apparel)ThingMaker.MakeThing(Masks.cloth, ThingDefOf.Cloth));
        Expect(Masks.Protection(companion, true) == 0.5f && Seen(companion) is [var met]
            && met.From == leader && met.To == companion && !met.Ill, "line to a masked guest on the way out");
        Expect(Seen(leader).Count == 1, "line from the ill guest");
        // From here they walk, as in a colony.
        var party = new[] { leader, companion };
        int walked = 0;
        for (; walked < 20000 && party.Any(p => p.Spawned); walked++)
        {
            int left = party.Count(p => p.Spawned);
            Find.TickManager.DoSingleTick();
            if (party.Count(p => p.Spawned) == left) continue;
            Expect(!party.Where(p => p.Spawned).SelectMany(Seen).Any(l => !l.From.Spawned || !l.To.Spawned),
                "no line to a guest who has left");
        }
        Expect(party.All(p => !p.Spawned && !p.Dead), "the whole group walks off the map, " +
            party.ToStringSafeEnumerable() + " at " + party.Select(p => p.PositionHeld).ToStringSafeEnumerable());
        Expect(Masks.Protection(companion, true) == 0.5f, "the guest takes the mask home");
        for (int i = 0; i < 60; i++) Find.TickManager.DoSingleTick();
        Expect(!map.mapPawns.FreeColonistsSpawned.Any(p => party.Contains(p.CurJob?.targetC.Thing)),
            "nobody carries a mask after them");
        Log.Message($"[ContactTracing:test] the group walked off the map in {walked} ticks");
        Log.Message($"[ContactTracing:test] whole group of two, one ill and one exposed, Hospitality={hospitality}");
    }
}
