using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    internal sealed class TimedRoute
    {
        internal Aim Aim { get; }
        internal Route Route { get; }
        internal long[] Durations { get; }
        internal long Uses { get; } = 1;
        internal long Cycle { get; }
        internal IReadOnlyList<(long Earliest, long Latest)> Openings { get; }
        readonly (long Earliest, long Latest) finish;
        readonly IReadOnlyList<(long From, long Until)> slots;
        readonly long?[] expires;
        readonly long[] earliest;
        readonly List<(int Producer, int Reader, long Lifetime)> links = new List<(int, int, long)>();

        sealed class Series
        {
            internal int Direction;
            internal long? Until;
            internal int LastRead = -1;
            internal readonly List<(int Step, long Life, long Amount)> Parts = new List<(int, long, long)>();
        }

        // One physical opening, plus a compact description of the work it
        // would take to keep the effect. Only this first use can be partly paid.
        internal TimedRoute(Aim aim, Route route, long remaining, long cycle, long uses,
            IReadOnlyList<(long Earliest, long Latest)> openings)
        {
            Aim = aim;
            Route = route;
            Durations = new[] { remaining };
            Cycle = cycle;
            Uses = uses;
            Openings = openings;
            slots = openings.Select(x => (x.Earliest, checked(x.Latest + remaining))).ToArray();
            finish = (0, slots[slots.Count - 1].Until);
        }

        internal TimedRoute(Aim aim, Route route, long[] durations, long? lifetime, long from,
            long until, long? close, IReadOnlyList<(long From, long Until)> free,
            IReadOnlyDictionary<(long Object, string Property), long> validUntil = null,
            IReadOnlyDictionary<(long Object, string Property), long> directions = null)
        {
            if (durations.Length != route.Steps.Count)
                throw new ArgumentException("Expected one duration per step", nameof(durations));
            Aim = aim;
            Route = route;
            Durations = durations;
            finish = Timing.Completion(lifetime, from, until, close);
            slots = Timing.Slots(free);
            if ((validUntil == null || validUntil.Count == 0) &&
                !route.Steps.Any(op => op.Changes.Any(c => op.Lifetime(c.Object, c.Property).HasValue))) return;

            expires = new long?[durations.Length];
            earliest = new long[durations.Length];
            var writes = new Dictionary<(long, string), Series>();
            Series For((long, string) key)
            {
                if (writes.TryGetValue(key, out var series)) return series;
                writes[key] = series = new Series();
                if (validUntil != null && validUntil.TryGetValue(key, out long at))
                {
                    if (at < 0) throw new ArgumentOutOfRangeException(nameof(validUntil));
                    series.Until = at;
                    if (directions != null && directions.TryGetValue(key, out long delta))
                        series.Direction = Math.Sign(delta);
                }
                return series;
            }

            // Earlier reads of a contribution are covered by its last read.
            // Input can expire at completion: the work settles before expiry.
            void Readers(Series series)
            {
                int read = series.LastRead;
                if (read < 0) return;
                if (series.Until.HasValue)
                    expires[read] = Math.Min(expires[read] ?? long.MaxValue, series.Until.Value);
                foreach (var part in series.Parts)
                    if (part.Step < read) links.Add((part.Step, read, part.Life));
            }

            for (int i = 0; i < durations.Length; i++)
            {
                var op = route.Steps[i];
                foreach (var r in op.Requirements) For((r.Object, r.Property)).LastRead = i;
                foreach (var c in op.Changes)
                {
                    var key = (c.Object, c.Property);
                    var series = For(key);
                    if (c.Delta < 0 && series.Direction >= 0) series.LastRead = i;
                    int direction = Math.Sign(c.Delta);
                    long amount = Math.Abs(c.Delta);
                    if (series.Direction != 0 && series.Direction != direction)
                    {
                        // Undo the newest predicted changes first. The old
                        // observation has a date but no invented batch sizes.
                        while (amount > 0 && series.Parts.Count > 0)
                        {
                            int top = series.Parts.Count - 1;
                            var part = series.Parts[top];
                            long used = Math.Min(amount, part.Amount);
                            amount -= used;
                            part.Amount -= used;
                            if (part.Amount > 0) series.Parts[top] = part;
                            else
                            {
                                if (part.Step < series.LastRead) links.Add((part.Step, series.LastRead, part.Life));
                                series.Parts.RemoveAt(top);
                            }
                        }
                        if (amount == 0)
                        {
                            if (i == durations.Length - 1 && key == (aim.Object, aim.Property))
                                finish = Timing.Completion(null, from, until, close);
                            continue;
                        }
                        Readers(series);
                        writes[key] = series = new Series();
                    }
                    series.Direction = direction;
                    if (op.Lifetime(c.Object, c.Property) is long life) series.Parts.Add((i, life, amount));
                }
            }
            foreach (var series in writes.Values) Readers(series);

            // Adding to the same property never renews an earlier part.
            // Unlike an input, the result must survive the sample itself.
            if (!writes.TryGetValue((aim.Object, aim.Property), out var goal)) return;
            int last = durations.Length - 1;
            var period = aim.Period;
            if (!period.HasValue && lifetime.HasValue) period = (from, until);
            if (period.HasValue)
            {
                var (begin, end) = period.Value;
                if (goal.Until < end || (begin == end && goal.Until == end)) expires[last] = 0;
                foreach (var part in goal.Parts)
                    earliest[part.Step] = Timing.Completion(part.Life, begin, end, null).Earliest;
            }
            else
            {
                if (goal.Until.HasValue)
                    expires[last] = Math.Min(expires[last] ?? long.MaxValue, Math.Max(0, goal.Until.Value - 1));
                foreach (var part in goal.Parts)
                    if (part.Step < last) links.Add((part.Step, last, part.Life - 1));
            }
        }

        internal IReadOnlyList<(long Earliest, long Latest)> Starts(long now) =>
            Openings ?? (links.Count == 0 ? Timing.Starts(now, Durations, finish, slots, expires, earliest)
                : new Schedule(now, this).Starts());

        long Latest(int step) => Math.Min(finish.Latest, expires?[step] ?? long.MaxValue);
        long Earliest(int step) => Math.Max(step == Durations.Length - 1 ? finish.Earliest : 0, earliest?[step] ?? 0);

        // An earlier finish leaves every later continuation possible. If
        // both ends use this step, it must fit both sets of constraints.
        internal long? End(long? ready, int step, TimedRoute shared = null) =>
            End(ready, step, shared, out _);

        long? End(long? ready, int step, TimedRoute shared, out long through)
        {
            through = 0;
            if (!ready.HasValue) return null;
            long seconds = Durations[step];
            long earliest = Math.Max(ready.Value, Earliest(step) - seconds);
            long latest = Latest(step) - seconds;
            if (shared != null)
            {
                if (shared.Durations[step] != seconds) return null;
                latest = Math.Min(latest, shared.Latest(step) - seconds);
                earliest = Math.Max(earliest, shared.Earliest(step) - seconds);
            }

            var other = shared?.slots ?? slots;
            int left = 0, right = 0;
            while (left < slots.Count && right < other.Count)
            {
                var first = slots[left];
                var second = other[right];
                long start = Math.Max(earliest, Math.Max(first.From, second.From));
                if (start > latest) return null;
                long end = Math.Min(first.Until, second.Until);
                if (end - start >= seconds)
                {
                    through = Math.Min(end, latest + seconds);
                    return start + seconds;
                }
                if (first.Until <= second.Until) left++;
                if (second.Until <= first.Until) right++;
            }
            return null;
        }

        internal bool HasLinks => links.Count > 0;

        // Only temporary intermediate products require these extra bounds.
        // Each edge says finish[to] >= finish[from] + delay. Work gives a
        // forward edge, a lifetime gives a reverse edge back to its producer.
        internal sealed class Schedule
        {
            readonly long now;
            readonly TimedRoute a, b;
            readonly int shared, split;
            readonly List<(int To, long Delay)>[] edges;
            readonly long[] seconds, ends, through;

            internal Schedule(long now, TimedRoute a, TimedRoute b = null)
            {
                this.now = now;
                this.a = a;
                this.b = b;
                split = a.Durations.Length;
                while (b != null && shared < split && shared < b.Durations.Length &&
                       a.Route.Steps[shared].Id == b.Route.Steps[shared].Id) shared++;

                int count = split + (b?.Durations.Length ?? 0) - shared;
                ends = new long[count];
                through = new long[count];
                seconds = new long[count];
                edges = new List<(int, long)>[count];
                for (int i = 0; i < count; i++) edges[i] = new List<(int, long)>();

                void Include(TimedRoute route, int offset)
                {
                    int At(int i) => i < shared ? i : offset + i;
                    for (int i = 0; i < route.Durations.Length; i++)
                    {
                        seconds[At(i)] = route.Durations[i];
                        if (i > 0) edges[At(i - 1)].Add((At(i), route.Durations[i]));
                    }
                    foreach (var link in route.links)
                        edges[At(link.Reader)].Add((At(link.Producer), -link.Lifetime));
                }
                Include(a, 0);
                if (b != null)
                {
                    Include(b, split - shared);
                    // The proposed head must really be first, even if both
                    // concerns could wait until later in the day.
                    if (shared == 0) edges[0].Add((split, seconds[split]));
                }
            }

            // Raise each finish to its first possible slot. A jump over a
            // gap starts a new path. A strictly rising path that repeats a
            // step without any such jump proves a contradictory cycle.
            bool Solve(long first, long latest = long.MaxValue)
            {
                var queue = new Queue<int>();
                var depth = new int[ends.Length];
                bool Raise(int i, long lower, int length)
                {
                    long ready = Math.Max(i == 0 ? first : now, lower - seconds[i]);
                    long? end = i < split
                        ? a.End(ready, i, i < shared ? b : null, out through[i])
                        : b.End(ready, i - split + shared, null, out through[i]);
                    if (!end.HasValue || (i == 0 && end.Value - seconds[0] > latest)) return false;
                    depth[i] = end == lower ? length : 0;
                    if (depth[i] >= ends.Length) return false;
                    ends[i] = end.Value;
                    queue.Enqueue(i);
                    return true;
                }
                for (int i = 0; i < ends.Length; i++) if (!Raise(i, 0, 0)) return false;
                while (queue.Count > 0)
                {
                    int i = queue.Dequeue();
                    foreach (var edge in edges[i])
                    {
                        if (edge.Delay > long.MaxValue - ends[i]) return false;
                        long lower = ends[i] + edge.Delay;
                        if (lower > ends[edge.To] && !Raise(edge.To, lower, depth[i] + 1)) return false;
                    }
                }
                return true;
            }

            internal IReadOnlyList<(long Earliest, long Latest)> Starts()
            {
                var result = new List<(long Earliest, long Latest)>();
                long start = now;
                while (Solve(start))
                {
                    // Subtract accumulated effort to get each step's waiting
                    // time. Raising all waits below a common floor preserves
                    // their order and can only shorten a product's age.
                    long first = ends[0] - seconds[0], last = long.MaxValue, effort = 0;
                    for (int i = 0; i < ends.Length; i++)
                    {
                        effort += seconds[i]; // a solved chain fits in the clock
                        last = Math.Min(last, through[i] - effort);
                    }
                    int prev = result.Count - 1;
                    if (prev >= 0 && result[prev].Latest + 1 == first)
                        result[prev] = (result[prev].Earliest, last);
                    else result.Add((first, last));
                    start = last + 1; // positive effort leaves room for this successor
                }
                return result.AsReadOnly();
            }

            // Only two steps that actually overlap in the earliest solution
            // need an ordering. Try both directions, retaining all lifetime
            // and calendar constraints. Shared work has a single vertex.
            internal bool Together() => First(now).HasValue;

            internal long? First(long latest = long.MaxValue)
            {
                if (!Solve(now, latest)) return null;
                int left = shared, right = split;
                while (left < split && right < ends.Length)
                {
                    if (ends[left] <= ends[right] - seconds[right]) left++;
                    else if (ends[right] <= ends[left] - seconds[left]) right++;
                    else return Separate(left, right, seconds[right], seconds[left], latest);
                }
                if (a.Uses > 1) return FitsRepeats(a, 0, split, ends.Length, latest);
                if (b.Uses > 1) return FitsRepeats(b, shared > 0 ? 0 : split, shared, split, latest);
                return ends[0] - seconds[0];
            }

            // A later use occupies [end + i * cycle - duration, end + i * cycle).
            // Locate the first possible collision by division. Both orders
            // constrain the original head, without booking future jobs.
            long? FitsRepeats(TimedRoute series, int head, int begin, int end, long latest)
            {
                long cycle = series.Cycle, duration = series.Route.First.Seconds;
                long span = checked((series.Uses - 1) * cycle);
                var route = series == a ? b : a;
                int shift = series == a ? split - shared : 0;
                for (int i = begin; i < end; i++)
                {
                    long start = ends[i] - seconds[i];
                    long distance = start - ends[head];
                    if (distance >= span) break;
                    long offset = distance <= 0 ? cycle : (1 + distance / cycle) * cycle;
                    if (ends[i] <= ends[head] + offset - duration) continue;

                    // Repeating the same narrow opening cannot rescue
                    // linked hot work that never fits between renewals.
                    if (route.HasLinks && series.Uses > end - begin)
                    {
                        int left = begin, right = end - 1;
                        while (ends[left] <= ends[head]) left++;
                        while (ends[right] - seconds[right] >= ends[head] + span) right--;
                        if (!FitsGaps(route, shift, left, right, cycle, cycle - duration))
                            return Separate(left, head, seconds[head], After(span, right), latest, right);
                    }
                    bool outside = seconds[i] > cycle - duration;
                    return Separate(i, head, duration - (outside ? cycle : offset),
                        After(outside ? span : offset, i), latest);
                }
                return ends[0] - seconds[0];
            }

            long After(long offset, int step) =>
                offset > long.MaxValue - seconds[step] ? long.MaxValue : offset + seconds[step];

            // Relax the real calendar to infinitely many identical gaps.
            // Empty cycles can be removed: every age bound only gets easier.
            // Thus n jobs, if possible at all inside the series, fit in the
            // first n gaps. A failure forces one end outside the series.
            bool FitsGaps(TimedRoute route, int shift, int left, int right, long cycle, long gap)
            {
                int count = right - left + 1;
                long limit = checked(count * cycle); // count < Uses
                var finish = new long[count];
                bool changed;
                do
                {
                    long ready = 0;
                    for (int i = 0; i < count; i++)
                    {
                        long work = seconds[left + i];
                        if (work > gap || work > limit - ready) return false;
                        long lower = Math.Max(ready + work, finish[i]);
                        long origin = (lower - 1) / cycle * cycle;
                        if (lower - origin > gap) origin += cycle;
                        if (origin == limit) return false;
                        ready = finish[i] = Math.Max(lower, origin + work);
                    }
                    changed = false;
                    foreach (var link in route.links)
                    {
                        int producer = link.Producer + shift - left;
                        int reader = link.Reader + shift - left;
                        if (producer < 0 || reader >= count) continue;
                        long lower = finish[reader] - link.Lifetime;
                        if (lower <= finish[producer]) continue;
                        finish[producer] = lower;
                        changed = true;
                    }
                } while (changed);
                return true;
            }

            long? Separate(int first, int second, long forward, long reverse, long latest, int? reverseEnd = null)
            {
                long? early = Before(first, second, forward, latest);
                if (early == now) return early;
                return Before(second, reverseEnd ?? first, reverse, early.HasValue ? early.Value - 1 : latest)
                    ?? early;
            }

            long? Before(int first, int second, long delay, long latest)
            {
                edges[first].Add((second, delay));
                long? fits = First(latest);
                edges[first].RemoveAt(edges[first].Count - 1);
                return fits;
            }
        }
    }

    // Personal estimates only. Free time and effects are half-open, while
    // each returned range includes both possible starting seconds.
    public static class Timing
    {
        public static IReadOnlyList<(long Earliest, long Latest)> Windows(long now, long remaining,
            long? lifetime, long from, long until, IEnumerable<(long From, long Until)> free,
            long? close = null)
        {
            if (remaining <= 0) throw new ArgumentOutOfRangeException(nameof(remaining));
            return Starts(now, new[] { remaining }, lifetime, from, until, free, close);
        }

        public static IReadOnlyList<(long Earliest, long Latest)> Starts(long now,
            IReadOnlyList<long> durations, long? lifetime, long from, long until,
            IEnumerable<(long From, long Until)> free, long? close = null) =>
            Starts(now, durations, Completion(lifetime, from, until, close), Slots(free));

        // Each renewal must finish exactly when its predecessor expires.
        // Only the first operation can use previously paid work.
        internal static IReadOnlyList<(long Earliest, long Latest)> Renewals(long now, long remaining,
            long duration, long lifetime, long from, long until, IReadOnlyList<(long From, long Until)> free,
            long close, bool replacing, bool earlier = false)
        {
            if (duration <= 0) throw new ArgumentOutOfRangeException(nameof(duration));
            var finish = Completion(lifetime, from, until, close);
            var slots = Slots(free);
            long repeats = from == until ? 0 : (until - from - 1) / lifetime;
            long span = repeats * lifetime; // strictly shorter than the requested period
            long earliest = replacing ? from : Math.Max(0, finish.Earliest - span);
            long latest = finish.Latest;
            if (earlier)
            {
                // Starting one cycle earlier can free a later cut for other
                // work. Keep only openings whose first effect still contributes
                // at 'from' and whose extra use is actually necessary.
                if (replacing || from == until || earliest == 0) return Array.Empty<(long, long)>();
                latest = Math.Min(latest, earliest - 1);
                earliest = Math.Max(0, from - lifetime + 1);
                span += lifetime; // the previous earliest was strictly positive
                repeats++;
            }
            var first = Starts(now, new[] { remaining }, (earliest, latest), slots);
            if (repeats == 0 || first.Count == 0) return first;
            if (duration > lifetime) return Array.Empty<(long, long)>();

            // The whole range of possible first finishes is narrower than
            // one lifetime. Project gaps in later completion times back into
            // that range. Even a very long period needs only one pass over
            // the calendar, independent of the number of renewals.
            long low = first[0].Earliest + remaining;
            long high = first[first.Count - 1].Latest + remaining;
            var gaps = new List<(long From, long Until)>();
            for (int i = 1; i < first.Count; i++)
                gaps.Add((first[i - 1].Latest + remaining + 1, first[i].Earliest + remaining));

            void Exclude(long begin, long end)
            {
                if (begin >= end) return;
                if (end - begin >= lifetime)
                {
                    gaps.Add((low, high + 1));
                    return;
                }
                long a = low + (begin - low) % lifetime;
                long b = low + (end - low) % lifetime;
                if (a < b) gaps.Add((a, b));
                else
                {
                    gaps.Add((a, low + lifetime));
                    if (low < b) gaps.Add((low, b));
                }
            }

            long next = low + lifetime;
            long stop = high + span + 1; // at most until
            foreach (var slot in slots)
            {
                if (slot.Until < next || slot.Until - slot.From < duration) continue;
                long begin = slot.From + duration;
                if (begin >= stop) break;
                Exclude(next, begin);
                next = Math.Min(slot.Until, stop - 1) + 1;
                if (next == stop) break;
            }
            Exclude(next, stop);

            var result = new List<(long Earliest, long Latest)>();
            long cursor = low;
            foreach (var gap in gaps.OrderBy(g => g.From))
            {
                if (gap.From > high) break;
                if (cursor < gap.From) result.Add((cursor - remaining, gap.From - 1 - remaining));
                cursor = Math.Max(cursor, gap.Until);
            }
            if (cursor <= high) result.Add((cursor - remaining, high - remaining));
            return result.AsReadOnly();
        }

        internal static (long Earliest, long Latest) Completion(long? lifetime, long from, long until, long? close)
        {
            if (lifetime <= 0) throw new ArgumentOutOfRangeException(nameof(lifetime));
            if (from < 0) throw new ArgumentOutOfRangeException(nameof(from));
            if (until < from) throw new ArgumentOutOfRangeException(nameof(until));
            if (close < 0) throw new ArgumentOutOfRangeException(nameof(close));

            // At a single instant the effect must expire strictly later.
            // For [from, until) expiry at until suffices. Subtract before
            // adding the one-second distinction, even at long.MaxValue.
            long earliest = lifetime.HasValue
                ? Math.Max(0L, until - lifetime.Value + (from == until ? 1 : 0)) : 0;
            return (earliest, Math.Min(from, close ?? from));
        }

        internal static IReadOnlyList<(long From, long Until)> Slots(IEnumerable<(long From, long Until)> free)
        {
            if (free == null) throw new ArgumentNullException(nameof(free));
            var slots = new List<(long From, long Until)>();
            foreach (var slot in free.OrderBy(x => x.From))
            {
                if (slot.From < 0 || slot.Until <= slot.From)
                    throw new ArgumentException("Invalid free time", nameof(free));
                int last = slots.Count - 1;
                if (last < 0 || slots[last].Until < slot.From) slots.Add(slot);
                else slots[last] = (slots[last].From, Math.Max(slots[last].Until, slot.Until));
            }
            return slots;
        }

        internal static IReadOnlyList<(long Earliest, long Latest)> Starts(long now,
            IReadOnlyList<long> durations, (long Earliest, long Latest) finish,
            IReadOnlyList<(long From, long Until)> slots, IReadOnlyList<long?> expires = null,
            IReadOnlyList<long> notBefore = null)
        {
            if (now < 0) throw new ArgumentOutOfRangeException(nameof(now));
            if (durations == null) throw new ArgumentNullException(nameof(durations));
            if (durations.Count == 0 || durations.Any(seconds => seconds <= 0))
                throw new ArgumentException("Expected positive step durations", nameof(durations));

            var (earliestFinish, latestFinish) = finish;
            var result = new List<(long Earliest, long Latest)>();
            int index = slots.Count - 1;
            for (int step = durations.Count - 1; step >= 0 && index >= 0; step--)
            {
                latestFinish = Math.Min(latestFinish, expires?[step] ?? long.MaxValue);
                long earliest = Math.Max(now, Math.Max(earliestFinish, notBefore?[step] ?? 0) - durations[step]);
                for (; index >= 0; index--)
                {
                    var slot = slots[index];
                    long start = Math.Max(earliest, slot.From);
                    long last = Math.Min(latestFinish, slot.Until) - durations[step];
                    if (start > last) continue;
                    if (step == 0)
                    {
                        result.Add((start, last));
                        continue;
                    }

                    // Preparations can wait without expiring. Any preceding
                    // step finishing by this latest start admits the suffix,
                    // including a step in the unused part of the same slot.
                    latestFinish = last;
                    earliestFinish = 0;
                    break;
                }
            }
            result.Reverse();
            return result.AsReadOnly();
        }

        internal static bool Together(long now, long opening, IReadOnlyList<TimedRoute> routes,
            HashSet<long> retained, IReadOnlyDictionary<(long Object, string Property), long> seen = null)
        {
            var needs = routes.Where(r => retained == null || retained.Contains(r.Route.First.Id))
                .GroupBy(r => r.Aim.Key).ToArray();
            if (needs.Length == 1)
                return needs[0].Any(r => r.Route.First.Id == opening && r.Starts(now).Any(w => w.Earliest == now));
            if (needs.Length != 2) return false;
            foreach (var first in needs[0])
            foreach (var second in needs[1])
            {
                if (first.Route.First.Id == opening && Pair(now, first, second, seen)) return true;
                if (first.Route.First.Id != opening && second.Route.First.Id == opening &&
                    Pair(now, second, first, seen)) return true;
            }
            return false;
        }

        // Individually usable openings can collide later. Waiting until a
        // private deadline could skip the only joint opportunity.
        internal static long? NextJoint(long now, IReadOnlyList<TimedRoute> routes,
            IReadOnlyDictionary<(long Object, string Property), long> seen)
        {
            var needs = routes.GroupBy(r => r.Aim.Key).ToArray();
            if (needs.Length != 2) return null;
            long? next = null;
            void Check(TimedRoute a, TimedRoute b)
            {
                long? start = a.Cycle > 0 && b.Cycle > 0 ? SeriesFit.First(now, a, b)
                    : new TimedRoute.Schedule(now, a, b).First();
                if (start.HasValue && (!next.HasValue || start < next)) next = start;
            }
            foreach (var a in needs[0])
            foreach (var b in needs[1])
            {
                if (!SharedInputs.Enough(a, b, seen)) continue;
                Check(a, b);
                if (a.Route.First.Id != b.Route.First.Id) Check(b, a);
            }
            return next;
        }

        static bool Pair(long now, TimedRoute a, TimedRoute b,
            IReadOnlyDictionary<(long Object, string Property), long> seen)
        {
            if (seen != null && !SharedInputs.Enough(a, b, seen)) return false;
            if (a.Cycle > 0 && b.Cycle > 0) return SeriesFit.Together(now, a, b);
            if (a.Uses > 1 || b.Uses > 1 || a.HasLinks || b.HasLinks)
                return new TimedRoute.Schedule(now, a, b).Together();
            bool shared = a.Route.First.Id == b.Route.First.Id;
            var end = a.End(now, 0, shared ? b : null);
            if (end - a.Durations[0] != now) return false;
            int i = 1, j = shared ? 1 : 0;
            while (shared && i < a.Durations.Length && j < b.Durations.Length &&
                   a.Route.Steps[i].Id == b.Route.Steps[j].Id)
            {
                end = a.End(end, i, b);
                if (!end.HasValue) return false;
                i++;
                j++;
            }

            // At equal progress in both chains only the earliest finish
            // matters. Each cell can follow either preceding step, so there
            // is no need to enumerate all orders of the two continuations.
            var row = new long?[b.Durations.Length - j + 1];
            row[0] = end;
            for (int k = 1; k < row.Length; k++) row[k] = b.End(row[k - 1], j + k - 1);
            for (; i < a.Durations.Length; i++)
            {
                row[0] = a.End(row[0], i);
                for (int k = 1; k < row.Length; k++)
                {
                    var left = b.End(row[k - 1], j + k - 1);
                    var above = a.End(row[k], i);
                    row[k] = !above.HasValue || left < above ? left : above;
                }
            }
            return row[row.Length - 1].HasValue;
        }
    }
}
