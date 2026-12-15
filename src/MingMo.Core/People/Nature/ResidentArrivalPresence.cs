using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace MingMo.Core.People.Nature
{
    public sealed class ResidentArrivalJointPresence
    {
        public string Region { get; }
        public string Cutoff { get; }
        public int AtMonth { get; }
        public long Lower { get; }
        public long Upper { get; }
        public IReadOnlyDictionary<string,ResidentArrivalPresence> Members { get; }

        internal ResidentArrivalJointPresence(ResidentArrivalPresence first, long lower, long upper,
            IReadOnlyDictionary<string,ResidentArrivalPresence> members)
        {
            Region = first.Region;
            Cutoff = first.Cutoff;
            AtMonth = first.AtMonth;
            Lower = lower;
            Upper = upper;
            Members = members;
        }
    }

    public sealed class ResidentArrivalPresence
    {
        public string Group { get; }
        public string Ticket { get; }
        public string Region { get; }
        public int AtMonth { get; }
        public string Cutoff { get; }
        public int CutoffDay { get; }
        public int VerifiedDay { get; }
        public long HistoricalArrivals { get; }
        public long Lower { get; }
        public long Upper { get; }
        public long DirectedDepartures { get; }
        public IReadOnlyDictionary<string,long> HistoricalQualification { get; }

        private ResidentArrivalPresence(string group, ResidentProjection source, int month, string cutoff, int cutoffDay,
            long lower, long upper, long directed)
        {
            Group = group;
            Ticket = source.CensusOrFlow;
            Region = source.Region;
            AtMonth = month;
            Cutoff = cutoff;
            CutoffDay = cutoffDay;
            VerifiedDay = cutoffDay;
            HistoricalArrivals = source.People;
            Lower = lower;
            Upper = upper;
            DirectedDepartures = directed;
            HistoricalQualification = new ReadOnlyDictionary<string,long>(
                source.Slices.ToDictionary(slice => slice.Labels["qualification"], slice => slice.People, StringComparer.Ordinal));
        }

        private ResidentArrivalPresence(ResidentArrivalPresence original, int day, long lower, long upper)
        {
            Group = original.Group;
            Ticket = original.Ticket;
            Region = original.Region;
            AtMonth = original.AtMonth;
            Cutoff = original.Cutoff;
            CutoffDay = original.CutoffDay;
            VerifiedDay = day;
            HistoricalArrivals = original.HistoricalArrivals;
            Lower = lower;
            Upper = upper;
            DirectedDepartures = original.DirectedDepartures;
            HistoricalQualification = original.HistoricalQualification;
        }

        // Read the completed World, never the pending P1 projection. Ration
        // posting witnesses completion at this location, not group membership.
        // The batch remains the authority for the historical ticket and its
        // original dates. Current counters only tighten the presence bounds.
        public static ResidentArrivalPresence ReadClosedDay(WorldState closed, string ticketId,
            int expectedDay, string expectedBatchId)
        {
            if (closed == null || expectedDay <= 0 || closed.Day != expectedDay ||
                string.IsNullOrWhiteSpace(expectedBatchId) || string.IsNullOrWhiteSpace(ticketId) ||
                closed.Month <= 0 || !closed.Batches.TryGetValue(closed.Month, out var batch) ||
                batch.Id != expectedBatchId || batch.Month != closed.Month ||
                batch.CutoffExclusive != 30L * batch.Month || expectedDay < batch.CutoffExclusive ||
                expectedDay - batch.CutoffExclusive >= 30 || !batch.Facts.ContainsKey("environment") ||
                !closed.FlowPools.TryGetValue(ticketId, out var ticket) || ticket.Id != ticketId ||
                ticket.Kind != "migration" || ticket.Status != "settled" ||
                !batch.OpeningBalances.TryGetValue(ticket.Destination, out var start) ||
                !batch.Regions.ContainsKey(ticket.Destination) ||
                !closed.Accounts.TryGetValue(ticket.Destination, out var current) ||
                current.Id != ticket.Destination || current.N("daily_household_day") != expectedDay ||
                current.N("daily_household_consumed", -1) < 0 ||
                current.N("daily_household_need", -1) < current.N("daily_household_consumed") ||
                start.People < 0 || start.Deaths < 0 || start.MigrationOut < 0 || start.Births < 0 ||
                start.MigrationIn < 0 || current.People < 0)
                return null;

            var movement = CacheMovement(closed);
            var original = Read(closed, ticketId, closed.Month, movement);
            if (original == null) return null;
            var life = movement(batch, original.Region);
            checked
            {
                long people = start.People + life.N("births") - life.N("deaths") - life.N("migration_out") + life.N("migration_in");
                long births = start.Births + life.N("births"), arrivals = start.MigrationIn + life.N("migration_in");
                long deaths = start.Deaths + life.N("deaths"), departures = start.MigrationOut + life.N("migration_out");
                if (people < original.Lower || current.Births < births || current.MigrationIn < arrivals ||
                    current.Deaths < deaths || current.MigrationOut < departures) return null;
                long added = (current.Births - births) + (current.MigrationIn - arrivals);
                long exited = (current.Deaths - deaths) + (current.MigrationOut - departures);
                if (people + added - exited != current.People ||
                    (expectedDay == batch.CutoffExclusive && (added != 0 || exited != 0))) return null;

                // No individual attribution between cutoffs. Neither births
                // nor inward movement can refill an earlier arrival cohort.
                long lower = Math.Max(0, original.Lower - exited);
                long upper = Math.Min(original.Upper, current.People);
                return lower <= upper ? new ResidentArrivalPresence(original, expectedDay, lower, upper) : null;
            }
        }

        public const string ArrivalGroupTopic = "resident_arrival_group";
        public const string DirectedDepartureTopic = "resident_arrival_group_departure_attributed";

        // Read only through a committed month. Distinct arrival tickets are
        // not a mutually exclusive current census: a person may travel again.
        public static ResidentArrivalPresence Read(WorldState state, string arrivalTicket, int throughMonth) =>
            ReadMany(state, new[] { arrivalTicket }, throughMonth).Values.SingleOrDefault();

        public static IReadOnlyDictionary<string,ResidentArrivalPresence> ReadMany(WorldState state,
            IEnumerable<string> arrivalTickets, int throughMonth) =>
            ReadMany(state, arrivalTickets, throughMonth, CacheMovement(state));

        // Only tickets physically settled at the same destination and cutoff
        // establish a disjoint incoming partition. Joint bounds never assign
        // a particular person, reserve a service, or confer a qualification.
        public static ResidentArrivalJointPresence ReadJoint(WorldState state, IEnumerable<string> arrivalTickets,
            int throughMonth)
        {
            if (arrivalTickets == null) throw new ArgumentNullException(nameof(arrivalTickets));
            var tickets = arrivalTickets.Distinct(StringComparer.Ordinal).ToArray();
            var movement = CacheMovement(state);
            var members = ReadMany(state, tickets, throughMonth, movement);
            if (members.Count == 0 || members.Count != tickets.Length) return null;
            var first = members.Values.First();
            int arrived = state.FlowPools[first.Ticket].SettledMonth;
            if (members.Values.Any(member => member.Region != first.Region ||
                state.FlowPools[member.Ticket].SettledMonth != arrived))
                return null;

            var arrivals = state.Batches[arrived].Facts[ArrivalGroupTopic].ToDictionary(f => f.S("ticket"), StringComparer.Ordinal);
            LandingBounds(state, state.Batches[arrived], first.Region, tickets, out long lower, out long upper);
            for (int month = arrived; month < throughMonth;)
            {
                var cutoff = state.Batches[++month];
                long known = members.Values.Sum(member =>
                    TargetedExits(cutoff, first.Region, arrivals[member.Ticket], state.FlowPools));
                AdvanceBounds(cutoff, first.Region, movement(cutoff, first.Region), known, ref lower, ref upper);
            }
            lower = Math.Max(lower, members.Values.Sum(member => member.Lower));
            upper = Math.Min(upper, members.Values.Sum(member => member.Upper));
            if (lower > upper) throw new ArgumentException("The joint count contradicts the disjoint individual bounds.");
            return new ResidentArrivalJointPresence(first, lower, upper, members);
        }

        private static IReadOnlyDictionary<string,ResidentArrivalPresence> ReadMany(WorldState state,
            IEnumerable<string> arrivalTickets, int throughMonth, Func<Batch,string,Fact> movement)
        {
            if (arrivalTickets == null) throw new ArgumentNullException(nameof(arrivalTickets));
            var results = new SortedDictionary<string,ResidentArrivalPresence>(StringComparer.Ordinal);
            foreach (string ticket in arrivalTickets.Distinct(StringComparer.Ordinal))
            {
                var bounds = Read(state, ticket, throughMonth, movement);
                if (bounds != null) results.Add(ticket, bounds);
            }
            return new ReadOnlyDictionary<string,ResidentArrivalPresence>(results);
        }

        private static Func<Batch,string,Fact> CacheMovement(WorldState state)
        {
            var months = new Dictionary<int,Dictionary<string,Fact>>();
            return (cutoff, region) =>
            {
                if (!months.TryGetValue(cutoff.Month, out var local))
                {
                    local = CommittedGroupLife.ForEnvironment(cutoff, state.FlowPools)
                        .ToDictionary(row => row.Subject, StringComparer.Ordinal);
                    months.Add(cutoff.Month, local);
                }
                return local[region];
            };
        }

        private static ResidentArrivalPresence Read(WorldState state, string arrivalTicket, int throughMonth,
            Func<Batch,string,Fact> movement)
        {
            if (state == null || string.IsNullOrWhiteSpace(arrivalTicket) ||
                !state.FlowPools.TryGetValue(arrivalTicket, out var ticket) ||
                !state.Batches.TryGetValue(ticket.StartMonth, out var posted) || posted.Id != ticket.BatchId ||
                posted.PostedFlows.Count(id => id == arrivalTicket) != 1 ||
                !state.Batches.TryGetValue(ticket.SettledMonth, out var settled) ||
                throughMonth < ticket.SettledMonth || throughMonth > state.Month ||
                !state.Batches.TryGetValue(throughMonth, out var readCutoff) ||
                !settled.Facts.TryGetValue(ArrivalGroupTopic, out var groups))
                return null;
            var matches = groups.Where(f => f.Topic == ArrivalGroupTopic && f.S("ticket") == arrivalTicket).ToArray();
            if (matches.Length != 1) return null;

            var projection = ResidentArrivalIntake.OnSettlement(settled, ticket);
            var group = matches[0];
            if (string.IsNullOrWhiteSpace(group.Basis) || groups.Count(f => f.Basis == group.Basis) != 1 ||
                group.Subject != projection.Region ||
                group.S("origin") != ticket.Origin || group.N("arrival_month", -1) != settled.Month ||
                group.N("day", -1) != settled.CutoffExclusive || group.N("people", -1) != projection.People ||
                !group.Refs.Contains(ticket.Id))
                return null;

            LandingBounds(state, settled, projection.Region, new[] { ticket.Id }, out long lower, out long upper);
            long attributed = 0;
            for (int month = settled.Month; month < throughMonth;)
            {
                var cutoff = state.Batches[++month];
                long known = TargetedExits(cutoff, projection.Region, group, state.FlowPools);
                AdvanceBounds(cutoff, projection.Region, movement(cutoff, projection.Region), known, ref lower, ref upper);
                attributed = checked(attributed + known);
            }
            return new ResidentArrivalPresence(group.Basis, projection, throughMonth, readCutoff.Id, readCutoff.CutoffExclusive, lower, upper, attributed);
        }

        private static void LandingBounds(WorldState state, Batch batch, string region, IEnumerable<string> tickets,
            out long lower, out long upper)
        {
            int Day(FlowPool ticket)
            {
                // The boundary draft precedes publication of its full freight
                // journal. Earlier deliveries are already irrevocably closed.
                if (!batch.Facts.ContainsKey("freight") && state.Domains.TryGetValue(World.DayFrame, out var frame) &&
                    frame.Rows.TryGetValue("freight/" + ticket.Id, out var prior) &&
                    prior.N("arrived_day") > batch.CutoffExclusive - 30 && prior.N("arrived_day") < batch.CutoffExclusive)
                    return (int)prior.N("arrived_day");
                return CommittedGroupLife.ArrivalDay(batch, ticket);
            }
            var groups = tickets.Select(t => state.FlowPools[t]).ToLookup(Day);
            if (groups.All(g => g.Key == batch.CutoffExclusive))
            {
                lower = upper = groups.SelectMany(g => g).Sum(t => t.People);
                return;
            }
            var reports = batch.Facts["environment"].Where(f => f.Subject == region).ToArray();
            var exposure = reports.Single(f => f.Topic == "resident_exposure_settled");
            var days = reports.Where(f => f.Topic == "resident_vital_day").ToLookup(f => f.N("day"));
            long leaving = batch.PostedFlows.Select(id => state.FlowPools[id])
                .Where(p => p.Kind == "migration" && p.Origin == region).Sum(p => p.People);
            lower = upper = 0;
            for (int day = groups.Min(g => g.Key); day <= batch.CutoffExclusive; day++)
            {
                foreach (var loss in days[day].Where(f => f.N("deaths") > 0))
                {
                    lower = Math.Max(0, lower - loss.N("deaths"));
                    upper = Math.Min(upper, loss.N("exposed") - loss.N("deaths"));
                }
                if (day == batch.CutoffExclusive && leaving > 0)
                {
                    lower = Math.Max(0, lower - leaving);
                    upper = Math.Min(upper, checked(exposure.N("opening_people") + exposure.N("month_births") -
                        exposure.N("month_deaths") + exposure.N("month_incoming") - exposure.N("month_outgoing") - leaving));
                }
                long arriving = groups[day].Sum(t => t.People);
                lower = checked(lower + arriving);
                upper = checked(upper + arriving);
            }
            if (lower > upper) throw new ArgumentException("Arrival exposures contradict local residents");
        }

        private static void AdvanceBounds(Batch cutoff, string region, Fact life, long directed, ref long lower, ref long upper)
        {
            long deaths = life.N("deaths"), departures = life.N("migration_out");
            // Earlier deliveries can absorb anonymous exits. They cannot
            // increase the upper bound of a previously arrived cohort.
            long early = cutoff.Facts["environment"].SingleOrDefault(f =>
                f.Topic == "resident_exposure_settled" && f.Subject == region)?.N("month_incoming") ?? 0;
            long beforeArrivals = checked(cutoff.OpeningBalances[region].People + early + life.N("births") - deaths - departures);
            if (directed > upper || beforeArrivals < 0)
                throw new ArgumentException("A committed exit exceeds the feasible source group or the local census.");
            lower = Math.Max(0, checked(lower - deaths - departures));
            upper = Math.Min(upper - directed, beforeArrivals);
            if (lower > upper)
                throw new ArgumentException("The group bounds contradict the committed local population.");
        }

        private static long TargetedExits(Batch batch, string region, Fact group,
            IReadOnlyDictionary<string,FlowPool> pools)
        {
            if (!batch.Facts.TryGetValue(DirectedDepartureTopic, out var facts)) return 0;
            var byFlow = new Dictionary<string,long>(StringComparer.Ordinal);
            var claims = new HashSet<(string Group, string Flow)>();
            long target = 0;
            foreach (var fact in facts.Where(f => f.S("region") == region))
            {
                string outbound = fact.S("outbound_flow"), inbound = fact.S("ticket");
                long people = fact.N("people", -1);
                if (fact.Topic != DirectedDepartureTopic || string.IsNullOrWhiteSpace(fact.Basis) ||
                    string.IsNullOrWhiteSpace(fact.Subject) || !claims.Add((fact.Subject, outbound)) ||
                    fact.N("month", -1) != batch.Month || fact.N("day", -1) != batch.CutoffExclusive ||
                    people <= 0 || !fact.Refs.Contains(outbound) || !fact.Refs.Contains(inbound) ||
                    !batch.PostedFlows.Contains(outbound) || !pools.TryGetValue(outbound, out var flow) ||
                    flow.Kind != "migration" || flow.Origin != region ||
                    !pools.TryGetValue(inbound, out var arrived) || arrived.Kind != "migration" ||
                    arrived.Status != "settled" || arrived.SettledMonth >= batch.Month ||
                    arrived.Destination != region || people > arrived.People)
                    throw new ArgumentException("An attributed exit lacks a unique earlier arrival and an actual same-period departure.");

                byFlow.TryGetValue(outbound, out long used);
                long total = checked(used + people);
                if (total > flow.People)
                    throw new ArgumentException("An attributed departure spends more than the posted population.");
                byFlow[outbound] = total;
                bool sameGroup = fact.Subject == group.Basis;
                if (sameGroup != (inbound == group.S("ticket")))
                    throw new ArgumentException("A targeted exit crossed source group identities.");
                if (sameGroup) target = checked(target + people);
            }
            return target;
        }
    }
}
