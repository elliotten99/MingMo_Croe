using System;

namespace MingMo.Core.Continuity
{
    // Synthetic W11 screen. The mask chooses a fixed schedule, never an
    // outcome. No added stock, rewritten contracts, or retroactive closures.
    internal static class CompoundExperiment
    {
        internal const string Scenario = "panel/compound_v1";
        private const string Site = "jianghuai";
        private const int Rain = 1, Credit = 2, Passage = 4, Office = 8, Staggered = 16;

        internal static void Configure(Opening opening, WorldOptions options)
        {
            if (!options.Parameters.TryGetValue(Scenario, out var spec)) return;
            long mask = spec?.N("mask", -1) ?? -1;
            if (mask < 0 || mask > Staggered || mask == 7 || mask == 11 || mask == 13 || mask == 14 ||
                spec.Numbers.Count != 1 || spec.Refs.Count != 0 || spec.Text.Count != 0 ||
                opening.Regions[Site].Basin != "huai_lower")
                throw new ArgumentException("Unknown compound experiment");
            // Require the entire common opening, including the daily clock,
            // private credit, building mobility and an unmodified road net.
            var expected = WholeWorld.Prepare(new WorldOptions { StartYear = 1627, Seed = options.Seed, Shock = true });
            expected.Parameters.Add(Scenario, spec);
            if (WorldSave.Digest(options) != WorldSave.Digest(expected))
                throw new ArgumentException("Compound experiment requires the standard 1627 whole world");
        }

        private static bool Active(WorldOptions options, int day, int factor)
        {
            if (!options.Parameters.TryGetValue(Scenario, out var spec)) return false;
            long mask = spec.N("mask");
            if (mask == Staggered)
                day -= factor == Rain ? 0 : factor == Credit ? 30 : factor == Passage ? 60 : 90;
            else if ((mask & factor) == 0) return false;
            return day >= 31 && day <= 180;
        }

        // Domain planners get only the two current economic constraints.
        // The detached MonthInput never exposes a future treatment schedule.
        internal static void Project(MonthInput input, string domain)
        {
            var options = input.Options;
            if (!options.Parameters.ContainsKey(Scenario)) return;
            bool credit = Active(options, input.Day, Credit);
            bool passage = Active(options, input.Day, Passage);
            options.Parameters.Remove(Scenario);
            if (domain == "economy" && (credit || passage))
                options.Parameters.Add(Scenario, new Record { Numbers = {
                    ["credit"] = credit ? 1 : 0, ["passage"] = passage ? 1 : 0 } });
        }

        // Replace the loss rate in the existing water budget. Do not draw
        // the same rain twice or suppress measured storm inflows.
        internal static long RechargeLoss(WorldOptions options, int day, string basin, Record stock,
            long rain, long ordinary, DomainState frame)
        {
            if (basin != "huai_lower" || !Active(options, day, Rain)) return ordinary;
            if (ordinary != 0) throw new InvalidOperationException("Conflicting Huai recharge exposure");
            var evidence = frame.Row("compound/rain");
            evidence.Text["basin"] = basin;
            evidence.Numbers["rain"] = rain;
            evidence.Numbers["prior"] = stock.N("recharge_loss_remainder");
            return 8500;
        }

        // Only new facilities. The same limit governs both the quotation and
        // acceptance of requests already received. Existing debts still run.
        internal static long Limit(MonthInput input, DomainPlan plan, string lender, string borrower, long limit)
        {
            if (borrower != Site || !input.Options.Parameters.TryGetValue(Scenario, out var now) || now.N("credit") != 1) return limit;
            plan.Facts.Add(new Fact { Topic = "compound_credit", Subject = borrower, Basis = lender,
                Numbers = { ["before"] = limit, ["after"] = 0 } });
            return 0;
        }

        // A single origin gate for returns, displacement and ordinary moves.
        // It does not affect already dispatched people, freight or mail.
        internal static long Places(MonthInput input, DomainPlan plan, string source, long places, long exposed)
        {
            if (source != Site || !input.Options.Parameters.TryGetValue(Scenario, out var now) || now.N("passage") != 1) return places;
            plan.Facts.Add(new Fact { Topic = "compound_passage", Subject = source, Basis = "outbound",
                Numbers = { ["before"] = places, ["after"] = 0,
                    ["pressure"] = input.Accounts[source].MigrationPressure, ["unsheltered"] = exposed } });
            return 0;
        }

        // Only a physically arrived, otherwise releasable bag waits. Match
        // its common destination. Reopening releases the backlog immediately.
        internal static bool Hold(WorldOptions options, int day, WorldState closed, Record bag)
        {
            if (!Active(options, day, Office) || closed.SignalPools[bag.Refs[0]].Values.S("post_to") != Site ||
                day >= Math.Max(bag.N("arrived"), bag.N("earliest")) + 3) return false;
            bag.Numbers["compound_hold"] = day;
            return true;
        }
    }
}
