using System;
using System.Linq;

namespace MingMo.Core.People.Nature
{
    // Reconcile one committed social and productive cutoff. The care and
    // nonfarm rows are disjoint uses of the same workforce. No assignment
    // to a particular household, hourly shift or clinical case follows.
    public sealed class CommittedWorkCapacity
    {
        public CommittedSociety Society { get; }
        public ResidentProjection Nonfarm { get; }
        public long NonfarmUsed { get; }
        public long PaidWork { get; }
        public long OtherNonfarmUsed => NonfarmUsed - PaidWork;
        public long NonfarmUnused => Nonfarm.People - NonfarmUsed;
        public long UnavailableBeforeAssignments { get; }

        private CommittedWorkCapacity(CommittedSociety society, ResidentProjection nonfarm,
            long used, long paid, long unavailable)
        {
            Society = society;
            Nonfarm = nonfarm;
            NonfarmUsed = used;
            PaidWork = paid;
            UnavailableBeforeAssignments = unavailable;
        }

        public static CommittedWorkCapacity Read(Batch batch, string region)
        {
            if (batch == null || batch.Month <= 0 || string.IsNullOrWhiteSpace(region) ||
                !batch.Regions.TryGetValue(region, out var settled) ||
                !batch.Industry.TryGetValue(region, out var industry) ||
                !batch.Facts.TryGetValue("environment", out var facts))
                throw new ArgumentException("A completed regional work allocation is required.");
            Fact Need(string topic)
            {
                var row = facts.SingleOrDefault(f => f.Topic == topic && f.Subject == region);
                if (row == null || row.N("month") != batch.Month || row.N("day") != batch.CutoffExclusive)
                    throw new ArgumentException("Missing or stale work fact: " + topic);
                return row;
            }
            long Units(Fact row, string key) => row.Numbers.TryGetValue(key, out long n) && n >= 0
                ? n : throw new ArgumentException("Missing or negative work units: " + key);

            var social = Need("region_social_settled");
            var society = CommittedSociety.Read(batch.Id, social);
            var allocation = Need("industrial_labor");
            long unavailable;
            checked
            {
                long allocated = Units(social, "care_workers") + Units(social, "students") +
                    Units(social, "teachers") + Units(social, "qualified_service_workers") +
                    Units(social, "household_formation_workers") + Units(social, "public_labor_used") +
                    Units(social, "service_workers") + Units(social, "productive_workers");
                // The residual includes nutrition loss. It cannot identify
                // anyone as ill or be charged again to the paid group.
                unavailable = Units(social, "working_age") - allocated;
                long patients = social.Numbers.ContainsKey("treatment_patient_days")
                    ? Math.Min(Units(social, "working_age"), (Units(social, "treatment_patient_days") + 29) / 30)
                    : Units(social, "care_need");
                if (unavailable < patients ||
                    Units(social, "care_need") != Units(social, "care_completed") + Units(social, "care_waiting"))
                    throw new ArgumentException("Care demand or occupied social workforce exceeds the cutoff.");
                long production = Units(social, "productive_workers");
                if (social.Numbers.ContainsKey("productive_after_housing") || social.Numbers.ContainsKey("housing_work_loss"))
                {
                    production -= Units(social, "housing_work_loss");
                    if (production != Units(social, "productive_after_housing"))
                        throw new ArgumentException("Housing losses do not match the productive workforce.");
                }
                long remaining = production - Units(allocation, "land_labor_used") - Units(allocation, "bast_establishment_workers");
                if (Units(allocation, "workers") != settled.NonfarmWorkers ||
                    settled.NonfarmWorkers != Math.Min(remaining, Units(allocation, "requested")) ||
                    Units(allocation, "agricultural_workers") != settled.AbleWorkers ||
                    settled.NonfarmWorkers + settled.AbleWorkers != remaining)
                    throw new ArgumentException("Industrial and agricultural work reuse a prior allocation.");
            }

            var choice = facts.SingleOrDefault(f => f.Topic == "private_wage_labor_available" && f.Subject == region);
            var paid = batch.Facts.TryGetValue("settlement", out var journal)
                ? journal.SingleOrDefault(f => f.Topic == "private_wage_settled" && f.Subject == region) : null;
            var split = WageWorkPartition.Read(region, batch.Month, settled.NonfarmWorkers, choice, paid);
            long worked = split.Slices.Where(s => s.Labels.ContainsKey("pay_basis")).Sum(s => s.People);
            if (worked > industry.WorkersUsed || industry.WorkersUsed > split.People ||
                worked > industry.YarnProduced || worked > industry.FiberUsed)
                throw new ArgumentException("Payroll does not fit actual production.");
            return new CommittedWorkCapacity(society, split, industry.WorkersUsed, worked, unavailable);
        }
    }
}
