using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ContactTracing;

// A sparse list of (portion index, hediff ID, cook mask) triples. The unmarked portions
// in a mixed stack stay clean. Splitting and eating take from the front.
[HarmonyPatch]
internal sealed class Meals : ThingComp
{
    private const int Width = 3;
    private List<int> portions;

    public override void Notify_RecipeProduced(Pawn pawn)
    {
        if (!Surveillance.Enabled || pawn == null) return;
        var list = Surveillance.On(pawn.Map);
        if (list == null || !Outbreak.Indoors(pawn.GetRoom())) return;
        foreach (var o in list)
        {
            if (!o.Cases.TryGetValue(pawn, out var c) || !c.Infectious(o.Rule)) continue;
            portions ??= new();
            int mask = System.BitConverter.SingleToInt32Bits(Masks.Protection(pawn, true));
            for (int i = 0; i < parent.stackCount; i++)
            {
                portions.Add(i);
                portions.Add(c.Illness.loadID);
                portions.Add(mask);
            }
        }
    }

    internal static void Transfer(List<int> source, List<int> destination, int count, int offset)
    {
        for (int i = source.Count - Width; i >= 0; i -= Width)
        {
            if (source[i] >= count) source[i] -= count;
            else
            {
                destination.Add(offset + source[i]);
                destination.Add(source[i + 1]);
                destination.Add(source[i + 2]);
                source.RemoveRange(i, Width);
            }
        }
    }

    // Marks follow a meal even while the cook is travelling. A returning cook
    // must still have the very same infection for any portion to count.
    public override void PostSplitOff(Thing piece)
    {
        if (portions == null || piece == parent) return;
        Transfer(portions, piece.TryGetComp<Meals>().portions ??= new(), piece.stackCount, 0);
        if (portions.Count == 0) portions = null;
    }

    public override void PreAbsorbStack(Thing otherStack, int count)
    {
        if (count <= 0 || otherStack.TryGetComp<Meals>() is not { portions: { } source } other) return;
        Transfer(source, portions ??= new(), count, parent.stackCount);
        if (source.Count == 0) other.portions = null;
    }

    // Ingested reaches this point after rejecting invalid food and before it splits or destroys the stack.
    [HarmonyPostfix, HarmonyPatch(typeof(Thing), "IngestedCalculateAmounts")]
    private static void Eaten(Thing __instance, Pawn ingester, int numTaken)
    {
        if (!Surveillance.Enabled) return;
        // FinalizeIngest still has the food in the feeder's hands here, even
        // when they picked it up before the first case appeared.
        if (__instance.ParentHolder is Pawn_CarryTracker hands
            && hands.pawn.jobs?.curDriver is JobDriver_FoodFeedPatient feed && feed.job.targetB.Pawn == ingester)
            Acts.Contact(hands.pawn, ingester, Act.Feed);
        if (__instance.TryGetComp<Meals>()?.portions is not { } portions) return;
        var list = Surveillance.On(ingester.Map);
        var room = ingester.GetRoom();
        if (list == null || !Outbreak.Indoors(room)) return;
        // One piece or a handful: trace every cook, but roll only the highest chance of each disease.
        foreach (var o in list)
        {
            (Case cook, float mask, float chance) best = default;
            for (int i = 0; i < portions.Count; i += Width)
            {
                if (portions[i] >= numTaken || !o.ById.TryGetValue(portions[i + 1], out var c)) continue;
                float mask = System.BitConverter.Int32BitsToSingle(portions[i + 2]);
                if (c == best.cook && mask >= best.mask || !o.RecordContact(c, ingester, Act.Meal)) continue;
                float chance = o.Chance(c, ingester, Act.Meal, room, cookProtection: mask);
                if (best.cook == null || chance > best.chance) best = (c, mask, chance);
            }
            if (best.cook != null) o.Roll(best.cook, ingester, Act.Meal, best.chance);
        }
    }

    public override void PostExposeData()
    {
        if (Scribe.mode == LoadSaveMode.LoadingVars || (Scribe.mode == LoadSaveMode.Saving && portions != null))
            Scribe_Collections.Look(ref portions, "ContactTracingPortions", LookMode.Value);
    }
}
