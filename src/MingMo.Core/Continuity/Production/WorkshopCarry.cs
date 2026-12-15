using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.Continuity
{
    internal static partial class ProductionClock
    {
        // Oldest work keeps first claim within each physical stock. Practice
        // and toolmaking use the same timber. A replacement lot starts at zero.
        private sealed class Inputs
        {
            private readonly Dictionary<string, long> left;
            private readonly Record site;
            private long timber, ore;

            internal Inputs(long cotton, long yarn, long bast, long wood, long metal, Record standing = null)
            {
                left = new Dictionary<string, long>(StringComparer.Ordinal)
                {
                    ["spin"] = cotton, ["weave"] = yarn, ["bast"] = bast
                };
                timber = wood;
                ore = metal;
                site = standing;
            }

            internal long Retain(string kind, long wanted)
            {
                if (kind == "iron_tools" || kind == "practice")
                {
                    long n = Math.Min(timber, wanted);
                    if (kind == "iron_tools") { n = Math.Min(ore, n); ore -= n; }
                    timber -= n;
                    return n;
                }
                // In-season field and extraction sites still exist. At the
                // cutoff only the recorded, unextracted stock can carry over.
                if (!left.TryGetValue(kind, out long available))
                {
                    if (site == null) return wanted;
                    available = site.N("standing/" + kind);
                }
                if (available < 0) throw new InvalidOperationException("Workshop inputs were issued twice.");
                long retained = Math.Min(available, wanted);
                left[kind] = available - retained;
                return retained;
            }
        }

        // Retain only unfinished work backed by the old, unissued inputs.
        // Current output and fresh arrivals cannot revive a depleted lot.
        internal static void CloseShop(Record row, Batch batch, WorldState state, string id)
        {
            var work = batch.Industry[id];
            var opening = batch.OpeningBalances[id];
            long issued = batch.PostedFlows.Select(key => state.FlowPools[key])
                .Where(p => p.Origin == id).Sum(p => p.Fiber);
            var sector = state.Domains["nonfarm"].Rows[id];
            long Left(string key) => Math.Max(0, state.Accounts[id].SectorStock.TryGetValue(key, out long n)
                ? n - (work.SectorProduced.TryGetValue(key, out long made) ? made : 0) : 0);
            long Held(string kind) => row.N(Ready + kind);
            long practice = work.SectorWorkers - work.SectorProduced.Values.Sum();
            long finishing = sector.N("v5/finishing_labor");
            if (work.FiberUsed > Held("spin") || work.BastFiberUsed > Held("bast") || work.YarnUsed > Held("weave") ||
                work.FiberProduced > Held("pick") * IndustryCapacity.FiberPerWorker ||
                work.BastFiberProduced > Held("cut") * IndustryCapacity.BastFiberPerWorker ||
                practice > Held("practice") || finishing > Held("finish") ||
                work.SectorProduced.Any(p => p.Value > Held(p.Key)) ||
                work.WorkersUsed * Period > row.N("prod_industry_days"))
                throw new InvalidOperationException("Unworked production at " + id);

            var inventory = new Inputs(opening.Fiber - work.FiberUsed - issued, opening.Yarn - work.YarnUsed,
                opening.BastFiber - work.BastFiberUsed, Left("timber"), Left("ore"), sector);
            long lost = 0, carry = 0;
            foreach (var pair in row.Numbers.Where(p => p.Key.StartsWith(Wip, StringComparison.Ordinal)).Reverse().ToArray())
            {
                string kind = Kind(pair.Key);
                long count = inventory.Retain(kind, pair.Value);
                if (count > 0) row.Numbers[pair.Key] = count;
                else row.Numbers.Remove(pair.Key);
                long labor = Cost(kind) * Age(pair.Key);
                lost = checked(lost + (pair.Value - count) * labor);
                carry = checked(carry + count * labor);
            }
            long done = CompletedDays(row) / Period;
            if (done < work.WorkersUsed) throw new InvalidOperationException("Missing prepared batch.");
            row.Numbers["prod_unposted_slots"] = done - work.WorkersUsed;
            StoreSeconds(row, "prod_lapsed", lost);
            StoreSeconds(row, "prod_carry", carry);
        }
    }
}
