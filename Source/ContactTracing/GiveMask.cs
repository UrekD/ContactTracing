using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace ContactTracing;

public sealed class FloatMenuOptionProvider_GiveMask : FloatMenuOptionProvider
{
    protected override bool Drafted => true;
    protected override bool Undrafted => true;
    protected override bool Multiselect => false;
    protected override bool RequiresManipulation => true;

    protected override FloatMenuOption GetSingleOptionFor(Pawn clickedPawn, FloatMenuContext context) =>
        GiveMask.Option(context.FirstSelectedPawn, clickedPawn);
}

[HarmonyPatch]
internal static class GiveMask
{
    // Only actual masks from storage. A helmet's incidental protection counts
    // when worn but never makes it a gift. Prefer the ordinary cloth mask.
    private static readonly List<ThingDef> masks = DefDatabase<ThingDef>.AllDefsListForReading
        .Where(d => d.IsApparel && d.GetModExtension<Mask>() is { wearer: > 0f } or { others: > 0f })
        .OrderBy(d => d == Masks.cloth ? 0 : 1).ToList();

    internal static bool Guest(Pawn p)
    {
        if (p.IsPrisonerOfColony) return p.guest.PrisonerIsSecure;
        if (p.IsSlaveOfColony) return p.guest.SlaveIsSecure;
        if (p.HostileTo(Faction.OfPlayer) || p.IsPrisoner || p.IsSlave) return false;
        var job = p.GetLord()?.LordJob;
        return p.HostFaction == Faction.OfPlayer || p.IsQuestLodger()
            || job is LordJob_VisitColony or LordJob_TradeWithColony || Visits.Hospitality(job);
    }

    private static bool Recipient(Pawn p, bool includeColonists) =>
        Outbreak.Person(p) && p.Spawned && p.apparel != null && !p.InAggroMentalState
        && !(p.IsMutant && p.mutant.Def.disableApparel)
        && (Guest(p) || (includeColonists && p.IsFreeNonSlaveColonist))
        && Masks.Protection(p, false) == 0f && Masks.Protection(p, true) == 0f;

    private static bool Fits(Pawn p, Apparel mask) =>
        !mask.WornByCorpse && !mask.IsBurning() && mask.PawnCanWear(p)
        && EquipmentUtility.CanEquip(mask, p) && ApparelUtility.HasPartsToWear(p, mask.def)
        && p.apparel.CanWearWithoutDroppingAnything(mask.def)
        && (p.Faction != Faction.OfPlayer || p.outfits == null || p.outfits.CurrentApparelPolicy?.filter.Allows(mask) == true)
        && (mask.Stuff != ThingDefOf.Human.race.leatherDef || p.Ideo?.LikesHumanLeatherApparel == true);

