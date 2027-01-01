using System;
using System.Collections.Generic;
using System.Linq;
using Bounds = System.Collections.Generic.Dictionary<(long Object, string Property), (long Min, long Max)>;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        static Aim[] DistinctParts(IEnumerable<Aim> parts) => parts.GroupBy(a => a.Key)
            .Select(g => g.First()).OrderBy(a => a.Object).ThenBy(a => a.Effect, StringComparer.Ordinal).ToArray();

        public IReadOnlyList<Aim> Prerequisites(Aim aim) =>
            DistinctParts(methods.Divisions(aim, blocked).Select(d => d.Part));

        public IReadOnlyList<Aim> Prerequisites(Aim aim, long now) =>
            DistinctParts(Handovers(aim, now).Select(d => d.Part));

        // Leave time for the speaker's own remaining operations. A later
        // opening may support a counteroffer even after today's slot ends.
        IEnumerable<(Aim Part, long Latest)> Handovers(Aim aim, long now)
        {
            if (aim == null || free.Count == 0) yield break;
            long limit = RequestLimit(aim, now) ?? free.Max(s => s.Until);
            if (limit <= now) yield break;
            long available = limit - now;
            long credit = pauses.Count == 0 ? 0 : pauses.Values.Max(p => p.Seconds);
            long horizon = available + Math.Min(credit, long.MaxValue - available);
            foreach (var (part, route) in methods.Divisions(aim, blocked, horizon,
                free.Count > 1 || credit > 0 || validUntil.Count != 0 || aim.Period.HasValue))
            {
                long left = route.Seconds - Credit(route.First.Id);
                if (left > limit - now) continue;
                var openings = Estimate(aim, route, left, limit, now).Starts(now);
                if (openings.Count == 0) continue;
                long last = openings.Max(s => s.Latest);
                if (closes.TryGetValue((part.Object, part.Property), out long close))
                    last = Math.Min(last, close);
                if (last > now) yield return (part, last);
            }
        }

        public long? RequestBy(Aim concern, Aim part, long now)
        {
            if (concern == null || part == null) return null;
            if (part.Key == concern.Key) return RequestBy(concern, now);
            if (!RequestLimit(concern, now).HasValue && !closes.ContainsKey((part.Object, part.Property)))
                return null;
            long? latest = Handovers(concern, now).Where(d => d.Part.Key == part.Key)
                .Max(d => (long?)d.Latest);
            var slot = free.SingleOrDefault(s => s.From <= now && now < s.Until);
            return latest.HasValue && slot.Until > now ? Math.Min(latest.Value, slot.Until) : (long?)null;
        }
    }

    public sealed partial class Methods
    {
        // Regress the whole suffix, including consumption and side effects.
        // A handover describes one change which would leave every other
        // input in the speaker's own view sufficient for that suffix.
        internal IEnumerable<(Aim Part, Route Suffix)> Divisions(Aim aim,
            IReadOnlyDictionary<long, Operation> blocked, long horizon = long.MaxValue,
            bool orderAffectsTime = false)
        {
            if (aim == null || aim.Payment != null || (!aim.FromProvision &&
                !experiences.Contains((aim.Effect, aim.Property, aim.Range)))) yield break;
            var target = (aim.Object, aim.Property);
            if (!view.TryGetValue(target, out long current) || aim.Reached(current)) yield break;

            var operations = Repeatable.Where(op => !blocked.ContainsKey(op.Id)).ToArray();
            orderAffectsTime |= operations.Any(op => op.HasDurations);
            // Reversing two independent preparations can be equivalent, but
            // never when one reads or changes the other's inputs or outputs.
            // Dates, paused work and short-lived effects can also distinguish
            // the two schedules even when their physical inputs are disjoint.
            bool Touches(Operation a, Operation b) => a.Changes.Any(c =>
                b.Changes.Any(x => (x.Object, x.Property) == (c.Object, c.Property)) ||
                b.Requirements.Any(r => (r.Object, r.Property) == (c.Object, c.Property)));
            bool Duplicate(Operation op, Operation[] rest)
            {
                if (orderAffectsTime) return false;
                foreach (var step in rest)
                {
                    if (Touches(op, step) || Touches(step, op)) break;
                    // Identity orders only interchangeable steps. The route
                    // with the other ordering has exactly the same handover.
                    if (op.Id > step.Id) return true;
                }
                return false;
            }

            var pending = new Stack<(Bounds Needs, Operation[] Suffix, long Seconds)>();
            pending.Push((new Bounds { [target] = (aim.Range.Min, aim.Range.Max) }, Array.Empty<Operation>(), 0));
            while (pending.Count != 0)
            {
                var (needs, rest, seconds) = pending.Pop();
                var gaps = needs.Where(x => view[x.Key] < x.Value.Min || view[x.Key] > x.Value.Max).ToArray();
                if (gaps.Length == 0) continue;
                if (gaps.Length == 1 && rest.Length != 0)
                {
                    var gap = gaps[0];
                    foreach (var e in experiences)
                    {
                        if (e.Property != gap.Key.Property || e.Range.Min < gap.Value.Min ||
                            e.Range.Max > gap.Value.Max || gap.Key == target && e.Effect == aim.Effect) continue;
                        var meaning = Interpretation(gap.Key.Object, e.Effect);
                        if (meaning != null) yield return (meaning, new Route(rest, seconds));
                    }
                }

                // Any unresolved input can drive the next regression. A
                // written order of requirements is not a sequence of work.
                bool Helps(Operation op, (long, string) key) => op.Changes.Any(c =>
                    (c.Object, c.Property) == key && Gap(view[key], needs[key], c.Delta) > 0);
                var available = operations.Where(op => op.Seconds <= horizon - seconds && !rest.Contains(op)).ToArray();
                if (gaps.Count(g => !available.Any(op => Helps(op, g.Key))) > 1) continue;
                foreach (var op in available)
                {
                    if (!gaps.Any(g => Helps(op, g.Key)) || Duplicate(op, rest)) continue;
                    var before = Before(op, needs, out _);
                    if (before == null || before.Keys.Any(k => !view.ContainsKey(k))) continue;
                    pending.Push((before, rest.Prepend(op).ToArray(), seconds + op.Seconds));
                }
            }
        }
    }
}
