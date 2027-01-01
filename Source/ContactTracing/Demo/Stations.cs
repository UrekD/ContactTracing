using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ContactTracing;

// One way to set up a station. Each is the number printed in the guide, typed here by hand:
// it must not come from the code it is checked against.
internal sealed class Situation
{
    internal readonly string Key;
    internal readonly float Guide;
    internal float Mod;
    internal Count Count;

    internal Situation(string key, float each, int times = 1)
    {
        Key = key;
        Guide = 1f - Mathf.Pow(1f - each, times);
    }
}

// A later slice of the mod adds its station to All.
internal abstract class Station
{
    protected readonly House House;
    internal readonly string Key;
    internal readonly IntVec3 Look;
    internal readonly Situation[] Situations;
    internal Situation Now;
    protected int elapsed;

    protected Station(House house, string key, IntVec3 look, params Situation[] situations)
    {
        House = house;
        Key = key;
        Look = look;
        Situations = situations;
        Now = situations[0];
    }

    internal static List<Station> All(House house) => new()
    {
        new Night(house), new Sharing(house), new Talking(house), new Care(house), new Supper(house),
        new Recovered(house), new Chain(house), new FreeRoom(house)
    };

    internal static readonly HediffDef Flu = DefDatabase<HediffDef>.GetNamed("Flu");

    internal virtual HediffDef Def => Flu;
    internal abstract Pawn Ill { get; }
    internal abstract Pawn Well { get; }
    internal virtual bool Guided => true;
    internal virtual bool Letters => false;

    // Everybody and everything the scene cannot do without. A player may kill, sell or break any of it.
    internal virtual bool Whole => Here(Ill) && Here(Well);

    protected static bool Here(Thing thing) => thing is { Spawned: true, Destroyed: false } && thing is not Pawn { Dead: true };

    protected virtual void Place() { }

    // Everybody well again, then one of them ill.
    internal virtual void Fresh()
    {
        elapsed = 0;
        House.Cure();
        By = default;
        House.Infect(Ill, Def);
    }

    internal void Stage()
    {
        House.Repair();
        House.Hungry = null;
        Place();
        House.Map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
        Fresh();
        Now.Mod = Promise();
    }

    // What the mod says about this situation as it stands.
    internal abstract float Promise();

    // The whole situation at once, through the same calls the game makes in a colony.
    internal abstract void Act();

    // One tick of the same with people doing it themselves. True when it is over.
    internal abstract bool Play();

    protected bool Sick(Pawn p) => p.health.hediffSet.HasHediff(Def);
    // Somebody was sent away, or the way is blocked. That is no try, however long it takes.
    internal virtual bool Stuck => false;
    internal virtual IEnumerable<Pawn> People => new[] { Ill, Well };

    // The game's own reports of a finished bill and of a bite taken.
    internal virtual void Made(Pawn by, List<Thing> products) { }
    internal virtual void Eaten(Pawn by, Thing what) { }

    internal bool Caught => Sick(Well);
    // How the illness can pass in this scene, and the roll that did it.
    protected abstract ContactTracing.Act[] Ways { get; }
    internal (Pawn from, ContactTracing.Act act) By;
    // Development mode, another ill person or a cure from outside: that is no try of this scene.
    internal virtual bool Meddled => !Sick(Ill) || (Caught && (By.from != Ill || !Ways.Contains(By.act)));
    // Caught here, and the Health tab says from whom and how.
    internal virtual bool Success => Caught && !Meddled
        && Case.For(Well.health.hediffSet.GetFirstHediffOfDef(Def)) is var c && c.From == Ill.LabelShort && c.Activity == By.act.ToString();
    internal virtual bool Odd => Meddled || (Caught && !Success);
    // Neither yes nor no: the scene did not get to its end.
    internal virtual bool Open => false;
    // The word for it in the list of tries.
    internal virtual string Ending => Meddled ? "None" : !Caught ? "Well" : Success ? "Caught" : "Odd";
    // Why this scene cannot show anything at the moment.
    internal virtual string Closed => null;
    internal virtual string Facts => null;

    protected Outbreak Outbreak => Surveillance.On(House.Map)?.Find(o => o.Def == Def);

