using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.People.Nature
{
    // A view over the already allocated nonfarm workforce, never additional
    // residents. Health and social care have already reduced that workforce.
    // Only the current spinning rule has one shift per available worker.
    public static class WageWorkPartition
    {
        // These are coupled bounds: trial paid plus renewal paid equals worked.
        // Without an attribution, neither upper bound is an exclusive entitlement.
        public static (long TrialMin, long TrialMax, long RenewalMin, long RenewalMax) Bounds(
            Fact willingness, long worked)
        {
            if (willingness == null || willingness.Topic != "private_wage_labor_available")
                throw new ArgumentException("Missing wage choice.");
            long willing = willingness.N("workers", -1);
            long trial = willingness.N("trial_workers", -1);
            long renewal = willingness.N("renewal_willing_lower_bound", -1);
            if (worked < 0 || worked > willing || trial < 0 || trial > willing || renewal != willing - trial)
                throw new ArgumentException("Wage choice and actual work do not reconcile.");
            return (Math.Max(0, worked - renewal), Math.Min(trial, worked),
                Math.Max(0, worked - trial), Math.Min(renewal, worked));
        }

        private static bool PriorPay(Fact choice, long prior)
        {
            long silver = choice.N("source_paid_silver");
            if (!choice.Numbers.Keys.Any(k => k.StartsWith("prior_rate/", StringComparison.Ordinal)))
                return silver == prior; // legacy one-silver evidence
            long remaining = prior;
            foreach (var id in choice.Refs.Distinct(StringComparer.Ordinal))
            {
                long units = choice.N("prior_hours/" + id), rate = choice.N("prior_rate/" + id);
                if (units <= 0 || units > remaining || rate <= 0 || rate > silver / units) return false;
                remaining -= units;
                silver -= units * rate;
            }
            return remaining == 0 && silver == 0;
        }

        public static ResidentProjection Read(string region, int month, long nonfarmWorkers,
            Fact willingness, Fact paid) => Project(region, month, nonfarmWorkers, willingness, paid, null);

        internal static ResidentProjection Project(string region, int month, long nonfarmWorkers,
            Fact willingness, Fact paid, (long TrialMin, long TrialMax)? clearedTrial)
        {
            bool Matches(Fact f) => f != null && f.Subject == region && f.N("as_of") == month &&
                !string.IsNullOrWhiteSpace(f.Basis) && f.S("worker_group") == WageLivelihoodRules.Group &&
                f.S("task") == WageLivelihoodRules.Task;
            if (string.IsNullOrWhiteSpace(region) || month <= 0 || nonfarmWorkers < 0 ||
                !Matches(willingness) || willingness.N("nonfarm_workers", -1) != nonfarmWorkers ||
                willingness.N("workers") > nonfarmWorkers)
                throw new ArgumentException("Wrong work group, period or nonfarm allocation.");

            long worked = paid == null ? 0 : paid.N("worked_hours");
            var bounds = Bounds(willingness, worked);
            if (clearedTrial.HasValue)
            {
                var allowed = clearedTrial.Value;
                if (allowed.TrialMin < bounds.TrialMin || allowed.TrialMax > bounds.TrialMax ||
                    allowed.TrialMin > allowed.TrialMax)
                    throw new ArgumentException("Cleared work does not fit the willing groups.");
                bounds = (allowed.TrialMin, allowed.TrialMax, worked - allowed.TrialMax, worked - allowed.TrialMin);
            }
            if (paid != null && (!Matches(paid) || paid.Topic != "private_wage_settled" ||
                paid.Basis == willingness.Basis || !paid.Refs.Contains(willingness.Basis) ||
                paid.S("employer") != region || paid.S("recipient") != WageGroupCustody.HolderId(region) ||
                !WageGroupCustody.Matches(worked, paid.N("unit_wage"), paid.N("paid_silver")) ||
                paid.N("fiber_used") != worked || paid.N("output_units") != worked))
                throw new ArgumentException("Only actual, linked spinning payroll can identify paid work.");

            long renewal = willingness.N("renewal_willing_lower_bound");
            if (renewal > 0)
            {
                long prior = willingness.N("source_worked_hours", -1);
                long exits = willingness.N("all_resident_exits_since_pay", -1);
                if (month == 1 || willingness.N("source_paid_month") != month - 1 ||
                    !PriorPay(willingness, prior) || prior < renewal || exits < 0 ||
                    exits > prior - renewal || willingness.N("feedback_enabled") != 1 ||
                    willingness.N("paid_workers_remaining_lower_bound") != prior - exits ||
                    !willingness.Refs.Any(s => !string.IsNullOrWhiteSpace(s)))
                    throw new ArgumentException("Renewal lacks a surviving prior work basis.");
            }

            var labels = new Dictionary<string, string> {
                ["region"] = region, ["occupation"] = "nonfarm", ["qualification"] = "qualification_unknown",
                ["work_month"] = month.ToString(CultureInfo.InvariantCulture)
            };
            var view = new ResidentProjection(region, "", willingness.Basis, nonfarmWorkers,
                nonfarmWorkers == 0 ? Array.Empty<ResidentSlice>() : new[] { new ResidentSlice(nonfarmWorkers, labels) });

            void Mark(Func<ResidentSlice, bool> select, string fact, string dimension, string value, long amount)
            {
                if (amount == 0) return;
                var source = view.Slices.Single(select);
                view = PeopleNatureGroups.Refine(view, view.Revision, source.Key, fact, dimension, value, amount).Projection;
            }

            void Group(string choice, long count, long settled)
            {
                Mark(s => s.Labels.ContainsKey("task") && !s.Labels.ContainsKey("choice"),
                    willingness.Basis, "choice", choice, count);
                if (settled == 0) return;
                bool Chosen(ResidentSlice s) => s.Labels.TryGetValue("choice", out var label) && label == choice;
                Mark(Chosen, paid.Basis, "work", "paid", settled);
                Mark(s => Chosen(s) && s.Labels.ContainsKey("work"), paid.Basis, "pay_basis", paid.Basis, settled);
            }

            long workers = willingness.N("workers");
            Mark(s => true, willingness.Basis, "task", WageLivelihoodRules.Task, workers);
            if (bounds.TrialMin == bounds.TrialMax)
            {
                Group("trial", workers - renewal, bounds.TrialMin);
                Group("renewal", renewal, bounds.RenewalMin);
            }
            else
            {
                // Keep the exact choice margins on the referenced source. The
                // receipt cannot distinguish the two choices within either set.
                Group("unknown_mix", workers, worked);
            }
            return view;
        }
    }
}
