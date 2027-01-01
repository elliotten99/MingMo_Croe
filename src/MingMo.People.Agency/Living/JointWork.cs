using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Key = System.ValueTuple<long, string>;

namespace MingMo.People.Agency.Living
{
    // Feasibility of ordinary, uninterrupted routes in the person's calendar.
    // No temporary chains, renewal cycles, unseen inputs or invented methods.
    // A null result from Starts means that this model does not cover the case.
    internal static class JointWork
    {
        internal static IReadOnlyDictionary<long, long> Starts(long now,
            IReadOnlyList<(Aim Aim, Route Route, long Until, long Remaining)> ways,
            IReadOnlyList<(long From, long Until)> free, IReadOnlyDictionary<Key, long> seen,
            IReadOnlyDictionary<Key, long> validUntil = null, HashSet<long> retained = null)
        {
            var search = new Search(ways, free, seen, validUntil, retained);
            return search.Supported ? search.Openings(now) : null;
        }

        // Conditional on the other ends also being reachable. This is not a
        // recommendation to promise the date or prefer a particular route.
        internal static long? Earliest(Aim goal, long now,
            IReadOnlyList<(Aim Aim, Route Route, long Until, long Remaining)> ways,
            IReadOnlyList<(long From, long Until)> free, IReadOnlyDictionary<Key, long> seen,
            IReadOnlyDictionary<Key, long> validUntil = null)
        {
            var search = new Search(ways, free, seen, validUntil, null);
            return search.Supported ? search.Completion(goal, now) : null;
        }

        sealed class End
        {
            internal Aim Aim;
            internal long Due, Minimum;
            internal (Route Route, long Remaining)[] Options;
        }

        sealed class State
        {
            // A changed field stays in the ledger even when restored. Earlier
            // effort depending on that field cannot be credited a second time.
            internal readonly Dictionary<Key, long> Ledger;
            internal readonly HashSet<End> Done;
            internal long Time;
            internal long? Completed;

            internal State(long now)
            {
                Ledger = new Dictionary<Key, long>();
                Done = new HashSet<End>();
                Time = now;
            }

            internal State(State previous, long start)
            {
                Ledger = new Dictionary<Key, long>(previous.Ledger);
                Done = new HashSet<End>(previous.Done);
                Time = start;
                Completed = previous.Completed;
            }
        }

        sealed class Search
        {
            readonly End[] ends;
            readonly IReadOnlyList<(long From, long Until)> slots;
            readonly IReadOnlyDictionary<Key, long> seen;
            internal readonly bool Supported;
            // Only relative changes are part of a search state. Even a field
            // restored to its original amount differs from an untouched one.
            readonly Key[] fields;
            readonly Hashtable visited = new Hashtable(StructuralComparisons.StructuralEqualityComparer);
            End requested;
            long? earliest;

            internal Search(IReadOnlyList<(Aim Aim, Route Route, long Until, long Remaining)> ways,
                IReadOnlyList<(long From, long Until)> free, IReadOnlyDictionary<Key, long> seen,
                IReadOnlyDictionary<Key, long> validUntil, HashSet<long> retained)
            {
                this.seen = seen;
                slots = Timing.Slots(free);
                ends = ways.GroupBy(w => (w.Aim.Key, Payment: w.Aim.Payment != null))
                    .Select(g => new End {
                        Aim = g.First().Aim, Due = g.Min(w => w.Until),
                        Options = g.Where(w => retained == null || retained.Contains(w.Route.First.Id))
                            .Select(w => (w.Route, w.Remaining)).Distinct().ToArray()
                    }).Where(e => e.Options.Length != 0).OrderBy(e => e.Due).ToArray();

                bool Temporary(Key field) => validUntil != null && validUntil.ContainsKey(field);
                Supported = ends.All(e => !e.Aim.Period.HasValue && !Temporary((e.Aim.Object, e.Aim.Property)) &&
                    e.Options.All(w => w.Remaining > 0 && w.Remaining <= w.Route.Seconds &&
                        w.Route.Seconds - w.Remaining < w.Route.First.Seconds &&
                        w.Route.Steps.All(op => !op.HasDurations &&
                            !op.Requirements.Any(r => Temporary((r.Object, r.Property))) &&
                            !op.Changes.Any(c => Temporary((c.Object, c.Property))))));

                var producers = ends.SelectMany(e => e.Options)
                    .SelectMany(w => w.Route.Steps.Select((step, i) => (Step: step,
                        Seconds: i == 0 ? step.Seconds - (w.Route.Seconds - w.Remaining) : step.Seconds)))
                    .ToArray();
                fields = producers.SelectMany(p => p.Step.Changes.Select(c => (c.Object, c.Property)))
                    .Distinct().ToArray();

                // A necessary bound, never a proof. Work that may serve more
                // than one end is omitted rather than counted twice.
                var goals = ends.ToLookup(e => (e.Aim.Object, e.Aim.Property));
                foreach (var action in producers)
                {
                    var touched = action.Step.Changes.SelectMany(c => goals[(c.Object, c.Property)]).ToArray();
                    foreach (var end in touched)
                    {
                        if (end.Minimum == 0) end.Minimum = long.MaxValue;
                        end.Minimum = Math.Min(end.Minimum, touched.Length == 1 ? action.Seconds : -1);
                    }
                }
            }