    protected float Once(Act act, Pawn target, int skill = 0, float? cook = null)
    {
        var o = Outbreak;
        if (o == null || !o.Cases.TryGetValue(Ill, out var c) || !c.Infectious(o.Rule) || o.AtCap(target)) return 0f;
        var room = target.GetRoom();
        return Outbreak.Indoors(room) && Outbreak.Indoors(Ill.GetRoom()) ? o.Chance(c, target, act, room, skill, cook) : 0f;
    }

    protected static float Any(float each, int times) => 1f - Mathf.Pow(1f - each, times);
}

internal sealed class Night : Station
{
    private const int Hours = 8;

    internal Night(House house) : base(house, "Night", house.At(7, 15),
        new Situation("Same", 0.01f, Hours), new Situation("Wall", 0f)) { }

    protected override ContactTracing.Act[] Ways => new[] { ContactTracing.Act.Room };
    internal override Pawn Ill => House["Ann"];
    internal override Pawn Well => House["Ben"];
    private Building_Bed Bed => Now == Situations[0] ? House.BedBen : House.BedNext;
    internal override bool Whole => base.Whole && Here(House.BedAnn) && Here(Bed);

    protected override void Place()
    {
        House.Lay(Ill, House.BedAnn);
        House.Lay(Well, Bed);
    }

    internal override float Promise() => Any(Outbreak?.Hourly(Well) ?? 0f, Hours);

    // The mod looks into the room at both ends of each hour.
    internal override void Act()
    {
        int now = Find.TickManager.TicksGame;
        for (int h = 0; h <= Hours; h++) Surveillance.Hour(House.Map, now + h * GenDate.TicksPerHour);
    }

    internal override bool Play() =>
        House.Map.IsHashIntervalTick(GenDate.TicksPerHour) && ++elapsed > Hours;
}

// The chance counts when somebody gets into bed beside another, not for each hour in it.
internal sealed class Sharing : Station
{
    private int misses, rest;

    internal Sharing(House house) : base(house, "Bed", house.At(10, 15), new Situation("Beside", 0.16f)) { }

    protected override ContactTracing.Act[] Ways => new[] { ContactTracing.Act.Bed };
    internal override Pawn Ill => House["Ann"];
    internal override Pawn Well => House["Ben"];
    private Building_Bed Bed => House.BedTwo;
    internal override bool Whole => base.Whole && Here(Bed);
    internal override bool Stuck => elapsed > 2500 || misses > 8;

    protected override void Place()
    {
        House.Stand(Well, House.At(11, 15), Rot4.North);
        House.Share(Ill, Well, Bed);
    }

    internal override void Fresh()
    {
        House.Stand(Well, House.At(11, 15), Rot4.North);
        base.Fresh();
        House.Lay(Ill, Bed);
        misses = rest = 0;
    }

    internal override float Promise() => Once(ContactTracing.Act.Bed, Well);

    internal override void Act() => House.Lay(Well, Bed);

    internal override bool Play()
    {
        elapsed++;
        if (Well.CurrentBed() == Bed) return ++rest > 120;
        if (elapsed % 30 != 1 || House.Busy(Well) || Well.Drafted || Ill.CurrentBed() != Bed) return false;
        misses++;
        House.Send(Well, JobMaker.MakeJob(JobDefOf.LayDown, Bed));
        return false;
    }
}

internal sealed class Talking : Station
{
    private const int Chats = 10;
    private bool missed;

    internal Talking(House house) : base(house, "Talking", house.At(8, 4),
        new Situation("Near", 0.02f, Chats), new Situation("Far", 0f)) { }

    protected override ContactTracing.Act[] Ways => new[] { ContactTracing.Act.Talk };
    internal override Pawn Ill => House["Gil"];
    internal override Pawn Well => House["Hana"];

    protected override void Place()
    {
        bool near = Now == Situations[0];
        House.Stand(Ill, House.At(3, 4), Rot4.East);
        House.Stand(Well, House.At(near ? 5 : 14, 4), Rot4.West);
        House.Stand(House["Ivo"], House.At(near ? 12 : 9, 6), Rot4.South);
        House.Stand(House["Jana"], House.At(15, 2), Rot4.West);
    }

