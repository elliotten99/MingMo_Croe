using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // Use the same personal evidence when considering a request and
        // when actually free to act. Answering may interrupt paid work.
        List<TimedRoute> RenewalOptions(Aim aim, long now, long limit, bool earlier, Func<Operation, long> paid)
        {
            var result = new List<TimedRoute>();
            if (!aim.Period.HasValue) return result;
            var key = (aim.Object, aim.Property);
            var (from, end) = aim.Period.Value;
            bool replacing = aim.Reached(seen[key]);
            if (replacing) from = RenewalAt(aim);
            if (from <= now || from >= end || (replacing ? earlier : validUntil.ContainsKey(key))) return result;
            foreach (var op in methods.Repeatable)
            {
                if (blocked.ContainsKey(op.Id) || !(op.Lifetime(aim.Object, aim.Property) is long life)) continue;
                long count = 1 + (end - from - 1) / life;
                long remaining = op.Seconds - paid(op);
                if (replacing && !BridgesOpening(aim, op, from)) continue;
                if (earlier)
                {
                    if (remaining >= end - now || count > (end - now - remaining - 1) / life) continue;
                    count++;
                }
                else if (!replacing && count == 1) continue;
                long loss = replacing ? expectedLosses[key].Where(p => p.At <= from).Sum(p => p.Delta) : 0;
                if (!Supplies(aim, op, count, loss)) continue;
                long latestFinish = limit;
                if (closes.TryGetValue(key, out long close))
                    latestFinish = Math.Min(limit, close - (count - 1) * life);
                if (latestFinish <= now) continue;
                var slots = Timing.Renewals(now, remaining, op.Seconds, life, from, end, free, latestFinish,
                    replacing, earlier);
                if (slots.Count == 0) continue;
                var route = new Route(new[] { op }, op.Seconds);
                result.Add(new TimedRoute(aim, route, remaining, life, count, slots));
            }
            return result;
        }

        public bool TracksEffects => occasions.Count != 0;

        // Test the proposed opening against each other concern separately.
        // This is a reason to take one step, not a promise of an entire day.
        // Every new reading or interruption can change the next decision.
        bool LeavesOpenings(long now, long first, List<TimedRoute> plans, HashSet<long> retained)
        {
            var needs = plans.Where(p => retained == null || retained.Contains(p.Route.First.Id))
                .GroupBy(p => p.Aim.Key).ToArray();
            // Pairwise sufficiency cannot make three distinct uses of
            // the same two portions. Count only unavoidable withdrawals:
            // never charge two purposes for one act, or assume a restock.
            var required = needs.Where(g => g.Select(r => r.Route.First.Id).Distinct().Count() == 1)
                .GroupBy(g => g.First().Route.First.Id).Select(group =>
                    (Step: group.First().First().Route.First, Uses: group.Max(g => g.Min(r => r.Uses))));
            var replenished = new HashSet<(long, string)>();
            foreach (var step in needs.SelectMany(g => g).SelectMany(r => r.Route.Steps))
                foreach (var change in step.Changes)
                    if (change.Delta > 0 || step.Lifetime(change.Object, change.Property).HasValue)
                        replenished.Add((change.Object, change.Property));
            var left = new Dictionary<(long, string), long>();
            foreach (var (step, uses) in required)
                foreach (var change in step.Changes)
                {
                    var key = (change.Object, change.Property);
                    if (change.Delta >= 0 || replenished.Contains(key)) continue;
                    if (!left.TryGetValue(key, out long amount) && !seen.TryGetValue(key, out amount)) continue;
                    if (uses > amount / -change.Delta) return false;
                    left[key] = amount + uses * change.Delta;
                }
            return plans.Any(p => p.Route.First.Id == first && p.Starts(now).Any(s => s.Earliest == now) &&
                needs.All(g => g.Key == p.Aim.Key || g.Any(other =>
                    Timing.Together(now, first, new[] { p, other }, null, seen))));
        }
    }
}
