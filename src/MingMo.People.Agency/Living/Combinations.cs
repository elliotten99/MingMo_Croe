using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // Each contrary result must differ on at least one observed condition.
        // Extend only explanations that fail to distinguish the next result,
        // dropping supersets. This leaves alternative minimal combinations.
        static IEnumerable<Dictionary<string, long>> Combinations(Contrast[] support, Contrast[] failures)
        {
            if (failures.Length < 2) yield break;
            var fixedTraits = support[0].Traits.Where(t => support.All(s =>
                s.Traits.TryGetValue(t.Key, out long n) && n == t.Value))
                .ToDictionary(t => t.Key, t => t.Value);
            var choices = new List<HashSet<string>> { new HashSet<string>() };
            foreach (var failure in failures)
            {
                var differs = fixedTraits.Where(t =>
                    failure.Traits.TryGetValue(t.Key, out long n) && n != t.Value)
                    .Select(t => t.Key).ToArray();
                if (differs.Length == 0) yield break;
                var retained = choices.Where(c => c.Overlaps(differs)).ToList();
                foreach (var prior in choices.Where(c => !c.Overlaps(differs)))
                    foreach (var name in differs)
                    {
                        var next = new HashSet<string>(prior) { name };
                        if (!retained.Any(c => c.IsSubsetOf(next))) retained.Add(next);
                    }
                choices = retained;
            }
            foreach (var choice in choices.Where(c => c.Count > 1))
                yield return choice.OrderBy(x => x, StringComparer.Ordinal)
                    .ToDictionary(x => x, x => fixedTraits[x]);
        }
    }
}
