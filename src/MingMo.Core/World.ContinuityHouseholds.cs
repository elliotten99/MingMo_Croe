using System;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // The daily labour proposal has already held back unpaid care time.
        // Engineering consumption is cumulative within this month. Its daily
        // increment must fit today's proposal even if earlier days had slack.
        private void PlanHouseholdMonth(int day, WorldState closed, DomainState plan)
        {
            int elapsed = (day - 1) % 30;
            foreach (string id in opening.Regions.Keys)
            {
                var prior = closed.Domains[DayFrame].Rows["local/" + id];
                var local = plan.Rows["local/" + id];
                long Last(string key) => elapsed == 0 ? 0 : prior.N(key);
                void Count(string key, long units) => local.Numbers[key] = checked(Last(key) + units);
                long project = local.N("canal_workers") - Last("canal_workers");
                if (local.N("day") != day || Last("house_month_days") != elapsed ||
                    project < 0 || project > local.N("house_work_cap"))
                    throw new InvalidOperationException("Inconsistent household or canal day.");
                if (local.N("ration_away") != prior.N("crew_away"))
                    throw new InvalidOperationException("Traveller meal and home headcount disagree");
                Continuity.Vitality.Accumulate(local, Count);
                Count("house_month_days", 1);
                Count("house_work_days", local.N("house_work_cap"));
                if (local.N("initiative_workers") != 0 || Last("house_initiative_days") != 0)
                    Count("house_initiative_days", local.N("initiative_workers"));
                Count("house_health_points", local.N("house_health_load"));
                Count("house_training_days", local.N("house_training_open"));
                Count("house_formation_days", local.N("house_formation_open"));
                Count("house_move_days", local.N("house_seek_move"));
                Count("house_care_days", local.N("house_care_hold"));
            }
        }

        // Only the social settlement receives aggregate windows. The private
        // payroll and the set of prospective carers never leave the read cut.
        private void ProjectHouseholdMonth(string domain, MonthInput input, DomainState plan)
        {
            if (domain != "environment" || !UsesWorldDay) return;
            foreach (string id in opening.Regions.Keys)
            {
                var local = plan.Rows["local/" + id];
                if (local.N("day") != input.Day || local.N("house_month_days") != 30)
                    throw new InvalidOperationException("A full household interval is required.");
                var summary = input.Environment.Row("household/" + id);
                foreach (string key in new[] { "house_month_days", "house_work_days", "house_health_points",
                    "house_training_days", "house_formation_days", "house_move_days", "house_care_days",
                    "house_unfed_milli_days", "house_missed_days", "house_light_days", "house_full_days" })
                    summary.Numbers[key] = local.N(key);
                summary.Numbers["house_canal_days"] = local.N("canal_workers");
                summary.Numbers["house_service_days"] = local.N("service_days");
                long initiative = local.N("house_initiative_days");
                if (initiative != 0) summary.Numbers["house_initiative_days"] = initiative;
                summary.Numbers["house_work_limit"] = (local.N("house_work_days") - local.N("canal_workers")
                    - local.N("service_days") - initiative) / 30;
            }
        }
    }
}
