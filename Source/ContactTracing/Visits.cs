using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace ContactTracing;

internal static class Visits
{
    internal static bool Hospitality(LordJob job) => job?.GetType().FullName == "Hospitality.LordJob_VisitColony";

    // Match only live visitor transitions. Never replace a lord, change its
    // membership or issue exit jobs to individual pawns.
    private static Action Departure(Lord lord)
    {
        if (lord == null || lord.faction == null || lord.faction.HostileTo(Faction.OfPlayer)
            || !lord.questTags.NullOrEmpty() || !lord.inSignalLeave.NullOrEmpty()) return null;
        if (lord.LordJob?.GetType() == typeof(LordJob_VisitColony) && lord.CurLordToil is LordToil_DefendPoint)
        {
            var exit = ((LordJob_VisitColony)lord.LordJob).exitSubgraph.StartingToil;
            var end = lord.Graph.transitions.Find(t => t.target == exit && t.sources.Contains(lord.CurLordToil)
                && t.triggers.Exists(trigger => trigger is Trigger_TicksPassed));
            if (end != null) return () => end.Execute(lord);
        }
        if (!Hospitality(lord.LordJob) || !lord.Graph.transitions.Exists(t => t.sources.Contains(lord.CurLordToil)
            && t.triggers.Exists(trigger => trigger.GetType().FullName == "Hospitality.Trigger_SentAway"))) return null;

        // The same callback as the Guest tab. Hospitality sets sentAway on the
        // group and computes its own visit score, goodwill and next visit.
        var tab = lord.LordJob.GetType().Assembly.GetType("Hospitality.ITab_Pawn_Guest");
        var send = tab?.GetMethod("SendHome", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public,
            null, new[] { typeof(Lord) }, null);
        return send?.ReturnType == typeof(void) ? () => send.Invoke(null, new object[] { lord }) : null;
    }

    internal static Command_Action Command(Pawn guest)
    {
        var lord = guest.GetLord();
        if (Surveillance.On(guest.Map) is not { Count: > 0 } || Departure(lord) == null) return null;
        return new Command_Action
        {
            defaultLabel = "ContactTracing_Leave".Translate(),
            defaultDesc = "ContactTracing_LeaveTip".Translate(),
            icon = lord.faction.def.FactionIcon,
            action = () =>
            {
                if (Question(guest) is Dialog_MessageBox dialog) Find.WindowStack.Add(dialog);
            }
        };
    }

    internal static (int ill, int exposed) Count(Lord lord, List<Outbreak> outbreaks)
    {
        int ill = 0, exposed = 0;
        foreach (var p in lord.ownedPawns)
        {
            if (!Outbreak.Person(p)) continue;
            if (outbreaks.Exists(o => o.Cases.TryGetValue(p, out var c) && c.Illness.Visible)) ill++;
            else if (outbreaks.Exists(o => o.Contacts.Recent(p.thingIDNumber, Find.TickManager.TicksGame))) exposed++;
        }
        return (ill, exposed);
    }

    internal static bool Together(Lord lord)
    {
        if (lord.ownedPawns.Any(p => !p.Spawned || p.Map != lord.Map || p.Downed || p.InMentalState
            || !p.health.capacities.CapableOf(PawnCapacityDefOf.Moving))) return false;
        // A downing can remove a member from ownedPawns before rescue. Like
        // vanilla's wounded-guest search, err on the side of their faction.
        return !lord.Map.mapPawns.AllPawns.Any(p => p.Faction == lord.faction && Outbreak.Person(p)
            && !p.IsPrisoner && !p.IsSlave && p.Downed && p.GetLord() == null);
    }

    internal static Dialog_MessageBox Question(Pawn guest)
    {
        var lord = guest.GetLord();
        if (Surveillance.On(guest.Map) is not { Count: > 0 } list || Departure(lord) == null) return null;
        var party = lord.ownedPawns.ToArray();
        var counts = Count(lord, list);
        TaggedString text = "ContactTracing_Party".Translate(lord.faction.Name, party.Count(Outbreak.Person),
            counts.ill, counts.exposed);
        string title = "ContactTracing_Leave".Translate();
        if (!Together(lord))
            return new Dialog_MessageBox(text + "\n\n" + "ContactTracing_Wait".Translate(), title: title);
        bool hospitality = Hospitality(lord.LordJob);
        if (hospitality) text += "\n\n" + "ContactTracing_Goodwill".Translate() + "\n"
            + "SendAwayQuestion".Translate(lord.faction.Named("FACTION"));
        text += "\n\n" + "ContactTracing_Stay".Translate();
        return new Dialog_MessageBox(text, hospitality ? "SendAway".Translate() : title, () =>
        {
            if (guest.GetLord() == lord && Surveillance.On(guest.Map) is { Count: > 0 } current
                && party.SequenceEqual(lord.ownedPawns) && Together(lord) && Count(lord, current) == counts
                && Departure(lord) is Action depart) depart();
            else Messages.Message("ContactTracing_Changed".Translate(), MessageTypeDefOf.RejectInput);
        }, "ContactTracing_Keep".Translate(), title: title);
    }
}
