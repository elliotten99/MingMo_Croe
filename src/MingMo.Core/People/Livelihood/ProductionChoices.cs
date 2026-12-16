using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Livelihood
{
    // Proposals only. No actor learns its counterparty's reservation price.
    public static class ProductionChoices
    {
        private static long Amount(Record row, string key)
        {
            long n = row.N(key);
            if (n < 0) throw new ArgumentException("Negative production quantity: " + key);
            return n;
        }

        // Total silver for the proposed term. A promised ration has no value
        // here until access and the household expense it replaces are proved.
        public static long? WorkerFloor(Record costs)
        {
            if (costs.N("care_blocked") != 0) return null;
            long expense = checked(Amount(costs, "other_income") + Amount(costs, "travel") +
                Amount(costs, "replacement_care") + Amount(costs, "payment_risk"));
            return Math.Max(0, expense - Amount(costs, "verified_meal_saving"));
        }

        // A bid describes a complete alternative for the same workshop period.
        // Inputs are residual after prior contracts. Signed opportunities belong
        // to the employer only. The worker's floor never enters this calculation.
        public static IReadOnlyList<Record> Compare(Record order, Record market, IEnumerable<Record> plans)
        {
            long demand = Amount(order, "units"), period = Amount(order, "period");
            long capacity = Math.Min(demand, Math.Min(Amount(order, "frames"), Amount(order, "fiber")));
            long cash = Amount(order, "free_silver");
            long loss = Amount(market, "miss_penalty");
            var wait = new Record { Text = { ["id"] = "defer", ["method"] = "defer" },
                Numbers = { ["net"] = checked(-demand * loss), ["unfilled"] = demand } };
            var alternatives = new List<Record> { wait };
            if (!market.Numbers.ContainsKey("unit_value"))
            {
                wait.Text["reason"] = "unknown_unit_value";
                return alternatives;
            }
            long value = Amount(market, "unit_value");
            var ids = new HashSet<string>(StringComparer.Ordinal) { "defer" };
            foreach (var p in plans)
            {
                string method = p.S("method"), id = p.S("id");
                if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
                    throw new ArgumentException("Missing or duplicate production alternative.");
                long output = Amount(p, "output"), hired = Amount(p, "hired"), quote = Amount(p, "quote");
                if (period == 0 || p.N("period") != period || p.S("unit") != "spinning_period" ||
                    output == 0 || output > capacity || hired > output || quote > cash) continue;
                if (method == "commission")
                {
                    if (p.N("authorized") != 1 || p.Refs.Count == 0 || hired != 0 ||
                        output > Amount(p, "contracted_capacity") || quote == 0) continue;
                }
                else
                {
                    if (output - hired > Amount(order, "regular") || hired > Amount(order, "eligible")) continue;
                    if (method == "hire" ? hired == 0 || quote == 0 :
                        (method != "self" && method != "reduce") || hired != 0 || quote != 0) continue;
                }
                long missed = demand - output;
                long beforePay = checked(output * value - missed * loss - Amount(p, "material_cost") -
                    Amount(p, "instruction_cost") - Amount(p, "opportunity_cost") - Amount(p, "delay_risk"));
                var row = new Record { Text = { ["id"] = id, ["method"] = method,
                    ["released_to"] = p.S("released_to", "unassigned") },
                    Numbers = { ["output"] = output, ["hire_units"] = hired, ["unfilled"] = missed,
                        ["before_pay"] = beforePay, ["net"] = checked(beforePay - quote), ["quote"] = quote } };
                row.Refs.AddRange(p.Refs);
                alternatives.Add(row);
            }
            var ranked = alternatives.OrderByDescending(a => a.N("net")).ThenBy(a => a.N("quote"))
                .ThenByDescending(a => a.N("output")).ThenBy(a => a.S("id"), StringComparer.Ordinal).ToArray();
            var outside = ranked.First(a => a.N("hire_units") == 0);
            foreach (var row in ranked)
            {
                row.Numbers["foregone_net"] = checked(ranked[0].N("net") - row.N("net"));
                if (row.N("hire_units") == 0) continue;
                row.Numbers["wage_ceiling"] = Math.Min(cash, Math.Max(0, checked(row.N("before_pay") - outside.N("net"))));
                row.Numbers["replaced_units"] = Math.Max(0,
                    row.N("hire_units") - Math.Max(0, row.N("output") - outside.N("output")));
            }
            return ranked;
        }

        // The regional order covers a household shortage, not a priced sale.
        // Minimise unmet yarn first, then spend the least of the funded offer.
        // The old "hours" field is the synthetic monthly spinning allotment,
        // never a conversion from a daily time card. World holds the money.
        public static Fact Project(MonthInput input, Fact offer, long eligible, long conditionalWorkers)
        {
            string id = offer.Subject;
            var a = input.Accounts[id];
            long reserved = Amount(offer, "hours"), wage = Amount(offer, "unit_wage");
            long installed = IndustryCapacity.For(input, id).Frames;
            long frames = installed - Amount(a, "contracted_spinning_frames");
            if (eligible < 0 || conditionalWorkers < eligible || conditionalWorkers > a.NonfarmWorkers ||
                frames < 0 || a.Fiber < 0 || wage <= 0 || offer.N("as_of") != input.Month ||
                offer.S("task") != PrivateEmployment.Task || offer.S("employer") != id)
                throw new InvalidOperationException("Inconsistent regional production reservation.");
            long demand = Amount(offer, "yarn_needed");
            var baseline = Nonfarm.Preview(input, id, conditionalWorkers, 0);
            long shortfall = Math.Max(0, demand - baseline.YarnProduced);
            // Baseline spinning is already using these inputs. No other use
            // for that crew was proved, so preserve every one of its units.
            long target = Nonfarm.DesiredYarn(installed, a, baseline.YarnUsed);
            long spare = Math.Min(target - baseline.YarnProduced, a.Fiber - baseline.FiberUsed);
            long ceiling = Math.Min(Math.Min(reserved, shortfall), spare);
            long hire = Math.Min(eligible, ceiling);
            var actual = hire == 0 ? baseline : Nonfarm.Preview(input, id, conditionalWorkers, hire);
            long total = checked(actual.YarnProduced + hire);
            if (total > frames || actual.FiberUsed + hire > a.Fiber ||
                actual.WorkersUsed + hire > a.NonfarmWorkers || total - baseline.YarnProduced != hire)
                throw new InvalidOperationException("Production projection exceeds the workshop or duplicates output.");
            var fact = new Fact { Topic = "production_choice", Subject = id, Basis = offer.Basis };
            fact.Refs.AddRange(offer.Refs);
            fact.Text["unit"] = "spinning_period";
            fact.Text["choice"] = hire > 0 ? "hire" : total == 0 ? "defer" : shortfall > 0 && spare > 0 ? "reduce" : "self";
            fact.Text["reason"] = hire > 0 ? "household_shortfall" : shortfall == 0 || (spare == 0 && total > 0) ? "regular_supply" :
                eligible == 0 ? "no_eligible_labor" : "no_incremental_output";
            fact.Text["released_to"] = conditionalWorkers > hire ? "unassigned" : "none";
            fact.Text["price_basis"] = "funded_household_priority_no_sale_quote";
            fact.Numbers["as_of"] = input.Month;
            fact.Numbers["baseline_output"] = baseline.YarnProduced;
            fact.Numbers["spare_spinning_frames"] = frames - baseline.YarnProduced;
            fact.Numbers["spare_fiber"] = a.Fiber - baseline.FiberUsed;
            fact.Numbers["chosen_output"] = total;
            fact.Numbers["additional_units"] = total - baseline.YarnProduced;
            fact.Numbers["replaced_units"] = hire - (total - baseline.YarnProduced);
            fact.Numbers["regular_workers"] = actual.WorkersUsed;
            fact.Numbers["regular_spinning"] = actual.YarnProduced;
            fact.Numbers["conditional_workers"] = conditionalWorkers;
            fact.Numbers["released_units"] = conditionalWorkers - hire;
            fact.Numbers["released_silver"] = checked((reserved - hire) * wage);
            if (Game.ReadBaseline(input.Options) == Game.WorldBaseline)
                fact.Numbers["additional_capacity"] = ceiling;
            fact.Numbers["hire_units"] = hire;
            fact.Numbers["unfilled_units"] = Math.Max(0, demand - total);
            fact.Numbers["wage_ceiling"] = checked(ceiling * wage);
            return fact;
        }
    }
}
