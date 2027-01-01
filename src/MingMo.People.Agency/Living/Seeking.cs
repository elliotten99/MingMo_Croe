using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Background
    {
        internal readonly Dictionary<(long From, long To), long> Ways =
            new Dictionary<(long, long), long>();

        public void KnowWay(long from, long to, long seconds)
        {
            if (from <= 0 || to <= 0 || from == to || seconds <= 0)
                throw new ArgumentException("Expected two distinct places and positive travel time");
            Ways.Add((from, to), seconds);
        }
    }

    public sealed partial class Resident
    {
        readonly Dictionary<(long From, long To), long> ways = new Dictionary<(long, long), long>();

        void LearnWays(Background prior)
        {
            foreach (var way in prior.Ways) ways.Add(way.Key, way.Value);
        }

        public long? WayTo(long from, long to) =>
            ways.TryGetValue((from, to), out long seconds) ? seconds : (long?)null;

        public void FailedWay(long from, long to) => ways.Remove((from, to));

        public IReadOnlyList<long> FamiliarObjects(string privateProperty = null) =>
            seen.Keys.Where(key => key.Item2 != privateProperty).Select(key => key.Item1)
                .Distinct().OrderBy(id => id).ToList().AsReadOnly();

        // Only the current personal sensation travels. Everything else in a
        // possible destination comes from the last visit, even if mistaken.
        public IReadOnlyList<long> Destinations(long now, long place, Aim need)
        {
            if (now < 0 || place <= 0 || need == null || need.Object != Person ||
                !seen.TryGetValue((need.Object, need.Property), out long sensation) ||
                !methods.Concerns().Any(a => a.Key == need.Key)) return Array.Empty<long>();
            long end = free.SingleOrDefault(s => s.From <= now && now < s.Until).Until;
            if (closes.TryGetValue((need.Object, need.Property), out long due)) end = Math.Min(end, due);
            if (end <= now) return Array.Empty<long>();

            var destinations = new List<long>();
            long extra = pauses.Count == 0 ? 0 : pauses.Values.Max(p => p.Seconds);
            foreach (var way in ways)
            {
                if (way.Key.From != place || way.Value >= end - now ||
                    !memories.TryGetValue(way.Key.To, out var history)) continue;
                var local = new Methods();
                local.Value(need.Effect);
                local.Experience(need.Effect, need.Property, need.Range);
                foreach (var pair in history.Seen) local.See(pair.Key.Item1, pair.Key.Item2, pair.Value);
                local.See(need.Object, need.Property, sensation);
                foreach (var op in methods.Repeatable)
                    if (!imitationHandles.Contains(op.Id) && !blocked.ContainsKey(op.Id)) local.Learn(op);
                // A trial may be absent from today's view. Check its concrete
                // materials against the remembered site before planning there.
                foreach (var trial in imitations.Values)
                    if (!blocked.ContainsKey(trial.Id) && CanImitateAt(trial, history.Seen))
                        local.RecallImitation(trial);
                // Only the first step can resume work already paid for.
                long available = end - now - way.Value;
                long horizon = available + Math.Min(extra, long.MaxValue - available);
                if (local.Plans(need, horizon).Any(r => r.Seconds - Credit(r.First.Id) <= available))
                    destinations.Add(way.Key.To);
            }
            destinations.Sort();
            return destinations.AsReadOnly();
        }
    }
}
