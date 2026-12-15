namespace MingMo.Core.People.Nature
{
    public enum HouseholdCareFilingStatus
    {
        SourceUnavailable, AuthorityUnavailable, AwaitingEvidence, AlreadyFulfilled, Ready
    }

    public static class HouseholdCareFiling
    {
        // Locate the settled source period by the original agreement. The
        // filing month never supplies a substitute worker-month.
        public static int? SourceMonth(long signedServiceMonth, int filingDay, int closedDay, int closedMonth)
        {
            if (signedServiceMonth <= 0 || signedServiceMonth > closedMonth || filingDay <= 0 ||
                closedDay != filingDay - 1 || signedServiceMonth * 30 > closedDay)
                return null;
            return (int)signedServiceMonth;
        }

        // World independently validates actor, witness identity, actual service
        // posting and the sole period ledger. This gate never claims a slot.
        public static HouseholdCareFilingStatus Read(long signedServiceMonth, long actualServiceDay,
            long authorizedDay, long validThroughDay, long revokedDay, int filingDay, int closedDay, int closedMonth,
            long witnessReceivedDay, bool alreadyFulfilled)
        {
            var month = SourceMonth(signedServiceMonth, filingDay, closedDay, closedMonth);
            if (!month.HasValue || actualServiceDay != (long)month.Value * 30)
                return HouseholdCareFilingStatus.SourceUnavailable;
            if (alreadyFulfilled) return HouseholdCareFilingStatus.AlreadyFulfilled;
            if (authorizedDay <= 0 || authorizedDay >= actualServiceDay || validThroughDay < filingDay ||
                revokedDay < 0 || (revokedDay > 0 && revokedDay <= filingDay))
                return HouseholdCareFilingStatus.AuthorityUnavailable;
            if (witnessReceivedDay <= actualServiceDay || witnessReceivedDay > closedDay)
                return HouseholdCareFilingStatus.AwaitingEvidence;
            return HouseholdCareFilingStatus.Ready;
        }
    }
}
