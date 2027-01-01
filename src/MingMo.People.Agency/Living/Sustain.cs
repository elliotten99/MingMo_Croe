using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        readonly Dictionary<(long, string), (long At, long Before, long After, long Life)> witnessedUses =
            new Dictionary<(long, string), (long, long, long, long)>();
        readonly Dictionary<(long, string), Observation> levels = new Dictionary<(long, string), Observation>();
        readonly Dictionary<(long, string, string), long> outages = new Dictionary<(long, string, string), long>();

        // Called before the reading is installed. Even a fully visible action
        // does not disclose its physical lifetime. A permanent alternative or
        // two familiar lifetimes make the same observed change ambiguous.
        public void WitnessRenewal(long at, long obj, string property, long after, long seconds)
        {
            var key = (obj, property);
            if (occasions.Count == 0 || at < seconds || seconds <= 0 || after < 0 ||
                !seen.TryGetValue(key, out long before) || before == after ||
                !MatchesSight(obj, property, before)) return;
            var estimates = methods.Repeatable.Where(op => !imitationHandles.Contains(op.Id) &&
                op.Seconds == seconds && op.Changes.Any(c => (c.Object, c.Property) == key &&
                    c.Delta == after - before)).Select(op => op.Lifetime(obj, property)).Distinct().Take(2).ToArray();
            if (estimates.Length == 1 && estimates[0] is long life && life <= long.MaxValue - at)
                witnessedUses[key] = (at, before, after, life);
        }

        bool ObserveLevel((long Object, string Property) key, long quantity, long? at)
        {
            if (occasions.Count == 0 || !at.HasValue || !sights.TryGetValue(key, out var current) ||
                current.SeenAt != at.Value || current.Amount != quantity) return false;
            // An opening shortage by itself is no evidence of a lapse.
            if (levels.TryGetValue(key, out var old) && old.SeenAt < current.SeenAt && old.Amount != quantity)
                foreach (var effect in RecognizedEffects(key.Property, quantity, old.Amount))
                    outages[(key.Object, key.Property, effect)] = current.SeenAt;
            levels[key] = current;
            if (!witnessedUses.TryGetValue(key, out var part)) return false;
            witnessedUses.Remove(key);
            if (part.At != at || part.After != quantity || !seen.TryGetValue(key, out long before) ||
                part.Before != before || validUntil.TryGetValue(key, out long due) && due <= at) return false;
            if (!expectedLosses.TryGetValue(key, out var changes)) changes = new List<(long, long)>();
            AddContribution(key, at.Value, quantity - before, part.Life, changes);
            return true;
        }

        // A visible decline within a safe range need not be a failure.
        // All expected changes at one instant are assessed together.
        long RenewalAt(Aim aim)
        {
            var key = (aim.Object, aim.Property);
            if (!expectedLosses.TryGetValue(key, out var parts) || !seen.TryGetValue(key, out long level))
                return long.MaxValue;
            foreach (var cut in parts.GroupBy(p => p.At).OrderBy(g => g.Key))
            {
                foreach (var loss in cut)
                {
                    if (loss.Delta > level || loss.Delta < level - long.MaxValue) return long.MaxValue;
                    level -= loss.Delta;
                }
                if (!aim.Reached(level)) return cut.Key;
            }
            return long.MaxValue;
        }

        // Direct recovery after witnessing a gap. A single affordable use is
        // a real option even when no full series can cover the remaining time.
        // It certifies neither uninterrupted history nor future obligations.
        bool Sustain(Aim aim, long now, long limit, bool earlier,
            List<(Aim Aim, Route Route, long Until, long Remaining)> ways, List<TimedRoute> scheduled,
            Action<Aim, Route, IReadOnlyList<(long Earliest, long Latest)>> openings,
            Func<Operation, long> paid = null)
        {
            if (!aim.Period.HasValue || earlier) return false;
            var (from, end) = aim.Period.Value;
            var key = (aim.Object, aim.Property);
            bool replacing = aim.Reached(seen[key]);
            if (!replacing && (now < from || now >= end || validUntil.ContainsKey(key) ||
                !outages.TryGetValue((aim.Object, aim.Property, aim.Effect), out long gap) ||
                gap < from || gap > now)) return false;

            long due = replacing ? RenewalAt(aim) : end - 1;
            if (due <= now || replacing && (due >= end || due > limit)) return false;
            bool multiple = replacing && expectedLosses[key].Count > 1;
            long loss = replacing ? expectedLosses[key].Where(p => p.At <= due).Sum(p => p.Delta) : 0;
            foreach (var op in methods.Repeatable)
            {
                if (blocked.ContainsKey(op.Id) || !(op.Lifetime(aim.Object, aim.Property) is long life) ||
                    !Supplies(aim, op, 1, loss)) continue;
                long remaining = op.Seconds - (paid == null ? Credit(op.Id) : paid(op));
                if (replacing && !BridgesOpening(aim, op, due)) continue;
                if (remaining > Math.Min(due, limit) - now) continue;
                long finish = replacing ? due : now + remaining;
                long start = finish - remaining;
                if (!free.Any(s => s.From <= start && s.Until >= finish)) continue;

                long count = 1 + (end - finish - 1) / life;
                bool full = !multiple && Supplies(aim, op, count, loss) &&
                    (!closes.TryGetValue(key, out long close) || close >= finish + (count - 1) * life) &&
                    Timing.Renewals(now, remaining, op.Seconds, life, finish, end, free, finish, true).Count != 0;
                if (replacing && full) continue; // handled by the ordinary renewal forecast
                if (!full) count = 1;
                var slots = new[] { (start, start) };
                var route = new Route(new[] { op }, op.Seconds);
                openings(aim, route, slots);
                scheduled.Add(new TimedRoute(aim, route, remaining, life, count, slots));
                ways.Add((aim, route, finish, remaining));
            }
            return multiple || !replacing;
        }
    }
}
