using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.Livelihood
{
    // Regional producer, not a private merchant. The offer reveals terms to
    // the addressed worker pool only. It conveys no cash or rights in the sale.
    public static class RegionalShiftOffer
    {
        private static bool FundedTerms(Fact offer, int day)
        {
            return day > 0 && offer != null && offer.Topic == "private_wage_offer" &&
                !string.IsNullOrWhiteSpace(offer.Subject) && !string.IsNullOrWhiteSpace(offer.Basis) &&
                offer.S("employer") == offer.Subject && offer.S("task") == PrivateEmployment.Task &&
                offer.S("group") == PrivateEmployment.Group && offer.N("as_of") == (day - 1) / 30 + 1 &&
                offer.N("hours") > 0 && offer.N("unit_wage") > 0 && offer.N("cloth_unmet") > 0 &&
                offer.N("hours") <= offer.N("yarn_needed") && offer.Refs.Count > 0 &&
                !offer.Refs.Any(string.IsNullOrWhiteSpace) &&
                offer.Refs.Distinct(StringComparer.Ordinal).Count() == offer.Refs.Count;
        }

        // Called on the draft immediately after World has held the cash and
        // verified its receipts, before it consumes the inputs or releases money.
        // The balance is a funded gap, not permission to hire a different group.
        public static long ValidatePlacement(Fact offer, Account employer, Account holder,
            IReadOnlyDictionary<string, long> funds, long worked, long availableFiber,
            long usableFrames, int day)
        {
            if (!FundedTerms(offer, day) || employer == null || holder == null || funds == null ||
                employer.Id != offer.Subject || employer.Location != offer.Subject ||
                holder.Id != WageGroupCustody.HolderId(offer.Subject) ||
                holder.Location != offer.Subject || holder.People != 0 ||
                employer.WorkingCapital < 0 || employer.Silver < employer.WorkingCapital ||
                employer.Silver - employer.WorkingCapital < Math.Max(2, employer.Need / 3) ||
                availableFiber != employer.Fiber || availableFiber < 0 || usableFrames < 0)
                throw new InvalidOperationException("Invalid regional shift terms, employer, wallet or retained resources.");

            long hours = offer.N("hours"), remaining = checked(hours * offer.N("unit_wage"));
            // One realized payment can have both a net commercial share and an
            // original cotton share. Check the combined backing on that ID only.
            foreach (var entry in funds)
            {
                if (entry.Key == "capital/" + offer.Basis && offer.N("own_capital") == entry.Value &&
                    entry.Value > 0 && entry.Value <= remaining && offer.Refs.Contains(entry.Key))
                {
                    remaining -= entry.Value;
                    continue;
                }
                long cotton = employer.N("cotton_proceeds/" + entry.Key);
                long margin = employer.N("commercial_proceeds/" + entry.Key);
                if (!offer.Refs.Contains(entry.Key) || entry.Value <= 0 || entry.Value > remaining ||
                    cotton < 0 || margin < 0 || entry.Value - cotton > margin)
                    throw new InvalidOperationException("Shift funding is not backed by the employer's current proceeds.");
                remaining -= entry.Value;
            }

            long capacity = Math.Min(hours, Math.Min(availableFiber, usableFrames));
            if (remaining != 0 || worked < 0 || worked > capacity || worked > employer.NonfarmWorkers)
                throw new InvalidOperationException("Unfunded or physically impossible regional shift.");
            return capacity - worked;
        }

        // A reply is conditional on this trial pool. It cannot recruit another
        // address, a previous payee, or people from a generic qualification count.
        // World verifies the reply against its original advertised terms and
        // current policy before passing the allocated nonfarm pool here.
        public static long ReadTrialLimit(string region, string businessKey, string holder,
            long workforce, Observation response, ShiftLaborAllocation allocation, int day)
        {
            if (day <= 0 || string.IsNullOrWhiteSpace(region) || string.IsNullOrWhiteSpace(businessKey) ||
                holder != WageGroupCustody.HolderId(region) || response?.Values == null || allocation == null)
                return 0;
            int month = (day - 1) / 30 + 1;
            var v = response.Values;
            long read = v.N("read_day"), sent = v.N("sent_day"), due = v.N("due_day"), reached = v.N("received_day");
            if (!allocation.MatchesTrial(region, month, workforce) ||
                response.Topic != "group_paid_work_response" || response.Status != "received" ||
                response.Source != "group:" + holder || response.Recipient != "region:" + region ||
                response.SourceMonth != month || response.DueMonth != month || response.ReceivedMonth != month ||
                string.IsNullOrWhiteSpace(response.Id) || string.IsNullOrWhiteSpace(v.S("received_commit")) ||
                v.Refs.Count != 1 || string.IsNullOrWhiteSpace(v.Refs[0]) || v.Refs[0] == response.Id ||
                read <= (month - 1) * 30L || read >= sent || sent >= due || due > reached || reached >= day ||
                v.N("valid_until") < day || v.S("business_key") != businessKey ||
                v.S("task") != PrivateEmployment.Task || v.S("action") != WageWorkDecision.RequestAction ||
                v.S("approach") != "conditional_trial" || v.S("hour_basis") != "conditional_trial_ceiling" ||
                v.S("trial_policy") != "private_employment/trial_workers" || string.IsNullOrWhiteSpace(v.S("intent")) ||
                v.N("committed_hours", -1) != 0 || v.N("hours") <= 0)
                return 0;
            return Math.Min(v.N("hours"), Math.Min(allocation.Total, allocation.Trial));
        }

        // Select only from the current eligible pool and the employer's matched
        // reserve. No cash, labour or unused capacity is transferred by this read.
        public static long SelectWork(Fact offer, Account employer, Account holder,
            IReadOnlyDictionary<string, long> funds, Observation response, ShiftLaborAllocation allocation,
            long availableFiber, long usableFrames, int day)
        {
            long capacity = ValidatePlacement(offer, employer, holder, funds, 0, availableFiber, usableFrames, day);
            if (response?.Values == null || response.Values.N("unit_wage", 1) != offer.N("unit_wage")) return 0;
            long trial = ReadTrialLimit(offer.Subject, offer.Basis, holder.Id, employer.NonfarmWorkers,
                response, allocation, day);
            return Math.Min(capacity, trial);
        }

        // Input comes from PlanRecruitment on the committed producer view.
        // World owns the actual sending date, transit and delivery markers.
        public static Signal Create(Fact offer, int sentDay)
        {
            if (!FundedTerms(offer, sentDay)) return null;
            string holder = WageGroupCustody.HolderId(offer.Subject);
            var signal = new Signal { Sender = "region:" + offer.Subject, Recipient = "group:" + holder,
                Topic = WageWorkDecision.OfferTopic, Lag = 1 };
            var terms = signal.Values;
            terms.Text["offer"] = offer.Basis;
            terms.Text["business_key"] = offer.Basis;
            terms.Text["recipient"] = holder;
            terms.Text["region"] = terms.Text["payer"] = offer.Subject;
            terms.Text["task"] = PrivateEmployment.Task;
            terms.Numbers["hours"] = offer.N("hours");
            terms.Numbers["unit_wage"] = offer.N("unit_wage");
            terms.Numbers["as_of"] = offer.N("as_of");
            terms.Numbers["valid_until"] = checked(offer.N("as_of") * 30);
            terms.Refs.Add(offer.Basis);
            return signal;
        }

        // Current demand must have been replanned against current free funds.
        // A replacement funding receipt need not be disclosed to workers.
        // This is a ceiling for the decision, never consent or a reservation.
        public static long Read(Observation arrived, Fact offer, int day)
        {
            if (!FundedTerms(offer, day) || arrived?.Values == null || arrived.Status != "received" ||
                arrived.Topic != WageWorkDecision.OfferTopic || string.IsNullOrWhiteSpace(arrived.Id) ||
                arrived.Source != "region:" + offer.Subject) return 0;
            var terms = arrived.Values;
            string holder = WageGroupCustody.HolderId(offer.Subject);
            long month = offer.N("as_of"), sent = terms.N("sent_day"), due = terms.N("due_day");
            long received = terms.N("received_day");
            if (arrived.Recipient != "group:" + holder || terms.S("recipient") != holder ||
                arrived.SourceMonth != month || arrived.DueMonth != month || arrived.ReceivedMonth != month ||
                sent <= (month - 1) * 30 || due <= sent || received < due || received >= day ||
                string.IsNullOrWhiteSpace(terms.S("received_commit")) ||
                terms.N("as_of") != month || terms.N("valid_until") != month * 30 ||
                terms.S("offer") != offer.Basis || terms.S("business_key") != offer.Basis ||
                terms.Refs.Count != 1 || terms.Refs[0] != offer.Basis ||
                terms.S("task") != offer.S("task") || terms.S("region") != offer.Subject ||
                terms.S("payer") != offer.Subject || terms.N("hours") <= 0 ||
                terms.N("unit_wage") != offer.N("unit_wage")) return 0;
            return Math.Min(terms.N("hours"), offer.N("hours"));
        }
    }
}
