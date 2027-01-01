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

// The building of the demonstration and the people in it. Coordinates count from the
// southwest corner of the outer wall.
internal sealed class House
{
    private const int Width = 40, Depth = 20;

    private sealed class Part
    {
        internal string Name, Stuff;
        internal int X, Z;
        internal Rot4 Rot;
        internal Thing Thing;
    }

    // Where someone belongs. Without a bed or a cell they wait wherever they are.
    private sealed class Post
    {
        internal Building_Bed Bed;
        internal IntVec3 Cell = IntVec3.Invalid;
        internal Rot4 Facing = Rot4.South;
        // The game uses its job objects again, so the number tells which job it is.
        internal int Errand = -1;
    }

    private static readonly AccessTools.FieldRef<Pawn_InteractionsTracker, int> lastTalk =
        AccessTools.FieldRefAccess<Pawn_InteractionsTracker, int>("lastInteractionTime");
    private static readonly AccessTools.FieldRef<Building_Door, bool> holdOpen =
        AccessTools.FieldRefAccess<Building_Door, bool>("holdOpenInt");
    private static readonly System.Reflection.MethodInfo close = AccessTools.Method(typeof(Building_Door), "DoorTryClose");

    private static readonly string[] names =
        { "Ann", "Ben", "Cara", "Dan", "Eve", "Finn", "Gil", "Hana", "Ivo", "Jana", "Kai", "Lea", "Max", "Nora" };

    internal readonly Map Map;
    internal readonly List<(string key, IntVec3 cell)> Rooms = new();
    private readonly IntVec3 origin;
    private readonly List<Part> parts = new();
    private readonly Dictionary<string, Pawn> people = new();
    private readonly Dictionary<Pawn, Post> posts = new();
    private readonly HashSet<Pawn> newcomers = new();
    private readonly Part bedAnn, bedBen, bedNext, bedTwo, sickbed, guestbed, stove, freeDoor;

    internal Building_Bed BedAnn => (Building_Bed)bedAnn.Thing;
    internal Building_Bed BedBen => (Building_Bed)bedBen.Thing;
    internal Building_Bed BedNext => (Building_Bed)bedNext.Thing;
    internal Building_Bed BedTwo => (Building_Bed)bedTwo.Thing;
    internal Building_Bed Sickbed => (Building_Bed)sickbed.Thing;
    internal Building_Bed Guestbed => (Building_Bed)guestbed.Thing;
    internal Building_WorkTable Stove => (Building_WorkTable)stove.Thing;
    internal Building_Door FreeDoor => (Building_Door)freeDoor.Thing;
    // Someone who may be hungry, because they are about to eat.
    internal Pawn Hungry;
    internal Pawn this[string name] => people[name];

    private static TerrainDef Planks => DefDatabase<TerrainDef>.GetNamed("WoodPlankFloor");

    internal IntVec3 At(int x, int z) => origin + new IntVec3(x, 0, z);

