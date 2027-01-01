using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ContactTracing.Testing;

internal static partial class AutoTest
{
    // Same vanilla selection code, outside the patch's exact worker check.
    private sealed class OtherWorker : IncidentWorker_DiseaseHuman { }

    private static (Pawn[] picks, int next) Draw(IncidentWorker worker, IncidentParms parms, int seed, FirstCases start)
    {
        ContactTracingMod.Options.Start = start;
        Rand.PushState(seed);
        try
        {
            var method = AccessTools.Method(typeof(IncidentWorker_DiseaseHuman), "ActualVictims");
            var picks = (IEnumerable<Pawn>)method.Invoke(worker, new object[] { parms });
            return (picks.ToArray(), Rand.Int);
        }
        finally { Rand.PopState(); }
    }

    private static void CheckIncidents(Map map)
    {
        Expect(map.IsPlayerHome && new Settings().Values == (1f, FirstCases.Random, FirstCases.Random, true), "home and mode defaults");
        CheckSettings();
        var options = ContactTracingMod.Options;
        var original = options.Start;
        try
        {
            options.Start = FirstCases.One;
            Expect(!Trace.LimitIncident(IncidentDef.Named("Disease_Flu").Worker, new RimWorld.Planet.Caravan())
                && !Trace.LimitIncident(IncidentDef.Named("Disease_AnimalPlague").Worker, map), "caravans and animals");
            // After reload and the last ward check. Only this disposable game loses pawns.
            var parms = new IncidentParms { target = map, forced = true };
            foreach (int size in new[] { 12, 6 })
            {
                foreach (var p in map.mapPawns.FreeColonistsAndPrisoners.Skip(size).ToArray()) p.DeSpawn();
                Expect(map.mapPawns.FreeColonistsAndPrisoners.Count == size, "colony size " + size);
                foreach (string name in new[] { "Disease_Flu", "Disease_Plague" })
                {
                    var def = IncidentDef.Named(name);
                    if (size == 12)
                    {
                        CheckLetter(def, parms);
                        CheckCompany(def, parms);
                    }
                    CompareOutbreaks(def, parms, size);
                }
            }
        }
        finally
        {
            options.Start = original;
            options.spread = 1f;
        }
    }

    private static void CheckSettings()
    {
        string file = Path.Combine(GenFilePaths.ConfigFolderPath, $"Mod_{saveName}_Test.xml");
        Settings Read() => LoadedModManager.ReadModSettings<Settings>(saveName, "Test");
        try
        {
            foreach (var choice in System.Enum.GetValues<FirstCases>())
            {
                bool lines = choice != FirstCases.Game;
                var test = new Settings { lines = lines };
                test.Start = choice;
                LoadedModManager.WriteModSettings(saveName, "Test", test);
                Expect(Read().Values == (1f, choice, FirstCases.Random, lines), "settings round trip " + choice);
            }
            // What the switch of rc6 and rc7 left in the file: on, off, untouched, and off in the other mode.
            foreach (var (old, close, everything) in new[]
                     {
                         ("<ContactTracingOnePatient>True</ContactTracingOnePatient>", FirstCases.One, FirstCases.Random),
                         ("<ContactTracingOnePatient>False</ContactTracingOnePatient>", FirstCases.Game, FirstCases.Random),
                         ("", FirstCases.Random, FirstCases.Random),
                         ("<ContactTracingOnePatientEverything>False</ContactTracingOnePatientEverything>", FirstCases.Random, FirstCases.Game)
                     })
            {
                File.WriteAllText(file, "<SettingsBlock><ModSettings Class=\"ContactTracing.Settings\">"
                    + "<ContactTracingSpread>0.5</ContactTracingSpread>" + old + "</ModSettings></SettingsBlock>");
                Expect(Read().Values == (0.5f, close, everything, true), "old settings " + old);
            }
        }
        finally { File.Delete(file); }
    }

