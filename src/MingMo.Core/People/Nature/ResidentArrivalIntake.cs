using System;
using System.Linq;

namespace MingMo.Core.People.Nature
{
    public sealed class ArrivalIntakeWindow
    {
        public ResidentProjection Group { get; }
        public int Month { get; }
        public long ReviewRequestLimit { get; }
        public bool EntireTicketInUnassessedIntake { get; }

        internal ArrivalIntakeWindow(ResidentProjection group, int month, bool entirelyUnassessed)
        {
            Group = group;
            Month = month;
            ReviewRequestLimit = group.People;
            EntireTicketInUnassessedIntake = entirelyUnassessed;
        }
    }

    public static class ResidentArrivalIntake
    {
        // No housing or work award is implied by a physical arrival. This
        // reads and refines the ticket's existing partition without moving it.
        public static ResidentProjection OnSettlement(Batch batch, FlowPool ticket)
        {
            var arrival = PeopleNatureGroups.FromArrival(ticket);
            if (batch == null || string.IsNullOrWhiteSpace(batch.Id) || batch.Month != arrival.SettledMonth ||
                batch.SettledFlows.Count(id => id == arrival.Ticket) != 1)
                throw new ArgumentException("Arrival must reference the actual cutoff of the one settled ticket.");

            var residents = new ResidentProjection(arrival.Destination, "", arrival.Ticket, arrival.People, arrival.Slices);
            return ApplyWholeTicketLabel(residents, ArrivalEventId(batch, ticket), "custody", "arrived");
        }

        // The arriving group can express a demand for local review from its
        // own experience. A request limit is not another reservation. Host
        // assessment is only an audit label and cannot become group knowledge.
        public static ArrivalIntakeWindow AtNextCutoff(Batch settlement, FlowPool ticket,
            int decisionMonth, Fact hostPressure)
        {
            var residents = OnSettlement(settlement, ticket);
            if (decisionMonth != checked(ticket.SettledMonth + 1))
                throw new ArgumentException("This arrival view is valid at the first local cutoff only.");

            string arrival = ArrivalEventId(settlement, ticket);
            bool entireTicket = hostPressure != null && hostPressure.Topic == "group_pressure" &&
                hostPressure.Subject == ticket.Destination && hostPressure.S("region") == ticket.Destination &&
                hostPressure.N("month", -1) == decisionMonth &&
                hostPressure.N("as_of", -1) == decisionMonth &&
                hostPressure.Refs.Contains(arrival) &&
                hostPressure.N("actual_migration_in", -1) >= ticket.People &&
                hostPressure.N("newcomers_unassessed", -1) == hostPressure.N("actual_migration_in", -1);
            if (entireTicket)
                residents = ApplyWholeTicketLabel(residents, arrival, "host_assessment", "unassessed");
            return new ArrivalIntakeWindow(residents, decisionMonth, entireTicket);
        }

        private static ResidentProjection ApplyWholeTicketLabel(ResidentProjection source, string cause,
            string dimension, string label)
        {
            var view = source;
            foreach (var slice in source.Slices)
                view = PeopleNatureGroups.Refine(view, view.Revision, slice.Key, cause, dimension, label,
                    slice.People).Projection;
            return view;
        }

        private static string ArrivalEventId(Batch batch, FlowPool ticket) =>
            CommittedGroupLife.ArrivalId(batch, ticket);
    }
}