    internal override void Fresh()
    {
        base.Fresh();
        missed = false;
    }

    internal override bool Stuck => missed && Now.Guide > 0f;

    internal override float Promise() => House.CanTalk(Ill, Well) ? Any(Once(ContactTracing.Act.Talk, Well), Chats) : 0f;

    internal override void Act()
    {
        for (int i = 0; i < Chats; i++) Chat(i);
    }

    // They take turns to speak. The game allows a chat within six cells and in sight.
    private void Chat(int turn)
    {
        var (a, b) = turn % 2 == 0 ? (Ill, Well) : (Well, Ill);
        if (House.CanTalk(a, b)) House.Talk(a, b);
        else missed = true;
    }

    internal override bool Play()
    {
        if (++elapsed % 200 != 0) return false;
        Chat(elapsed / 200);
        return elapsed >= Chats * 200;
    }
}

internal abstract class Bedside : Station
{
    private int misses, rest;

    protected Bedside(House house, string key, IntVec3 look, params Situation[] situations)
        : base(house, key, look, situations) { }

    protected override ContactTracing.Act[] Ways => new[] { ContactTracing.Act.Tend };
    protected abstract Pawn Carer { get; }
    protected abstract Pawn Patient { get; }
    protected abstract Building_Bed Bed { get; }
    internal override bool Whole => base.Whole && Here(Bed);

    protected override void Place()
    {
        House.Stand(Carer, Bed.Position + new IntVec3(2, 0, 0), Rot4.West);
        if (Patient.playerSettings.medCare == MedicalCareCategory.NoCare) Patient.playerSettings.medCare = MedicalCareCategory.NoMeds;
    }

    // A good doctor is careful. The numbers of the guide are for one who has never learned it.
    internal override void Fresh()
    {
        base.Fresh();
        House.Lay(Patient, Bed);
        misses = rest = 0;
        var medicine = Carer.skills.GetSkill(SkillDefOf.Medicine);
        medicine.Level = 0;
        medicine.xpSinceLastLevel = 0f;
    }

    internal override float Promise() =>
        Once(ContactTracing.Act.Tend, Well, Carer.skills.GetSkill(SkillDefOf.Medicine).Level);

    internal override void Act() => TendUtility.DoTend(Carer, Patient, null);

    internal override bool Stuck => elapsed > 5000 || misses > 8;

    internal override bool Play()
    {
        elapsed++;
        if (House.Busy(Carer)) return false;
        if (!Patient.health.HasHediffsNeedingTend()) return ++rest > 120;
        if (elapsed % 30 != 1 || Carer.Drafted || !Patient.InBed()
            || !Carer.CanReach(Patient, PathEndMode.InteractionCell, Danger.Deadly)) return false;
        misses++;
        var job = JobMaker.MakeJob(JobDefOf.TendPatient, Patient);
        job.count = 1;
        job.endAfterTendedOnce = true;
        House.Send(Carer, job);
        return false;
    }
}

internal sealed class Care : Bedside
{
    internal Care(House house) : base(house, "Care", house.At(18, 15),
        new Situation("Bare", 0.08f), new Situation("Carer", 0.04f), new Situation("Both", 0.02f)) { }

    internal override Pawn Ill => House["Dan"];
    internal override Pawn Well => House["Cara"];
    protected override Pawn Carer => Well;
    protected override Pawn Patient => Ill;
    protected override Building_Bed Bed => House.Sickbed;

    protected override void Place()
    {
        base.Place();
        House.Mask(Well, Now != Situations[0]);
        House.Mask(Ill, Now == Situations[2]);
    }
}

// The carer has had the flu some days ago, the patient has it now.
internal sealed class Recovered : Bedside
{
    private static readonly int[] days = { 1, 10, 20 };

    internal Recovered(House house) : base(house, "Recovered", house.At(21, 4),
        new Situation("One", 0f), new Situation("Ten", 0f), new Situation("Twenty", 0.08f)) { }

    internal override Pawn Ill => House["Kai"];
    internal override Pawn Well => House["Lea"];
    protected override Pawn Carer => Well;
    protected override Pawn Patient => Ill;
    protected override Building_Bed Bed => House.Guestbed;