    private static void CheckLetter(IncidentDef def, IncidentParms parms)
    {
        var map = (Map)parms.target;
        var worker = def.Worker;
        const int seed = 179;
        var normal = Draw(worker, parms, seed, FirstCases.Game);
        var first = normal.picks[0];
        Expect(normal.picks.Length > 1, "need a multiple-victim incident");
        ContactTracingMod.Options.spread = 0f;
        foreach (var start in new[] { FirstCases.One, FirstCases.Random })
        {
            var paused = Draw(worker, parms, seed, start);
            Expect(paused.picks.SequenceEqual(normal.picks) && paused.next == normal.next, "paused event changed");
        }
        ContactTracingMod.Options.spread = 1f;
        var foreign = new IncidentWorker_DiseaseHuman { def = new IncidentDef {
            defName = "OtherFlu", diseaseIncident = def.diseaseIncident,
            diseaseVictimFractionRange = def.diseaseVictimFractionRange } };
        foreach (var other in new IncidentWorker[] { foreign, IncidentDef.Named("Disease_Malaria").Worker })
        {
            var off = Draw(other, parms, seed, FirstCases.Game);
            foreach (var start in new[] { FirstCases.Random, FirstCases.One })
            {
                var on = Draw(other, parms, seed, start);
                Expect(off.picks.Length > 1 && off.picks.SequenceEqual(on.picks) && off.next == on.next,
                    "changed " + other.def.defName);
            }
        }

        void Fire()
        {
            Rand.PushState(seed);
            try { Expect(worker.TryExecute(parms), "failed to fire " + def); }
            finally { Rand.PopState(); }
        }

        if (def.diseaseIncident == HediffDefOf.Plague)
        {
            var drug = first.health.AddHediff(DefDatabase<HediffDef>.GetNamed("PenoxycylineHigh"));
            Fire();
            Expect(Surveillance.On(map) == null, "blocked plague jumped to another victim");
            first.health.RemoveHediff(drug);
        }
        int before = Find.LetterStack.LettersListForReading.Count;
        Fire();
        var outbreak = Surveillance.On(map).Single();
        outbreak.Announce();
        var letter = (StandardLetter)Find.LetterStack.LettersListForReading.Single(l => l.ID == outbreak.LetterId);
        Expect(outbreak.Cases.Keys.Single() == first && outbreak.Def == def.diseaseIncident
            && letter.lookTargets.targets.Single().Thing == first && letter.Text.Resolve().Contains(first.LabelNoCountColored.Resolve())
            && Find.LetterStack.LettersListForReading.Count == before + 1
            && Trace.Restore(map, letter.ID) == outbreak.Contacts, "single traced letter for " + def);
        Log.Message($"[ContactTracing:test] {def} picked {normal.picks.Length}, one patient and one letter for {first.LabelShort}");
        first.health.RemoveHediff(outbreak.Cases[first].Illness);
        Surveillance.Tick(map);
    }

    private static void Chat(Pawn a, Pawn b, int age = 0)
    {
        var entry = new PlayLogEntry_Interaction(InteractionDefOf.Chitchat, a, b, null);
        AccessTools.Field(typeof(LogEntry), "ticksAbs").SetValue(entry, Find.TickManager.TicksAbs - age);
        Find.PlayLog.Add(entry);
    }

