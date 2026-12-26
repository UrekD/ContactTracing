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

public sealed class Settings : ModSettings
{
    public float spread = 1f;

    public override void ExposeData() => Scribe_Values.Look(ref spread, "ContactTracingSpread", 1f);
}

public sealed class ContactTracingMod : Mod
{
    internal static Settings Options { get; private set; }

    public ContactTracingMod(ModContentPack content) : base(content) => Options = GetSettings<Settings>();

    public override string SettingsCategory() => "Contact Tracing";

    public override void DoSettingsWindowContents(Rect inRect)
    {
        var list = new Listing_Standard();
        list.Begin(inRect);
        list.LabelDouble("ContactTracing_Spread".Translate(), Options.spread.ToStringPercent());
        Options.spread = list.Slider(Options.spread, 0f, Rules.Tuning.maxSpread);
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
        new Harmony("urekd.contacttracing").PatchAll(typeof(Rules).Assembly);
    }
}
