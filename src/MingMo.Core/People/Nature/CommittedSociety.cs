using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace MingMo.Core.People.Nature
{
    // These are margins at the social rule's own cutoff, not a jointly sampled
    // household or personal health/work profile and not a second population ledger.
    public sealed class CommittedSociety
    {
        public string Region { get; }
        public string Cutoff { get; }
        public long Month { get; }
        public long Day { get; }
        public long OrdinaryCareWorkerMonths => Margins["care_workers"] - Margins["medicine_care_workers"];
        public IReadOnlyDictionary<string, long> Margins { get; }

        private CommittedSociety(string region, string cutoff, long month, long day, IDictionary<string, long> margins)
        {
            Region = region;
            Cutoff = cutoff;
            Month = month;
            Day = day;
            Margins = new ReadOnlyDictionary<string, long>(margins);
        }

        public static CommittedSociety Read(string cutoff, Fact report)
        {
            if (string.IsNullOrWhiteSpace(cutoff) || report == null ||
                report.Topic != "region_social_settled" || string.IsNullOrWhiteSpace(report.Subject))
                throw new ArgumentException("A committed regional society report is required");

            var margins = new SortedDictionary<string, long>(StringComparer.Ordinal);
            foreach (string field in new[] { "people", "dependents", "working_age", "household_units",
                         "care_need", "care_waiting", "care_completed", "external_care_completed",
                         "care_workers", "medicine_used", "medicine_care_workers", "productive_workers",
                         "productive_units", "qualified", "qualified_productive", "clerical_service_workers",
                         "public_labor_used", "household_food_need" })
            {
                if (!report.Numbers.TryGetValue(field, out long amount) || amount < 0)
                    throw new ArgumentException("The society report is missing a nonnegative " + field, nameof(report));
                margins.Add(field, amount);
            }
            if (checked(margins["dependents"] + margins["working_age"]) != margins["people"])
                throw new ArgumentException("Age margins do not cover this social cutoff", nameof(report));
            if (margins["medicine_care_workers"] > margins["care_workers"])
                throw new ArgumentException("Medicine workers exceed the actual care workers", nameof(report));
            return new CommittedSociety(report.Subject, cutoff, report.N("month"), report.N("day"), margins);
        }
    }
}