    // Who joins the first patient, and what the letter says about it.
    private static void CheckCompany(IncidentDef def, IncidentParms parms)
    {
        var map = (Map)parms.target;
        var people = map.mapPawns.FreeColonistsAndPrisoners.Where(p => Trace.Unprotected(p, def)).ToArray();
        Expect(people.Length >= 7, "need seven people without protection, not " + people.Length);
        Pawn a = people[0], b = people[1], stranger = people[2], old = people[3], c = people[4];
        Find.PlayLog.AllEntries.Clear();
        Chat(a, b);
        Chat(c, a);
        Chat(a, old, GenDate.TicksPerDay + 1);
        var ward = map.mapPawns.FreeColonistsSpawned.Select(p => p.GetRoom()).First(Outbreak.Shared);
        var bed = (Building_Bed)GenSpawn.Spawn(ThingMaker.MakeThing(
            DefDatabase<ThingDef>.GetNamed("DoubleBed"), ThingDefOf.WoodLog), ward.ExtentsClose.CenterCell, map);
        Pawn x = people[5], y = people[6];
        x.ownership.ClaimBedIfNonMedical(bed);
        Expect(!Trace.Near(x, y), "one bed, one owner");
        y.ownership.ClaimBedIfNonMedical(bed);
        Expect(Trace.Near(x, y) && Trace.Near(y, x) && Trace.Near(a, b) && Trace.Near(a, c) && !Trace.Near(b, c)
            && !Trace.Near(a, stranger) && !Trace.Near(a, old) && !Trace.Near(a, x), "who was near whom");

        // Seeds where a comes first and three fall ill, and where nobody was near the first.
        int three = -1, alone = 0;
        for (int seed = 0; seed < 2000; seed++)
        {
            var picks = Draw(def.Worker, parms, seed, FirstCases.Random).picks;
            Expect(picks.Skip(1).All(p => p != picks[0] && Trace.Near(picks[0], p)) && picks.Distinct().Count() == picks.Length,
                "a stranger fell ill with the first");
            if (picks[0] == a && picks.Length == 3 && three < 0) three = seed;
            if (picks[0] == stranger || picks[0] == old) { alone++; Expect(picks.Length == 1, "company for a loner"); }
        }
        Expect(three >= 0 && alone > 0, "no outbreak of three in 2000");

        void Fire(FirstCases start, params Pawn[] ill)
        {
            ContactTracingMod.Options.Start = start;
            int before = Find.LetterStack.LettersListForReading.Count;
            Rand.PushState(three);
            try { Expect(def.Worker.TryExecute(parms), "failed to fire " + def); }
            finally { Rand.PopState(); }
            Expect(Find.LetterStack.LettersListForReading.Count == before + 1, "one letter");
            var sick = map.mapPawns.FreeColonistsAndPrisoners.Where(p => p.health.hediffSet.HasHediff(def.diseaseIncident)).ToArray();
            Expect(sick.ToHashSet().SetEquals(ill), $"{sick.ToStringSafeEnumerable()} fell ill, not {ill.ToStringSafeEnumerable()}");
            if (ill.Length == 0) return;
            var outbreak = Surveillance.On(map).Single();
            outbreak.Announce();
            var letter = (StandardLetter)Find.LetterStack.LettersListForReading.Single(l => l.ID == outbreak.LetterId);
            var named = letter.Text.Resolve().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith("  - ")).ToArray();
            Expect(named.OrderBy(l => l).SequenceEqual(ill.Select(p => "  - " + p.LabelNoCountColored.Resolve()).OrderBy(l => l))
                && letter.Text.Resolve().StartsWith(ill.Length + " ")
                && letter.lookTargets.targets.Select(t => t.Thing).ToHashSet().SetEquals(ill)
                && Trace.Restore(map, letter.ID) == outbreak.Contacts, "letter for " + ill.Length + ": " + letter.Text.Resolve());
            foreach (var p in ill) p.health.RemoveHediff(outbreak.Cases[p].Illness);
            Surveillance.Tick(map);
        }

