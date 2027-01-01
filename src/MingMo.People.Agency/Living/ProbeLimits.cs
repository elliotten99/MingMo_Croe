using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // Price the attempt even if it fails. An inferred gain is never an
        // input to another person's work. Nothing is reserved in the world.
        bool FitsProbe(Operation step, long now, long limit,
            IReadOnlyList<(Aim Aim, Route Route, long Until, long Remaining)> ways)
        {
            long remaining = step.Seconds - Credit(step.Id);
            if (blocked.ContainsKey(step.Id) || remaining > limit - now) return false;
            long finish = now + remaining;
            foreach (var r in step.Requirements)
            {
                var key = (r.Object, r.Property);
                if (!seen.TryGetValue(key, out long q) || q < r.Min || q > r.Max ||
                    validUntil.TryGetValue(key, out long end) && end < finish) return false;
            }

            var spent = new Dictionary<(long, string), long>();
            foreach (var c in step.Changes)
            {
                var key = (c.Object, c.Property);
                if (!seen.TryGetValue(key, out long q) || q < -c.Delta || q > long.MaxValue - Math.Max(0, c.Delta))
                    return false;
                if (c.Delta < 0) spent.Add(key, q + c.Delta);
            }
            if (ways.Count == 0 && undertakings.Count == 0 && earned.Count == 0) return true;
            // A sequence of renewals is more than the first known operation.
            if (ways.Any(w => w.Aim.Period.HasValue)) return false;

            var known = new List<(Aim Aim, long Due, TimedRoute Later)>();
            var remainingWays = new List<(Aim Aim, Route Route, long Until, long Remaining)>();
            void Check(Aim aim, Route route, long due, long left)
            {
                // Propose can only start a plain multi-step route if all its
                // remaining work fits in the same opening.
                bool Fits(long from) => free.Any(slot =>
                    Math.Min(slot.Until, due) - Math.Max(slot.From, from) >= left);
                if (!Fits(now)) return;
                var original = Estimate(aim, route, left, due, now);
                if (original.Starts(now).Count == 0) return;
                known.Add((aim, due, null));
                // Notice discards partial effort when an input changes.
                var first = route.First;
                if (first.Requirements.Any(r => spent.ContainsKey((r.Object, r.Property))) ||
                    first.Changes.Any(c => spent.ContainsKey((c.Object, c.Property))))
                    left = route.Seconds;
                if (!Fits(finish)) return;
                var later = Estimate(aim, route, left, due, finish);
                if (later.Starts(finish).Count == 0) return;
                // An earlier responsibility may replenish an input. Apply
                // the single-route stock test only to the timed fallback.
                if (SuppliesAfter(aim, route, spent)) known[known.Count - 1] = (aim, due, later);
                remainingWays.Add((aim, route, due, left));
            }

            // A route's Until may only be the end of this opening. For
            // accepted work and earned payments use the actual terms below.
            foreach (var way in ways)
                if (!way.Aim.Undertaken)
                    Check(way.Aim, way.Route, way.Until, way.Remaining);

            // Today's short opening may have excluded every known route even
            // though a later opening can still serve the accepted request.
            void Protect(Aim aim, long until)
            {
                var key = (aim.Object, aim.Property);
                if (!seen.TryGetValue(key, out long quantity) || aim.Reached(quantity)) return;
                long due = Math.Min(free.Max(slot => slot.Until), until);
                if (closes.TryGetValue(key, out long close)) due = Math.Min(due, close);
                if (due <= now) return;
                long extra = pauses.Count == 0 ? 0 : pauses.Values.Max(x => x.Seconds);
                long available = due - now;
                foreach (var route in methods.Plans(aim, available + Math.Min(extra, long.MaxValue - available), true))
                {
                    if (route.Steps.Any(op => blocked.ContainsKey(op.Id) || imitationHandles.Contains(op.Id))) continue;
                    if (aim.Payment != null && (route.Steps.Count != 1 ||
                        !IsTransfer(route.First, aim.Object, aim.Payment))) continue;
                    Check(aim, route, due, route.Seconds - Credit(route.First.Id));
                }
            }
            foreach (var term in undertakings)
                if (term.From <= now && term.Until > now) Protect(term.Goal, term.Until);
            if (earned.Count != 0)
                foreach (var debt in PaymentConcerns()) Protect(debt, long.MaxValue);

            // Several ways or repeated words may cover the same end.
            // Preserve its tightest attainable time, not the loosest one.
            var ends = known.GroupBy(w => w.Aim.Key).ToArray();
            if (ends.Length == 0) return true;
            var stock = new Dictionary<(long, string), long>(seen);
            foreach (var item in spent) stock[item.Key] = item.Value;
            foreach (var end in ends)
                if (!remainingWays.Any(w => w.Aim.Key == end.Key && w.Until == end.Min(e => e.Due))) return false;
            var starts = JointWork.Starts(finish, remainingWays, free, stock, validUntil);
            if (starts != null) return starts.Count > 0;
            var after = new List<TimedRoute>();
            foreach (var end in ends)
            {
                long due = end.Min(w => w.Due);
                var preserved = end.Where(w => w.Due == due && w.Later != null).ToArray();
                if (preserved.Length == 0) return false;
                after.AddRange(preserved.Select(w => w.Later));
            }
            return ends.Length < 2 || ends.Length == 2 && Timing.NextJoint(finish, after, stock).HasValue;
        }

        // A route may replenish a supply between uses. Recheck only affected
        // balances, including minimum stock required but not consumed.
        static bool SuppliesAfter(Aim aim, Route route, Dictionary<(long, string), long> spent)
        {
            if (spent.Count == 0) return true;
            var stock = new Dictionary<(long, string), long>(spent);
            foreach (var op in route.Steps)
            {
                foreach (var r in op.Requirements)
                    if (stock.TryGetValue((r.Object, r.Property), out long q) && (q < r.Min || q > r.Max))
                        return false;
                foreach (var c in op.Changes)
                {
                    var key = (c.Object, c.Property);
                    if (!stock.TryGetValue(key, out long q)) continue;
                    if (q < -c.Delta || q > long.MaxValue - Math.Max(0, c.Delta)) return false;
                    stock[key] = q + c.Delta;
                }
            }
            return !stock.TryGetValue((aim.Object, aim.Property), out long amount) || aim.Reached(amount);
        }
    }
}
