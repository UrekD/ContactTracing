using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ContactTracing;

// An empty extension uses the matching row in ContactTracing_Rules. Other mods
// can put the same fields directly on their own hediff's extension.
public sealed class Transmission : DefModExtension
{
    public IncidentDef incident;
    public float chance, days;
    public bool beforeSymptoms;
}

internal enum Act { Talk, Tend, Surgery, Feed, Carry, Bed, Meal, Room }

public sealed class TuningDef : Def
{
    public List<Transmission> diseases;
    public List<StatDef> gearStats;
    public float helmetProtection;
    public float talk, tend, surgery, feed, carry, bed, meal, room;
    public float cleanlinessWeight, maxSkillReduction, extraCaseWeight, maxSpread;
    public int roomCells, secondaryLimit, colonistsPerCase, immuneDays, traceDays;

    internal float Weight(Act act) => act switch
    {
        Act.Talk => talk, Act.Tend => tend, Act.Surgery => surgery, Act.Feed => feed,
        Act.Carry => carry, Act.Bed => bed, Act.Meal => meal, Act.Room => room,
        _ => 0f
    };

    internal int Cap(int colonists)
    {
        int share = colonists / Mathf.Max(1, colonistsPerCase);
        // Let one case spread once in a starting trio. Leave at least one well.
        return colonists >= 3 ? Mathf.Max(2, share) : share;
    }

    internal float Risk(Transmission illness, Act act, float spread, int cases, float cleanliness,
        int skill, float protection, float sourceProtection = 0f)
    {
        float chance = illness.chance * Weight(act) * Mathf.Clamp(spread, 0f, maxSpread);
        chance /= 1f + Mathf.Max(0, cases - 1) * extraCaseWeight;
        chance /= 1f + Mathf.Max(0f, cleanliness) * cleanlinessWeight;
        if (act == Act.Tend)
            chance *= 1f - maxSkillReduction * skill / SkillRecord.MaxLevel;
        return Mathf.Clamp01(chance * (1f - Mathf.Clamp01(protection)) * (1f - Mathf.Clamp01(sourceProtection)));
    }
}

internal enum FirstCases { One, Random, Game }

public sealed class Settings : ModSettings
{
    public float spread = 1f;
    public bool lines = true;

    // Close contact is the only mode in 0.2. Keep the live 'everything'
    // selector from the two-mode branch at merge. Each mode remembers its choice.
    private bool everything => false;
    private FirstCases startClose = FirstCases.Random, startEverything = FirstCases.Random;
    internal ref FirstCases Start => ref (everything ? ref startEverything : ref startClose);
    internal (float, FirstCases, FirstCases, bool) Values => (spread, startClose, startEverything, lines);

    public override void ExposeData()
    {
        Scribe_Values.Look(ref spread, "ContactTracingSpread", 1f);
        Scribe_Values.Look(ref lines, "ContactTracingLines", true);
        Scribe_Values.Look(ref startClose, "ContactTracingStart", Before("ContactTracingOnePatient"));
        Scribe_Values.Look(ref startEverything, "ContactTracingStartEverything", Before("ContactTracingOnePatientEverything"));
    }

    // Until 0.2.0-rc7 this was a switch. The game writes only values that differ from their
    // default, so a switch left at its default is not in the file and gets the new default.
    private static FirstCases Before(string key)
    {
        bool? one = null;
        if (Scribe.mode == LoadSaveMode.LoadingVars) Scribe_Values.Look(ref one, key);
        return one switch { true => FirstCases.One, false => FirstCases.Game, null => FirstCases.Random };
    }
}

public sealed class ContactTracingMod : Mod
{
    internal static Settings Options { get; private set; }
    private (float, FirstCases, FirstCases, bool) written;

    public ContactTracingMod(ModContentPack content) : base(content)
    {
        Options = GetSettings<Settings>();
        written = Options.Values;
    }

    // The game writes whenever the window closes. Without a change there is nothing to write.
    public override void WriteSettings()
    {
        var now = GetSettings<Settings>().Values;
        if (now == written) return;
        written = now;
        base.WriteSettings();
    }

    // The demonstration plays with its own copy. What it changes never reaches the settings file.
    internal static void Use(Settings demo) =>
        Options = demo ?? LoadedModManager.GetMod<ContactTracingMod>().GetSettings<Settings>();

    public override string SettingsCategory() => "Contact Tracing";

    public override void DoSettingsWindowContents(Rect inRect)
    {
        var list = new Listing_Standard();
        list.Begin(inRect);
        list.LabelDouble("ContactTracing_Spread".Translate(), Options.spread.ToStringPercent());
        Options.spread = list.Slider(Options.spread, 0f, Rules.Tuning.maxSpread);
        list.Label("ContactTracing_Start".Translate(), tooltip: "ContactTracing_StartTip".Translate());
        foreach (var choice in System.Enum.GetValues<FirstCases>())
            if (list.RadioButton(("ContactTracing_Start" + choice).Translate(), Options.Start == choice, 12f,
                    ("ContactTracing_Start" + choice + "Tip").Translate())) Options.Start = choice;
        list.Gap();
        list.CheckboxLabeled("ContactTracing_Lines".Translate(), ref Options.lines,
            "ContactTracing_LinesTip".Translate(Rules.Tuning.traceDays, Lines.Most));
        list.Gap();
        if (Demo.Running != null) list.Label("ContactTracing_DemoSettings".Translate());
        else if (Current.ProgramState != ProgramState.Entry) list.Label("ContactTracing_DemoFromMenu".Translate());
        else if (list.ButtonText("ContactTracing_DemoStart".Translate(), widthPct: 0.5f)) Demo.Start();
        list.End();
    }
}

[StaticConstructorOnStartup]
internal static class Rules
{
    internal static readonly TuningDef Tuning = DefDatabase<TuningDef>.GetNamed("ContactTracing_Rules");
    internal static readonly Dictionary<HediffDef, Transmission> Diseases = new();

    static Rules()
    {
        foreach (var def in DefDatabase<HediffDef>.AllDefs)
        {
            var ext = def.GetModExtension<Transmission>();
            if (ext == null) continue;
            var rule = ext.incident != null ? ext : Tuning.diseases.Find(d => d.incident?.diseaseIncident == def);
            if (rule?.incident?.diseaseIncident != def || !rule.incident.diseasePartsToAffect.NullOrEmpty()
                || !typeof(HediffWithComps).IsAssignableFrom(def.hediffClass)
                || rule.chance <= 0f || rule.days <= 0f)
            {
                Log.Error("[ContactTracing] Expected a whole-body HediffWithComps, disease incident, chance and days for " + def.defName);
                continue;
            }
            Diseases.Add(def, rule);
            def.comps ??= new();
            def.comps.Add(new HediffCompProperties { compClass = typeof(Case) });
        }
        foreach (var def in DefDatabase<ThingDef>.AllDefs)
        {
            if (def.ingestible?.IsMeal == true && typeof(ThingWithComps).IsAssignableFrom(def.thingClass))
                def.comps.Add(new CompProperties(typeof(Meals)));
        }
        new Harmony("urekd.contacttracing").PatchAllUncategorized(typeof(Rules).Assembly);
    }
}
