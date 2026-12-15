using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.People.Nature
{
    public enum GroupLifeKind { Birth, Maturity, CensusDeath, UnattributedMortality, Departure, Arrival }

    public sealed class GroupLifeEvent
    {
        public string Id { get; }
        public string Source { get; }
        public string Region { get; }
        public int Day { get; }
        public GroupLifeKind Kind { get; }
        public long People { get; }

        internal GroupLifeEvent(string id, string source, string region, int day, GroupLifeKind kind, long people)
        {
            Id = id;
            Source = source;
            Region = region;
            Day = day;
            Kind = kind;
            People = people;
        }
    }

    public static class CommittedGroupLife
    {
        // Projection of existing postings. Its quantities are not instructions
        // to change Account.People or to move a current coverage assignment.
        public static IReadOnlyList<GroupLifeEvent> Read(Batch batch, string region,
            IReadOnlyDictionary<string, FlowPool> pools)
        {
            if (batch == null || string.IsNullOrWhiteSpace(batch.Id) || batch.Month <= 0 ||
                pools == null || string.IsNullOrWhiteSpace(region) || !batch.Regions.TryGetValue(region, out var closure))
                throw new ArgumentException("A committed regional cutoff with flow postings is required.");

            var departures = MigrationPools(batch, pools, false).Where(p => p.Origin == region);
            var arrivals = MigrationPools(batch, pools, true).Where(p => p.Destination == region);
            return ReadRegion(batch, region, closure,
                batch.Facts["environment"].Where(f => f.Subject == region), departures, arrivals);
        }

        private static IReadOnlyList<GroupLifeEvent> ReadRegion(Batch batch, string region, RegionSettlement closure,
            IEnumerable<Fact> facts, IEnumerable<FlowPool> departures, IEnumerable<FlowPool> arrivals)
        {
            var events = new List<GroupLifeEvent>();
            string root = batch.Id + "/life/" + Uri.EscapeDataString(region);
            string month = batch.Month.ToString(CultureInfo.InvariantCulture);
            Fact Find(string topic) => facts.SingleOrDefault(f => f.Topic == topic &&
                f.N("month", -1) == batch.Month && f.N("day", -1) == batch.CutoffExclusive);
            void Add(GroupLifeKind kind, long people, string key, string source, int? day = null)
            {
                if (people < 0) throw new ArgumentException("Life event quantity cannot be negative.");
                if (people != 0)
                    events.Add(new GroupLifeEvent(root + "/" + key, source, region, day ?? batch.CutoffExclusive, kind, people));
            }

            var environment = Find("region_environment_settled");
            if (environment == null || environment.N("births", -1) != closure.Births ||
                environment.N("deaths", -1) != closure.Deaths)
                throw new ArgumentException("Population postings disagree with their environment receipt.");
            string environmentId = "region_environment_settled/" + region + "/" + month;
            var social = Find("region_social_settled");
            var exposure = Find("resident_exposure_settled");
            if (exposure == null)
            {
                Add(GroupLifeKind.Birth, closure.Births, "birth", environmentId);
                Add(GroupLifeKind.CensusDeath, closure.Deaths, "census-death", environmentId);
                if (social != null)
                    Add(GroupLifeKind.Maturity, social.N("matured", -1), "maturity",
                        "region_social_settled/" + region + "/" + month);
            }
            else
            {
                int previous = batch.CutoffExclusive - 30;
                foreach (var row in facts.Where(f => f.Topic == "resident_vital_day").OrderBy(f => f.N("day")))
                {
                    int day = checked((int)row.N("day", -1));
                    if (day <= previous || day > batch.CutoffExclusive || row.N("month") != batch.Month ||
                        string.IsNullOrWhiteSpace(row.Basis))
                        throw new ArgumentException("Repeated or misdated daily population receipt");
                    previous = day;
                    string stamp = "/" + day.ToString(CultureInfo.InvariantCulture);
                    Add(GroupLifeKind.Birth, row.N("births", -1), "birth" + stamp, row.Basis, day);
                    Add(GroupLifeKind.CensusDeath, row.N("deaths", -1), "census-death" + stamp, row.Basis, day);
                    Add(GroupLifeKind.Maturity, row.N("matured", -1), "maturity" + stamp, row.Basis, day);
                }
                long Total(GroupLifeKind k) => events.Where(e => e.Kind == k).Sum(e => e.People);
                if (Total(GroupLifeKind.Birth) != closure.Births || Total(GroupLifeKind.CensusDeath) != closure.Deaths ||
                    Total(GroupLifeKind.Maturity) != social?.N("matured", -1) ||
                    exposure.N("month_births") != closure.Births || exposure.N("month_deaths") != closure.Deaths)
                    throw new ArgumentException("The monthly life report disagrees with the daily events");
            }
            var unresolved = Find("unattributed_census_deaths");
            if (unresolved != null)
            {
                if (unresolved.N("anonymous_deaths", -1) != closure.Deaths)
                    throw new ArgumentException("Deferred mortality disagrees with posted deaths.");
                Add(GroupLifeKind.UnattributedMortality, unresolved.N("unattributed", -1), "unattributed-mortality",
                    "unattributed_census_deaths/" + region + "/" + month);
            }

            foreach (var pool in departures)
                Add(GroupLifeKind.Departure, pool.People, "departure/" + Uri.EscapeDataString(pool.Id), pool.Id);
            foreach (var pool in arrivals)
                Add(GroupLifeKind.Arrival, pool.People, "arrival/" + Uri.EscapeDataString(pool.Id), pool.Id,
                    ArrivalDay(batch, pool));
            return events.AsReadOnly();
        }

        internal static int ArrivalDay(Batch batch, FlowPool pool)
        {
            if (!batch.Facts.TryGetValue("freight", out var freight)) return batch.CutoffExclusive;
            var receipt = freight.SingleOrDefault(f => f.Basis == pool.Id && f.Topic == "freight_progress");
            long day = receipt?.N("arrived_day") ?? 0;
            if (day <= batch.CutoffExclusive - 30 || day > batch.CutoffExclusive || receipt.Subject != pool.Destination)
                throw new ArgumentException("Missing physical arrival day for a settled migration");
            return (int)day;
        }

        private static IEnumerable<FlowPool> MigrationPools(Batch batch,
            IReadOnlyDictionary<string, FlowPool> pools, bool arrival)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in arrival ? batch.SettledFlows : batch.PostedFlows)
            {
                if (!seen.Add(id) || !pools.TryGetValue(id, out var pool) || pool.Id != id)
                    throw new ArgumentException("Batch flow reference is duplicated or missing.");
                if (pool.Kind != "migration") continue;
                if (arrival ? pool.Status != "settled" || pool.SettledMonth != batch.Month :
                    pool.BatchId != batch.Id || pool.StartMonth != batch.Month)
                    throw new ArgumentException("Migration ticket does not belong to this settlement cutoff.");
                yield return pool;
            }
        }

        internal static string ArrivalId(Batch batch, FlowPool ticket) =>
            batch.Id + "/life/" + Uri.EscapeDataString(ticket.Destination) +
            "/arrival/" + Uri.EscapeDataString(ticket.Id);

        public const string EnvironmentInput = "population_life";
        public const string RegionTopic = "population_life_settled";

        public static List<Fact> ForEnvironment(Batch batch, IReadOnlyDictionary<string, FlowPool> pools)
        {
            if (batch == null || string.IsNullOrWhiteSpace(batch.Id) || batch.Month <= 0 || pools == null)
                throw new ArgumentException("A committed batch with flow postings is required.");
            var departures = MigrationPools(batch, pools, false).ToLookup(p => p.Origin, StringComparer.Ordinal);
            var arrivals = MigrationPools(batch, pools, true).ToLookup(p => p.Destination, StringComparer.Ordinal);
            var facts = batch.Facts["environment"].ToLookup(f => f.Subject, StringComparer.Ordinal);
            var rows = new List<Fact>();
            foreach (var region in batch.Regions.Keys)
            {
                var events = ReadRegion(batch, region, batch.Regions[region], facts[region], departures[region], arrivals[region]);
                long Count(GroupLifeKind kind) => events.Where(e => e.Kind == kind).Sum(e => e.People);
                var row = new Fact { Topic = RegionTopic, Subject = region,
                    Basis = batch.Id + "/life/" + Uri.EscapeDataString(region) };
                row.Numbers.Add("month", batch.Month);
                row.Numbers.Add("births", Count(GroupLifeKind.Birth));
                row.Numbers.Add("deaths", Count(GroupLifeKind.CensusDeath));
                row.Numbers.Add("migration_in", Count(GroupLifeKind.Arrival));
                row.Numbers.Add("migration_out", Count(GroupLifeKind.Departure));
                row.Refs.AddRange(events.Select(e => e.Id));
                rows.Add(row);
            }
            return rows;
        }

        // The caller must look up the actual existing caregiver placement and
        // its authoritative coverage at the cited cutoff. A district birth
        // count or a matching household string alone proves no relationship.
        public static string ReadBirthCareHousehold(GroupLifeEvent birth, ResidentPlacement caregiver,
            string caregiverCoverage, Fact committedAssignment)
        {
            if (birth == null || birth.Kind != GroupLifeKind.Birth || caregiver == null ||
                !caregiver.Alive || caregiver.TransitTicket.Length != 0 || caregiver.LastRegion != birth.Region ||
                string.IsNullOrWhiteSpace(caregiverCoverage) || committedAssignment == null ||
                committedAssignment.Topic != "resident_birth_care_committed" ||
                string.IsNullOrWhiteSpace(committedAssignment.Subject) || committedAssignment.Subject == caregiver.Person ||
                string.IsNullOrWhiteSpace(committedAssignment.Basis) ||
                committedAssignment.N("people", -1) != 1 ||
                committedAssignment.N("day", -1) < birth.Day ||
                committedAssignment.N("day", -1) < caregiver.LastChangedDay ||
                committedAssignment.S("region") != birth.Region ||
                committedAssignment.S("household") != caregiver.Household ||
                committedAssignment.S("caregiver") != caregiver.Person ||
                committedAssignment.S("birth") != birth.Id ||
                !committedAssignment.Refs.Contains(birth.Id) ||
                !committedAssignment.Refs.Contains(caregiverCoverage))
                return null;
            return caregiver.Household;
        }
    }
}