    internal override void Fresh()
    {
        base.Fresh();
        House.Cure();
        House.Infect(Well, Def);
        House.Recover(Well, Def);
        House.Later(Well, days[Array.IndexOf(Situations, Now)]);
        House.Infect(Ill, Def);
    }
}

internal sealed class Supper : Station
{
    private static readonly RecipeDef recipe = DefDatabase<RecipeDef>.GetNamed("CookMealSimple");
    private Thing meal;
    private bool eaten;
    private int misses;

    internal Supper(House house) : base(house, "Supper", house.At(29, 15),
        new Situation("Bare", 0.06f), new Situation("Cook", 0.03f)) { }

    protected override ContactTracing.Act[] Ways => new[] { ContactTracing.Act.Meal };
    internal override Pawn Ill => House["Finn"];
    internal override Pawn Well => House["Eve"];
    internal override bool Whole => base.Whole && Here(House.Stove);
    // An evening without a meal is no try, so it does not count as one where nobody caught anything.
    internal override bool Stuck => elapsed > 6000 || misses > 8 || (meal is { Destroyed: true } && !eaten);

    protected override void Place()
    {
        House.Stand(Ill, House.At(24, 16), Rot4.North);
        House.Stand(Well, House.At(34, 14), Rot4.North);
        House.Mask(Ill, Now == Situations[1]);
        Ill.skills.GetSkill(SkillDefOf.Cooking).Level = SkillRecord.MaxLevel;
    }

    internal override void Fresh()
    {
        base.Fresh();
        misses = 0;
        if (meal is { Destroyed: false }) meal.Destroy();
        while (House.Meal() is { } left) left.Destroy();
        meal = null;
        eaten = false;
        House.Stock();
        House.Stove.BillStack.Clear();
        House.Hungry = Well;
    }

    internal override float Promise() =>
        Once(ContactTracing.Act.Meal, Well, cook: Masks.Protection(Ill, true));

    // Cooked by the game's recipe and eaten by the game's rules, only without the walking.
    internal override void Act()
    {
        var rice = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("RawRice"));
        rice.stackCount = 10;
        foreach (var made in GenRecipe.MakeRecipeProducts(recipe, Ill, new List<Thing> { rice }, rice, House.Stove))
            if (made.Ingested(Well, 0.9f) <= 0f) throw new InvalidOperationException(Well + " did not eat " + made);
        rice.Destroy();
    }

    internal override void Made(Pawn by, List<Thing> products)
    {
        if (by == Ill && meal == null) meal = products.Find(t => t.def == ThingDefOf.MealSimple);
    }

    // Only the ill cook's own meal counts, and only once the right person has eaten it.
    internal override void Eaten(Pawn by, Thing what)
    {
        if (what == meal && by == Well) eaten = true;
    }

    internal override bool Play()
    {
        elapsed++;
        if (House.Busy(Ill) || House.Busy(Well)) return false;
        if (eaten) return true;
        if (elapsed % 30 != 0) return false;
        if (meal != null)
        {
            if (!meal.Spawned || Well.Drafted) return false;
            misses++;
            meal.SetForbidden(false, warnOnFail: false);
            var eat = JobMaker.MakeJob(JobDefOf.Ingest, meal);
            eat.count = 1;
            House.Send(Well, eat);
            return false;
        }
        if (Ill.Drafted) return false;
        House.Stock();
        var bills = House.Stove.BillStack;
        if (bills.Count == 0)
        {
            var bill = (Bill_Production)recipe.MakeNewBill();
            bill.repeatMode = BillRepeatModeDefOf.RepeatCount;
            bill.repeatCount = 1;
            bill.SetStoreMode(BillStoreModeDefOf.DropOnFloor);
            bills.AddBill(bill);
        }
        var cook = ((WorkGiver_Scanner)DefDatabase<WorkGiverDef>.GetNamed("DoBillsCook").Worker).JobOnThing(Ill, House.Stove, true);
        if (cook == null) return false;
        misses++;
        House.Send(Ill, cook);
        return false;
    }
}

