using System;
using System.Numerics;

namespace MingMo.People.Agency.Living
{
    // Each series already fits the person's calendar. Only the opening
    // varies. After that every completion is fixed by the previous expiry.
    internal static class SeriesFit
    {
        internal static bool Together(long now, TimedRoute a, TimedRoute b) =>
            First(now, a, b, true).HasValue;

        internal static long? First(long now, TimedRoute a, TimedRoute b) => First(now, a, b, false);

        static long? First(long now, TimedRoute a, TimedRoute b, bool fixedStart)
        {
            long? best = null;
            bool shared = a.Route.First.Id == b.Route.First.Id;
            if (shared && !Shared(a, b)) return null;
            foreach (var left in a.Openings)
            foreach (var right in b.Openings)
            {
                long lo = Math.Max(now, left.Earliest);
                long hi = Math.Min(left.Latest, fixedStart ? now : best ?? long.MaxValue);
                if (shared)
                {
                    lo = Math.Max(lo, right.Earliest);
                    hi = Math.Min(hi, right.Latest);
                }
                if (lo > hi || lo >= best) continue;
                if (!shared)
                {
                    // All offsets between these two bounds are attainable.
                    // Extending the prefix of A starts only adds offsets.
                    long latest = right.Latest - (lo + a.Durations[0]);
                    if (latest < 0) continue;
                    bool By(long t) => Fits(a, b, Math.Max(0, right.Earliest - (t + a.Durations[0])),
                        latest, a.Uses - 1, b.Uses, b.Durations[0]);
                    if (!By(hi)) continue;
                    while (lo < hi)
                    {
                        long mid = lo + (hi - lo) / 2;
                        if (By(mid)) hi = mid;
                        else lo = mid + 1;
                    }
                }
                if (lo == now) return lo;
                best = lo;
            }
            return best;
        }

        // Equal openings use one action. Subsequent equal completions can
        // share too. Ignore full turns and check the closest pass either side.
        static bool Shared(TimedRoute a, TimedRoute b)
        {
            if (a.Durations[0] != b.Durations[0]) return false;
            long last = (a.Uses - 1) * a.Cycle;
            long delay = b.Cycle - b.Route.First.Seconds;
            if (b.Uses == 1 || last <= delay) return true;
            long count = Math.Min(b.Uses - 1, 1 + (last - delay - 1) / b.Cycle);
            count = Math.Min(count, Order(a.Cycle, b.Cycle) - 1);
            return count == 0 ||
                Minimum(count, a.Cycle, b.Cycle, b.Cycle).Value >= b.Route.First.Seconds &&
                Minimum(count, a.Cycle, -b.Cycle, -b.Cycle).Value >= a.Route.First.Seconds;
        }

        // The origin is an A completion. A has spans renewals left, B has
        // uses actions including the one starting at an offset in [lo, hi].
        static bool Fits(TimedRoute a, TimedRoute b, long lo, long hi, long spans, long uses, long initial)
        {
            long period = a.Cycle, work = a.Route.First.Seconds;
            long last = spans * period;
            if (hi >= last) return true;
            long slack = period - work - initial;
            if (slack < 0) return false;

            // The offsets span less than the sum of the two periods. When
            // B is much faster, cut at A completions (at most three pieces).
            // Place B's first action in the gap, then measure the remaining
            // A starts from that B completion. This swap can happen only once.
            if (period > b.Cycle && hi - lo >= b.Cycle)
            {
                while (lo <= hi)
                {
                    long cell = lo / period, begin = cell * period;
                    long left = lo - begin, right = Math.Min(hi - begin, slack);
                    if (left <= right && Fits(b, a, slack - right, slack - left,
                        uses - 1, spans - cell, work)) return true;
                    lo = begin + period;
                }
                return false;
            }

            // Only B renewals starting before the last A completion can
            // collide. The number of such starts now changes at most twice.
            long repeat = b.Route.First.Seconds, delay = b.Cycle - repeat + initial;
            while (lo <= hi)
            {
                long count = uses == 1 || last - lo <= delay ? 0 :
                    Math.Min(uses - 1, 1 + (last - lo - 1 - delay) / b.Cycle);
                long stop = count == 0 ? hi : Math.Min(hi, last - delay - (count - 1) * b.Cycle - 1);
                long left = lo % period, right = stop % period;
                bool Test(long from, long to) => from <= to &&
                    (count == 0 || FitsRepeats(period, period - work - repeat,
                        b.Cycle, delay, count, from, to));
                // Between A completions B's first start must be in [0, slack].
                if (stop - lo >= period - 1 ? Test(0, slack) :
                    left <= right ? Test(left, Math.Min(slack, right)) :
                    Test(left, slack) || Test(0, Math.Min(slack, right))) return true;
                lo = stop + 1;
            }
            return false;
        }

        // On the circle of A's period, each B renewal allows phases from
        // its own origin through origin + slack. The origins are successive
        // backwards steps of one B cycle. If lo fails, the first feasible
        // phase must be an origin with at least period - slack clear ahead.
        static bool FitsRepeats(long period, long slack, long cycle, long delay, long count,
            long lo, long hi)
        {
            if (slack < 0) return false;
            long first = Mod(-delay, period), step = Mod(-cycle, period);
            count = Math.Min(count, Order(period, cycle));
            long gap = period - slack;
            if (Minimum(count, period, step, first - lo - 1).Value >= gap - 1) return true;
            if (count == 1) return first >= lo && first <= hi;

            // Three-gap theorem. The neighbours of origin zero give two
            // index jumps (+r and -l). Where neither jump stays in bounds,
            // the successor uses both. Each class is a whole index range.
            var right = Minimum(count - 1, period, step, step);
            var left = Minimum(count - 1, period, -step, -step);
            long r = right.Index + 1, l = left.Index + 1;
            bool Hit(long begin, long end)
            {
                if (begin >= end) return false;
                long offset = (long)(((BigInteger)begin * step + first - lo) % period);
                return Minimum(end - begin, period, step, offset).Value <= hi - lo;
            }
            return right.Value >= gap && Hit(0, count - r) ||
                left.Value >= gap && Hit(l, count) ||
                right.Value + left.Value >= gap && Hit(count - r, l);
        }

        static long Order(long period, long cycle) =>
            period / (long)BigInteger.GreatestCommonDivisor(period, cycle);

        static long Mod(long value, long period)
        {
            long r = value % period;
            return r < 0 ? r + period : r;
        }

        // Minimum of (offset + index * step) mod period. After each wrap
        // only its first point can lower the minimum. Those points form a
        // smaller progression modulo step. Reverse to halve the modulus at
        // least every other call. Products of residues may exceed the clock.
        static (long Value, long Index) Minimum(long count, long period, long step, long offset)
        {
            long start = Mod(offset, period), stride = Mod(step, period);
            if (count == 1 || start == 0 || stride == 0) return (start, 0);
            BigInteger end = start + (BigInteger)(count - 1) * stride;
            if (stride > period - stride)
            {
                var back = Minimum(count, period, period - stride, (long)(end % period));
                return (back.Value, count - 1 - back.Index);
            }
            if (end < period) return (start, 0);
            var low = Minimum((long)(end / period), stride, -period, start - period);
            if (low.Value >= start) return (start, 0);
            return (low.Value, (long)(((BigInteger)(low.Index + 1) * period + low.Value - start) / stride));
        }
    }
}
