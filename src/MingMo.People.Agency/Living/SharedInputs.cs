using System;
using System.Collections.Generic;
using System.Numerics;

namespace MingMo.People.Agency.Living
{
    internal static class SharedInputs
    {
        // A necessary condition only. The order of a refill and a withdrawal
        // cannot be inferred from the totals, nor can a temporary withdrawal.
        internal static bool Enough(TimedRoute a, TimedRoute b,
            IReadOnlyDictionary<(long Object, string Property), long> seen)
        {
            var balances = new Dictionary<(long, string), (long Left, bool Refilled, bool Shared)>();
            var first = a.Route.Steps;
            var second = b.Route.Steps;
            int common = 0;
            while (common < first.Count && common < second.Count && first[common].Id == second[common].Id)
                common++;

            void Count(Operation op, long uses, bool other)
            {
                foreach (var change in op.Changes)
                {
                    var key = (change.Object, change.Property);
                    if (!balances.TryGetValue(key, out var stock))
                    {
                        if (other) continue;
                        stock.Left = seen.TryGetValue(key, out long amount) ? amount : -1;
                    }
                    if (other) stock.Shared = true;
                    if (change.Delta > 0 || op.Lifetime(change.Object, change.Property).HasValue)
                        stock.Refilled = true;
                    else if (stock.Left >= 0)
                    {
                        long cost = -change.Delta;
                        stock.Left = uses > stock.Left / cost ? -1 : stock.Left - uses * cost;
                    }
                    balances[key] = stock;
                }
            }

            for (int i = 0; i < first.Count; i++)
                Count(first[i], i == 0 ? a.Uses : 1, false);
            // With a shared start, renewals coincide once per common period.
            // Divide the indices instead of forming that period or adding counts.
            if (common > 0 && b.Uses > 1)
            {
                long shared = 1;
                if (a.Uses > 1)
                {
                    long gcd = (long)BigInteger.GreatestCommonDivisor(a.Cycle, b.Cycle);
                    shared += Math.Min((a.Uses - 1) / (b.Cycle / gcd), (b.Uses - 1) / (a.Cycle / gcd));
                }
                Count(second[0], b.Uses - shared, true);
            }
            for (int i = common; i < second.Count; i++)
                Count(second[i], i == 0 ? b.Uses : 1, true);

            foreach (var stock in balances.Values)
                if (stock.Shared && !stock.Refilled && stock.Left < 0) return false;
            return true;
        }
    }
}
