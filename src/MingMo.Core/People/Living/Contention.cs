using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace MingMo.Core.People.Living
{
    public enum ClaimResult { Granted, Impossible, Contested }

    // A package is indivisible. Each shared limit (including a parent
    // allowance) appears under its own resource key in the same package.
    public sealed class Claim
    {
        public long Id { get; }
        public IReadOnlyList<(long Resource, long Amount)> Needs { get; }

        public IReadOnlyList<long> Earlier { get; private set; } = Array.Empty<long>();

        // Only for explicit precedence already verified by World.
        public Claim After(params long[] earlierClaimIds) =>
            new Claim(Id, Needs.ToArray()) { Earlier = Array.AsReadOnly(earlierClaimIds.Distinct().ToArray()) };

        public Claim(long id, params (long Resource, long Amount)[] needs)
        {
            Id = id;
            Needs = Array.AsReadOnly(needs.ToArray());
        }
    }

    public static class Contention
    {
        // No reservations or writes here. World supplies the remaining capacity
        // at a single instant and performs the actual debits after adjudication.
        public static IReadOnlyDictionary<long, ClaimResult> Resolve(IEnumerable<Claim> claims,
            IReadOnlyDictionary<long, long> capacity)
        {
            var results = new Dictionary<long, ClaimResult>();
            var possible = new Dictionary<long, Dictionary<long, long>>();
            var ordered = new Dictionary<long, IReadOnlyList<long>>();
            var remaining = new Dictionary<long, long>();
            var contested = new HashSet<long>();
            foreach (var claim in claims)
            {
                results.Add(claim.Id, ClaimResult.Impossible);
                var needs = new Dictionary<long, long>();
                bool fits = true;
                foreach (var row in claim.Needs)
                {
                    needs.TryGetValue(row.Resource, out long prior);
                    if (row.Amount <= 0 || !capacity.TryGetValue(row.Resource, out long limit) ||
                        limit < prior || row.Amount > limit - prior)
                    {
                        fits = false;
                        break;
                    }
                    needs[row.Resource] = prior + row.Amount;
                }
                if (!fits) continue;

                possible.Add(claim.Id, needs);
                if (claim.Earlier.Count > 0) ordered.Add(claim.Id, claim.Earlier);
                foreach (var need in needs)
                {
                    if (contested.Contains(need.Key)) continue;
                    if (!remaining.TryGetValue(need.Key, out long left)) left = capacity[need.Key];
                    // Mark the resource, never the first package crossing its limit.
                    if (need.Value > left) contested.Add(need.Key);
                    else remaining[need.Key] = left - need.Value;
                }
            }

            foreach (var id in possible.Keys) results[id] = ClaimResult.Granted;
            var users = possible.SelectMany(p => p.Value.Keys.Where(contested.Contains)
                .Select(resource => (resource, p.Key))).ToLookup(x => x.resource, x => x.Key);
            foreach (var resource in contested)
            {
                var pending = new HashSet<long>(users[resource]);
                if (ordered.Count > 0)
                    ClearProvenPrefix(pending, resource, capacity[resource], ordered, possible);
                foreach (var id in pending) results[id] = ClaimResult.Contested;
            }
            return new ReadOnlyDictionary<long, ClaimResult>(results);
        }

        // A group may proceed together only if it fits and every member
        // demonstrably precedes every claimant outside that group.
        static void ClearProvenPrefix(HashSet<long> users, long resource, long left,
            Dictionary<long, IReadOnlyList<long>> ordered, Dictionary<long, Dictionary<long, long>> needs)
        {
            var edges = users.Where(ordered.ContainsKey).SelectMany(id => ordered[id]
                .Where(users.Contains).Select(earlier => (earlier, id))).ToArray();
            var followers = edges.ToLookup(edge => edge.earlier, edge => edge.id);
            var count = users.ToDictionary(id => id, id => 0);
            foreach (var edge in edges) count[edge.id]++;
            var ready = new Queue<long>(users.Where(id => count[id] == 0));
            var order = new List<long>(users.Count);
            while (ready.Count > 0)
            {
                var id = ready.Dequeue();
                order.Add(id);
                foreach (var later in followers[id])
                    if (--count[later] == 0) ready.Enqueue(later);
            }
            if (order.Count != users.Count) return;

            // Any proven group is a prefix in every topological order. At
            // a cut k the prefix sinks must directly precede all suffix
            // sources: no intermediate vertex could be on either side.
            // Count the cuts where each vertex or edge contributes once.
            int n = order.Count;
            var index = order.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
            var sourceFrom = new int[n];
            var sinkThrough = Enumerable.Repeat(n, n).ToArray();
            foreach (var edge in edges)
            {
                int a = index[edge.earlier], b = index[edge.id];
                sourceFrom[b] = Math.Max(sourceFrom[b], a + 1);
                sinkThrough[a] = Math.Min(sinkThrough[a], b);
            }

            var sinks = new int[n + 2];
            var sources = new int[n + 2];
            var links = new int[n + 2];
            for (int i = 0; i < n; i++)
            {
                sinks[i + 1]++;
                sinks[sinkThrough[i] + 1]--;
                sources[sourceFrom[i]]++;
                sources[i + 1]--;
            }
            foreach (var edge in edges)
            {
                int from = sourceFrom[index[edge.id]], through = sinkThrough[index[edge.earlier]];
                if (from > through) continue;
                links[from]++;
                links[through + 1]--;
            }
            int proven = 0;
            for (int k = 1; k <= n; k++)
            {
                var amount = needs[order[k - 1]][resource];
                if (amount > left) break;
                left -= amount;
                sinks[k] += sinks[k - 1];
                sources[k] += sources[k - 1];
                links[k] += links[k - 1];
                if ((long)sinks[k] * sources[k] == links[k]) proven = k;
            }
            for (int i = 0; i < proven; i++) users.Remove(order[i]);
        }
    }
}
