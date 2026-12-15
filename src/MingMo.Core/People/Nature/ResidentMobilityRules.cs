using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.People.Nature
{
    public sealed class ResidentMobilityChoice
    {
        public long Demand { get; }
        public long Remain { get; }
        public long WaitForFood { get; }
        public long Seek { get; }
        public Fact Evidence { get; }

        internal ResidentMobilityChoice(long demand, long remain, long wait, Fact evidence)
        {
            Demand = demand;
            Remain = remain;
            WaitForFood = wait;
            Seek = demand - remain - wait;
            Evidence = evidence;
        }
    }

    public static class ResidentMobilityRules
    {
        public const string Policy = "resident_mobility_choices";

        // The local group compares its actual food cover and dated known
        // support. This records quantities for planning, not named consent.
        public static ResidentMobilityChoice ReadLocal(MonthInput input, string region, long demand,
            long inTransitGrain, long ration)
        {
            Account residents = input.Accounts[region];
            RegionSpec profile = input.Opening.Regions[region];
            if (input.Month < 1 || demand < 0 || demand > residents.People || inTransitGrain < 0 ||
                ration <= 0 || residents.Need < 0 || residents.Grain < 0)
                throw new ArgumentException("Resident mobility needs an actual local cutoff");

            var care = SelfReceipts(input, region, "local_recovery_return").FirstOrDefault(o =>
                o.Values.S("region") == region && o.Values.S("service_completed_kind") == "care" &&
                o.Values.N("service_completed") > 0 && o.Values.N("service_units") > 0 &&
                o.Values.N("valid_until", -1) >= input.Month && o.Values.Refs.Count > 0);
            var pressure = SelfReceipts(input, region, "group_pressure").FirstOrDefault(o =>
                o.Values.S("region") == region && o.Values.Numbers.ContainsKey("care_waiting"));
            var worked = SelfReceipts(input, region, "service_performed").FirstOrDefault(o =>
                o.Values.S("source_region") == region && o.Values.S("target") == region &&
                o.Values.N("units") > 0 && o.Values.N("arrived_month") > 0 &&
                o.Values.N("through_month") >= input.Month && o.Values.Refs.Count > 0);

            long careAvailable = care == null || pressure == null ? 0 :
                Math.Min(Math.Max(0, pressure.Values.N("care_waiting")),
                    Math.Min(care.Values.N("service_completed"), care.Values.N("service_units")));
            long workAvailable = worked == null ? 0 : Math.Min(residents.ServiceWorkers, worked.Values.N("units"));
            // Work and care beneficiaries can overlap. Use a single lower
            // claim, and never promise a dedicated right for a person.
            bool foodCovered = residents.Shortfall == 0 && residents.Need > 0 &&
                residents.Grain / residents.Need >= Math.Max(1, profile.SaleReserveMonths);
            long remain = foodCovered ? Math.Min(demand, Math.Max(careAvailable, workAvailable)) : 0;
            long wait = Math.Min(demand - remain, inTransitGrain / ration);
            var report = new Fact
            {
                Topic = "resident_group_mobility_choice", Subject = region,
                Basis = "resident-mobility/" + region + "/" + input.Month.ToString(CultureInfo.InvariantCulture)
            };
            report.Text["scope"] = "ordinary_resident_group";
            report.Numbers["as_of"] = input.Month;
            report.Numbers["in_place"] = residents.People;
            report.Numbers["qualification_in_place"] = residents.QualifiedWorkers;
            report.Numbers["demand"] = demand;
            report.Numbers["retain_local"] = remain;
            report.Numbers["wait_for_pending_food"] = wait;
            report.Numbers["search"] = demand - remain - wait;
            report.Numbers["real_grain"] = residents.Grain;
            report.Numbers["real_need"] = residents.Need;
            report.Numbers["real_shortfall"] = residents.Shortfall;
            report.Numbers["in_transit_grain"] = inTransitGrain;
            report.Numbers["verified_local_work"] = workAvailable;
            report.Numbers["known_completed_local_care"] = careAvailable;
            if (pressure != null) report.Numbers["known_care_waiting"] = pressure.Values.N("care_waiting");
            foreach (var proof in new[] { care, pressure, worked })
                if (proof != null) report.Refs.Add(proof.Id);
            return new ResidentMobilityChoice(demand, remain, wait, report);
        }

        private static IEnumerable<Observation> SelfReceipts(MonthInput input, string region, string topic)
        {
            string address = "region:" + region;
            return input.Observations(address, topic).Where(o => o.Status == "received" &&
                o.Source == address && !string.IsNullOrWhiteSpace(o.Id) && o.ReceivedMonth < input.Month &&
                o.SourceMonth > 0 && o.ReceivedMonth >= o.SourceMonth &&
                o.SourceMonth >= input.Month - 3 &&
                o.Values.N("as_of", -1) == o.SourceMonth)
                .OrderByDescending(o => o.SourceMonth).ThenBy(o => o.Id, StringComparer.Ordinal);
        }
    }
}