        Fire(FirstCases.Random, a, b, c);
        Fire(FirstCases.One, a);
        // Half protected. Vanilla could count them in the draw and then leave them well.
        b.health.immunity.TryAddImmunityRecord(def.diseaseIncident, def.diseaseIncident);
        b.health.immunity.GetImmunityRecord(def.diseaseIncident).immunity = 0.3f;
        Fire(FirstCases.Random, a, c);
        b.health.immunity.GetImmunityRecord(def.diseaseIncident).immunity = 0f;
        if (def.diseaseIncident == HediffDefOf.Plague)
        {
            var drug = a.health.AddHediff(DefDatabase<HediffDef>.GetNamed("PenoxycylineHigh"));
            Fire(FirstCases.Random);
            a.health.RemoveHediff(drug);
        }
        x.ownership.UnclaimBed();
        y.ownership.UnclaimBed();
        bed.Destroy();
        Log.Message($"[ContactTracing:test] {def} three near each other and one letter for {a.LabelShort}, {b.LabelShort}, " +
            $"{c.LabelShort}; strangers stayed well, {alone} without company");
        // For the comparison everybody has talked with everybody, as in a small colony.
        Find.PlayLog.AllEntries.Clear();
        var all = map.mapPawns.FreeColonistsAndPrisoners.ToArray();
        for (int i = 0; i < all.Length; i++)
            for (int j = 0; j < i; j++) Chat(all[i], all[j]);
    }

    private static void CompareOutbreaks(IncidentDef def, IncidentParms parms, int size)
    {
        var rule = Rules.Diseases[def.diseaseIncident];
        var other = new OtherWorker { def = def };
        int initial = 0, shared = 0, isolated = 0, sharedOne = 0, isolatedOne = 0, sharedRandom = 0, isolatedRandom = 0;
        int most = System.Math.Clamp(((Map)parms.target).mapPawns.ColonistsSpawnedCount / 3, 1, 3);
        Expect(most == (size == 12 ? 3 : 2), "a third of the colony");
        var counts = new int[4];
        const int runs = 500;
        for (int seed = 0; seed < runs; seed++)
        {
            var control = Draw(other, parms, seed, FirstCases.Random);
            var off = Draw(def.Worker, parms, seed, FirstCases.Game);
            var on = Draw(def.Worker, parms, seed, FirstCases.One);
            var random = Draw(def.Worker, parms, seed, FirstCases.Random);
            Expect(off.picks.SequenceEqual(control.picks) && off.next == control.next, "off changed picks or RNG");
            Expect(on.picks.Single() == off.picks[0] && random.picks[0] == off.picks[0], "changed the first pick");
            Expect(random.picks.Length <= most, "more than a third of the colony");
            if (Trace.Unprotected(random.picks[0], def)) counts[random.picks.Length]++;
            else Expect(random.picks.Length == 1, "company for a protected first pick");
            initial += off.picks.Length;
            shared += Total(off.picks.Length, false);
            sharedOne += Total(on.picks.Length, false);
            isolated += Total(off.picks.Length, true);
            isolatedOne += Total(on.picks.Length, true);
            sharedRandom += Total(random.picks.Length, false);
            isolatedRandom += Total(random.picks.Length, true);

            int Total(int start, bool care) => Simulate(rule, size, start, care, seed + 10000);
        }
        Log.Message($"[ContactTracing:test] {runs} {def.defName} size={size} initial={initial}/{runs} " +
            $"random={counts[1]}/{counts[2]}/{counts[3]} (one/two/three, at most {most}) " +
            $"shared={shared}/{sharedRandom}/{sharedOne} sickroom={isolated}/{isolatedRandom}/{isolatedOne} (totals game/random/one)");
        // Several first cases nearly fill the cap by themselves, so care hardly changes that total.
        Expect(sharedOne >= isolatedOne && sharedRandom >= isolatedRandom && shared > sharedRandom && sharedRandom > sharedOne
            && isolated > isolatedRandom && isolatedRandom > isolatedOne, "unexpected outbreak totals " + def);
        // 70, 22 and 8%, with four standard deviations of room. The seeds are fixed.
        var shares = most == 3 ? new[] { 0.7, 0.22, 0.08 } : new[] { 0.7, 0.3, 0 };
        int drawn = counts.Sum();
        for (int i = 0; i < 3; i++)
            Expect(System.Math.Abs(counts[i + 1] - drawn * shares[i]) <= 4 * System.Math.Sqrt(drawn * shares[i] * (1 - shares[i])),
                $"{counts[i + 1]} of {drawn} outbreaks with {i + 1}, not about {shares[i]:P0}");
    }

    // A contact model, not 500 played colonies. Fully susceptible adults, ordinary cleanliness.
    // Either one shared room for eight hours a night or isolation plus one masked visit per
    // patient per day. New cases start their infectious days tomorrow. All remain ill until
    // transmission stops, so initial cases over the cap stand and prevent further spread.
    private static int Simulate(Transmission rule, int size, int count, bool care, int seed)
    {
        var tuning = Rules.Tuning;
        int cap = tuning.Cap(size);
        var cases = new List<(int end, int passed)>();
        for (int i = 0; i < count; i++) cases.Add(((int)rule.days, 0));
        var cloth = DefDatabase<ThingDef>.GetNamed("Apparel_ClothMask");
        float source = care ? Masks.Reduction(cloth, true) : 0f;
        float target = care ? Masks.Reduction(cloth, false) : 0f;
        var random = new System.Random(seed);
        for (int day = 0; cases.Count < cap && day < cases[^1].end; day++)
        {
            int today = cases.Count;
            for (int i = 0; i < (care ? today : 8) && cases.Count < cap; i++)
            {
                int from = care ? i : -1;
                if (!care)
                    for (int j = 0; j < today; j++)
                        if (day < cases[j].end && (from < 0 || cases[j].passed < cases[from].passed)) from = j;
                if (from < 0 || day >= cases[from].end || cases[from].passed >= tuning.secondaryLimit) continue;
                float risk = tuning.Risk(rule, care ? Act.Tend : Act.Room, 1f, cases.Count, 0f, 10, target, source);
                if (random.NextDouble() >= risk) continue;
                cases[from] = (cases[from].end, cases[from].passed + 1);
                cases.Add((day + 1 + (int)rule.days, 0));
            }
        }
        return cases.Count;
    }
}
