using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.People.Nature
{
    public sealed class ResidentSlice
    {
        public string Key { get; }
        public long People { get; }
        public IReadOnlyDictionary<string, string> Labels { get; }

        internal ResidentSlice(long people, IDictionary<string, string> labels)
        {
            var ordered = new SortedDictionary<string, string>(labels, StringComparer.Ordinal);
            Labels = new ReadOnlyDictionary<string, string>(ordered);
            People = people;
            Key = string.Concat(ordered.Select(pair => Encode(pair.Key) + Encode(pair.Value)));
        }

        private static string Encode(string value) =>
            value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value;
    }

    public sealed class ResidentProjection
    {
        // Keys on slices are local to this single coverage and cutoff.
        public string Region { get; }
        public string Destination { get; }
        public string CensusOrFlow { get; }
        public long Revision { get; }
        public long People { get; }
        public IReadOnlyList<ResidentSlice> Slices { get; }

        internal ResidentProjection(string region, string destination, string basis,
            long people, IEnumerable<ResidentSlice> slices, long revision = 0)
        {
            Region = region;
            Destination = destination;
            CensusOrFlow = basis;
            Revision = revision;
            People = people;
            Slices = Array.AsReadOnly(slices.OrderBy(s => s.Key, StringComparer.Ordinal).ToArray());
        }
    }

    // A completed arrival is a historical increment, not a new live census
    // or a housing/household assignment. Its ticket makes it traceable.
    public sealed class ArrivedResidentGroup
    {
        public string Origin { get; }
        public string Destination { get; }
        public string Ticket { get; }
        public int SettledMonth { get; }
        public long People { get; }
        public IReadOnlyList<ResidentSlice> Slices { get; }

        internal ArrivedResidentGroup(FlowPool ticket, IReadOnlyList<ResidentSlice> slices)
        {
            Origin = ticket.Origin;
            Destination = ticket.Destination;
            Ticket = ticket.Id;
            SettledMonth = ticket.SettledMonth;
            People = ticket.People;
            Slices = slices;
        }
    }

    public sealed class ResidentRefinement
    {
        public ResidentProjection Projection { get; }
        public string Fact { get; }
        public string SourceSlice { get; }
        public long SourceRevision { get; }
        public string Dimension { get; }
        public string Label { get; }
        public long Affected { get; }
        public string Reason { get; }

        internal ResidentRefinement(ResidentProjection projection, string fact, string sourceSlice,
            string dimension, string label, long affected, string reason, long sourceRevision)
        {
            Projection = projection;
            Fact = fact;
            SourceSlice = sourceSlice;
            SourceRevision = sourceRevision;
            Dimension = dimension;
            Label = label;
            Affected = affected;
            Reason = reason;
        }
    }

    public static class PeopleNatureGroups
    {
        // The caller supplies the post-vital, pre-transfer count and a real
        // cutoff reference. Do not add this view to a later resident ledger.
        public static ResidentProjection FromResidents(string region, string cutoff,
            long closedPeople, RegionSettlement census)
        {
            CheckId(region, nameof(region));
            CheckId(cutoff, nameof(cutoff));
            if (census == null) throw new ArgumentNullException(nameof(census));
            return Project(region, "", cutoff, closedPeople, census.ResidentGroups);
        }

        // A flow's published composition is an exclusive subset, not another
        // census. When the flow settles, the authoritative World must retire it.
        public static ResidentProjection FromTransit(FlowPool ticket)
        {
            ValidateMigrationTicket(ticket);
            if (ticket.Status != "in_transit" || ticket.SettledMonth != 0)
                throw new ArgumentException("An actual in-transit migration ticket is required", nameof(ticket));
            return Project(ticket.Origin, ticket.Destination, ticket.Id, ticket.People, ticket.PeopleGroups);
        }

        public static ArrivedResidentGroup FromArrival(FlowPool ticket)
        {
            ValidateMigrationTicket(ticket);
            if (ticket.Status != "settled" || ticket.SettledMonth <= ticket.StartMonth)
                throw new ArgumentException("An actually settled migration ticket is required", nameof(ticket));
            var arrived = Project(ticket.Destination, "", ticket.Id, ticket.People, ticket.PeopleGroups);
            return new ArrivedResidentGroup(ticket, arrived.Slices);
        }

        private static void ValidateMigrationTicket(FlowPool ticket)
        {
            if (ticket == null) throw new ArgumentNullException(nameof(ticket));
            CheckId(ticket.Id, nameof(ticket.Id));
            CheckId(ticket.Origin, nameof(ticket.Origin));
            CheckId(ticket.Destination, nameof(ticket.Destination));
            if (ticket.Kind != "migration" || ticket.People <= 0 ||
                ticket.Origin == ticket.Destination || ticket.StartMonth <= 0)
                throw new ArgumentException("A posted migration ticket with actual custody is required", nameof(ticket));
        }

        // These are alternate projections. Pressure and housing are not
        // independent populations and do not establish a joint distribution.
        public static ResidentProjection FromPressure(string cutoff, Fact report) =>
            FromPartition(cutoff, report, "group_pressure", "actual_people", "pressure",
                new[] { "infirm", "strained", "recovering", "stable_people" });

        public static ResidentProjection FromHousing(string cutoff, Fact report) =>
            FromPartition(cutoff, report, "regional_shelter_balance", "people", "housing",
                new[] { "ordinary_housed", "kin_hosted", "service_hosted", "unsheltered", "other_shortfall" });

        private static ResidentProjection FromPartition(string cutoff, Fact report, string topic,
            string totalField, string dimension, string[] fields)
        {
            CheckId(cutoff, nameof(cutoff));
            if (report == null || report.Topic != topic ||
                !report.Numbers.TryGetValue(totalField, out long people) || people < 0)
                throw new ArgumentException("A real partition and its total are required", nameof(report));
            CheckId(report.Subject, nameof(report));
            var values = new List<ResidentSlice>();
            foreach (string field in fields)
            {
                if (!report.Numbers.TryGetValue(field, out long count) || count < 0)
                    throw new ArgumentException("Invalid population partition: " + field, nameof(report));
                if (count > 0)
                    values.Add(new ResidentSlice(count, new Dictionary<string, string> { [dimension] = field }));
            }
            if (values.Sum(v => v.People) != people)
                throw new ArgumentException("The partition does not cover its reported people", nameof(report));
            return new ResidentProjection(report.Subject, "", cutoff, people, values);
        }

        private static ResidentProjection Project(string region, string destination, string basis,
            long people, IReadOnlyDictionary<string, long> composition)
        {
            if (people < 0 || composition == null)
                throw new ArgumentException("Invalid population census");
            if (composition.Count == 0)
            {
                var unknown = people == 0 ? Array.Empty<ResidentSlice>() :
                    new[] { CensusSlice(people, "qualification_unknown") };
                return new ResidentProjection(region, destination, basis, people, unknown);
            }

            bool skills = composition.Keys.All(k => ResidentGroupSampling.GroupNames.Contains(k));
            bool qualifications = composition.Keys.All(k => ResidentGroupSampling.QualificationGroups.Contains(k));
            if ((!skills && !qualifications) || composition.Values.Any(n => n < 0) ||
                composition.Values.Sum() != people)
                throw new ArgumentException("Census labels must be exclusive and sum to the reported population");
            return new ResidentProjection(region, destination, basis, people,
                composition.Where(x => x.Value > 0).Select(x => CensusSlice(x.Value, x.Key)));
        }

        private static ResidentSlice CensusSlice(long people, string qualification) =>
            new ResidentSlice(people, new Dictionary<string, string> { ["qualification"] = qualification });

        // The quantity must belong to THIS slice, established by the source
        // fact. A regional marginal does not specify a cross-label intersection.
        // This returns a candidate view; World owns versions, deduplication and commit.
        public static ResidentRefinement Refine(ResidentProjection prior, long expectedRevision, string sourceSlice, string fact,
            string dimension, string label, long affected)
        {
            if (prior == null) throw new ArgumentNullException(nameof(prior));
            if (expectedRevision != prior.Revision)
                throw new ArgumentException("The source projection revision has changed", nameof(expectedRevision));
            CheckId(sourceSlice, nameof(sourceSlice));
            CheckId(fact, nameof(fact));
            CheckId(dimension, nameof(dimension));
            CheckId(label, nameof(label));
            var source = prior.Slices.SingleOrDefault(s => s.Key == sourceSlice) ??
                throw new ArgumentException("Unknown source slice", nameof(sourceSlice));
            if (affected < 0 || affected > source.People)
                throw new ArgumentOutOfRangeException(nameof(affected));

            ResidentRefinement Result(ResidentProjection view, string reason) =>
                new ResidentRefinement(view, fact, sourceSlice, dimension, label, affected, reason, prior.Revision);
            if (affected == 0)
                return Result(prior, "no_affected_people");
            if (source.Labels.TryGetValue(dimension, out string old) && old == label)
                return Result(prior, "label_already_applies");

            var labels = source.Labels.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
            labels[dimension] = label;
            var changed = new ResidentSlice(affected, labels);
            var slices = prior.Slices.Where(s => s.Key != sourceSlice && s.Key != changed.Key).ToList();
            bool merged = false;
            var match = prior.Slices.SingleOrDefault(s => s.Key == changed.Key);
            if (match != null)
            {
                changed = new ResidentSlice(checked(affected + match.People), labels);
                merged = true;
            }
            slices.Add(changed);
            if (affected < source.People)
                slices.Add(new ResidentSlice(source.People - affected,
                    source.Labels.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal)));
            return Result(new ResidentProjection(prior.Region, prior.Destination, prior.CensusOrFlow, prior.People, slices, checked(prior.Revision + 1)),
                merged ? "coalesced_equal_labels" : affected < source.People ? "affected_subset" : "whole_slice_relabelled");
        }

        private static void CheckId(string value, string parameter)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("A stable reference is required", parameter);
        }
    }
}