            // Only charge a compulsory, independent operation. If any end
            // has an alternative, shares an effect or requires a chain, leave
            // it to the search. A replenishable field has no such simple bound.
            bool ShortOfInputs()
            {
                if (ends.Length < 2 || ends.Any(e => e.Options.Length != 1 ||
                    e.Options[0].Route.Steps.Count != 1 || e.Minimum <= 0 ||
                    !seen.TryGetValue((e.Aim.Object, e.Aim.Property), out long n) || e.Aim.Reached(n)))
                    return false;
                var changes = ends.SelectMany(e => e.Options[0].Route.First.Changes).ToArray();
                var supplied = changes.Where(c => c.Delta > 0).Select(c => (c.Object, c.Property)).ToHashSet();
                var left = new Dictionary<Key, long>();
                foreach (var change in changes)
                {
                    var key = (change.Object, change.Property);
                    if (supplied.Contains(key)) continue;
                    if (!left.TryGetValue(key, out long amount) && !seen.TryGetValue(key, out amount))
                        return true;
                    if (change.Delta < -amount) return true;
                    left[key] = amount + change.Delta;
                }
                return false;
            }

            internal IReadOnlyDictionary<long, long> Openings(long now)
            {
                var starts = new Dictionary<long, long>();
                if (ShortOfInputs()) return starts;
                var initial = new State(now);
                foreach (var end in ends)
                foreach (var option in end.Options)
                {
                    long id = option.Route.First.Id;
                    if (starts.TryGetValue(id, out long known) && known == now) continue;
                    long? start = Slot(now, option.Remaining, end.Due);
                    if (!start.HasValue || starts.TryGetValue(id, out known) && known <= start.Value) continue;
                    var next = Try(initial, start.Value, end, option.Route, 0, option.Remaining);
                    if (next == null || !Finish(next)) continue;
                    starts[id] = start.Value;
                    // A failed search exhausted its states for every opening.
                    // A successful one stopped early, so those states must
                    // remain eligible when checking the next first move.
                    visited.Clear();
                }
                return starts;
            }

            internal long? Completion(Aim goal, long now)
            {
                requested = ends.SingleOrDefault(e => e.Aim.Key == goal.Key &&
                    (e.Aim.Payment != null) == (goal.Payment != null));
                if (requested != null && !ShortOfInputs()) Finish(new State(now));
                return earliest;
            }

            // Without releases or expiring contributions an earlier placement
            // of the very same route preserves all subsequent opportunities.
            long? Slot(long ready, long duration, long due)
            {
                foreach (var slot in slots)
                {
                    long start = Math.Max(ready, slot.From);
                    if (duration > due - start) break;
                    if (duration <= slot.Until - start) return start;
                }
                return null;
            }

