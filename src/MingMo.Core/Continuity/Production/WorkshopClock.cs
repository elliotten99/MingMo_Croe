using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.Continuity
{
    internal static partial class ProductionClock
    {
        private const string Wip = "prod_wip/";
        private const string Ready = "prod_ready/";
        private const int BastCost = 1 + IndustryCapacity.ExtraBastSpinningLabor;

        internal static long Limit(Record window, string kind, long capacity) =>
            window == null ? capacity : Math.Min(window.N(Ready + kind), capacity);

        private static long Workshops(MonthInput cut, RegionSpec r, Account a, Record prior, Record old,
            Record row, int elapsed, ref long offer, long cotton, long bast,
            long outsideField, long outsideCrop, Func<string,string,long,bool> keepForField)
        {
            long free = offer;
            var tasks = new Dictionary<string, long>(StringComparer.Ordinal);
            long Start(string kind, long n, int cost = 1)
            {
                long count = Math.Min(n, free / cost);
                if (count <= 0) return 0;
                tasks.TryGetValue(kind, out long scheduled);
                tasks[kind] = scheduled + count;
                free -= count * cost;
                return count;
            }

            List<string> reserve = null;
            if (free > 0 && r.N("sector_enabled") != 0)
            {
                // Run the existing priority and input checks against closed
                // stocks. This preview never publishes its issues or signals.
                if (outsideCrop > 0 && row.N("harvest_gap") > 0) reserve = new List<string>();
                var preview = new IndustrySettlement();
                long jobs = RegionalProduction.Plan(cut, r, a, prior, new Record(), new DomainPlan(), preview,
                    dailyOffer: free, extraction: row, reserve: reserve);
                Start("practice", jobs - preview.SectorProduced.Values.Sum());
                foreach (var pair in preview.SectorProduced) Start(pair.Key, pair.Value);
            }
            Start("pick", cotton);
            Start("cut", bast);
            long frames = r.N("textile_frames");
            long need = row.N(WearClock.Need,TradeRules.Need(a.People));
            long goal = Math.Max(0, 2 * need + 2 - a.Cloth);
            long weave = Start("weave", Math.Min(goal, Math.Min(frames, a.Yarn)));
            long order = Nonfarm.DesiredYarn(frames, a, weave);
            long spin = Start("spin", Math.Min(order, a.Fiber));
            if (!cut.Options.Parameters.TryGetValue("nonfarm", out var p) || p.N("bast_spinning_enabled", 1) == 1)
                Start("bast", Math.Min(order - spin, Math.Min(a.BastFiber, prior.N("bast_input_requested"))), BastCost);
            if (weave > 0 && prior.N("v5/yarn/cotton") > 0 && row.N("craft_declined") == 0) Start("finish", 1);

            // Trial candidates are alternatives in the existing period pool.
            // A proposed place is neither accepted work nor a second output.
            long used = offer - free;
            long trial = 0;
            if (spin > 0 && free > 0 && a.Cloth < need && a.Yarn < 2 * need - a.Cloth &&
                a.Silver - a.WorkingCapital > Math.Max(2, a.Need / 3) &&
                cut.Options.Parameters.TryGetValue("private_employment", out var policy) &&
                policy.N("enabled") == 1 && policy.N("payment_enabled", 1) == 1)
            {
                long stop = policy.N("stop_new/" + r.Id);
                if (stop == 0 || cut.Month < stop)
                    trial = Math.Min(Math.Min(free, spin), policy.N("trial_workers", 1));
            }
            // One fresh textile shift can still go to the crop. Leave trial
            // placements, dependent finishing/spinning and existing pieces
            // intact. If the field is full there is no competing use.
            if (keepForField != null && used > outsideField && trial == 0)
            {
                string kind = spin > 0 ? "spin" : "weave";
                if (tasks.TryGetValue(kind, out long slots) &&
                    (kind == "spin" || !tasks.ContainsKey("finish") && !tasks.ContainsKey("bast")))
                {
                    long held = elapsed == 0 ? 0 : old.N(Ready + kind);
                    foreach (var entry in old.Numbers)
                        if (entry.Key.StartsWith(Wip, StringComparison.Ordinal) && Kind(entry.Key) == kind)
                            held += entry.Value;
                    if (slots > held && keepForField(r.Id, kind, used))
                    {
                        tasks[kind]--;
                        offer--;
                        used--;
                    }
                }
            }
            // Only a spare hand after all earlier commitments may guide.
            // The trainee still needs the entire single finishing operation.
            if (row.N("craft_pair") == 1 && tasks.ContainsKey("finish") && free > trial)
                used += Start("guide", 1);
            // Only fill still-requested shifts after ordinary work, trial
            // places and guidance. They accrue the same weather and WIP debt.
            if (reserve != null)
                foreach (string kind in reserve)
                {
                    if (free <= trial || used + trial >= outsideCrop) break;
                    used += Start(kind, 1);
                }
            row.Numbers["prod_candidate"] = trial;
            row.Text["prod_shop"] = prior.N("labor_requested") == 0 ? "no_request" :
                offer == 0 ? "no_free_crew" : used == 0 ? "no_feasible_task" : "working";
            Advance(old, row, tasks, elapsed, a);
            return used + trial;
        }

        private static int Cost(string kind) => kind == "bast" ? BastCost : 1;
        private static void Add(Record row, string key, long count)
        {
            if (count > 0) row.Numbers[key] = checked(row.N(key) + count);
        }

        private static long RecordedSeconds(Record row) =>
            row.Numbers.Where(p => p.Key.StartsWith(Wip, StringComparison.Ordinal))
                .Sum(p => checked(Age(p.Key) * p.Value * Cost(Kind(p.Key))));

        private static long CompletedDays(Record row) =>
            row.Numbers.Where(p => p.Key.StartsWith(Ready, StringComparison.Ordinal))
                .Sum(p => checked(Period * p.Value * Cost(p.Key.Substring(Ready.Length))));

        // A cohort is a number of homogeneous workpieces at the same age.
        // Thirty different pieces handled on the final day have age one,
        // never the age of a single finished piece. Oldest pieces resume first.
        // These are conditional operations. Only World issues inputs at posting.
        private static void Advance(Record old, Record row, Dictionary<string, long> tasks, int elapsed, Account stock)
        {
            long paused = 0, working = 0, held = 0, lost = 0;
            int available = checked(Shift - (int)row.N("weather_industry_lost"));
            int required = Shift * Period;
            long Stock(string key) => stock.SectorStock.TryGetValue(key, out long n) ? n : 0;
            var inputs = new Inputs(stock.Fiber, stock.Yarn, stock.BastFiber, Stock("timber"), Stock("ore"));
            // A lost animal can no longer back a prior workpiece. A new
            // birth starts with zero preparation even if the crew returns.
            long herd = row.N("extract/livestock", long.MaxValue);
            long Retain(string kind, long count)
            {
                if (kind != "livestock") return inputs.Retain(kind, count);
                long kept = Math.Min(herd, count);
                herd -= kept;
                return kept;
            }
            if (elapsed > 0)
                foreach (var pair in old.Numbers.Where(p => p.Key.StartsWith(Ready, StringComparison.Ordinal)))
                {
                    string kind = pair.Key.Substring(Ready.Length);
                    long retained = Retain(kind, pair.Value);
                    lost = checked(lost + (pair.Value - retained) * Cost(kind) * required);
                    Add(row, pair.Key, retained);
                    if (tasks.TryGetValue(kind, out long slots))
                    {
                        long done = Math.Min(slots, retained);
                        tasks[kind] -= done;
                        held = checked(held + done * Cost(kind) * available);
                    }
                }
            foreach (var pair in old.Numbers.Reverse().Where(p => p.Key.StartsWith(Wip, StringComparison.Ordinal)))
            {
                int age = Age(pair.Key);
                string kind = Kind(pair.Key);
                tasks.TryGetValue(kind, out long slots);
                long count = Retain(kind, pair.Value);
                long resume = available == 0 ? 0 : Math.Min(count, slots);
                lost = checked(lost + (pair.Value - count) * Cost(kind) * age);
                if (age <= 0 || age >= required || pair.Value <= 0)
                    throw new InvalidOperationException("Invalid age or quantity in workshop.");
                Add(row, pair.Key, count - resume);
                paused += count - resume;
                if (resume == 0) continue;
                tasks[kind] = slots - resume;
                int applied = Math.Min(required - age, available);
                Add(row, age + applied == required ? Ready + kind : Group(age + applied, kind), resume);
                working = checked(working + resume * Cost(kind) * applied);
                held = checked(held + resume * Cost(kind) * (available - applied));
            }
            foreach (var pair in tasks)
            {
                if (available == 0) continue;
                Add(row, Group(available, pair.Key), pair.Value);
                working = checked(working + pair.Value * Cost(pair.Key) * available);
            }
            StoreSeconds(row, "prod_input_lost", checked((elapsed > 0 ? Seconds(old, "prod_input_lost") : 0) + lost));
            StoreSeconds(row, "prod_opening_wip", elapsed > 0 ? Seconds(old, "prod_opening_wip") : RecordedSeconds(old));
            row.Numbers["prod_work_today"] = working / Shift;
            row.Numbers["prod_held_today"] = held / Shift;
            if (working % Shift != 0) row.Numbers["prod_work_today_remainder"] = working % Shift;
            if (held % Shift != 0) row.Numbers["prod_held_today_remainder"] = held % Shift;
            row.Numbers["prod_paused"] = paused;
            bool delayed = available < Shift && (working > 0 || tasks.Values.Any(n => n > 0));
            row.Numbers["prod_interrupted_days"] = (elapsed > 0 ? old.N("prod_interrupted_days") : 0) +
                (paused > 0 || delayed ? 1 : 0);
            StoreSeconds(row, "prod_work", checked((elapsed > 0 ? Seconds(old, "prod_work") : 0) + working));
            StoreSeconds(row, "prod_held", checked((elapsed > 0 ? Seconds(old, "prod_held") : 0) + held));
            if (paused > 0 || delayed) row.Text["prod_shop"] = working == 0 ? "interrupted" : "partial";
        }

        internal static void ProjectShop(Record row, MonthInput input, string id)
        {
            var shop = input.Environment.Row("production/" + id);
            if (row.Numbers.TryGetValue(WearClock.Need,out long need)) shop.Numbers[WearClock.Need] = need;
            foreach (var pair in row.Numbers.Where(p => p.Key.StartsWith(Ready, StringComparison.Ordinal)))
            {
                shop.Numbers.Add(pair.Key, pair.Value);
                string kind = pair.Key.Substring(Ready.Length);
                if (kind != "pick" && kind != "cut" && kind != "weave" && kind != "spin" && kind != "bast" && kind != "finish" && kind != "guide")
                    Add(shop, "prod_sector_slots", pair.Value);
            }
            foreach (string key in new[] { "prod_days", "prod_industry_days", "prod_work_days", "prod_held_days",
                "prod_interrupted_days", "prod_candidate_days", "prod_unfilled_days", "prod_idle_days",
                "prod_input_lost_days", "prod_opening_wip_days" })
                shop.Numbers[key] = row.N(key);
            StoreSeconds(shop, "prod_wip", RecordedSeconds(row));
            foreach (var key in new[] { "prod_work", "prod_held", "prod_candidate", "prod_industry",
                "prod_input_lost", "prod_opening_wip" })
                if (row.N(key + "_remainder") > 0) shop.Numbers[key + "_remainder"] = row.N(key + "_remainder");
            if (checked(Seconds(shop, "prod_work") + Seconds(shop, "prod_opening_wip")) !=
                checked(Seconds(shop, "prod_input_lost") + Seconds(shop, "prod_wip") + CompletedDays(row) * Shift))
                throw new InvalidOperationException("Unreconciled workshop time.");
            // The paid-work and ordinary previews compete for this cut of
            // cotton. Trading retains the rest of the actual physical balance.
            var view = input.Accounts[id];
            long usable = Limit(shop, "spin", view.Fiber);
            shop.Numbers["fiber_withheld"] = view.Fiber - usable;
            view.Fiber = usable;
        }
    }
}
