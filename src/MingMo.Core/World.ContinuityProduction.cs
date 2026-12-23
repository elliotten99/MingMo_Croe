using System;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private void PlanProductionDay(int day, WorldState closed, DomainState plan)
        {
            long Sow(string id) => SowingThrough(closed, plan, id, HouseholdMeal).N("crew");
            if (atlas == null || options.Parameters.TryGetValue("v5/autonomy", out var o) && o.N("enabled", 1) == 0)
            {
                ProductionClock.Plan(day, opening, options, closed, plan, Sow);
                return;
            }

            bool KeepForField(string id, string task, long used)
            {
                var person = Participant(plan, id, "cultivator", 1, day);
                var local = plan.Rows["local/" + id];
                var old = closed.Domains[DayFrame].Rows["local/" + id];
                var shop = closed.Domains["nonfarm"].Rows[id];
                var actor = Outlook(person, local, day, 8);
                // The meal reservation and the crop calendar are known now.
                // Harvest yield and today's stoppages are not. Paid presence
                // comes from household verification of a delivered notice.
                long gap = local.N("harvest_gap"), need = local.N("harvest_need");
                long paid = local.N("house_paid_present");
                long field = 1 + (gap > 0 ? 1 : 0) + (gap > need / 2 ? 1 : 0) +
                    (local.S("prod_stage") == "harvest" ? 1 : 0) + (old.N("window_gap") > 0 ? 1 : 0) +
                    (old.N("prod_farm_short_days") > 0 ? 1 : 0);
                long unmet = local.N("prod_grain_gap") - local.N("prod_protected_gap");
                if (unmet > 0 && local.N("prod_history_gap") > 0)
                    field += 1;
                long shopValue = 4 + Math.Min(2, shop.N("cloth_unmet")) + (paid > 0 ? 1 : 0) +
                    (old.N("prod_unfilled_days") > 0 ? 1 : 0);
                long cost = shop.N("labor_used") < shop.N("labor_granted") ? 1 : 0;
                var tend = OptionFor("field", "tend_grain", id, id, field, 0, hours: 8);
                var make = OptionFor("workshop", task, id, "workshop/" + id, shopValue, cost, risk: 1, hours: 8);
                var choice = LocalChoice.Select(actor, day, id, "household_livelihood", new[] { tend, make });
                choice.Text["task"] = task;
                choice.Numbers["workshop_before"] = used;
                choice.Numbers["paid_present"] = paid;
                choice.Numbers["harvest_gap"] = gap;
                choice.Numbers["harvest_need"] = need;
                choice.Numbers["next_unprotected"] = unmet;
                choice.Numbers["cloth_unmet"] = shop.N("cloth_unmet");
                choice.Numbers["farm_short_days"] = old.N("prod_farm_short_days");
                choice.Numbers["unfilled_days"] = old.N("prod_unfilled_days");
                plan.Rows.Add("field_choice/" + id, choice);
                return choice.S("choice") == "field";
            }
            ProductionClock.PlanShifts(day, opening, options, closed, plan, Sow, KeepForField);
        }

        private void ProjectProductionMonth(string domain, MonthInput input, DomainState plan)
        {
            if (!UsesWorldDay || (domain != "environment" && domain != "nonfarm")) return;
            foreach (string id in opening.Regions.Keys)
            {
                var row = plan.Rows["local/" + id];
                if (row.N("day") != input.Day || row.N("prod_days") != ProductionClock.Period ||
                    !ProductionClock.WorkshopReconciles(row))
                    throw new InvalidOperationException("Incomplete daily field or workshop window.");
                if (domain == "nonfarm")
                {
                    ProductionClock.ProjectShop(row, input, id);
                    ProjectResources(input, plan, id);
                    ProjectCraft(input, plan, id);
                    continue;
                }
                var household = input.Environment.Rows["household/" + id];
                if (row.N("prod_net_days") + row.N("prod_public_days") !=
                    household.N("house_work_days") - household.N("house_canal_days"))
                    throw new InvalidOperationException("Field and workshop hours overlap a public shift.");
                var window = input.Environment.Row("field/" + id);
                foreach (var key in ProductionClock.FieldKeys) window.Numbers[key] = row.N(key);
                foreach (var key in new[] { "prod_requested", "prod_area", "prod_cycle_area", "prod_cycle_limit",
                    "prod_farm_remainder", "prod_cycle_seconds", "prod_cycle_intensity_seconds" })
                    if (row.Numbers.TryGetValue(key, out long n)) window.Numbers[key] = n;
                if(gardenSites.Contains(id))GardenClock.Project(plan.Rows[GardenClock.Plot(id)],window);
                if (sowingEnabled)
                {
                    SowingClock.Project(plan.Rows[SowingClock.Row + id], window);
                    FieldArea.Project(row, window);
                }
                if (soilEnabled) SoilClock.Project(plan.Rows[SoilClock.Row + id], window);
                window.Text["prod_stage"] = row.S("prod_stage");
                window.Numbers["prod_bast_prepared"] = row.N("prod_ready/bast");
            }
        }

        private void DeliverProductionDay(int day, DomainState frame)
        {
            if (day % ProductionClock.Period != 0) return;
            var batch = state.Batches[state.Month];
            var field = batch.Facts["environment"].Where(f => f.Topic == "field_work")
                .ToDictionary(f => f.Subject, StringComparer.Ordinal);
            foreach (string id in opening.Regions.Keys)
            {
                var row = frame.Rows["local/" + id];
                var result = field[id];
                var industry = batch.Industry[id];
                if (result.N("active") == 1)
                {
                    row.Numbers["prod_cycle_limit"] = result.N("cycle_limit");
                    row.Numbers["prod_cycle_area"] = result.N("cycle_area");
                    row.Numbers["prod_cycle_seconds"] = result.N("cycle_seconds");
                    if (sowingEnabled)
                    {
                        row.Numbers["prod_cycle_intensity"] = result.N("cycle_intensity");
                        row.Numbers["prod_cycle_intensity_seconds"] = result.N("cycle_intensity_seconds");
                    }
                }
                if (row.S("prod_stage") == "harvest")
                {
                    ProductionClock.RecordHarvest(row, batch.MonthOfYear, day, batch.Regions[id].Produced,
                        result.N("cycle_intensity_seconds", result.N("cycle_seconds")));
                }
                row.Numbers["prod_industry_posted"] = industry.WorkersUsed;
                row.Numbers["prod_grain_posted"] = batch.Regions[id].Produced;
                ProductionClock.CloseShop(row, batch, state, id);
            }
        }
    }
}
