using System;
using System.Linq;

namespace MingMo.Core.People.Nature
{
    // Within the current net nonfarm allocation. Social care, illness and public
    // work already removed upstream cannot be subtracted a second time here.
    public sealed class ShiftLaborAllocation
    {
        private readonly Fact choice;
        private readonly int month;
        private readonly long accepted;
        public long Trial { get; }
        public long Renewal { get; }
        public long DistinctTrial { get; }
        public long UnidentifiedTrial => Trial - DistinctTrial;
        public long Total => Math.Min(accepted, Trial + Renewal);
        public string Reason { get; }
        public string Identity => IdentityFor(Total);

        private ShiftLaborAllocation(Fact choice, int month, long accepted, long trial, long renewal,
            long distinct, string zeroReason)
        {
            this.choice = WorldSave.Copy(choice);
            this.month = month;
            this.accepted = accepted;
            Trial = trial;
            Renewal = renewal;
            DistinctTrial = distinct;
            Reason = accepted == 0 ? "no_response" : Total == 0 ? zeroReason :
                renewal == 0 ? "trial_available" : trial == 0 ? "renewal_available" : "mixed_available";
        }

        // The net source was validated at allocation. Do not debit care or public work again.
        public bool MatchesTrial(string region, int period, long workforce) =>
            choice.Subject == region && month == period && choice.N("nonfarm_workers", -1) == workforce;

        public static ShiftLaborAllocation Read(string region, int month, long nonfarmWorkers,
            Fact willingness, long acceptedLimit, ResidentProjection boundShift = null)
        {
            if (acceptedLimit < 0) throw new ArgumentOutOfRangeException(nameof(acceptedLimit));
            var pool = WageWorkPartition.Read(region, month, nonfarmWorkers, willingness, null);
            long trial = 0, renewal = 0, distinct = 0, disqualified = 0;
            bool uncertainRenewal = false;
            if (boundShift == null)
            {
                // Current trial willingness was actually drawn from this net
                // pool. A past payment does not locate its recipients here.
                trial = willingness.N("trial_workers");
                uncertainRenewal = willingness.N("renewal_willing_lower_bound") > 0;
            }
            else
            {
                if (boundShift.CensusOrFlow != pool.CensusOrFlow || boundShift.Region != region ||
                    boundShift.Destination != "" || boundShift.People != pool.People ||
                    boundShift.Slices.Sum(s => s.People) != pool.People)
                    throw new ArgumentException("Shift does not cover the current work allocation.");
                // Extra labels can refine existing choices, never change their quantities.
                foreach (var original in pool.Slices)
                {
                    long covered = boundShift.Slices.Where(s => original.Labels.All(kv =>
                        s.Labels.TryGetValue(kv.Key, out var value) && value == kv.Value) &&
                        s.Labels.ContainsKey("choice") == original.Labels.ContainsKey("choice")).Sum(s => s.People);
                    if (covered != original.People) throw new ArgumentException("Changed work partition.");
                }
                foreach (var slice in boundShift.Slices)
                {
                    string Label(string key) => slice.Labels.TryGetValue(key, out var value) ? value : "";
                    if (Label("choice") == "") continue;
                    if (Label("work") != "" || Label("pay_basis") != "")
                        throw new ArgumentException("Already settled workers cannot be offered again.");
                    // No extra occupational gate is invented for spinning.
                    if (Label("task_eligibility") == "denied")
                    {
                        disqualified += slice.People;
                        continue;
                    }
                    if (Label("shift_use") != nameof(ShiftEvidence.Free) ||
                        string.IsNullOrWhiteSpace(Label("shift_basis"))) continue;

                    bool linked = !string.IsNullOrWhiteSpace(Label("cohort_basis")) &&
                        !string.IsNullOrWhiteSpace(willingness.S("prior_work_cohort")) &&
                        Label("prior_work_cohort") == willingness.S("prior_work_cohort");
                    if (Label("choice") == "trial")
                    {
                        trial += slice.People;
                        if (linked && Label("cohort_relation") == "excluded") distinct += slice.People;
                    }
                    else if (linked && Label("cohort_relation") == "same") renewal += slice.People;
                    else uncertainRenewal = true;
                }
            }
            // Reuse the existing source/receipt checks. This is a ceiling,
            // never an extra pool from a separately counted arrival ticket.
            WageWorkIntersection.Read(region, month, nonfarmWorkers, willingness, acceptedLimit,
                willingness.N("workers"), renewal);
            string zero = nonfarmWorkers == 0 ? "no_workers" :
                willingness.N("workers") == 0 ? "no_willing_workers" :
                disqualified == willingness.N("workers") ? "no_qualification" :
                uncertainRenewal ? "renewal_unproved" : "no_free_shift";
            return new ShiftLaborAllocation(willingness, month, acceptedLimit, trial, renewal, distinct, zero);
        }

        public (long Total, long TrialMin, long TrialMax, long RenewalMin, long RenewalMax) ForWorked(long worked)
        {
            if (worked < 0 || worked > Total) throw new ArgumentOutOfRangeException(nameof(worked));
            return (worked, Math.Max(0, worked - Renewal), Math.Min(worked, Trial),
                Math.Max(0, worked - Trial), Math.Min(worked, Renewal));
        }

        public string IdentityFor(long worked)
        {
            ForWorked(worked);
            if (worked == 0) return "no_work";
            if (Trial == 0) return "same_cohort";
            if (Renewal == 0 && UnidentifiedTrial == 0) return "distinct_replacement";
            // Only the observed amount, not the pool's composition alone,
            // can prove that two disjoint subsets necessarily worked.
            return worked > Trial && worked > Renewal + UnidentifiedTrial ? "mixed" : "unidentified";
        }

        public ResidentProjection ProjectPaid(Fact paid)
        {
            if (paid == null || paid.N("term_end") != month || paid.N("accepted_limit", -1) != accepted)
                throw new ArgumentException("Unmatched shift period or accepted offer.");
            var bounds = ForWorked(paid.N("worked_hours"));
            return WageWorkPartition.Project(choice.Subject, month, choice.N("nonfarm_workers"), choice, paid,
                (bounds.TrialMin, bounds.TrialMax));
        }
    }
}