    internal House(Map map)
    {
        Map = map;
        origin = map.Center - new IntVec3(Width / 2, 0, Depth / 2);
        for (int x = -2; x < Width + 2; x++)
            for (int z = -2; z < Depth + 2; z++) Clear(At(x, z));

        for (int x = 0; x < Width; x++)
            for (int z = 0; z < Depth; z++)
            {
                map.terrainGrid.SetTerrain(At(x, z), Planks);
                bool door = (x, z) is (3, 12) or (10, 12) or (17, 12) or (24, 12) or (33, 12) or (7, 15)
                    or (8, 8) or (20, 8) or (28, 8) or (35, 8) or (32, 4) or (0, 10);
                bool wall = x is 0 or Width - 1 || z is 0 or 8 or 12 or Depth - 1
                    || (z > 12 && x is 7 or 14 or 21 or 28) || (z < 8 && x is 17 or 24 or 32);
                if (door) Add("Door", x, z, Rot4.North, "WoodLog");
                else if (wall) Add("Wall", x, z, Rot4.North, "BlocksSandstone");
                map.roofGrid.SetRoof(At(x, z), RoofDefOf.RoofConstructed);
            }
        freeDoor = parts.Find(p => (p.X, p.Z) == (32, 4));

        for (int x = 0; x < Width; x++)
        {
            Add("HiddenConduit", x, 8, Rot4.North);
            Add("HiddenConduit", x, 12, Rot4.North);
        }
        for (int z = 9; z < 12; z++) Add("HiddenConduit", 37, z, Rot4.North);
        Add("VanometricPowerCell", 38, 9, Rot4.North);
        foreach (var (x, z) in new[] { (1, 13), (13, 13), (15, 13), (22, 13), (29, 13), (38, 17), (1, 3), (16, 3),
            (23, 6), (25, 3), (38, 3), (2, 11), (14, 11), (26, 11) }) Add("StandingLamp", x, z, Rot4.North);

        Rooms.Add(("Bedroom", At(4, 15)));
        bedAnn = Add("Bed", 2, 17, Rot4.South, "WoodLog");
        bedBen = Add("Bed", 5, 17, Rot4.South, "WoodLog");
        Add("EndTable", 3, 18, Rot4.South, "WoodLog");
        Rooms.Add(("NextRoom", At(11, 15)));
        bedNext = Add("Bed", 9, 17, Rot4.South, "WoodLog");
        Add("EndTable", 10, 18, Rot4.South, "WoodLog");
        bedTwo = Add("DoubleBed", 12, 17, Rot4.South, "WoodLog");
        Rooms.Add(("Sickroom", At(18, 15)));
        sickbed = Add("HospitalBed", 16, 17, Rot4.South, "Steel");
        Add("HospitalBed", 19, 17, Rot4.South, "Steel");
        Rooms.Add(("Kitchen", At(24, 15)));
        stove = Add("ElectricStove", 23, 18, Rot4.North);
        Add("Shelf", 26, 14, Rot4.South, "WoodLog");
        Rooms.Add(("Dining", At(33, 18)));
        Add("Table2x4c", 32, 15, Rot4.East, "WoodLog");
        for (int x = 32; x < 36; x++)
        {
            Add("DiningChair", x, 14, Rot4.North, "WoodLog");
            Add("DiningChair", x, 17, Rot4.South, "WoodLog");
        }
        Rooms.Add(("Hall", At(8, 6)));
        foreach (var (x, z) in new[] { (1, 1), (16, 1), (1, 7), (16, 7) }) Add("PlantPot", x, z, Rot4.North, "WoodLog");
        Rooms.Add(("Guests", At(21, 6)));
        guestbed = Add("HospitalBed", 19, 1, Rot4.North, "Steel");
        Rooms.Add(("Free", At(29, 6)));
        Rooms.Add(("FreeNext", At(36, 6)));
        Add("ShelfSmall", 25, 7, Rot4.South, "WoodLog");
        Add("ShelfSmall", 26, 7, Rot4.South, "WoodLog");

        Repair();
        foreach (int x in new[] { 25, 26 })
            GenSpawn.Spawn(Make("Apparel_ClothMask", "Cloth"), At(x, 7), map).SetForbidden(false, warnOnFail: false);
        map.fogGrid.ClearAllFog();

        Home("Ann", BedAnn);
        Home("Ben", BedBen);
        Home("Cara", 18, 16, Rot4.West);
        Home("Dan", 20, 14, Rot4.West);
        Home("Finn", 24, 16, Rot4.North);
        Home("Eve", 34, 14, Rot4.North);
        Home("Gil", 3, 4, Rot4.East);
        Home("Hana", 5, 4, Rot4.West);
        Home("Ivo", 12, 4, Rot4.West);
        Home("Jana", 15, 2, Rot4.West);
        Home("Kai", 20, 5, Rot4.South);
        Home("Lea", 21, 2, Rot4.West);
        Home("Max", 27, 4, Rot4.East);
        Home("Nora", 29, 4, Rot4.West);
    }