            bool CanContinue(State state)
            {
                long needed = 0;
                foreach (var end in ends)
                {
                    if (state.Done.Contains(end)) continue;
                    if (end.Due <= state.Time) return false;
                    if (end.Minimum <= 0) continue;
                    long available = 0;
                    foreach (var slot in slots)
                        available += Math.Max(0, Math.Min(slot.Until, end.Due) - Math.Max(slot.From, state.Time));
                    if (end.Minimum > available - needed) return false;
                    needed += end.Minimum;
                }

                // Equal inventories, already protected outcomes and time of
                // the requested result make later arrivals redundant.
                var key = new long[fields.Length + ends.Length + 1];
                for (int i = 0; i < fields.Length; i++)
                    key[i] = state.Ledger.TryGetValue(fields[i], out long n) ? n : -1;
                for (int i = 0; i < ends.Length; i++)
                    if (state.Done.Contains(ends[i])) key[fields.Length + i] = 1;
                key[key.Length - 1] = state.Completed ?? -1;
                if (visited[key] is long earlier && earlier <= state.Time) return false;
                visited[key] = state.Time;
                return true;
            }

            bool Finish(State state)
            {
                if (state.Done.Count == ends.Length)
                {
                    if (requested == null) return true;
                    if (state.Completed < earliest || !earliest.HasValue) earliest = state.Completed;
                    return false;
                }
                if (earliest.HasValue && (state.Completed ?? state.Time) >= earliest.Value ||
                    !CanContinue(state)) return false;
                foreach (var end in ends)
                {
                    if (state.Done.Contains(end)) continue;
                    foreach (var option in end.Options)
                    {
                        var route = option.Route;
                        long duration = route.Seconds;
                        // A prior route may already have done the preparation.
                        // Reuse a suffix only when its actual inputs now suffice.
                        for (int offset = 0; offset < route.Steps.Count; offset++)
                        {
                            long left = offset == 0 && !Disturbed(route.First, state) ? option.Remaining : duration;
                            long? start = Slot(state.Time, left, end.Due);
                            if (start.HasValue)
                            {
                                var next = Try(state, start.Value, end, route, offset, left);
                                if (next != null && Finish(next)) return true;
                                if (earliest.HasValue && (state.Completed ?? state.Time) >= earliest.Value)
                                    return false;
                            }
                            duration -= route.Steps[offset].Seconds;
                            if (state.Done.Count == 0) break;
                        }
                    }
                }
                return false;
            }

            static bool Disturbed(Operation op, State state) =>
                op.Requirements.Any(r => state.Ledger.ContainsKey((r.Object, r.Property))) ||
                op.Changes.Any(c => state.Ledger.ContainsKey((c.Object, c.Property)));

            State Try(State previous, long start, End target, Route route, int offset, long remaining)
            {
                var state = new State(previous, start);
                bool Read(Key key, out long amount) =>
                    state.Ledger.TryGetValue(key, out amount) || seen.TryGetValue(key, out amount);
                long credit = offset == 0 ? route.Seconds - remaining : 0;
                for (int i = offset; i < route.Steps.Count; i++)
                {
                    var step = route.Steps[i];
                    state.Time += step.Seconds - credit;
                    credit = 0;
                    foreach (var r in step.Requirements)
                        if (!Read((r.Object, r.Property), out long n) || n < r.Min || n > r.Max) return null;
                    foreach (var c in step.Changes)
                    {
                        var key = (c.Object, c.Property);
                        if (!Read(key, out long n) || c.Delta < -n || c.Delta > long.MaxValue - n) return null;
                        state.Ledger[key] = n + c.Delta;
                    }
                    foreach (var end in ends)
                    {
                        var aim = end.Aim;
                        if (!Read((aim.Object, aim.Property), out long n)) return null;
                        if (state.Done.Contains(end))
                        {
                            if (!aim.Reached(n)) return null;
                            continue;
                        }
                        if (state.Time > end.Due) return null;
                        // A payment requires its own recognized transfer, not
                        // just another source of stock in the recipient's pot.
                        if (!aim.Reached(n) || aim.Payment != null &&
                            !end.Options.Any(w => w.Route.Steps.Count == 1 && w.Route.First.Id == step.Id)) continue;
                        state.Done.Add(end);
                        if (end == requested) state.Completed = state.Time;
                    }
                }
                return state.Done.Contains(target) ? state : null;
            }
        }
    }
}