// Who had it from whom. Four people swap roles by lot, so the right answer is never the same.
internal sealed class Chain : Station
{
    private readonly string[] cast = { "Gil", "Hana", "Ivo", "Jana" };
    private readonly Dictionary<Pawn, Pawn> truth = new();
    private int blocked;
    private Pawn First => House[cast[0]];
    private Pawn Second => House[cast[1]];
    private Pawn Third => House[cast[2]];
    private Pawn Apart => House[cast[3]];

    internal Chain(House house) : base(house, "Chain", house.At(8, 4), new Situation("Named", 1f)) { }

    protected override ContactTracing.Act[] Ways => new[] { ContactTracing.Act.Talk };
    internal override Pawn Ill => First;
    internal override Pawn Well => Third;
    internal override bool Whole => base.Whole && Here(Second) && Here(Apart);
    internal override bool Letters => true;
    internal override bool Stuck => blocked > 25;
    internal override IEnumerable<Pawn> People => cast.Select(name => House[name]);

    internal override void Fresh()
    {
        blocked = 0;
        cast.Shuffle();
        truth.Clear();
        House.Stand(First, House.At(3, 4), Rot4.East);
        House.Stand(Second, House.At(5, 4), Rot4.West);
        House.Stand(Third, House.At(13, 4), Rot4.East);
        House.Stand(Apart, House.At(15, 4), Rot4.West);
        base.Fresh();
        // The fourth meets the third while both are well. That must not count as a contact.
        House.Talk(Apart, Third);
    }

    internal override float Promise() => Surveillance.Enabled ? 1f : 0f;

    internal override string Closed =>
        ContactTracingMod.Options.spread > 0f ? null : "ContactTracing_Demo_Zero".Translate();

    internal override void Act()
    {
        for (int i = 0; i < 5000 && !Sick(Second); i++) Chat(First, Second);
        if (!Sick(Second)) return;
        Move();
        for (int i = 0; i < 5000 && !Sick(Third); i++) Chat(Second, Third);
    }

    private bool Passes(Pawn p) => Outbreak is { } o && o.Cases.TryGetValue(p, out var c) && c.Infectious(o.Rule);

    private void Move() => House.Stand(Second, House.At(11, 4), Rot4.East);

    // Our own record of what happened, kept apart from the mod's.
    private void Chat(Pawn ill, Pawn well)
    {
        blocked = House.CanTalk(ill, well) ? 0 : blocked + 1;
        if (blocked > 0) return;
        bool before = Sick(well);
        House.Talk(ill, well);
        if (!before && Sick(well)) truth[well] = ill;
    }

    internal override bool Play()
    {
        if (++elapsed % 200 != 0) return false;
        if (!Sick(Second)) Chat(First, Second);
        else
        {
            if (Second.Position.x < House.At(9, 4).x) House.Go(Second, House.At(11, 4), Rot4.East);
            Chat(Second, Third);
        }
        // After three days nobody catches the flu from this one any more.
        return !Passes(Sick(Second) ? Second : First);
    }

    // The first one may well have recovered before the end.
    internal override bool Meddled => (Sick(Second) && !truth.ContainsKey(Second)) || (Sick(Third) && !truth.ContainsKey(Third));
    // A wrong name is counted here.
    internal override bool Odd => false;
    internal override bool Success => Sick(Second) && Sick(Third) && Right;
    // What did happen is named correctly. A wrong name is wrong in a chain without an end too.
    internal override bool Open => !Sick(Third) && Right;
    internal override string Ending => Meddled ? "None" : Success ? "Right" : Open ? "Open" : "Wrong";

    private bool Right
    {
        get
        {
            if (Outbreak is not { } o) return false;
            foreach (var p in new[] { First, Second, Third })
            {
                if (!Sick(p)) continue;
                string said = Said(p);
                if (said == null) return false;
                foreach (string name in cast)
                    if (said.Contains(name) != (truth.TryGetValue(p, out var from) && from == House[name])) return false;
            }
            int now = Find.TickManager.TicksGame;
            return o.Contacts.Recent(Second.thingIDNumber, now) && (!Sick(Third) || o.Contacts.Recent(Third.thingIDNumber, now))
                && !o.Contacts.Recent(Apart.thingIDNumber, now);
        }
    }