    private static bool Giver(Pawn p) => p.IsFreeNonSlaveColonist && p.IsColonistPlayerControlled
        && !p.IsQuestLodger() && !p.Downed && p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation);

    private static bool Assigned(Pawn p) => p.workSettings is { Initialized: true } work
        && (work.WorkIsActive(WorkTypeDefOf.Doctor) || work.WorkIsActive(WorkTypeDefOf.Warden));

    private static bool Automatic(Pawn p) => Masks.Guests(p.Map) && Surveillance.On(p.Map) is { Count: > 0 }
        && !p.Drafted && Assigned(p);

    private static bool Pending(Pawn p)
    {
        bool For(Job job) => job?.def == JobDefOf.HaulToCell && job.targetC.Thing == p;
        foreach (var worker in p.Map.mapPawns.FreeColonistsSpawned)
        {
            if (For(worker.CurJob)) return true;
            foreach (var next in worker.jobs.jobQueue)
                if (For(next.job)) return true;
        }
        return false;
    }

    internal static Apparel FindMask(Pawn giver, Pawn p)
    {
        if (!Recipient(p, true) || !Giver(giver) || p.Map != giver.Map || Pending(p)
            || p.IsForbidden(giver) || !giver.CanReserve(p.Position) || !giver.CanReach(p, PathEndMode.Touch, Danger.Some)) return null;
        var map = giver.Map;
        foreach (var def in masks)
        {
            Apparel best = null;
            int distance = int.MaxValue;
            foreach (Apparel item in map.listerThings.ThingsOfDef(def))
            {
                int d = item.Position.DistanceToSquared(giver.Position);
                if (d >= distance || !item.IsInAnyStorage() || item.IsForbidden(giver)
                    || map.reservationManager.IsReserved(item) || !Fits(p, item)
                    || !giver.CanReserveAndReach(item, PathEndMode.ClosestTouch, Danger.Some)) continue;
                best = item;
                distance = d;
            }
            if (best != null) return best;
        }
        return null;
    }

    // Haul to the recipient's cell. The normal Core driver reserves both
    // stock and destination without claiming a patient a doctor may need.
    // C adds a moving recipient. On removal a plain haul remains, with the
    // same walk and pickup indices. ForceTargetWear can strip the recipient.
    internal static Job Delivery(Apparel item, Pawn p)
    {
        var job = JobMaker.MakeJob(JobDefOf.HaulToCell, item, p.Position, p);
        job.haulMode = HaulMode.ToCellNonStorage;
        job.count = 1;
        return job;
    }

    private static bool Gift(Job job) => job.def == JobDefOf.HaulToCell && job.haulMode == HaulMode.ToCellNonStorage
        && job.targetC.Pawn != null && job.targetA.Thing is Apparel mask && masks.Contains(mask.def);

    [HarmonyPostfix, HarmonyPatch(typeof(JobDriver_HaulToCell), nameof(JobDriver_HaulToCell.GetReport))]
    private static void Report(JobDriver_HaulToCell __instance, ref string __result)
    {
        if (Gift(__instance.job))
            __result = "ContactTracing_Delivering".Translate(__instance.job.targetC.Pawn.LabelShort);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(JobDriver_HaulToCell), "MakeNewToils")]
    private static void Handoff(JobDriver_HaulToCell __instance, ref IEnumerable<Toil> __result)
    {
        var job = __instance.job;
        if (Gift(job)) __result = Deliver(__result, __instance, job.targetC.Pawn, (Apparel)job.targetA.Thing);
    }

    private static IEnumerable<Toil> Deliver(IEnumerable<Toil> haul, JobDriver driver, Pawn p, Apparel item)
    {
        var giver = driver.pawn;
        driver.AddFailCondition(() => !p.Spawned || p.Map != giver.Map || !Giver(giver)
            || (!driver.job.playerForced && !Automatic(giver)) || item.Destroyed
            || (item.Spawned && (!item.IsInAnyStorage() || item.IsForbidden(giver))));
        foreach (var toil in haul)
        {
            if (toil.debugName != nameof(Toils_Haul.CarryHauledThingToCell))
            {
                yield return toil;
                continue;
            }
            // Follow them even if they have moved since the order.
            toil.initAction = () =>
            {
                if (giver == p) driver.ReadyForNextToil();
                else giver.pather.StartPath(p, PathEndMode.Touch);
            };
            yield return toil;
            break;
        }
        yield return Toils_General.Do(() =>
        {
            if (giver.carryTracker.CarriedThing != item || (p != giver && !giver.CanReachImmediate(p, PathEndMode.Touch))
                || p.IsForbidden(giver) || !Recipient(p, driver.job.playerForced) || !Fits(p, item))
            {
                driver.EndJobWith(JobCondition.Incompletable);
                return;
            }
            giver.carryTracker.innerContainer.Remove(item);
            p.apparel.Wear(item);
        });
    }

    // Normal work only. Emergency jobs and the need to eat or sleep come first.
    [HarmonyPrefix, HarmonyPatch(typeof(JobGiver_Work), nameof(JobGiver_Work.TryIssueJobPackage))]
    private static bool Offer(JobGiver_Work __instance, Pawn pawn, ref ThinkResult __result)
    {
        if (__instance.emergency || pawn.Map == null || !Automatic(pawn) || !Giver(pawn)) return true;
        if (!masks.Exists(def => pawn.Map.listerThings.ThingsOfDef(def).Count != 0)) return true;
        foreach (var p in pawn.Map.mapPawns.AllHumanlikeSpawned)
        {
            if (!Recipient(p, false) || FindMask(pawn, p) is not Apparel mask) continue;
            __result = new ThinkResult(Delivery(mask, p), __instance, JobTag.MiscWork);
            return false;
        }
        return true;
    }

    internal static FloatMenuOption Option(Pawn giver, Pawn p)
    {
        if (!Giver(giver) || !Outbreak.Person(p) || !Guest(p)) return null;
        string label = "ContactTracing_Give".Translate();
        if (FindMask(giver, p) == null)
            return new FloatMenuOption(label + " (" + "ContactTracing_Unavailable".Translate() + ")", null);
        return new FloatMenuOption(label, () =>
        {
            if (FindMask(giver, p) is Apparel item && Guest(p))
                giver.jobs.TryTakeOrderedJob(Delivery(item, p));
            else Messages.Message("ContactTracing_Unavailable".Translate(), p, MessageTypeDefOf.RejectInput);
        });
    }

    internal static int OrderSelected(List<Pawn> selected)
    {
        if (selected.Count == 0 || !selected[0].Spawned) return 0;
        int count = 0;
        var helpers = selected[0].Map.mapPawns.FreeColonistsSpawned
            .Where(p => Giver(p) && !p.Drafted && p.Awake() && !p.InBed())
            .OrderByDescending(Assigned).ToList();
        foreach (var p in selected)
        {
            for (int i = 0; i < helpers.Count; i++)
            {
                var helper = helpers[(count + i) % helpers.Count];
                if (FindMask(helper, p) is not Apparel mask) continue;
                if (!helper.jobs.TryTakeOrderedJob(Delivery(mask, p), requestQueueing: true)) continue;
                count++;
                break;
            }
        }
        return count;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
    private static IEnumerable<Gizmo> Commands(IEnumerable<Gizmo> __result, Pawn __instance)
    {
        foreach (var gizmo in __result) yield return gizmo;
        var p = __instance;
        if (!p.Spawned || !Outbreak.Person(p)) yield break;
        var selected = Find.Selector.SelectedPawns;
        if (selected.Count == 0 || p != selected[0]) yield break;
        var outbreaks = Surveillance.On(p.Map);
        if (selected.Any(q => Outbreak.Person(q) && (Guest(q)
            || outbreaks?.Exists(o => o.Contacts.Recent(q.thingIDNumber, Find.TickManager.TicksGame)) == true)))
            yield return new Command_Action
            {
                defaultLabel = "ContactTracing_Give".Translate(),
                defaultDesc = "ContactTracing_GiveTip".Translate(),
                icon = Masks.cloth.uiIcon,
                action = () =>
                {
                    var people = Find.Selector.SelectedPawns.ToList();
                    int n = OrderSelected(people);
                    Messages.Message("ContactTracing_Ordered".Translate(n, people.Count),
                        n > 0 ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, historical: false);
                }
            };
        if (outbreaks is { Count: > 0 } && selected.Count == 1 && Visits.Command(p) is Command command)
            yield return command;
    }
}