    private static Thing Make(string name, string stuff = null)
    {
        var def = DefDatabase<ThingDef>.GetNamed(name);
        return ThingMaker.MakeThing(def, !def.MadeFromStuff ? null
            : stuff == null ? GenStuff.DefaultStuffFor(def) : DefDatabase<ThingDef>.GetNamed(stuff));
    }

    private void Clear(IntVec3 cell)
    {
        Map.roofGrid.SetRoof(cell, null);
        foreach (var thing in cell.GetThingList(Map).ToList())
            if (thing is not Pawn && thing.Spawned)
            {
                if (thing.def.destroyable) thing.Destroy();
                else thing.DeSpawn();
            }
        Map.terrainGrid.SetTerrain(cell, TerrainDefOf.Soil);
        Map.snowGrid.SetDepth(cell, 0f);
        Map.sandGrid?.SetDepth(cell, 0f);
    }

    private Part Add(string name, int x, int z, Rot4 rot, string stuff = null)
    {
        var part = new Part { Name = name, X = x, Z = z, Rot = rot, Stuff = stuff };
        parts.Add(part);
        return part;
    }

    // Puts back what a player has broken, sold or carried away. Whatever they built stays.
    internal void Repair()
    {
        // The game reports an error for a sleeper whose lost bed has another one in its place.
        foreach (var p in people.Values)
            if (p is { Spawned: true, Dead: false } && p.CurJob?.targetA.Thing is Building_Bed { Destroyed: true }) p.jobs.StopAll();
        foreach (var part in parts)
        {
            if (part.Thing is { Destroyed: false, Spawned: true }) continue;
            part.Thing = Make(part.Name, part.Stuff);
            part.Thing.SetFactionDirect(Faction.OfPlayer);
            // The cell is the southwest corner, whichever way the thing is turned.
            var cell = At(part.X, part.Z);
            GenSpawn.Spawn(part.Thing, cell + (cell - GenAdj.OccupiedRect(cell, part.Rot, part.Thing.def.size).Min), Map, part.Rot);
            if (part.Name == "HospitalBed") ((Building_Bed)part.Thing).Medical = true;
        }
        Mend();
        for (int x = 0; x < Width; x++)
            for (int z = 0; z < Depth; z++)
            {
                var cell = At(x, z);
                if (Map.roofGrid.RoofAt(cell) == null) Map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
                // A cleaner floor lowers the chance. Only in the free room may somebody try that.
                if (!(x > 24 && z < 8) && cell.GetTerrain(Map) != Planks) Map.terrainGrid.SetTerrain(cell, Planks);
                foreach (var thing in cell.GetThingList(Map).ToList())
                    if (thing is Filth || thing.def == ThingDefOf.MealSimple) thing.Destroy();
            }
        foreach (string name in names)
            if (!people.TryGetValue(name, out var p) || p.Dead || p.Destroyed || p.Map != Map || !p.Spawned)
            {
                if (p != null)
                {
                    posts.Remove(p);
                    newcomers.Remove(p);
                    if (p.Corpse is { Destroyed: false } corpse) corpse.Destroy();
                }
                people[name] = Someone(name);
            }
        Stock();
        Map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
    }

    // In a long evening the stove breaks down some day, as in any colony. Nobody here has parts for it.
    private void Mend()
    {
        foreach (var part in parts)
            if (part.Thing is { Spawned: true } && part.Thing.TryGetComp<CompBreakdownable>() is { BrokenDown: true } broken) broken.Notify_Repaired();
    }

    // A meal takes ten. Rice keeps for forty days, and a long evening has more.
    internal void Stock()
    {
        var rice = Rice();
        rice?.SetForbidden(false, warnOnFail: false);
        if (rice?.stackCount >= 20) return;
        rice?.Destroy();
        rice = Make("RawRice");
        rice.stackCount = rice.def.stackLimit;
        GenSpawn.Spawn(rice, At(26, 14), Map).SetForbidden(false, warnOnFail: false);
    }

