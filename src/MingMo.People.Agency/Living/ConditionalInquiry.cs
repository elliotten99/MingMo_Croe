using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // If two independent ends appear to need the same dwindling input,
        // check whether even having enough could still save both. A failed
        // calendar cannot be repaired just by recounting the supplies.
        void CheckShortage(Proposal hold, long now, long budget,
            List<(Aim Aim, Route Route, long Until, long Remaining)> ways)
        {
            var uses = ways.SelectMany(w => w.Route.Steps.SelectMany(s => s.Changes)
                .Where(c => c.Delta < 0).Select(c => (w.Aim, c.Object, c.Property, Cost: -c.Delta)));
            var clues = new List<(long Object, string Property, long Slack)>();
            if (hold.Clues != null) clues.AddRange(hold.Clues);
            foreach (var group in uses.GroupBy(u => (u.Object, u.Property)))
            {
                var key = group.Key;
                if (key.Object == Person || !NeedsCheck(key, now) ||
                    !group.Select(u => u.Aim.Key).Distinct().Skip(1).Any()) continue;
                long amount = 0;
                foreach (var part in group) amount += Math.Min(long.MaxValue - amount, part.Cost);
                if (seen[key] >= amount) continue;
                // Alternatives need not all be paid for. Include an amount
                // for each possible combination of one route per end.
                var levels = new HashSet<long> { 0 };
                foreach (var end in ways.GroupBy(w => w.Aim.Key))
                {
                    var costs = new HashSet<long>();
                    foreach (var way in end)
                    {
                        long cost = 0;
                        foreach (var c in way.Route.Steps.SelectMany(step => step.Changes))
                            if ((c.Object, c.Property) == key && c.Delta < 0)
                                cost += Math.Min(long.MaxValue - cost, -c.Delta);
                        costs.Add(cost);
                    }
                    levels = levels.SelectMany(n => costs.Select(v => n + Math.Min(long.MaxValue - n, v))).ToHashSet();
                }
                var possible = new Dictionary<(long, string), long>(seen);
                bool Fits(long delay)
                {
                    if (delay > budget) return false;
                    foreach (long level in levels)
                    {
                        if (level <= seen[key]) continue;
                        possible[key] = level;
                        if (JointWork.Starts(now + delay, ways, free, possible, validUntil)?.Count > 0) return true;
                    }
                    return false;
                }
                if (Fits(3)) clues.Add((key.Object, key.Property, Fits(9) ? 9 : 3));
            }
            hold.Clues = clues.Distinct().ToArray();
        }

        // A conditional decision personally accepted earlier can supply a
        // reason to look. Try the alternatives on a private copy. Neither an
        // imagined reading nor an unverified report becomes a personal fact.
        void CheckConditions(Proposal hold, long now, long budget, List<Offer> offers,
            List<(Aim Aim, Route Route, long Until, long Remaining)> ways, bool alternatives)
        {
            if (grounds.Length == 0 || receipts.Count == 0 || budget < 3) return;
            var candidates = offers.Select(o => o.Key).ToHashSet();
            var keys = new HashSet<(long Object, string Property)>();
            foreach (var g in grounds)
            {
                if (g.Actor != Person || !candidates.Contains(g.First) || !candidates.Contains(g.Other) ||
                    !receipts.TryGetValue(g.Evidence, out var e) || e.First != g.First || e.Other != g.Other ||
                    e.Concede != g.Concede || e.From > now || e.Until < now || !e.Condition.HasValue) continue;
                var c = e.Condition.Value;
                var key = (c.Object, c.Property);
                if (c.Object == Person || !seen.ContainsKey(key) && Language.Description(c.Object) == null) continue;
                if (sights.TryGetValue(key, out var sight) && seen.ContainsKey(key) &&
                    !reports.Values.Any(h => h.Target == c.Object && h.Action == c.Property &&
                        h.Observation.SeenAt > sight.SeenAt && h.Observation.Amount != sight.Amount)) continue;
                keys.Add(key);
            }
            if (keys.Count == 0) return;

            var clues = new List<(long Object, string Property, long Slack)>();
            if (hold.Clues != null) clues.AddRange(hold.Clues);
            foreach (var key in keys)
            {
                // Membership in every relevant range is constant between
                // boundaries. Try each distinct case, never install a guess.
                var values = new HashSet<long> { 0 };
                foreach (var e in receipts.Values)
                {
                    if (!e.Condition.HasValue || e.From > now || e.Until < now) continue;
                    var c = e.Condition.Value;
                    if ((c.Object, c.Property) != key) continue;
                    values.Add(c.Min);
                    if (c.Max < long.MaxValue) values.Add(c.Max + 1);
                }
                var view = new Dictionary<(long, string), long>(seen);
                bool Resolves(long delay)
                {
                    if (delay > budget) return false;
                    long ready = now + delay;
                    bool CanFit(Offer head, HashSet<long> keep)
                    {
                        var possible = JointWork.Starts(ready, ways, free, seen, validUntil, keep);
                        return possible != null && possible.TryGetValue(head.Key, out long at) && at == ready;
                    }
                    foreach (long value in values)
                    {
                        if (seen.TryGetValue(key, out long known) && known == value) continue;
                        view[key] = value;
                        var result = Choice.DecideCore(ready, offers, grounds, Person, receipts.Values,
                            alternatives, view, CanFit);
                        if (result.First.HasValue) return true;
                    }
                    return false;
                }
                if (Resolves(3)) clues.Add((key.Object, key.Property, Resolves(9) ? 9 : 3));
            }
            hold.Clues = clues.GroupBy(c => (c.Object, c.Property))
                .Select(g => (g.Key.Object, g.Key.Property, g.Max(c => c.Slack))).ToArray();
        }
    }
}
