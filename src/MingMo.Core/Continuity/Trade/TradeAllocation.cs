using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    public sealed class TradeClaim
    {
        public string Id { get; }
        public string Holder { get; }
        public int Priority { get; }
        public long Units { get; }
        public long Weight { get; }

        public TradeClaim(string id, string holder, int priority, long units, long weight = 1)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(holder) ||
                priority < 0 || units <= 0 || weight <= 0) throw new ArgumentException("Invalid claim");
            Id = id;
            Holder = holder;
            Priority = priority;
            Units = units;
            Weight = weight;
        }
    }

    public static partial class TradeRules
    {
        // One fungible pool, after World has checked authorizations, route room
        // and budgets. A repeated letter cannot increase the beneficiary weight.
        public static IReadOnlyDictionary<string, long> Allocate(long available,
            IEnumerable<TradeClaim> claims, long tieOffset = 0)
        {
            NonNegative(available, tieOffset);
            var distinct = new Dictionary<string, TradeClaim>(StringComparer.Ordinal);
            var allocation = new SortedDictionary<string, long>(StringComparer.Ordinal);
            foreach (var c in claims)
            {
                if (c == null) throw new ArgumentException("Null claim");
                if (distinct.TryGetValue(c.Id, out var old) && (old.Holder != c.Holder ||
                    old.Units != c.Units || old.Priority != c.Priority || old.Weight != c.Weight))
                    throw new ArgumentException("Conflicting claim versions: " + c.Id);
                distinct[c.Id] = c;
                allocation[c.Holder] = 0;
            }

            foreach (var tier in distinct.Values.GroupBy(c => c.Priority).OrderBy(g => g.Key))
            {
                var pool = tier.GroupBy(c => c.Holder, StringComparer.Ordinal)
                    .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new Share(g)).ToArray();
                int start = (int)(tieOffset % pool.Length);
                var ranked = pool.Skip(start).Concat(pool.Take(start)).ToList();
                available = Fill(ranked, available);
                foreach (var s in pool) allocation[s.Holder] += s.Done;
            }
            return new ReadOnlyDictionary<string, long>(allocation);
        }

        private sealed class Share
        {
            public readonly string Holder;
            public readonly long Target;
            public readonly BigInteger Weight;
            public long Done;

            public Share(IGrouping<string, TradeClaim> orders)
            {
                Holder = orders.Key;
                Target = orders.Sum(c => c.Units);
                long weight = orders.First().Weight;
                if (orders.Any(c => c.Weight != weight))
                    throw new ArgumentException("Conflicting beneficiary weights: " + Holder);
                Weight = (BigInteger)Target * weight;
            }
        }

        private static long Fill(List<Share> pool, long available)
        {
            // Same next-lot comparison as World.Clear. Jump over whole equal
            // progress intervals, removing saturated holders before rounding.
            while (pool.Count > 0 && available > 0)
            {
                var total = pool.Aggregate(BigInteger.Zero, (sum, x) => sum + x.Weight);
                var saturated = pool.Where(x => available * x.Weight >= total * x.Target).ToArray();
                if (saturated.Length == 0)
                {
                    long budget = available;
                    foreach (var x in pool)
                    {
                        x.Done = (long)(budget * x.Weight / total);
                        available -= x.Done;
                    }
                    break;
                }
                foreach (var x in saturated)
                {
                    x.Done = x.Target;
                    available -= x.Done;
                    pool.Remove(x);
                }
            }

            // Less than one extra pass's worth remains. Keep ordinal ties
            // (rotated only by the externally supplied prior-round cursor).
            while (pool.Count > 0 && available > 0)
            {
                var first = pool[0];
                foreach (var x in pool)
                    if ((x.Done + 1) * first.Weight < (first.Done + 1) * x.Weight) first = x;
                if (++first.Done == first.Target) pool.Remove(first);
                available--;
            }
            return available;
        }
    }
}
