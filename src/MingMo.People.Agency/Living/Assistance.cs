using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        public IReadOnlyList<Aim> Prerequisites(Aim aim) => methods.Prerequisites(aim, blocked);
    }

    public sealed partial class Methods
    {
        // Ask what would make a known final step possible. This is neither a
        // new personal preference nor evidence that another person can help.
        internal IReadOnlyList<Aim> Prerequisites(Aim aim, IReadOnlyDictionary<long, Operation> blocked)
        {
            if (aim == null || (!aim.FromProvision && !experiences.Contains((aim.Effect, aim.Property, aim.Range))))
                return Array.Empty<Aim>();
            var target = (aim.Object, aim.Property);
            if (!view.TryGetValue(target, out long current) || aim.Reached(current)) return Array.Empty<Aim>();

            var goal = new Dictionary<(long, string), (long Min, long Max)>
                { [target] = (aim.Range.Min, aim.Range.Max) };
            var candidates = new Dictionary<(long Object, string Effect), Aim>();
            // A measured binding is a consequence of an already observed fit.
            // Its old deltas cannot predict a fit after somebody changes it.
            foreach (var op in Repeatable)
            {
                if (blocked.ContainsKey(op.Id) ||
                    !op.Changes.Any(c => (c.Object, c.Property) == target)) continue;
                var before = Before(op, goal, out _);
                if (before == null || current < before[target].Min || current > before[target].Max) continue;

                var gaps = before.Where(x => view[x.Key] < x.Value.Min || view[x.Key] > x.Value.Max)
                    .Take(2).ToArray();
                if (gaps.Length != 1) continue;
                var gap = gaps[0];
                var (obj, property) = gap.Key;
                foreach (var e in experiences)
                {
                    // Overlap alone does not guarantee the input. The whole
                    // understood outcome must satisfy the regressed bounds.
                    if (e.Property != property || e.Range.Min < gap.Value.Min || e.Range.Max > gap.Value.Max)
                        continue;
                    var meaning = Interpretation(obj, e.Effect);
                    if (meaning != null) candidates[(obj, e.Effect)] = meaning;
                }
            }
            return candidates.Values.OrderBy(a => a.Object).ThenBy(a => a.Effect, StringComparer.Ordinal).ToArray();
        }
    }
}
