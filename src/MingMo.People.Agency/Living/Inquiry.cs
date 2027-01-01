using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        public IReadOnlyList<long> InspectableObjects(string privateProperty = null)
        {
            var result = new HashSet<long>(FamiliarObjects(privateProperty));
            foreach (var memory in memories.Values)
                foreach (var key in memory.Seen.Keys)
                    if (key.Item2 != privateProperty) result.Add(key.Item1);
            foreach (var op in methods.Repeatable.Concat(imitations.Values))
            {
                foreach (var r in op.Requirements)
                    if (r.Property != privateProperty) result.Add(r.Object);
                foreach (var c in op.Changes)
                    if (c.Property != privateProperty) result.Add(c.Object);
            }
            return result.OrderBy(id => id).ToList().AsReadOnly();
        }

        public IReadOnlyList<long> InquiryTargets(long now, long inspectionSeconds, Aim need)
        {
            if (now < 0 || inspectionSeconds <= 0 || need == null ||
                !seen.TryGetValue((need.Object, need.Property), out long current) || need.Reached(current))
                return Array.Empty<long>();
            long end = free.SingleOrDefault(s => s.From <= now && now < s.Until).Until;
            if (closes.TryGetValue((need.Object, need.Property), out long close)) end = Math.Min(end, close);
            if (need.Period.HasValue)
            {
                var period = need.Period.Value;
                end = Math.Min(end, period.From > now ? period.From : period.Until - 1);
            }
            if (end <= now || end - now <= inspectionSeconds) return Array.Empty<long>();
            long available = end - now - inspectionSeconds;
            long extra = pauses.Count == 0 ? 0 : pauses.Values.Max(p => p.Seconds);
            long horizon = available + Math.Min(extra, long.MaxValue - available);
            var projected = methods.KnownParts(blocked, out var originals);
            var targets = new HashSet<long>();
            foreach (var route in projected.Plans(need, horizon, need.Undertaken))
            {
                if (route.Seconds - Credit(route.First.Id) > available) continue;
                if (need.Payment != null && (route.Steps.Count != 1 ||
                    !IsTransfer(originals[route.First.Id], need.Object, need.Payment))) continue;
                var missing = MissingObject(route, originals);
                if (missing == 0) return Array.Empty<long>();
                if (missing <= 0) continue;
                // A familiar object seen only at another site is not an
                // unknown local source competing with a return journey.
                if (!seen.Keys.Any(k => k.Item1 == missing) &&
                    memories.Values.Any(m => m.Seen.Keys.Any(k => k.Item1 == missing))) continue;
                targets.Add(missing);
            }
            return targets.OrderBy(id => id).ToList().AsReadOnly();
        }

        // Intersect the possible initial quantities of unread fields through
        // the whole route. No guessed value is ever installed in a memory.
        long MissingObject(Route route, Dictionary<long, Operation> originals)
        {
            long obj = 0;
            var bounds = new Dictionary<string, (long Min, long Max)>();
            bool Limit(long id, string property, long min, long max, long delta)
            {
                if (seen.ContainsKey((id, property))) return true;
                if (obj != 0 && obj != id) return false;
                obj = id;
                if (!bounds.TryGetValue(property, out var after)) after = (0, long.MaxValue);
                long lower = Math.Max(after.Min, delta);
                long upper = Math.Min(after.Max, long.MaxValue + Math.Min(0L, delta));
                if (lower > upper) return false;
                lower = Math.Max(lower - delta, min);
                upper = Math.Min(upper - delta, max);
                bounds[property] = (lower, upper);
                return lower <= upper;
            }
            foreach (var step in route.Steps.Reverse())
            {
                var op = originals[step.Id];
                foreach (var c in op.Changes)
                    if (!Limit(c.Object, c.Property, 0, long.MaxValue, c.Delta)) return -1;
                foreach (var r in op.Requirements)
                    if (!Limit(r.Object, r.Property, r.Min, r.Max, 0)) return -1;
            }
            return obj;
        }
    }

    public sealed partial class Methods
    {
        // Search the known part of each route, including preparations.
        // These partial steps are private to the inquiry, never executable.
        internal Methods KnownParts(Dictionary<long, Operation> blocked, out Dictionary<long, Operation> originals)
        {
            var result = new Methods();
            result.values.UnionWith(values);
            result.experiences.UnionWith(experiences);
            foreach (var item in view) result.view.Add(item.Key, item.Value);
            originals = new Dictionary<long, Operation>();
            foreach (var op in Repeatable)
            {
                if (blocked.ContainsKey(op.Id)) continue;
                var part = new Operation(op.Id, op.Name, op.Seconds);
                foreach (var c in op.Changes)
                    if (view.ContainsKey((c.Object, c.Property))) part.Change(c.Object, c.Property, c.Delta);
                if (part.Changes.Count == 0) continue;
                foreach (var r in op.Requirements)
                    if (view.ContainsKey((r.Object, r.Property))) part.Require(r.Object, r.Property, r.Min, r.Max);
                result.Learn(part);
                originals.Add(op.Id, op);
            }
            return result;
        }
    }
}
