using System;
using System.Globalization;
using System.Linq;

namespace MingMo.Core
{
    // The register changes the next assessment. It holds neither people nor cash.
    internal static class RegionalDues
    {
        internal static long Units(long people) => people <= 0 ? 0 : Math.Max(1, people / 42);

        private static string CountKey(long month) =>
            "reported_people/" + month.ToString(CultureInfo.InvariantCulture);

        internal static bool Selected(MonthInput input, RegionSpec region)
        {
            int year = OpeningEvidence.ScenarioYear(input);
            return region.N("dues_register_enabled") == 1 &&
                year >= region.N("dues_register_first_year") && year <= region.N("dues_register_last_year");
        }

        private static bool Applies(MonthInput input, string id)
        {
            var region = input.Opening.Regions[id];
            var j = input.Jurisdictions[id];
            return Selected(input, region) && region.S("dues_register_basis") == "ming_huidian_registers" &&
                   j.LegalPolity == "ming" && j.Controller == "ming";
        }

        private static bool Certified(MonthInput input, string id, Record old, Observation notice, long authoritySince)
        {
            var v = notice.Values;
            var j = input.Jurisdictions[id];
            var reportMonth = v.N("return_month");
            return notice.Source == "region:" + id && notice.Recipient == notice.Source &&
                notice.Status == "received" && notice.SourceMonth < input.Month &&
                notice.ReceivedMonth > notice.SourceMonth && notice.ReceivedMonth <= input.Month &&
                v.S("region") == id && v.S("controller") == j.Controller && v.S("collector") == j.Collector &&
                v.N("as_of") == notice.SourceMonth && v.N("valid_until") >= input.Month &&
                v.N("capacity") > 0 && v.Refs.Count > 0 && reportMonth >= authoritySince && reportMonth < notice.SourceMonth &&
                old.Numbers.TryGetValue(CountKey(reportMonth), out var locallyReported) &&
                v.N("registered_people", -1) == locallyReported;
        }

        internal static long Household(MonthInput input, DomainPlan result, string id, Record old, Record row)
        {
            var a = input.Accounts[id];
            if (!Applies(input,id))
            {
                if (old.Numbers.ContainsKey("registered_people"))
                {
                    row.Numbers["registered_people"] = old.N("registered_people");
                    row.Numbers["register_source_month"] = old.N("register_source_month");
                }
                return Units(a.People);
            }
            var region = input.Opening.Regions[id];
            var j = input.Jurisdictions[id];
            // Keep the source counts the district actually filed so a later certificate
            // cannot substitute today's local census into an older investigation.
            foreach (var n in old.Numbers.Where(n => n.Key.StartsWith("reported_people/", StringComparison.Ordinal)))
                row.Numbers[n.Key] = n.Value;
            row.Numbers[CountKey(input.Month)] = a.People;
            long registered = old.N("registered_people", region.People);
            long previousMonth = old.N("register_source_month");
            bool continued = old.S("register_controller") == j.Controller && old.S("register_collector") == j.Collector;
            long authoritySince = continued ? old.N("register_authority_since",input.Month) : input.Month;
            row.Numbers["register_authority_since"] = authoritySince;
            row.Text["register_collector"] = j.Collector;
            var review = input.Observations("region:" + id, "regional_office_return")
                .Where(o => Certified(input,id,old,o,authoritySince) && o.Values.N("return_month") >= previousMonth)
                .OrderByDescending(o => o.Values.N("return_month")).ThenByDescending(o => o.SourceMonth)
                .ThenBy(o => o.Id,StringComparer.Ordinal).FirstOrDefault();
            if (review != null)
            {
                row.Text["register_authorization"] = review.Id;
                row.Numbers["register_certified_capacity"] = review.Values.N("capacity");
                if (review.Values.N("return_month") > previousMonth)
                {
                    long verified = review.Values.N("registered_people");
                    var change = new Fact { Topic = "regional_dues_roll_reviewed", Subject = id, Basis = review.Id };
                    change.Numbers["previous_people"] = registered; change.Numbers["registered_people"] = verified;
                    change.Numbers["previous_assessed"] = old.N("assessed");
                    change.Numbers["return_month"] = previousMonth = review.Values.N("return_month");
                    change.Refs.AddRange(review.Values.Refs); result.Facts.Add(change);
                    registered = verified;
                }
            }
            row.Text["register_basis"] = region.S("dues_register_basis");
            row.Text["register_controller"] = j.Controller;
            row.Numbers["registered_people"] = registered;
            row.Numbers["register_source_month"] = previousMonth;
            long outstanding = Math.Max(0, old.N("assessed") - Math.Max(a.TaxRemitted, old.N("remitted")));
            // One application can reconcile a census discrepancy or an existing arrear.
            // Its workload is synthetic and is never added to the amount owed.
            long changed = Math.Abs(a.People - registered);
            row.Numbers["register_due"] = Math.Max(changed > 0 ? 1 + (changed-1)/42 : 0,
                outstanding > 0 || previousMonth == 0 && a.People > 0 ? 1 : 0);
            row.Numbers["prior_cash_arrears"] = outstanding;
            return a.People == 0 ? 0 : Units(registered);
        }

        internal static long Capacity(Record row, long staffed, long ordinary)
        {
            long extra = Math.Min(row.N("prior_cash_arrears"), Math.Min(staffed - ordinary, row.N("register_certified_capacity")));
            row.Numbers["ordinary_capacity"] = ordinary;
            row.Numbers["reviewed_arrears_capacity"] = extra;
            return ordinary + extra;
        }

        internal static void Report(MonthInput input, DomainPlan result, string id, Record row)
        {
            if (!Applies(input,id)) return;
            var a = input.Accounts[id];
            var j = input.Jurisdictions[id];
            var v = new Record();
            v.Text["region"] = id; v.Text["controller"] = j.Controller; v.Text["collector"] = j.Collector;
            v.Text["source_basis"] = row.S("register_basis");
            v.Numbers["as_of"] = input.Month; v.Numbers["people"] = a.People;
            v.Numbers["births"] = a.Births; v.Numbers["deaths"] = a.Deaths;
            v.Numbers["migration_in"] = a.MigrationIn; v.Numbers["migration_out"] = a.MigrationOut;
            v.Numbers["assessed"] = row.N("assessed"); v.Numbers["actual_local_debit"] = row.N("actual_local_debit");
            v.Numbers["arrears"] = row.N("due"); v.Numbers["cash_due"] = Math.Max(0, row.N("due") - row.N("awaiting_debit_report"));
            v.Numbers["registered_people"] = row.N("registered_people"); v.Numbers["register_due"] = row.N("register_due");
            v.Refs.Add(row.S("register_basis"));
            result.Signals.Add(new Signal { Sender = "region:" + id, Recipient = "region:" + id,
                Topic = "regional_assessment_return", Lag = 1, Values = v });
        }
    }
}
