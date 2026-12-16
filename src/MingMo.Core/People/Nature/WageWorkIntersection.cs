using System;

namespace MingMo.Core.People.Nature
{
    public static class WageWorkIntersection
    {
        // Limits supplied by World for one task and one committed holder. An
        // addressed offer caps work, not the number of people who know about it.
        // freeWithinWilling is a guaranteed count INSIDE this choice, after
        // competing uses. It must not be a regional manpower margin.
        public static (long Total, long TrialMin, long TrialMax, long RenewalMin, long RenewalMax) Read(
            string region, int month, long nonfarmWorkers, Fact willingness, long receivedOfferLimit,
            long freeWithinWilling, long? provedFreeRenewers = null)
        {
            WageWorkPartition.Read(region, month, nonfarmWorkers, willingness, null);
            long renewals = willingness.N("renewal_willing_lower_bound");
            long proved = provedFreeRenewers ?? 0;
            if (receivedOfferLimit < 0 || freeWithinWilling < 0 || freeWithinWilling > willingness.N("workers") ||
                proved < 0 || proved > renewals || proved > freeWithinWilling)
                throw new ArgumentException("Shift evidence exceeds this choice.");
            if (proved > 0 && (string.IsNullOrWhiteSpace(willingness.S("prior_work_cohort")) ||
                string.IsNullOrWhiteSpace(willingness.S("payment_receipt")) ||
                string.IsNullOrWhiteSpace(willingness.S("prior_shift"))))
                throw new ArgumentException("Renewal requires the prior paid cohort and delivered evidence.");

            // At most 'renewals' of the free workers could be renewal choices.
            // Only the balance is guaranteed trial capacity. A receipt alone
            // never proves any returning worker is in this day's free set.
            long trial = Math.Max(0, freeWithinWilling - renewals);
            long total = Math.Min(receivedOfferLimit, checked(trial + proved));
            return (total, Math.Max(0, total - proved), Math.Min(total, trial),
                Math.Max(0, total - trial), Math.Min(total, proved));
        }

        // Use the identical availability bounds again after material, equipment
        // and funding limits. A narrower cleared pool never widens at posting.
        public static ResidentProjection ReadCleared(string region, int month, long nonfarmWorkers,
            Fact willingness, Fact paid, long receivedOfferLimit, long freeWithinWilling,
            long? provedFreeRenewers = null)
        {
            if (paid == null || paid.N("worked_hours") > receivedOfferLimit)
                throw new ArgumentException("Actual work must fit the received offer.");
            long worked = paid.N("worked_hours");
            var allowed = Read(region, month, nonfarmWorkers, willingness, worked,
                freeWithinWilling, provedFreeRenewers);
            if (allowed.Total != worked)
                throw new ArgumentException("Worked amount exceeds the cleared shift.");
            return WageWorkPartition.Project(region, month, nonfarmWorkers, willingness, paid,
                (allowed.TrialMin, allowed.TrialMax));
        }
    }
}
