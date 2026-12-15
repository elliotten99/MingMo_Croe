using System;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.Livelihood
{
    // Checks the same aggregate spinning shift. World alone reserves cash, clears
    // sale claims, issues material, and transfers pay to the existing group wallet.
    public static class WageWorkEvidence
    {
        public static bool Validate(Fact offer, Fact labor, Fact reserved, Fact paid,
            long availableFiber, long usableFrames)
        {
            if (offer == null || labor == null || reserved == null || paid == null ||
                offer.Topic != "private_wage_offer" || labor.Topic != "private_wage_labor_available" ||
                reserved.Topic != "private_wage_reserved" || paid.Topic != "private_wage_settled" ||
                string.IsNullOrWhiteSpace(paid.Subject) || string.IsNullOrWhiteSpace(paid.Basis) ||
                string.IsNullOrWhiteSpace(offer.Basis) || string.IsNullOrWhiteSpace(labor.Basis) ||
                reserved.Basis != paid.Basis || offer.Basis == labor.Basis ||
                offer.Subject != paid.Subject || labor.Subject != paid.Subject || reserved.Subject != paid.Subject ||
                offer.S("employer") != paid.Subject || offer.S("group") != PrivateEmployment.Group ||
                labor.S("worker_group") != PrivateEmployment.Group || offer.S("task") != PrivateEmployment.Task ||
                labor.S("task") != PrivateEmployment.Task || offer.N("unit_wage") <= 0)
                return false;

            long month = offer.N("as_of"), requested = offer.N("hours"), worked = paid.N("worked_hours");
            if (month <= 0 || labor.N("as_of") != month || requested <= 0 || offer.N("cloth_unmet") <= 0 ||
                requested > offer.N("yarn_needed") || !WageGroupCustody.Matches(requested, offer.N("unit_wage"), reserved.N("reserved_silver")) ||
                requested != reserved.N("offered_hours") || worked <= 0 || worked > requested ||
                worked > availableFiber || worked > usableFrames || worked > labor.N("workers") ||
                labor.N("workers") > labor.N("nonfarm_workers") ||
                !WageGroupCustody.Matches(worked, offer.N("unit_wage"), paid.N("paid_silver")) || paid.N("output_units") != worked || paid.N("fiber_used") != worked ||
                !ValidCohort(paid) || (Tagged(paid) && paid.S("labor_basis") != labor.Basis))
                return false;

            return JournalMatches(reserved, offer, labor, reserved, reserved.N("reserved_silver")) &&
                   JournalMatches(paid, offer, labor, reserved, paid.N("paid_silver"));
        }

        // The World has already authenticated the advertised terms and reply
        // against its committed mailbox. Reconcile this specific reply and the
        // current allocation to both journal rows, including partial fulfilment.
        public static bool ValidateExecution(Fact offer, Fact labor, Fact reserved, Fact paid,
            Observation response, ShiftLaborAllocation allocation, long availableFiber, long usableFrames)
        {
            if (allocation == null || response?.Values == null || !TaggedPayment(paid) ||
                !Validate(offer, labor, reserved, paid, availableFiber, usableFrames)) return false;

            long period = offer.N("as_of"), worked = paid.N("worked_hours"), limit = paid.N("accepted_limit");
            var terms = response.Values;
            string intent = terms.S("intent");
            if (response.Topic != "group_paid_work_response" || response.Status != "received" ||
                string.IsNullOrWhiteSpace(response.Id) || response.Source != "group:" + paid.S("recipient") ||
                response.Recipient != "region:" + paid.Subject || response.SourceMonth != period ||
                response.ReceivedMonth != period || terms.S("task") != offer.S("task") ||
                terms.N("unit_wage", 1) != offer.N("unit_wage") ||
                terms.S("action") != WageWorkDecision.RequestAction || terms.S("business_key") != offer.Basis ||
                terms.N("received_day") <= (period - 1) * 30 || terms.N("received_day") >= period * 30 ||
                terms.N("valid_until") < period * 30 || string.IsNullOrWhiteSpace(terms.S("received_commit")) ||
                string.IsNullOrWhiteSpace(intent) || paid.S("work_intent") != intent ||
                reserved.S("work_intent") != intent || terms.Refs.Count != 1 ||
                string.IsNullOrWhiteSpace(terms.Refs[0]) || terms.Refs[0] == response.Id ||
                !reserved.Refs.Contains(response.Id) || !paid.Refs.Contains(response.Id) ||
                !reserved.Refs.Contains(terms.Refs[0]) || !paid.Refs.Contains(terms.Refs[0]) ||
                limit != reserved.N("accepted_limit") || limit > terms.N("hours") || limit > offer.N("hours") ||
                allocation.Total > limit || worked > allocation.Total)
                return false;

            // The reserved pool may include more than the workers who actually
            // received pay. Never copy a staffing identity onto a smaller shift.
            var bounds = allocation.ForWorked(worked);
            return reserved.S("allocation_identity") == allocation.Identity &&
                reserved.N("eligible_hours", -1) == allocation.Total &&
                reserved.N("trial_available", -1) == allocation.Trial &&
                reserved.N("renewal_available", -1) == allocation.Renewal &&
                reserved.N("distinct_trial", -1) == allocation.DistinctTrial &&
                reserved.N("unidentified_trial", -1) == allocation.UnidentifiedTrial &&
                paid.S("allocation_identity") == allocation.IdentityFor(worked) &&
                paid.N("trial_min", -1) == bounds.TrialMin && paid.N("trial_max", -1) == bounds.TrialMax &&
                paid.N("renewal_min", -1) == bounds.RenewalMin && paid.N("renewal_max", -1) == bounds.RenewalMax;
        }

        private static bool TaggedPayment(Fact paid) =>
            paid != null && Tagged(paid) && paid.S("qualification") == "qualification_unknown";

        private static bool JournalMatches(Fact row, Fact offer, Fact labor, Fact reserved, long remaining)
        {
            if (row.S("employer") != offer.Subject || row.S("recipient") != WageGroupCustody.HolderId(offer.Subject) ||
                row.S("task") != PrivateEmployment.Task || row.S("worker_group") != PrivateEmployment.Group ||
                row.N("unit_wage") != offer.N("unit_wage") || row.N("as_of") != offer.N("as_of") ||
                row.N("term_end") != offer.N("as_of") || !row.Refs.Contains(offer.Basis) ||
                !row.Refs.Contains(labor.Basis) || row.Refs.Distinct(StringComparer.Ordinal).Count() != row.Refs.Count)
                return false;

            const string prefix = "funding/";
            foreach (var part in row.Numbers.Where(n => n.Key.StartsWith(prefix, StringComparison.Ordinal)))
            {
                string source = part.Key.Substring(prefix.Length);
                if (string.IsNullOrWhiteSpace(source) || !offer.Refs.Contains(source) || !row.Refs.Contains(source) ||
                    part.Value <= 0 || part.Value > remaining || part.Value > reserved.N(part.Key))
                    return false;
                remaining -= part.Value;
            }
            return remaining == 0;
        }

        // A pre-existing untagged journal is still readable at wallet scope.
        // Never reconstruct a specific cohort or a skill from that old evidence.
        internal static bool Tagged(Record row) => row.Text.ContainsKey("work_cohort") ||
            row.Text.ContainsKey("labor_basis") || row.Numbers.ContainsKey("cohort_workers");

        internal static bool ValidCohort(Fact row) => !Tagged(row) ||
            (!string.IsNullOrWhiteSpace(row.S("work_cohort")) && !string.IsNullOrWhiteSpace(row.S("labor_basis")) &&
             row.Refs.Contains(row.S("labor_basis")) && row.N("cohort_workers") > 0 &&
             row.N("cohort_workers") == row.N("worked_hours"));
    }
}
