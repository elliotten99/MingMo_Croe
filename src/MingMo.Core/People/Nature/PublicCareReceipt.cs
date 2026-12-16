using System;
using System.Globalization;

namespace MingMo.Core.People.Nature
{
    public sealed class PublicCareReceipt
    {
        public string Region { get; }
        public string CompletionId { get; }
        public string WorkId { get; }
        public int CompletionMonth { get; }
        public int WorkMonth { get; }
        public long Completed { get; }
        public long WorkUsed { get; }

        private PublicCareReceipt(string region, int completionMonth, int workMonth, long care,
            long work, string completionId, string workId)
        {
            Region = region;
            CompletionMonth = completionMonth;
            WorkMonth = workMonth;
            Completed = care;
            WorkUsed = work;
            CompletionId = completionId;
            WorkId = workId;
        }

        // Consume a public-domain result from World at the next cutoff. The
        // society history independently bounds its real work at the earlier shift.
        public static PublicCareReceipt Read(Fact completion, string region, int currentMonth, SocietyAudit work)
        {
            if (completion == null || work == null || currentMonth < 3 ||
                completion.Topic != "local_recovery_completed" || completion.Subject != region ||
                completion.S("region") != region || completion.S("service") != "care" ||
                completion.S("purpose") != "recovery_service" ||
                completion.N("as_of", -1) != currentMonth - 1 ||
                completion.N("labor_month", -1) != currentMonth - 2 ||
                string.IsNullOrWhiteSpace(completion.Basis))
                return null;

            int workMonth = currentMonth - 2;
            string workId = "region_social_settled/" + region + "/" + workMonth.ToString(CultureInfo.InvariantCulture);
            long care = completion.N("care_units"), workers = completion.N("workers_used");
            long volunteers = completion.N("volunteer_workers", -1), substitutes = completion.N("substitutes_worked", -1);
            long grant = completion.N("grant_sessions", -1), cloth = completion.N("cloth_used", -1);
            if (care <= 0 || care != completion.N("service_units") || workers != care ||
                workers > work.PublicLaborUsed || !completion.Refs.Contains(workId) ||
                volunteers < 0 || volunteers > workers || substitutes != workers - volunteers ||
                grant < 0 || grant > care || cloth != care - grant)
                return null;

            string completionId = "local_recovery_completed/" + region + "/" +
                (currentMonth - 1).ToString(CultureInfo.InvariantCulture);
            return new PublicCareReceipt(region, currentMonth - 1, workMonth, care, workers, completionId, workId);
        }
    }
}