    private Pawn Someone(string name)
    {
        int index = Array.IndexOf(names, name);
        float age = 24 + index * 2;
        Pawn p = null;
        // Some life stories forbid cooking or doctoring.
        for (int tries = 0; tries < 40; tries++)
        {
            if (p != null) Find.WorldPawns.PassToWorld(p, PawnDiscardDecideMode.Discard);
            p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                forceGenerateNewPawn: true, canGeneratePawnRelations: false, allowAddictions: false,
                fixedBiologicalAge: age, fixedChronologicalAge: age, forceBaselinerChance: 1f, forceNoGear: true));
            foreach (var trait in p.story.traits.allTraits.ToList()) p.story.traits.RemoveTrait(trait);
            if (p.CombinedDisabledWorkTags == WorkTags.None) break;
        }
        p.Name = new NameTriple(name, name, "Hill");
        p.health.Reset();
        GenSpawn.Spawn(p, At(2 + index * 2, 10), Map);
        foreach (string worn in new[] { "Apparel_Pants", index % 2 == 0 ? "Apparel_CollarShirt" : "Apparel_BasicShirt" })
            p.apparel.Wear((Apparel)Make(worn, "Cloth"), dropReplacedApparel: false);
        posts[p] = new Post();
        newcomers.Add(p);
        return p;
    }

    // Nobody has shown this one their place yet.
    internal bool New(Pawn p) => newcomers.Contains(p);

    private void Home(string name, Building_Bed bed) => Lay(people[name], bed);
    private void Home(string name, int x, int z, Rot4 facing) => Stand(people[name], At(x, z), facing);

    private Post PostOf(Pawn p) => posts.TryGetValue(p, out var post) ? post : posts[p] = new Post();

    internal void Stand(Pawn p, IntVec3 cell, Rot4 facing)
    {
        posts[p] = new Post { Cell = cell, Facing = facing };
        newcomers.Remove(p);
        if (p.Drafted) p.drafter.Drafted = false;
        p.jobs.StopAll();
        p.jobs.posture = PawnPosture.Standing;
        p.Position = cell;
        p.Notify_Teleported();
        p.Rotation = facing;
        Hold(p);
    }

    // Someone who gets well in a medical bed stands beside it afterwards.
    internal void Lay(Pawn p, Building_Bed bed)
    {
        posts[p] = new Post { Bed = bed, Cell = bed.Medical ? bed.Position + IntVec3.East : IntVec3.Invalid };
        newcomers.Remove(p);
        if (p.Drafted) p.drafter.Drafted = false;
        bool shared = bed.SleepingSlotsCount > 1;
        if (p.CurrentBed() == bed && p.CurJobDef == JobDefOf.LayDown
            && (!shared || p.Position == RestUtility.GetBedSleepingSlotPosFor(p, bed))) return;
        foreach (var other in Map.mapPawns.FreeColonistsSpawned)
            if (other != p && other.CurJob?.targetA.Thing == bed && !(shared && bed.IsOwner(other))) other.jobs.StopAll();
        p.jobs.StopAll();
        // Whoever the player gave this bed to loses it.
        p.ownership.ClaimBedIfNonMedical(bed);
        p.Position = RestUtility.GetBedSleepingSlotPosFor(p, bed);
        p.Notify_Teleported(endCurrentJob: false);
        Start(p, JobMaker.MakeJob(JobDefOf.LayDown, bed));
    }

    // The game sorts the owners of a bed anew each time, so both have to own it before one lies down.
    // Some beliefs forbid a shared bed, most of them only outside a marriage.
    internal static void Share(Pawn a, Pawn b, Building_Bed bed)
    {
        if (!BedUtility.WillingToShareBed(a, b) && a.relations.GetDirectRelation(PawnRelationDefOf.Spouse, b) == null)
            a.relations.AddDirectRelation(PawnRelationDefOf.Spouse, b);
        foreach (var ideo in Find.IdeoManager.IdeosListForReading)
        {
            if (BedUtility.WillingToShareBed(a, b)) break;
            a.ideo?.SetIdeo(ideo);
            b.ideo?.SetIdeo(ideo);
        }
        foreach (var owner in bed.OwnersForReading.ToList())
            if (owner != a && owner != b) owner.ownership.UnclaimBed();
        a.ownership.ClaimBedIfNonMedical(bed);
        b.ownership.ClaimBedIfNonMedical(bed);
    }

    // The game complains about more than ten jobs in one tick. A paused game stays in the same
    // tick, however often the player presses a button.
    private static void Start(Pawn p, Job job) =>
        p.jobs.StartJob(job, JobCondition.InterruptForced, addToJobsThisTick: false);

    // The game throws healthy people out of a medical bed, and then they look for work of their own.
    private static bool MayLie(Pawn p, Building_Bed bed) =>
        bed is { Spawned: true } && (!bed.Medical || HealthAIUtility.ShouldSeekMedicalRest(p));

    // On foot, not at once.
    internal void Go(Pawn p, IntVec3 cell, Rot4 facing) => posts[p] = new Post { Cell = cell, Facing = facing };

    internal void Loose(Pawn p) => posts[p] = new Post();

    // One thing to do by themselves. Afterwards they go back to their post.
    internal void Send(Pawn p, Job job)
    {
        PostOf(p).Errand = job.loadID;
        p.jobs.StartJob(job, JobCondition.InterruptForced);
    }

    internal bool Busy(Pawn p) => p.CurJob != null && PostOf(p).Errand == p.CurJob.loadID;

    internal bool Holds(Pawn p) => posts.ContainsKey(p) && !p.Drafted;

    private void Hold(Pawn p)
    {
        if (p.Drafted || p.Downed || p.CurJob is { playerForced: true } || Busy(p)) return;
        var post = PostOf(p);
        post.Errand = -1;
        var job = p.CurJob;
        if (MayLie(p, post.Bed))
        {
            if ((job?.def != JobDefOf.LayDown || job.targetA.Thing != post.Bed) && p.CanReserveAndReach(post.Bed, PathEndMode.OnCell, Danger.Deadly))
                Start(p, JobMaker.MakeJob(JobDefOf.LayDown, post.Bed));
            return;
        }
        if (post.Cell.IsValid && p.Position != post.Cell && p.CanReach(post.Cell, PathEndMode.OnCell, Danger.Deadly))
        {
            if (job?.def != JobDefOf.Goto || job.targetA.Cell != post.Cell)
                Start(p, JobMaker.MakeJob(JobDefOf.Goto, post.Cell));
            return;
        }
        if (job?.def == JobDefOf.Wait && job.startTick + 2000 > Find.TickManager.TicksGame) return;
        // The wait runs out by itself, so nobody stands still for ever in a saved game.
        var wait = JobMaker.MakeJob(JobDefOf.Wait, 2500);
        if (post.Cell.IsValid) wait.overrideFacing = post.Facing;
        Start(p, wait);
    }

    // Nobody goes hungry, leaves, chats by chance or falls seriously ill.
    internal void Keep()
    {
        int now = Find.TickManager.TicksGame;
        foreach (var p in people.Values)
        {
            if (!p.Spawned || p.Dead) continue;
            Hold(p);
            if (now % 30 != 0) continue;
            Quiet(p);
            foreach (var need in p.needs.AllNeeds)
                need.CurLevelPercentage = (need is Need_Rest && p.InBed()) || (need is Need_Food && p == Hungry) ? 0.3f : 1f;
            p.MentalState?.RecoverFromState();
            foreach (var h in p.health.hediffSet.hediffs)
                if (Rules.Diseases.ContainsKey(h.def) && h.Severity > 0.55f) h.Severity = 0.55f;
        }
        if (now % 250 != 0) return;
        Mend();
        foreach (var (_, cell) in Rooms) Warm(cell);
        Warm(At(20, 10));
        Map.weatherManager.curWeather = Map.weatherManager.lastWeather = WeatherDefOf.Clear;
    }

    private void Warm(IntVec3 cell)
    {
        if (cell.GetRoom(Map) is { UsesOutdoorTemperature: false } room) room.Temperature = 21f;
    }

    // The game lets people chat again a while after their last chat.
    private static void Quiet(Pawn p) => lastTalk(p.interactions) = Find.TickManager.TicksGame;

    internal bool Talk(Pawn a, Pawn b)
    {
        lastTalk(a.interactions) = lastTalk(b.interactions) = -9999;
        bool talked = a.interactions.TryInteractWith(b, InteractionDefOf.Chitchat);
        Quiet(a);
        Quiet(b);
        return talked;
    }

    internal static bool CanTalk(Pawn a, Pawn b) => a.Spawned && b.Spawned
        && SocialInteractionUtility.IsGoodPositionForInteraction(a, b)
        && SocialInteractionUtility.CanInitiateInteraction(a, InteractionDefOf.Chitchat)
        && SocialInteractionUtility.CanReceiveInteraction(b, InteractionDefOf.Chitchat);

    internal void Door(bool open)
    {
        holdOpen(FreeDoor) = open;
        if (open && !FreeDoor.Open) FreeDoor.StartManualOpenBy(people["Max"]);
        else if (!open && FreeDoor.Open) close.Invoke(FreeDoor, null);
        Map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
    }

    internal static bool Masked(Pawn p) => Masks.Protection(p, true) > 0f || Masks.Protection(p, false) > 0f;

    internal static void Mask(Pawn p, bool wear)
    {
        if (wear == Masked(p)) return;
        if (wear)
        {
            p.apparel.Wear((Apparel)Make("Apparel_ClothMask", "Cloth"), dropReplacedApparel: false);
            return;
        }
        foreach (var item in p.apparel.WornApparel.ToList())
            if (Masks.Reduction(item.def, true) > 0f || Masks.Reduction(item.def, false) > 0f)
            {
                p.apparel.Remove(item);
                item.Destroy();
            }
    }

    // Everyone on the map is as if they had never been ill.
    internal void Cure()
    {
        foreach (var p in Map.mapPawns.AllPawnsSpawned.ToList())
        {
            if (!Outbreak.Person(p)) continue;
            foreach (var h in p.health.hediffSet.hediffs.ToList()) p.health.RemoveHediff(h);
            p.health.immunity.ImmunityListForReading.Clear();
            Case.Unprotect(p);
            p.needs?.mood?.thoughts.memories.Memories.Clear();
        }
        // The mod drops an empty outbreak at the end of a tick, with its letter and its contacts.
        Surveillance.Tick(Map);
    }

    internal static void Infect(Pawn p, HediffDef def) => p.health.AddHediff(def);

    // Recovery as in the game: full immunity first, then the illness goes.
    internal static void Recover(Pawn p, HediffDef def)
    {
        var illness = p.health.hediffSet.GetFirstHediffOfDef(def);
        p.health.immunity.TryAddImmunityRecord(def, def);
        p.health.immunity.ImmunityListForReading.Find(r => r.hediffDef == def).immunity = 1f;
        p.health.RemoveHediff(illness);
    }

    // The game's own loss of immunity and the mod's own date, moved on together.
    internal static void Later(Pawn p, int days)
    {
        int ticks = days * GenDate.TicksPerDay;
        foreach (var r in p.health.immunity.ImmunityListForReading)
            r.immunity = Mathf.Max(0f, r.immunity + r.ImmunityChangePerTick(p, sick: false, null) * ticks);
        Case.Pass(p, ticks);
    }

    private Thing Rice() => At(26, 14).GetFirstThing(Map, DefDatabase<ThingDef>.GetNamed("RawRice"));

    internal Thing Meal()
    {
        foreach (var meal in Map.listerThings.ThingsOfDef(ThingDefOf.MealSimple))
            if (meal.Spawned) return meal;
        return null;
    }
}
