using System;

namespace MingMo.Core.People.Nature
{
    // Worker-months already removed from the original Society labor pool.
    // This record can assign provenance but cannot debit the pool again.
    public sealed class HouseholdCareAttribution
    {
        public const string AuthorizedTopic = "resident_household_care_committed";
        public const string PerformedTopic = "resident_household_care_performed";
        public long WorkerMonths { get; }
        public long UnattributedWorkerMonths { get; }
        public string Source { get; }
        public string Fulfillment { get; }

        private HouseholdCareAttribution(CommittedSociety social, Fact performed, long used, long unassigned)
        {
            Source = social.Cutoff;
            Fulfillment = performed.Basis;
            WorkerMonths = used;
            UnattributedWorkerMonths = unassigned;
        }

        // Caller provides the already validated placements and the spent total
        // from the sole World ledger. World owns uniqueness of both the care
        // authorization and the fulfillment in this social cutoff.
        public static HouseholdCareAttribution Read(CommittedSociety social, ResidentPlacement caregiver,
            ResidentPlacement dependent, string caregiverCustody, string dependentCustody,
            Fact authorized, Fact performed, long previouslyAttributed, long previouslyAttributedToCaregiver)
        {
            if (social == null || social.Month <= 0 || social.Day <= 0 || social.Day % 30 != 0 ||
                social.Day / 30 != social.Month || previouslyAttributed < 0 || previouslyAttributedToCaregiver != 0 ||
                previouslyAttributed > social.OrdinaryCareWorkerMonths || caregiver == null || dependent == null ||
                caregiver.Person == dependent.Person || caregiver.Household != dependent.Household ||
                string.IsNullOrWhiteSpace(caregiverCustody) || string.IsNullOrWhiteSpace(dependentCustody) ||
                caregiverCustody == dependentCustody || authorized == null || performed == null)
                return null;

            bool AtSite(ResidentPlacement resident) => resident.Alive && resident.TransitTicket.Length == 0 &&
                resident.LastRegion == social.Region && resident.LastChangedDay <= social.Day;
            bool SameParties(Fact row) => row.Subject == caregiver.Person && row.S("dependent") == dependent.Person &&
                row.S("household") == caregiver.Household && row.S("region") == social.Region &&
                !string.IsNullOrWhiteSpace(row.Basis);
            long approvedDay = authorized.N("day", -1);
            long used = performed.N("worker_months", -1);
            long remaining = social.OrdinaryCareWorkerMonths - previouslyAttributed;
            if (!AtSite(caregiver) || !AtSite(dependent) || !SameParties(authorized) || !SameParties(performed) ||
                authorized.Topic != AuthorizedTopic || performed.Topic != PerformedTopic ||
                approvedDay <= 0 || approvedDay >= social.Day || approvedDay < caregiver.LastChangedDay ||
                approvedDay < dependent.LastChangedDay || authorized.N("through_day", -1) < social.Day ||
                !authorized.Refs.Contains(caregiverCustody) || !authorized.Refs.Contains(dependentCustody) ||
                performed.Basis == authorized.Basis || performed.N("day", -1) != social.Day ||
                performed.S("authorization") != authorized.Basis || performed.S("cutoff") != social.Cutoff ||
                !performed.Refs.Contains(authorized.Basis) || !performed.Refs.Contains(social.Cutoff) ||
                used != 1 || used > authorized.N("worker_months", -1) || used > remaining)
                return null;

            return new HouseholdCareAttribution(social, performed, used, remaining - used);
        }
    }
}
