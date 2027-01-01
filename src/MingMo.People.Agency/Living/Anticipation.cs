using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Background
    {
        internal readonly Dictionary<string, (long Source, string Begin, string End)> Occasions =
            new Dictionary<string, (long, string, string)>();

        // Knowledge about when a benefit matters, e.g. how to read the
        // arrival and departure columns of a notice. Neither the affected
        // workpiece nor a target quantity or an action is encoded here.
        public void AssociateTime(string effect, long source, string begin, string end = null)
        {
            Operation.Key(source, begin);
            if (end != null) Operation.Text(end);
            Occasions.Add(Operation.Text(effect), (source, begin, end));
        }
    }

    public sealed partial class Resident
    {
        readonly Dictionary<string, (long Source, string Begin, string End)> occasions;
        readonly bool timeSensitive;
        long? reconsider;
        readonly Dictionary<(long Object, string Property), long> directions =
            new Dictionary<(long, string), long>();
        readonly Dictionary<(long Object, string Property), long> validUntil =
            new Dictionary<(long, string), long>();

        // Only personally observed changes with a known, matching cause.
        // Each entry is an expectation. The World has its own physical clock.
        readonly Dictionary<(long, string), List<(long At, long Delta)>> expectedLosses =
            new Dictionary<(long, string), List<(long, long)>>();

        // A deadline for looking again is not an observation of the material.
        // In particular it cannot change the recorded amount on its own.
        public IReadOnlyList<(long Object, string Property)> ChecksDue(long now) =>
            validUntil.Count == 0 ? Array.Empty<(long, string)>() :
                validUntil.Where(v => v.Value <= now && seen.ContainsKey(v.Key)).Select(v => v.Key).ToArray();

        void UpdateDurations((long, string) key, List<(long At, long Delta)> changes)
        {
            if (changes.Count == 0)
            {
                expectedLosses.Remove(key);
                validUntil.Remove(key);
                directions.Remove(key);
                return;
            }
            expectedLosses[key] = changes;
            validUntil[key] = changes.Min(c => c.At);
            directions[key] = changes[0].Delta;
        }

        void ObserveDuration((long, string) key, long lost, long? at)
        {
            var changes = expectedLosses[key];
            // An unexpected replacement invalidates the estimate. A matching
            // loss of one part leaves the other known dates intact.
            if (!at.HasValue || changes.Where(c => c.At <= at.Value).Sum(c => c.Delta) != lost)
                changes.Clear();
            else changes.RemoveAll(c => c.At <= at.Value);
            UpdateDurations(key, changes);
        }

        void RememberDurations(Proposal proposal, long at)
        {
            foreach (var pair in proposal.Observed)
            {
                var (obj, property) = pair.Key;
                long delta = pair.Value.After - pair.Value.Before;
                long? lifetime = proposal.Step.Lifetime(obj, property);
                if (!expectedLosses.TryGetValue(pair.Key, out var changes))
                {
                    if (!lifetime.HasValue) continue;
                    changes = new List<(long, long)>();
                }
                if (changes.Count > 0 && validUntil[pair.Key] <= at)
                {
                    long lost = changes.Where(c => c.At <= at).Sum(c => c.Delta);
                    delta = pair.Value.After - (pair.Value.Before - lost);
                    changes.RemoveAll(c => c.At <= at);
                }
                if (!proposal.Step.Changes.Any(c => c.Object == obj && c.Property == property && c.Delta == delta))
                {
                    changes.Clear();
                    UpdateDurations(pair.Key, changes);
                    continue;
                }
                AddContribution(pair.Key, at, delta, lifetime, changes);
            }
        }

        void AddContribution((long, string) key, long at, long delta, long? lifetime,
            List<(long At, long Delta)> changes)
        {
            while (changes.Count > 0 && delta != 0)
            {
                int i = changes.Count - 1;
                var prior = changes[i];
                if (Math.Sign(prior.Delta) == Math.Sign(delta)) break;
                long offset = Math.Sign(delta) * Math.Min(Math.Abs(delta), Math.Abs(prior.Delta));
                prior.Delta += offset;
                delta -= offset;
                if (prior.Delta == 0) changes.RemoveAt(i);
                else changes[i] = prior;
            }
            if (delta != 0 && lifetime.HasValue && lifetime <= long.MaxValue - at)
                changes.Add((at + lifetime.Value, delta));
            UpdateDurations(key, changes);
        }

        void RevisitAt(long now, long at)
        {
            if (at > now && (!reconsider.HasValue || at < reconsider.Value)) reconsider = at;
        }

        // No unseen calendar values are filled in. A point has a single
        // observed time, a period needs two independently available readings.
        bool Recognize(Aim aim, long now, out (long From, long Until)? period)
        {
            period = null;
            if (!occasions.TryGetValue(aim.Effect, out var cue)) return true;
            if (!seen.TryGetValue((cue.Source, cue.Begin), out long from)) return false;
            long until = from;
            if (cue.End != null && (!seen.TryGetValue((cue.Source, cue.End), out until) || until <= from))
                return false;
            if (until <= now) return false;
            period = (from, until);
            RevisitAt(now, until);
            return true;
        }

        bool NeedsRenewal(Aim aim, long now)
        {
            if (!aim.Period.HasValue) return false;
            var (from, until) = aim.Period.Value;
            long at = RenewalAt(aim);
            if (at <= now || at >= until) return false;
            return from <= at || methods.Repeatable.Any(op => !blocked.ContainsKey(op.Id) &&
                BridgesOpening(aim, op, at));
        }

        // Replacing a benefit before the period only makes sense when
        // waiting for its loss would be too late and this use spans the start.
        bool BridgesOpening(Aim aim, Operation op, long due)
        {
            long from = aim.Period.Value.From;
            if (from <= due) return true;
            long gap = from - due;
            // Loss changes the workpiece. Progress on the present state
            // cannot be credited to work begun after the change.
            return gap < op.Seconds && op.Lifetime(aim.Object, aim.Property) is long life && gap < life;
        }

        // A direct effect can succeed itself at the expiry cut. Check the
        // first and last use of every monotone input without manufacturing
        // a list of future jobs. A measured binding needs remeasurement.
        bool Supplies(Aim aim, Operation op, long count, long loss)
        {
            var goal = (aim.Object, aim.Property);
            bool Fits(long obj, string prop, long q) => op.Requirements.All(r =>
                r.Object != obj || r.Property != prop || (q >= r.Min && q <= r.Max));
            foreach (var r in op.Requirements)
            {
                var key = (r.Object, r.Property);
                if (!seen.TryGetValue(key, out long q) || q < r.Min || q > r.Max ||
                    key != goal && validUntil.ContainsKey(key)) return false;
            }
            foreach (var c in op.Changes)
            {
                var key = (c.Object, c.Property);
                if (!seen.TryGetValue(key, out long q)) return false;
                long Capacity(long amount) => c.Delta > 0 ? (long.MaxValue - amount) / c.Delta : amount / -c.Delta;
                if (key == goal)
                {
                    if (Capacity(q) == 0 || loss != 0 && Math.Sign(loss) != Math.Sign(c.Delta)) return false;
                    long next = q + c.Delta - loss;
                    if (!aim.Reached(next) || count > 1 && (Capacity(next) == 0 || !Fits(c.Object, c.Property, next)))
                        return false;
                }
                else if (validUntil.ContainsKey(key) || op.Lifetime(c.Object, c.Property).HasValue ||
                    count > Capacity(q) || !Fits(c.Object, c.Property, q + (count - 1) * c.Delta)) return false;
            }
            return true;
        }

        // Only the first operation may use paid work. The rest is a forecast.
        TimedRoute Estimate(Aim aim, Route route, long remaining, long limit, long now)
        {
            long[] durations = route.Steps.Select(s => s.Seconds).ToArray();
            durations[0] -= route.Seconds - remaining;
            long from = limit, until = limit;
            long? lifetime = null;
            if (aim.Period.HasValue)
            {
                (from, until) = aim.Period.Value;
                // Once a period is under way an observed outage can still
                // be repaired for the remainder. No past time is credited.
                if (from <= now) from = until - 1;
                lifetime = route.Steps[route.Steps.Count - 1].Lifetime(aim.Object, aim.Property);
            }
            return new TimedRoute(aim, route, durations, lifetime, from, until, limit, free, validUntil, directions);
        }
    }
}
