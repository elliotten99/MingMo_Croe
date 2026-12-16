using MingMo.Core.People.Nature;

internal static class HouseholdCareFilingChecks
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        HouseholdCareFilingStatus File(int day, int lastClosedMonth, int witness = 59, int authorized = 29,
            int through = 62, int revoked = 0, bool paid = false, int serviceMonth = 1, int serviceDay = 30) =>
            HouseholdCareFiling.Read(serviceMonth, serviceDay, authorized, through, revoked, day, day - 1,
                lastClosedMonth, witness, paid);

        Require(HouseholdCareFiling.SourceMonth(1, 61, 60, 2) == 1 &&
            HouseholdCareFiling.SourceMonth(2, 59, 58, 1) == null &&
            HouseholdCareFiling.SourceMonth(1, 30, 29, 0) == null &&
            HouseholdCareFiling.SourceMonth(1, 61, 59, 2) == null,
            "Filing replaced the source month, anticipated a posting, or used a stale closed day.");
        Require(File(59, 1) == HouseholdCareFilingStatus.AwaitingEvidence &&
            File(61, 2) == HouseholdCareFilingStatus.Ready &&
            File(61, 2, witness: 61) == HouseholdCareFilingStatus.AwaitingEvidence &&
            File(62, 2, witness: 61) == HouseholdCareFilingStatus.Ready,
            "The witness was read before commitment or could not be read after the month changed.");
        Require(File(61, 2, serviceMonth: 2) == HouseholdCareFilingStatus.SourceUnavailable &&
            File(61, 2, authorized: 30) == HouseholdCareFilingStatus.AuthorityUnavailable &&
            File(61, 2, through: 60) == HouseholdCareFilingStatus.AuthorityUnavailable &&
            File(61, 2, revoked: 61) == HouseholdCareFilingStatus.AuthorityUnavailable &&
            File(62, 2, revoked: 61, paid: true) == HouseholdCareFilingStatus.AlreadyFulfilled,
            "Authority was invented late, an unrelated month's work was used, or revocation rewrote prior fulfillment.");

        // Model the single authoritative source balance, not a second posting.
        // A and B have independently established rights to seek the actual slot.
        long before = 1;
        long Remainder(HouseholdCareFilingStatus filing) =>
            filing == HouseholdCareFilingStatus.Ready ? before - 1 : before;
        long fromFirst = Remainder(File(61, 2));
        long afterRevocation = Remainder(File(61, 2, revoked: 61));
        Require(fromFirst == 0 && afterRevocation == 1 &&
            Remainder(File(62, 2, paid: true)) == 1 &&
            File(62, 2, witness: 61) == HouseholdCareFilingStatus.Ready,
            "Denied or repeated filing used the old slot, or a genuine next-day filing could not compete for it.");
        Console.WriteLine("Controlled M1/D30 service, D59 witness: D59 cannot read its own open-day evidence; D61 may read only the original M1 source. D61 witness is readable D62.");
        Console.WriteLine("D61 lost authority leaves the original slot for another lawful D62 case; an already fulfilled filing never posts again. The NAT check does not write World.");
    }
}
