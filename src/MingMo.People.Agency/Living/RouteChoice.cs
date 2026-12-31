using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    internal static class RouteChoice
    {
        // One time obligation per end. The bounds describe possible durations,
        // not the method to take on a later decision cut.
        sealed class Need
        {
            internal long Until, Minimum = long.MaxValue;
            internal readonly Dictionary<long, long> Tail = new Dictionary<long, long>();
        }

        internal static Verdict Decide(long now,
            IEnumerable<(Aim Aim, Route Route, long Until, long Remaining)> ways,
            IEnumerable<Offer> offers, IEnumerable<Ground> grounds, long actor,
            IEnumerable<ChoiceEvidence> evidence, bool alternatives,
            IReadOnlyDictionary<(long, string), long> seen)
        {
            if (alternatives) return Choice.Decide(now, offers, grounds, actor, evidence, true, seen);
            var needs = new Dictionary<(long, string, string, long), Need>();
            var costs = new Dictionary<long, long>();
            foreach (var way in ways)
            {
                var aim = way.Aim;
                var key = (aim.Object, aim.Property, aim.Effect, aim.Target);
                if (!needs.TryGetValue(key, out var need))
                    needs.Add(key, need = new Need { Until = way.Until });
                var first = way.Route.First;
                long tail = way.Route.Seconds - first.Seconds;
                costs[first.Id] = way.Remaining - tail;
                need.Minimum = Math.Min(need.Minimum, way.Remaining);
                if (!need.Tail.TryGetValue(first.Id, out long old) || tail < old)
                    need.Tail[first.Id] = tail;
            }
            // Test every opening against the same deadlines. No ordering of
            // equal deadlines is observable. A shared opening costs time once.
            var windows = needs.Values.OrderBy(n => n.Until).ToArray();
            bool Fits(Offer opening, HashSet<long> retained)
            {
                long end = now + opening.Seconds;
                long? extra = null;
                foreach (var need in windows)
                {
                    long seconds = need.Minimum;
                    if (retained != null)
                    {
                        long? best = null;
                        foreach (var pair in need.Tail)
                            if (retained.Contains(pair.Key))
                            {
                                long total = costs[pair.Key] + pair.Value;
                                if (!best.HasValue || total < best.Value) best = total;
                            }
                        if (!best.HasValue) continue;
                        seconds = best.Value;
                    }

                    // At least one end must really use this opening. All others
                    // can use it too, or take a separate shorter route. Keep
                    // only the extra time needed to witness one use, never its id.
                    if (need.Tail.TryGetValue(opening.Key, out long tail))
                    {
                        seconds = Math.Min(seconds, tail);
                        extra = Math.Min(extra ?? long.MaxValue, tail - seconds);
                    }
                    if (need.Until < end || seconds > need.Until - end) return false;
                    end += seconds;
                    // A previous witness that now misses this deadline cannot
                    // become valid again. A later end may supply a new one.
                    if (extra > need.Until - end) extra = null;
                }
                return extra.HasValue;
            }
            var actions = offers.Select(o => new Offer(o.Key, costs[o.Key], o.Until, o.Started));
            return Choice.DecideCore(now, actions, grounds, actor, evidence, false, seen, Fits);
        }
    }
}
