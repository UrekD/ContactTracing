using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace ContactTracing.Testing;

// What the review before 0.2.0 found. One run shows everything that is wrong, not only the first.
internal static partial class AutoTest
{
    private static readonly List<string> wrong = new();

    private static void Try(string name, System.Action check)
    {
        try { check(); }
        catch (System.Exception ex) { wrong.Add(name + ": " + (ex is System.InvalidOperationException ? ex.Message : ex.ToString())); }
    }

    private static bool Stops(JobDriver driver) =>
        driver.globalFailConditions.Any(check => check() == JobCondition.Incompletable);

    private static T Watched<T>(T driver) where T : JobDriver
    {
        AccessTools.Method(typeof(T), "MakeNewToils").Invoke(driver, null);
        return driver;
    }

    private static void Dressed(Pawn p, System.Action<ThingFilter> change, System.Action check)
    {
        var old = p.outfits.CurrentApparelPolicy;
        var policy = new ApparelPolicy(179, "Test");
        policy.filter.SetAllow(ThingCategoryDefOf.Apparel, true);
        change(policy.filter);
        p.outfits.CurrentApparelPolicy = policy;
        try { check(); }
        finally { p.outfits.CurrentApparelPolicy = old; }
    }

    // During the outbreak. The patient wears a mask the mod put on, the other patient has a bare head.
    private static void CheckWardrobe(Pawn patient, Pawn other)
    {
        var cloth = DefDatabase<ThingDef>.GetNamed("Apparel_ClothMask");
        var mask = patient.apparel.WornApparel.Single(a => a.def == cloth);
        void Undress(string why)
        {
            var job = Choose(patient);
            Expect(job?.def == JobDefOf.RemoveApparel && job.targetA.Thing == mask, $"{why}: the mask comes off, not {job}");
            var remove = Watched(new JobDriver_RemoveApparel { pawn = patient, job = job });
            Expect(!Stops(remove), why + ": the mask stays on and blocks every other change of clothes");
            // The outfit overrules the outbreak and nothing else.
            void Keep(string when, System.Action on, System.Action off)
            {
                on();
                try { Expect(Stops(remove), $"{why}: the mask comes off {when}"); }
                finally { off(); }
            }
            Keep("against a force order", () => patient.outfits.forcedHandler.SetForced(mask, true),
                () => patient.outfits.forcedHandler.SetForced(mask, false));
            Keep("while drafted", () => patient.drafter.Drafted = true, () => patient.drafter.Drafted = false);
            var required = new ApparelRequirement { bodyPartGroupsMatchAny = cloth.apparel.bodyPartGroups, requiredDefs = new() { cloth } };
            Keep("though it is required", () => patient.apparel.ActiveRequirementsForReading.Add(required),
                () => patient.apparel.ActiveRequirementsForReading.Remove(required));
            Expect(!Stops(remove), why + ": the mask stays on after the reason to keep it is gone");
        }
        Try("1 banned mask", () => Dressed(patient, f => f.SetAllow(cloth, false), () => Undress("banned")));
        Try("1 worn-out mask", () =>
        {
            int hitPoints = mask.HitPoints;
            mask.HitPoints = 1;
            try { Dressed(patient, f => f.AllowedHitPointsPercents = new FloatRange(0.5f, 1f), () => Undress("worn out")); }
            finally { mask.HitPoints = hitPoints; }
        });

        var map = other.Map;
        var helmet = (Apparel)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("Apparel_PowerArmorHelmet"));
        other.apparel.Wear(helmet);
        JobDriver_Wear Walk(bool started)
        {
            var job = JobMaker.MakeJob(JobDefOf.Wear, ThingMaker.MakeThing(cloth, ThingDefOf.Cloth));
            job.jobGiver = optimizer;
            var wear = new JobDriver_Wear { pawn = other, job = job };
            if (started) wear.Notify_Starting();
            return Watched(wear);
        }
        try
        {
            var fetch = Walk(started: true);
            Expect(!Stops(fetch), "fetch a mask in peace");
            Try("2 switched off on the walk", () =>
            {
                Masks.SetAutomatic(map, false);
                try
                {
                    Expect(!Stops(Walk(started: false)), "an ordinary change of clothes goes on");
                    Expect(Stops(fetch), "the helmet comes off for a mask nobody wants any more");
                }
                finally { Masks.SetAutomatic(map, true); }
            });
            Try("2 banned on the walk", () => Dressed(other, f => f.SetAllow(cloth, false),
                () => Expect(Stops(fetch), "the helmet comes off for a mask the outfit bans")));
            // Any hat with a rating, as the surgical mask of another mod.
            var hat = DefDatabase<ThingDef>.GetNamed("Apparel_Tuque");
            var rating = new Mask { wearer = 0.6f, others = 0.7f };
            hat.modExtensions ??= new();
            hat.modExtensions.Add(rating);
            try
            {
                foreach (var def in new[] { cloth, hat, DefDatabase<ThingDef>.GetNamedSilentFail("Apparel_GasMask") })
                {
                    if (def == null) continue;
                    var face = (Apparel)ThingMaker.MakeThing(def, def.MadeFromStuff ? ThingDefOf.Cloth : null);
                    Try("2 helmet under threat", () =>
                    {
                        Expect(JobGiver_OptimizeApparel.ApparelScoreRaw(other, face) > 5f, def + " wanted in peace");
                        other.drafter.Drafted = true;
                        try { Expect(JobGiver_OptimizeApparel.ApparelScoreRaw(other, face) < 0f, def + " replaces an armor helmet under threat"); }
                        finally { other.drafter.Drafted = false; }
                    });
                }
            }
            finally { hat.modExtensions.Remove(rating); }
        }
        finally { other.apparel.Remove(helmet); }
        if (ModsConfig.BiotechActive) Try("1 worn-out gas mask", () => CheckGasMask(other));
    }

    // During the outbreak, with the real jobs. Tox gas reaches the patient while the mask comes off.
    private static void CheckGasMask(Pawn p)
    {
        var map = p.Map;
        var cell = p.Position;
        var mask = (Apparel)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("Apparel_GasMask"));
        GenPlace.TryPlaceThing(mask, cell, map, ThingPlaceMode.Near);
        void Gas(byte tox) => map.gasGrid.SetDirect(p.Position, 0, tox, 0, 0);
        try
        {
            Dress(p, JobMaker.MakeJob(JobDefOf.Wear, mask));
            Expect(mask.Wearer == p, "fetch the gas mask");
            mask.HitPoints = 1;
            Dressed(p, f => f.AllowedHitPointsPercents = new FloatRange(0.5f, 1f), () =>
            {
                Job Remove()
                {
                    var job = Choose(p);
                    Expect(job?.def == JobDefOf.RemoveApparel && job.targetA.Thing == mask, $"the mask comes off, not {job}");
                    return job;
                }
                try
                {
                    Dress(p, Remove(), () => Gas(100));
                    Expect(mask.Wearer == p, "the mask comes off in tox gas");
                    Expect(p.mindState.nextApparelOptimizeTick > Find.TickManager.TicksGame, "try again later, not at once");
                }
                finally { Gas(0); }
                Dress(p, Remove());
                Expect(mask.Wearer == null, "the mask stays on after the gas has cleared");
            });
        }
        finally
        {
            p.Position = cell;
            mask.Destroy();
        }
    }

    // After the last outbreak. The mask is back in storage and the patient wears the helmet again.
    private static void CheckShelf(Pawn p)
    {
        var mask = (Apparel)p.Map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamed("Apparel_ClothMask")).Single(t => t.IsInValidStorage());
        Expect(JobGiver_OptimizeApparel.ApparelScoreRaw(p, mask) < 0f, "leave the returned mask in storage");
        int now = Find.TickManager.TicksGame;
        Find.TickManager.DebugSetTicksGame(now + GenDate.TicksPerDay + 1);
        try { Expect(JobGiver_OptimizeApparel.ApparelScoreRaw(p, mask) > 0f, "still banned from every head a day later"); }
        finally { Find.TickManager.DebugSetTicksGame(now); }
    }

    private static void CheckSpeech(Pawn speaker, Pawn a, Pawn b)
    {
        Find.PlayLog.AllEntries.Clear();
        Find.PlayLog.Add(new PlayLogEntry_InteractionWithMany(InteractionDefOf.Chitchat, speaker, new() { a, b }, null));
        Expect(!Trace.Near(a, b), "two listeners of a speech count as having talked");
        Chat(a, b);
        Expect(Trace.Near(a, b), "a conversation after the speech");
    }

    // One piece or a handful: the same cook can pass on both illnesses, each with one roll.
    private static void CheckPlate(Pawn cook, Pawn eater)
    {
        var ills = new[] { DefDatabase<HediffDef>.GetNamed("Flu"), HediffDefOf.Plague };
        var old = ills.Select(d => Rules.Diseases[d].chance).ToArray();
        try
        {
            foreach (var d in ills) Rules.Diseases[d].chance = 1000f;
            foreach (int pieces in new[] { 1, 10 })
            {
                foreach (var d in ills) cook.health.AddHediff(d);
                var food = ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("Pemmican"));
                food.stackCount = 20;
                food.Notify_RecipeProduced(cook);
                int rolls = 0;
                Outbreak.Rolled = (_, _, to, act, _, _) => rolls += to == eater && act == Act.Meal ? 1 : 0;
                try { food.Ingested(eater, pieces * 0.05f); }
                finally { Outbreak.Rolled = null; }
                int caught = ills.Count(d => eater.health.hediffSet.HasHediff(d)), eaten = 20 - food.stackCount;
                foreach (var p in new[] { cook, eater })
                    foreach (var d in ills)
                        if (p.health.hediffSet.GetFirstHediffOfDef(d) is { } h) p.health.RemoveHediff(h);
                Surveillance.Tick(cook.Map);
                Expect(eaten == pieces && rolls == 2 && caught == 2, $"{eaten} pieces, {rolls} rolls and {caught} illnesses, not {pieces}, 2 and 2");
            }
        }
        finally { for (int i = 0; i < ills.Length; i++) Rules.Diseases[ills[i]].chance = old[i]; }
    }
}
