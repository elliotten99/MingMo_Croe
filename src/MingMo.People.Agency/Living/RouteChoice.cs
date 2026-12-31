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
            internal readonly Dictionary<long, long> Total = new Dictionary<long, long>();
        }

        sealed class Prefix
        {
            internal long Opening, Seconds;
            internal readonly Dictionary<Need, long> Tail = new Dictionary<Need, long>();
        }

        internal static Verdict Decide(long now,
            IEnumerable<(Aim Aim, Route Route, long Until, long Remaining)> ways,
            IEnumerable<Offer> offers, IEnumerable<Ground> grounds, long actor,
            IEnumerable<ChoiceEvidence> evidence, bool alternatives,
            IReadOnlyDictionary<(long, string), long> seen)
        {
            if (alternatives) return Choice.Decide(now, offers, grounds, actor, evidence, true, seen);
            var needs = new Dictionary<(long, string, string, QuantityRange, (long, long)?), Need>();
            var prefixes = new Dictionary<(Prefix Parent, long Step), Prefix>();
            foreach (var way in ways)
            {
                var key = way.Aim.Key;
                if (!needs.TryGetValue(key, out var need))
                    needs.Add(key, need = new Need { Until = way.Until });
                long first = way.Route.First.Id;
                need.Minimum = Math.Min(need.Minimum, way.Remaining);
                if (!need.Total.TryGetValue(first, out long old) || way.Remaining < old)
                    need.Total[first] = way.Remaining;

                // A step is shared only after the same preceding sequence.
                // Subtract paid time once, even when the opening occurs again.
                Prefix parent = null;
                long tail = way.Route.Seconds;
                foreach (var step in way.Route.Steps)
                {
                    tail -= step.Seconds;
                    if (!prefixes.TryGetValue((parent, step.Id), out var node))
                        prefixes.Add((parent, step.Id), node = new Prefix { Opening = first, Seconds = way.Remaining - tail });
                    if (!node.Tail.TryGetValue(need, out old) || tail < old)
                        node.Tail[need] = tail;
                    parent = node;
                }
            }
            // Test the opening alone (independent continuations), then any
            // longer common prefix. Only the opening is proposed to the actor.
            var choices = prefixes.Where(p => p.Key.Parent == null || p.Value.Tail.Count > 1)
                .ToLookup(p => p.Value.Opening, p => p.Value);
            var windows = needs.Values.OrderBy(n => n.Until).ToArray();
            bool Fits(Prefix prefix, HashSet<long> retained)
            {
                long end = now + prefix.Seconds;
                long? extra = null;
                foreach (var need in windows)
                {
                    long seconds = need.Minimum;
                    if (retained != null)
                    {
                        long? best = null;
                        foreach (var pair in need.Total)
                            if (retained.Contains(pair.Key))
                            {
                                if (!best.HasValue || pair.Value < best.Value) best = pair.Value;
                            }
                        if (!best.HasValue) continue;
                        seconds = best.Value;
                    }

                    // At least one end must really use this opening. All others
                    // can use it too, or take a separate shorter route. Keep
                    // only the extra time needed to witness one use, never its id.
                    if (prefix.Tail.TryGetValue(need, out long tail))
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
            var actions = offers.Select(o => new Offer(o.Key, prefixes[(null, o.Key)].Seconds, o.Until, o.Started));
            return Choice.DecideCore(now, actions, grounds, actor, evidence, false, seen,
                (opening, retained) => choices[opening.Key].Any(prefix => Fits(prefix, retained)));
        }
    }
}
