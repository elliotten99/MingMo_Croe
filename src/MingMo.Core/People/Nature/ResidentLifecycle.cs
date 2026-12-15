using System;

namespace MingMo.Core.People.Nature
{
    public sealed class ResidentPlacement
    {
        public string Person { get; }
        public string Household { get; }
        public string LastRegion { get; }
        public string TransitTicket { get; }
        public bool Alive { get; }
        public int LastChangedDay { get; }

        public ResidentPlacement(string person, string household, string lastRegion,
            string transitTicket, bool alive, int lastChangedDay)
        {
            if (string.IsNullOrWhiteSpace(person) || string.IsNullOrWhiteSpace(household) ||
                string.IsNullOrWhiteSpace(lastRegion) || transitTicket == null || lastChangedDay < 0)
                throw new ArgumentException("A resident placement needs identity, household and dated custody");
            Person = person;
            Household = household;
            LastRegion = lastRegion;
            TransitTicket = transitTicket;
            Alive = alive;
            LastChangedDay = lastChangedDay;
        }
    }

    public static class ResidentLifecycle
    {
        // The caller supplies receipts from the committed ledger for this
        // cutoff. The immutable result is a preview for World, not a posting.
        public static ResidentPlacement ReadOutcome(ResidentPlacement prior, int day,
            Fact committedReceipt, FlowPool committedTicket = null)
        {
            if (prior == null) throw new ArgumentNullException(nameof(prior));
            if (!prior.Alive || committedReceipt == null || day <= prior.LastChangedDay ||
                committedReceipt.N("day", -1) != day || committedReceipt.Subject != prior.Person ||
                committedReceipt.S("household") != prior.Household ||
                string.IsNullOrWhiteSpace(committedReceipt.Basis) ||
                committedReceipt.S("region") != prior.LastRegion ||
                committedReceipt.N("people") != 1)
                return prior;

            ResidentPlacement Move(string region, string journey, bool alive) =>
                new ResidentPlacement(prior.Person, prior.Household, region, journey, alive, day);

            if (committedReceipt.Topic == "resident_death_committed" &&
                committedReceipt.Refs.Exists(reference => !string.IsNullOrWhiteSpace(reference)) &&
                committedReceipt.S("ticket") == prior.TransitTicket)
                return Move(prior.LastRegion, "", false);

            if (committedTicket == null || committedTicket.Kind != "migration" ||
                committedTicket.People < 1 || committedTicket.Origin != prior.LastRegion ||
                string.IsNullOrWhiteSpace(committedTicket.Id) ||
                string.IsNullOrWhiteSpace(committedTicket.Destination) ||
                committedTicket.Destination == committedTicket.Origin ||
                committedTicket.Id != committedReceipt.S("ticket") ||
                !committedReceipt.Refs.Contains(committedTicket.Id) ||
                committedTicket.Destination != committedReceipt.S("destination"))
                return prior;

            if (committedReceipt.Topic == "resident_departure_committed" &&
                prior.TransitTicket.Length == 0 && committedTicket.Status == "in_transit" &&
                committedTicket.SettledMonth == 0)
                return Move(prior.LastRegion, committedTicket.Id, true);

            if (committedReceipt.Topic == "resident_arrival_committed" &&
                prior.TransitTicket == committedTicket.Id && committedTicket.Status == "settled" &&
                committedTicket.SettledMonth > committedTicket.StartMonth)
                return Move(committedTicket.Destination, "", true);

            return prior;
        }
    }
}