    // The very line of the Health tab, without the advice below it.
    private string Said(Pawn p) => p.health.hediffSet.GetFirstHediffOfDef(Def) is { } h
        ? Case.For(h).CompTipStringExtra?.Split('\n')[0] : null;

    internal override string Facts
    {
        get
        {
            if (truth.Count == 0) return null;
            var lines = new List<string>();
            foreach (var p in new[] { Second, Third })
                if (truth.TryGetValue(p, out var from))
                    lines.Add("ContactTracing_Demo_Truth".Translate(p.LabelShort, from.LabelShort, Said(p) ?? "-"));
            return string.Join("\n", lines);
        }
    }
}

internal sealed class FreeRoom : Station
{
    internal HediffDef Illness = Flu;
    internal int Hours = 8;
    internal bool Chatting = true;
    private float before;
    private bool plain;

    internal FreeRoom(House house) : base(house, "Free", house.At(32, 4), new Situation("Own", 0f)) { }

    protected override ContactTracing.Act[] Ways => new[] { ContactTracing.Act.Room, ContactTracing.Act.Talk };
    internal override HediffDef Def => Illness;
    internal override Pawn Ill => House["Max"];
    internal override Pawn Well => House["Nora"];
    internal override bool Guided => false;
    internal override bool Letters => true;

    // Only what this switch did itself. A slider at zero is the player's own, and so is one moved after the switch.
    internal bool Plain
    {
        get => plain &= ContactTracingMod.Options.spread <= 0f;
        set
        {
            if (value == Plain) return;
            if (value) before = ContactTracingMod.Options.spread;
            ContactTracingMod.Options.spread = value ? 0f : before;
            plain = value;
        }
    }

    // One to eleven cells. The doorway in the middle is left out: nobody can close that door.
    internal int Apart
    {
        get => Mathf.RoundToInt((Well.Position - Ill.Position).LengthHorizontal);
        set
        {
            int x = 26 + value;
            House.Stand(Ill, House.At(26, 4), Rot4.East);
            House.Stand(Well, House.At(x == 32 ? 33 : x, 4), Rot4.West);
            Place();
        }
    }

    // Wherever the player has put them, that is where they stay. Someone new comes to the room first.
    protected override void Place()
    {
        Welcome(Ill, 27, Rot4.East, Well);
        Welcome(Well, 29, Rot4.West, Ill);
        House.Loose(Ill);
        House.Loose(Well);
    }

    private void Welcome(Pawn p, int x, Rot4 facing, Pawn other)
    {
        if (House.New(p)) House.Stand(p, House.At(other.Position == House.At(x, 4) ? 28 : x, 4), facing);
    }

    private float Hourly => Outbreak?.Hourly(Well) ?? 0f;
    private float Talk => Chatting && House.CanTalk(Ill, Well) ? Once(ContactTracing.Act.Talk, Well) : 0f;

    internal override float Promise() => Any(1f - (1f - Hourly) * (1f - Talk), Hours);

    internal override void Act()
    {
        int now = Find.TickManager.TicksGame;
        Surveillance.Hour(House.Map, now);
        for (int h = 1; h <= Hours; h++)
        {
            Chat();
            Surveillance.Hour(House.Map, now + h * GenDate.TicksPerHour);
        }
    }

    private void Chat()
    {
        if (Chatting && House.CanTalk(Ill, Well)) House.Talk(Ill, Well);
    }

    internal override bool Play()
    {
        if (elapsed > 0 && House.Map.IsHashIntervalTick(GenDate.TicksPerHour, GenDate.TicksPerHour / 2)) Chat();
        return House.Map.IsHashIntervalTick(GenDate.TicksPerHour) && ++elapsed > Hours;
    }

    internal override string Facts
    {
        get
        {
            if (Caught) return null;
            string text = "ContactTracing_Demo_Here".Translate(Apart, Hourly.ToStringPercent("F2"), Talk.ToStringPercent("F2"));
            if (House.FreeDoor.Open) text += " " + "ContactTracing_Demo_Airing".Translate();
            return text;
        }
    }
}
