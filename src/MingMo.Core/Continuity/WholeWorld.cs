using System;
using MingMo.Core.People.Nature;

namespace MingMo.Core.Continuity
{
    /// <summary>
    /// Opt into the linked regional ledgers of the V5 opening. The existing
    /// building model supplies synthetic capacities, including housing and
    /// storage. No clerks, titles, shocks or prior-year harvests are supplied.
    /// Pass the returned copy to Game.OpenNew with Game.WorldBaseline.
    /// Restore saved worlds directly with Game.Restore.
    /// </summary>
    public static class WholeWorld
    {
        public static WorldOptions Prepare(WorldOptions requested)
        {
            if (requested == null) throw new ArgumentNullException(nameof(requested));
            foreach (var entry in requested.Parameters)
                if (entry.Value == null) throw new ArgumentException("Empty options for " + entry.Key, nameof(requested));

            // One deep copy and the existing choice of migration census. A
            // detailed table and general qualification transport cannot coexist.
            var options = Game.PrepareNewOptions(requested, Game.WorldBaseline);
            var p = options.Parameters;

            // Add only missing defaults. A positive explicit child with a
            // disabled prerequisite is an inconsistent request, not an opt-out.
            bool Switch(string domain, string name = "enabled", bool available = true, bool auto = true)
            {
                if (p.TryGetValue(domain, out var row) && row.Numbers.TryGetValue(name, out long value))
                {
                    if (value != 0 && value != 1)
                        throw new ArgumentException("Expected 0 or 1 for " + domain + "/" + name);
                    if (value == 1 && !available)
                        throw new ArgumentException("Missing prerequisite for " + domain + "/" + name);
                    return value == 1;
                }
                if (!available || !auto) return false;
                if (row == null) p.Add(domain, row = new Record());
                row.Numbers.Add(name, 1);
                return true;
            }

            if (!Switch(World.DailyHouseholdFoodOption) || !Switch(World.DailyPhaseCheckpointOption))
                throw new ArgumentException("The V5 world requires the daily food clock and checkpoints.");

            bool work = Switch("private_employment");
            bool earnings = Switch("earned_livelihood", available: work);
            bool group = Switch("earned_livelihood", "worker_group_delivery_enabled", earnings);
            Switch("earned_livelihood", "worker_payment_day_delivery_enabled", group, auto: false);
            Switch("earned_livelihood", "production_attribution_enabled", earnings);

            // Follow actual household issues into repeated, season-dependent service.
            Switch("v5/wear");
            // A file already entrusted to a named officer cannot revert to
            // anonymous authority when the incumbent leaves.
            Switch("justice","custody");
            bool buildings = Switch("building_assets");
            bool crowding = Switch("building_assets", "local_crowding_new_build", buildings);
            bool marginal = Switch("building_assets", "marginal_local_use", crowding);
            Switch("building_assets", "defer_uncommitted_granary", marginal);

            // Existing public work can request material even without the
            // building stock model. Project renewal needs both ledgers.
            bool repair = Switch("repair_procurement");
            var market = p["repair_procurement"];
            if (repair && !market.Text.ContainsKey("mode")) market.Text.Add("mode", "purchase");
            if (market.Text.TryGetValue("mode", out var mode) &&
                mode != "purchase" && mode != "gift" && mode != "refuse")
                throw new ArgumentException("Unknown repair procurement mode.");
            Switch("repair_procurement", "material_market_feedback", repair);
            Switch("repair_procurement", "funding_enabled", repair, auto: false);
            Switch("building_assets", "reconfirm_expired_project", buildings && repair);

            bool cabinet = Switch("cabinet_opportunity");
            bool feedback = Switch("outcome_feedback");
            Switch("outcome_feedback", "cabinet_receipt_order", cabinet && feedback);

            bool migration = !p.TryGetValue("economy", out var economy) || economy.N("migration_enabled", 1) != 0;
            Switch(ResidentMobilityRules.Policy, available: migration);
            bool reports = economy == null || economy.N("trade_enabled", 1) != 0 &&
                economy.N("market_reports_enabled", 1) != 0;
            Switch(World.MarketIntroductions, available: reports);
            bool detailed = Switch("population_composition", auto: false);
            Switch("qualification_transport", available: !detailed);
            // PopulationOpening validates the caller's complete regional table
            // when opening. Do not infer a distribution or training permission.
            Switch("population_composition", "systematic_migration_sampling", detailed);
            bool roles = Switch("regional_office", "role_decisions", detailed);
            Switch("regional_office", "case_contact", roles);
            Switch("regional_office", "in_service_clerical_training", detailed, auto: false);
            return options;
        }
    }
}
