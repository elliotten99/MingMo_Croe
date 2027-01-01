using System;
using System.Collections.Generic;
using System.Linq;
using Key = System.ValueTuple<long, string>;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        readonly Dictionary<Key, long> changingInputs = new Dictionary<Key, long>();

        readonly Dictionary<long, long> lastReviews = new Dictionary<long, long>();

        // Include unsuccessful searches. A failed search leaves the old
        // sight in place and must not cause another trip on that same basis.
        public void RememberReview(long obj, long now)
        {
            if (obj > 0 && now >= 0 && (!lastReviews.TryGetValue(obj, out long previous) || previous < now))
                lastReviews[obj] = now;
        }

        public bool CanReviewAgain(long obj, string property, long now)
        {
            var key = (obj, property);
            if (!lastReviews.TryGetValue(obj, out long previous) || previous >= now ||
                !seen.ContainsKey(key) || !NeedsCheck(key, now)) return false;
            return validUntil.TryGetValue(key, out long end) && previous < end && end <= now ||
                sights.TryGetValue(key, out var look) && look.SeenAt >= previous && look.SeenAt < now;
        }

        bool NeedsCheck(Key key, long now)
        {
            if (!seen.TryGetValue(key, out long current)) return false;
            if (!sights.TryGetValue(key, out var look) || look.Amount != current) return true;
            if (validUntil.TryGetValue(key, out long end)) return look.SeenAt < end && end <= now;
            // Yesterday's stock is suspect only if this person has actually
            // seen it vary. The clock alone cannot undermine a stable reading.
            return changingInputs.ContainsKey(key) && look.SeenAt / 86400 < now / 86400;
        }

        // For each input, how much lower or higher could the initial reading
        // be without invalidating this route? A preparation can supply a later
        // input. Accumulate the limits at each actual use, including repeats.
        Dictionary<Key, (long Less, long More)> InputMargins(Route route)
        {
            var margins = new Dictionary<Key, (long Less, long More)>();
            var levels = new Dictionary<Key, long>();
            long Level(Key key) => levels.TryGetValue(key, out long n) ? n : seen[key];

            void Limit(Key key, long min, long max)
            {
                long initial = seen[key];
                long current = Level(key);
                if (!margins.TryGetValue(key, out var room)) room = (initial, long.MaxValue - initial);
                margins[key] = (Math.Min(room.Less, current - min),
                    max == long.MaxValue ? room.More : Math.Min(room.More, max - current));
            }

            foreach (var step in route.Steps)
            {
                foreach (var r in step.Requirements)
                {
                    var key = (r.Object, r.Property);
                    if (!seen.ContainsKey(key)) return null;
                    if (r.Min > 0 || r.Max < long.MaxValue) Limit(key, r.Min, r.Max);
                }
                foreach (var c in step.Changes)
                {
                    var key = (c.Object, c.Property);
                    if (!seen.ContainsKey(key)) return null;
                    long before = Level(key);
                    if (c.Delta < 0) Limit(key, -c.Delta, long.MaxValue);
                    if (c.Delta < -before || c.Delta > long.MaxValue - before) return null;
                    levels[key] = before + c.Delta;
                }
            }
            return margins.Values.Any(m => m.Less < 0 || m.More < 0) ? null : margins;
        }

        void AttachClues(Proposal hold, long now,
            IEnumerable<(Route Route, long Until, long Remaining)> ways, Verdict verdict, long budget)
        {
            var live = ways.Where(w => w.Until >= now && w.Remaining <= w.Until - now).ToArray();
            var openings = live.Select(w => w.Route.First.Id).ToHashSet();
            foreach (var g in grounds)
                if (g.Actor == Person && g.First != g.Other && openings.Contains(g.First) &&
                    verdict.Grounds.TryGetValue(g.Id, out var state) &&
                    (state == Standing.Supported || g.IsFatal && state == Standing.Unresolved))
                    live = live.Where(w => w.Route.First.Id != g.Other).ToArray();
            if (live.Select(w => w.Route.First.Id).Distinct().Take(2).Count() < 2) return;
            long slack = Math.Min(budget, live.Min(w => w.Until - now - w.Remaining));
            if (slack <= 0) return;
            var paths = live.Select(w => (First: w.Route.First.Id, Room: InputMargins(w.Route))).ToArray();
            if (paths.Any(p => p.Room == null)) return;
            var groups = paths.GroupBy(p => p.First).ToArray();
            var clues = new List<(long, string, long)>();
            foreach (var key in paths.SelectMany(p => p.Room.Keys).Distinct())
            {
                if (key.Item1 == Person || hold.Concerns.Any(a => (a.Object, a.Property) == key)) continue;
                // All paths include today's remembered value. Their union for
                // one first step therefore has no holes on this single axis.
                var unrestricted = (Less: seen[key], More: long.MaxValue - seen[key]);
                var limits = groups.Select(group =>
                {
                    var allowed = group.Select(p => p.Room.TryGetValue(key, out var room) ? room : unrestricted);
                    return (allowed.Max(r => r.Less), allowed.Max(r => r.More));
                });
                if (limits.Distinct().Take(2).Count() < 2) continue;
                if (NeedsCheck(key, now)) clues.Add((key.Item1, key.Item2, slack));
                else if (changingInputs.TryGetValue(key, out long changed) && !validUntil.ContainsKey(key) &&
                    changed / 86400 == now / 86400)
                {
                    long delay = 86400 - now % 86400;
                    if (slack - delay >= 3) RevisitAt(now, now + delay);
                }
            }
            hold.Clues = clues.AsReadOnly();
        }

        public IReadOnlyList<(long Object, string Property)> ClueTargets(Proposal intent, long seconds)
        {
            if (seconds <= 0 || intent?.Clues == null || intent.ChosenBy != trialOwner)
                return Array.Empty<(long, string)>();
            return intent.Clues.Where(c => c.Slack >= seconds).Select(c => (c.Object, c.Property)).ToArray();
        }

        public IReadOnlyList<(long Object, string Property)> ClueQuestions(long other, long now, Proposal intent)
        {
            // Leave time for a question, an answer and personal inspection.
            // A reply can justify checking but cannot settle the measurement.
            const int seconds = 3 + 3 + 3;
            if (other <= 0 || other == Person || !HasTimeToCheck(now, seconds))
                return Array.Empty<(long, string)>();
            bool CanAsk((long Object, string Property) key)
            {
                if (Language.Description(key.Object) == null || !Language.WouldAsk(other, key.Property) ||
                    !NeedsCheck(key, now)) return false;
                var topic = (other, key.Object, key.Property);
                long basis = sights.TryGetValue(key, out var look) ? look.SeenAt : -1;
                if (validUntil.TryGetValue(key, out long end) && end <= now) basis = Math.Max(basis, end);
                // Only a later personal observation or a newly elapsed known
                // lifetime starts another question. Replays cannot do so.
                if (askedAbout.TryGetValue(topic, out long asked) && basis <= asked) return false;
                return !reports.TryGetValue(topic, out var heard) || basis > heard.Observation.SeenAt;
            }
            return ClueTargets(intent, seconds).Where(CanAsk).ToArray();
        }
    }
}
