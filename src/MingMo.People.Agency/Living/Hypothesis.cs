using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed class Hypothesis
    {
        // Feature and Observed describe a single reading only. A conjunction
        // has no synthetic property name that could collide with a real one.
        public string Feature { get; }
        public long Value { get; }
        public long Alternative { get; }
        public long? Observed { get; }
        public IReadOnlyDictionary<string, long> Conditions { get; }
        public long? Prediction { get; }
        public IReadOnlyList<long> Support { get; }
        public IReadOnlyList<long> RefutedBy { get; }
        public IReadOnlyList<long> Unknown { get; }
        public bool Viable => RefutedBy.Count == 0;

        internal bool Matches(IReadOnlyDictionary<string, long> traits) => Same(Conditions, traits);

        internal static bool Same(IReadOnlyDictionary<string, long> first, IReadOnlyDictionary<string, long> second) =>
            first.Count == second.Count && first.All(c => second.TryGetValue(c.Key, out long n) && n == c.Value);

        internal Hypothesis(Dictionary<string, long> conditions, long alternative,
            Dictionary<string, long> observed, long prediction,
            IEnumerable<(long Witness, Dictionary<string, long> Traits, long Result)> evidence)
        {
            Conditions = new ReadOnlyDictionary<string, long>(conditions);
            Alternative = alternative;
            if (conditions.Count == 1)
            {
                Feature = conditions.Single().Key;
                Value = conditions[Feature];
                if (observed.TryGetValue(Feature, out long n)) Observed = n;
            }
            long? Predict(Dictionary<string, long> traits)
            {
                bool complete = true;
                foreach (var c in conditions)
                    if (!traits.TryGetValue(c.Key, out long n)) complete = false;
                    else if (n != c.Value) return alternative;
                return complete ? prediction : (long?)null;
            }
            Prediction = Predict(observed);
            var rows = evidence.Select(e => (e.Witness, Expected: Predict(e.Traits), e.Result))
                .OrderBy(e => e.Witness).ToArray();
            Support = Array.AsReadOnly(rows.Where(e => e.Expected == e.Result)
                .Select(e => e.Witness).Distinct().ToArray());
            RefutedBy = Array.AsReadOnly(rows.Where(e => e.Expected.HasValue && e.Expected != e.Result)
                .Select(e => e.Witness).Distinct().ToArray());
            Unknown = Array.AsReadOnly(rows.Where(e => !e.Expected.HasValue)
                .Select(e => e.Witness).Distinct().ToArray());
        }
    }

    public sealed partial class Resident
    {
        Dictionary<string, long> ViewedTraits(long obj) => sights
            .Where(s => s.Key.Object == obj && MatchesSight(obj, s.Key.Property, s.Value.Amount))
            .ToDictionary(s => s.Key.Property, s => s.Value.Amount);

        // Keep each trial's original alternative even when a new result
        // would make a different forecast look more convincing.
        IEnumerable<Hypothesis> CompareTraits(string motion, string property, long before, long prediction,
            Contrast[] support, Contrast[] failures, Dictionary<string, long> observed)
        {
            var examples = support.Concat(failures).ToArray();
            if (!forecasts.TryGetValue((motion, property, before, prediction), out var prior))
                prior = new List<(IReadOnlyDictionary<string, long>, long)>();
            var candidates = support.SelectMany(s => s.Traits).Distinct()
                .Select(t => new Dictionary<string, long> { [t.Key] = t.Value })
                .Concat(Combinations(support, failures)).ToList();
            foreach (var old in prior.Where(h => h.Conditions.Count > 1))
                if (!candidates.Any(c => Hypothesis.Same(old.Conditions, c)))
                    candidates.Add(old.Conditions.ToDictionary(c => c.Key, c => c.Value));
            foreach (var conditions in candidates)
            {
                var original = prior.Where(h => Hypothesis.Same(h.Conditions, conditions))
                    .Select(h => h.Alternative).Distinct().ToArray();
                var outcomes = failures.Where(f => conditions.Any(t =>
                    f.Traits.TryGetValue(t.Key, out long n) && n != t.Value))
                    .Select(f => f.After).Distinct();
                IEnumerable<long> alternatives = original.Length != 0 ? original : outcomes.DefaultIfEmpty(before);
                foreach (long alternative in alternatives)
                    yield return new Hypothesis(conditions, alternative, observed, prediction,
                        examples.Select(e => (e.Witness, e.Traits, e.After)));
            }
        }
    }
}
