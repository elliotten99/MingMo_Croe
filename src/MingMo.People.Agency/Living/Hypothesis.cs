using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    // One falsifiable claim. Given the motion and starting reading on the
    // enclosing Probe, an exact trait match predicts Probe.Predicted. A known
    // mismatch predicts Alternative. An unseen trait makes neither prediction.
    public sealed class Hypothesis
    {
        public string Feature { get; }
        public long Value { get; }
        public long Alternative { get; }
        public long? Observed { get; }
        public long? Prediction { get; }
        public IReadOnlyList<long> Support { get; }
        public IReadOnlyList<long> RefutedBy { get; }
        public IReadOnlyList<long> Unknown { get; }
        public bool Viable => RefutedBy.Count == 0;

        internal Hypothesis(string feature, long value, long alternative, long? observed,
            long prediction, IEnumerable<(long Witness, long? Reading, long Result)> evidence)
        {
            Feature = feature;
            Value = value;
            Alternative = alternative;
            Observed = observed;
            long? Predict(long? reading) => !reading.HasValue ? (long?)null :
                reading.Value == value ? prediction : alternative;
            Prediction = Predict(observed);
            var rows = evidence.ToArray();
            Support = Array.AsReadOnly(rows.Where(e => Predict(e.Reading) == e.Result)
                .Select(e => e.Witness).OrderBy(w => w).ToArray());
            RefutedBy = Array.AsReadOnly(rows.Where(e => e.Reading.HasValue && Predict(e.Reading) != e.Result)
                .Select(e => e.Witness).OrderBy(w => w).ToArray());
            Unknown = Array.AsReadOnly(rows.Where(e => !e.Reading.HasValue)
                .Select(e => e.Witness).OrderBy(w => w).ToArray());
        }
    }

    public sealed partial class Resident
    {
        Dictionary<string, long> ViewedTraits(long obj) => sights
            .Where(s => s.Key.Object == obj && MatchesSight(obj, s.Key.Property, s.Value.Amount))
            .ToDictionary(s => s.Key.Property, s => s.Value.Amount);

        // Only local observations of this movement, field and starting value
        // enter this comparison. Keep a trial's original alternative even when
        // a new outcome would make a different one look more convincing.
        static IEnumerable<Hypothesis> CompareTraits(long before, long prediction,
            Contrast[] support, Contrast[] failures, Dictionary<string, long> observed)
        {
            var examples = support.Concat(failures).ToArray();
            foreach (var trait in support.SelectMany(s => s.Traits).Distinct())
            {
                string name = trait.Key;
                long value = trait.Value;
                long? Read(Dictionary<string, long> fields) =>
                    fields.TryGetValue(name, out long n) ? n : (long?)null;
                var prior = examples.Where(e => e.Forecast?.Predicted == prediction)
                    .SelectMany(e => e.Forecast.Hypotheses)
                    .Where(h => h.Feature == name && h.Value == value)
                    .Select(h => h.Alternative).Distinct().ToArray();
                var outcomes = failures.Where(f => f.Traits.TryGetValue(name, out long n) && n != value)
                    .Select(f => f.After).Distinct();
                // With only a demonstration a null effect is a guess. Where
                // contrary cases were seen first, predict those actual readings.
                IEnumerable<long> alternatives = prior.Length != 0 ? prior : outcomes.DefaultIfEmpty(before);
                foreach (long alternative in alternatives)
                    yield return new Hypothesis(name, value, alternative, Read(observed), prediction,
                        examples.Select(e => (e.Witness, Read(e.Traits), e.After)));
            }
        }
    }
}
