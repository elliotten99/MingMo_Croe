using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    // A prediction, recorded before any physical check. Witnesses identify
    // supporting episodes, never an operation definition or a permission.
    public sealed partial class Probe
    {
        public string Motion { get; }
        public long Object { get; }
        public string Property { get; }
        public long Before { get; }
        public long Predicted { get; }
        public bool Confirmed { get; }
        public IReadOnlyDictionary<string, long> Features { get; }
        public string Status { get; }
        public IReadOnlyDictionary<string, long> CommonFeatures { get; }
        public IReadOnlyList<string> UnresolvedFeatures { get; }
        public IReadOnlyList<long> Conflicts { get; }
        public IReadOnlyList<long> Witnesses { get; }
        public IReadOnlyList<long> Counterexamples { get; }
        public IReadOnlyList<Hypothesis> Hypotheses { get; }
        public bool Discriminates { get; }
        internal IReadOnlyDictionary<string, long> Opening { get; }
        public IReadOnlyList<long> OwnWitnesses { get; }
        public IReadOnlyList<long> ObservedWitnesses { get; }
        internal object Owner { get; }
        public long Witness => Witnesses[0];

        internal Probe(string motion, Aim aim, long before, long predicted, bool confirmed,
            Dictionary<string, long> features, IEnumerable<long> support, IEnumerable<long> failures,
            string status, Dictionary<string, long> common, IEnumerable<string> unresolved, IEnumerable<long> conflicts,
            Hypothesis[] hypotheses, Dictionary<string, long> opening,
            object owner, IEnumerable<long> own)
        {
            Owner = owner;
            OwnWitnesses = Array.AsReadOnly(own.Distinct().OrderBy(x => x).ToArray());
            ObservedWitnesses = Array.AsReadOnly(support.Concat(failures).Except(OwnWitnesses)
                .OrderBy(x => x).ToArray());
            Hypotheses = Array.AsReadOnly(hypotheses);
            Opening = new ReadOnlyDictionary<string, long>(opening);
            Discriminates = hypotheses.Where(h => h.Viable && h.Prediction.HasValue)
                .Select(h => h.Prediction).Distinct().Skip(1).Any();
            Motion = motion;
            Object = aim.Object;
            Property = aim.Property;
            Before = before;
            Predicted = predicted;
            Confirmed = confirmed;
            Status = status;
            CommonFeatures = new ReadOnlyDictionary<string, long>(common);
            UnresolvedFeatures = Array.AsReadOnly(unresolved.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            Conflicts = Array.AsReadOnly(conflicts.Distinct().OrderBy(x => x).ToArray());
            Features = new ReadOnlyDictionary<string, long>(features);
            Witnesses = Array.AsReadOnly(support.Distinct().OrderBy(x => x).ToArray());
            Counterexamples = Array.AsReadOnly(failures.Distinct().OrderBy(x => x).ToArray());
        }
    }

    public sealed partial class Methods
    {
        internal bool RecognizesField(string property) => experiences.Any(e => e.Property == property);
    }

    public sealed partial class Resident
    {
        sealed class Contrast
        {
            internal long Witness, Object, After, Seconds;
            internal bool Own;
            internal Dictionary<string, long> Traits;
            // Object zero denotes a cost on the thing acted upon. Separate
            // supplies remain bound to the actual stock personally observed.
            internal Dictionary<(long Object, string Property), long> Costs;
        }

        readonly Dictionary<(string Motion, string Property, long Before), List<Contrast>> contrasts =
            new Dictionary<(string, string, long), List<Contrast>>();
        readonly HashSet<long> recordedMotions = new HashSet<long>();
        readonly Dictionary<(string Motion, long Object, string Property, long Before), long> probeHandles =
            new Dictionary<(string, long, string, long), long>();

        public bool MatchesSight(long obj, string property, long amount) =>
            sights.TryGetValue((obj, property), out var sight) && sight.Amount == amount &&
            seen.TryGetValue((obj, property), out long current) && current == amount;

        public void ObserveOwnMotion(Proposal own, long witness, string motion, long seconds,
            IReadOnlyDictionary<(long Object, string Property), long> opening = null)
        {
            if (own?.Step == null || own.ChosenBy != trialOwner || witness <= 0 || seconds <= 0 ||
                string.IsNullOrWhiteSpace(motion) || own.Observed.Count == 0 ||
                own.Settled || own.MotionOwner != null || habits.HasWitness(witness) || recordedMotions.Contains(witness) ||
                motionWitnesses.ContainsKey(witness) || own.Probe != null &&
                (own.Probe.Owner != trialOwner || own.Probe.Motion != motion)) return;
            // One proposal describes one attempt. A second receipt, even
            // with a different id, cannot turn that observation into two.
            own.PracticedMotion = motion;
            own.MotionOwner = trialOwner;
            own.MotionWitness = witness;
            own.MotionEffective = RememberContrast(witness, motion, seconds, own.Observed.Select(x =>
                (x.Key.Item1, x.Key.Item2, x.Value.Before, x.Value.After)).ToArray(), true, own.Probe, opening);
        }

        bool? RememberContrast(long witness, string motion, long seconds,
            IReadOnlyList<(long Object, string Property, long Before, long After)> changes, bool own, Probe forecast = null,
            IReadOnlyDictionary<(long Object, string Property), long> opening = null)
        {
            if (!recordedMotions.Add(witness)) return null;
            bool? effective = null;
            foreach (var c in changes)
            {
                if (!MatchesSight(c.Object, c.Property, own ? c.After : c.Before) ||
                    opening != null && (!opening.TryGetValue((c.Object, c.Property), out long first) ||
                        first != c.Before)) continue;
                var key = (motion, c.Property, c.Before);
                if (!contrasts.TryGetValue(key, out var examples))
                {
                    // A failure can be witnessed before the first success.
                    if (!methods.RecognizesField(c.Property)) continue;
                    contrasts.Add(key, examples = new List<Contrast>());
                }
                var planned = forecast != null && forecast.Object == c.Object &&
                    forecast.Property == c.Property && forecast.Before == c.Before && forecast.Motion == motion
                    ? forecast : null;
                var traits = ViewedTraits(c.Object);
                // Restrict the episode to this witness's uninterrupted readings.
                // A later look cannot supply a missing or disturbed opening.
                if (opening != null)
                    foreach (var field in traits.Keys.ToArray())
                        if (!opening.TryGetValue((c.Object, field), out long atStart) || atStart != traits[field])
                            traits.Remove(field);
                // A field discovered only afterwards could not have been tested.
                if (planned != null)
                    foreach (var field in traits.Keys.ToArray())
                        if (!planned.Opening.TryGetValue(field, out long initial) || initial != traits[field])
                            traits.Remove(field);
                foreach (var changed in changes)
                    if (changed.Object == c.Object) traits.Remove(changed.Property);
                var costs = changes.Where(x => x.After < x.Before &&
                    (x.Object != c.Object || x.Property != c.Property))
                    .ToDictionary(x => (x.Object == c.Object ? 0L : x.Object, x.Property),
                        x => x.Before - x.After);
                if (planned != null)
                {
                    RememberBranches(planned);
                    effective = c.After == planned.Predicted;
                }
                examples.Add(new Contrast { Witness = witness, Object = c.Object, After = c.After,
                    Seconds = seconds, Own = own, Traits = traits, Costs = costs });
            }
            return effective;
        }

        Probe Explain(Aim aim, string motion, long before, long prediction,
            Contrast[] support, Contrast[] failures)
        {
            if (support.All(s => s.Object == aim.Object) &&
                !failures.Any(f => f.Object == aim.Object && f.Own)) return null;
            // A supply may have survived one attempt but been consumed
            // by another. Remove it from the comparison, not the old record.
            var spent = support.Concat(failures).SelectMany(c => c.Costs.Keys)
                .Where(k => k.Object == 0).Select(k => k.Property).ToHashSet();
            if (spent.Count != 0)
            {
                Contrast WithoutSupplies(Contrast episode)
                {
                    if (!episode.Traits.Keys.Any(spent.Contains)) return episode;
                    return new Contrast { Object = episode.Object, Own = episode.Own, Witness = episode.Witness,
                        After = episode.After, Seconds = episode.Seconds,
                        Costs = episode.Costs, Traits = episode.Traits.Where(t => !spent.Contains(t.Key))
                            .ToDictionary(t => t.Key, t => t.Value) };
                }
                support = support.Select(WithoutSupplies).ToArray();
                failures = failures.Select(WithoutSupplies).ToArray();
            }
            var common = support.SelectMany(s => s.Traits).Distinct()
                .Where(t => support.All(s => s.Traits.TryGetValue(t.Key, out long v) && v == t.Value))
                .ToDictionary(t => t.Key, t => t.Value);
            var opening = ViewedTraits(aim.Object);
            var hypotheses = CompareTraits(motion, aim.Property, before, prediction, support, failures, opening)
                .Where(h => !h.Conditions.Keys.Any(spent.Contains)).ToArray();
            var viable = hypotheses.Where(h => h.Viable).ToArray();
            var shared = viable.Where(h => h.Prediction == prediction)
                .SelectMany(h => h.Conditions).Distinct().ToDictionary(c => c.Key, c => c.Value);
            var conflicts = failures.Where(f => !viable.Any(h => h.Prediction == prediction &&
                h.Support.Contains(f.Witness) && !h.Unknown.Contains(f.Witness))).ToArray();
            var unresolved = viable.Where(h => !h.Prediction.HasValue || h.Unknown.Count != 0 ||
                viable.Length > 1).SelectMany(h => h.Conditions.Keys).Distinct();
            // One action may change several objects. Keep the local
            // contrasts, but those are still a single lived episode.
            bool confirmed = viable.Length == 1 && shared.Count > 0 && failures.Length != 0 && viable[0].Unknown.Count == 0 &&
                support.Any(s => s.Own && !aidedAttempts.Contains(s.Witness)) && support.Select(s => s.Witness).Distinct().Skip(1).Any() &&
                support.Select(s => s.Object).Distinct().Skip(1).Any();
            string status = viable.Length == 0 && hypotheses.Length != 0 ? "conflict" :
                conflicts.Length > 0 ? "not_distinguished" : shared.Count == 0 ? "no_shared_feature" :
                confirmed ? "transfer" : "probe";
            return new Probe(motion, aim, before, prediction, confirmed, shared,
                support.Select(s => s.Witness), failures.Select(f => f.Witness), status,
                common, unresolved, conflicts.Select(f => f.Witness), hypotheses, opening, trialOwner,
                support.Concat(failures).Where(s => s.Own).Select(s => s.Witness));
        }

        Proposal Explore(long now, long until, Aim[] aims, Dictionary<Aim, long> needs,
            IReadOnlyList<(Aim Aim, Route Route, long Until, long Remaining)> ways,
            long place = 0, List<Proposal> candidates = null)
        {
            var missing = new Proposal("missing_method_or_window", aims);
            if (contrasts.Count == 0) return missing;
            var explanations = new List<Probe>();
            var options = new List<Proposal>();
            foreach (var aim in aims)
            {
                if (aim.Payment != null || aim.Undertaken || aim.Period.HasValue ||
                    !seen.TryGetValue((aim.Object, aim.Property), out long before) ||
                    !MatchesSight(aim.Object, aim.Property, before)) continue;
                long limit = until;
                if (closes.TryGetValue((aim.Object, aim.Property), out long close)) limit = Math.Min(limit, close);
                if (needs.TryGetValue(aim, out long due)) limit = Math.Min(limit, due);
                foreach (var pair in contrasts)
                {
                    var (motion, property, start) = pair.Key;
                    if (property != aim.Property || start != before) continue;
                    var examples = pair.Value;
                    foreach (var group in examples.Where(s => aim.Reached(s.After)).GroupBy(s => s.After))
                    {
                        var probe = Explain(aim, motion, before, group.Key, group.ToArray(),
                            examples.Where(s => s.After != group.Key).ToArray());
                        if (probe == null) continue;
                        explanations.Add(probe);
                        if (probe.Conflicts.Count != 0 || probe.Features.Count == 0) continue;
                        var key = (motion, aim.Object, property, before);
                        if (!probeHandles.TryGetValue(key, out long id))
                        {
                            while (reserved.Contains(nextOccurrence)) nextOccurrence--;
                            probeHandles.Add(key, id = nextOccurrence--);
                            imitationHandles.Add(id);
                        }
                        long seconds = examples.Max(s => s.Seconds);
                        var step = new Operation(id, motion, seconds)
                            .Require(aim.Object, property, before, before)
                            .Change(aim.Object, property, group.Key - before);
                        foreach (var field in probe.Hypotheses.Where(h => h.Viable)
                            .SelectMany(h => h.Conditions.Keys).Distinct())
                            if (probe.Opening.TryGetValue(field, out long reading))
                                step.Require(aim.Object, field, reading, reading);
                        // Reserve in thought the largest witnessed loss of each
                        // resource, including losses when the outcome failed.
                        var costs = examples.SelectMany(s => s.Costs).GroupBy(c => c.Key)
                            .Select(g => (Object: g.Key.Object == 0 ? aim.Object : g.Key.Object,
                                g.Key.Property, Cost: g.Max(c => c.Value))).ToArray();
                        if (costs.Any(c => c.Object == aim.Object && c.Property == property) ||
                            costs.GroupBy(c => (c.Object, c.Property)).Any(g => g.Count() > 1)) continue;
                        foreach (var c in costs)
                            step.Require(c.Object, c.Property, c.Cost).Change(c.Object, c.Property, -c.Cost);
                        probe.DescribePractice(step);
                        if (!FitsProbe(step, now, limit, ways))
                        {
                            if (place > 0 && candidates != null)
                                PrepareTrial(aim, probe, step, now, limit, candidates);
                            continue;
                        }
                        var goals = new[] { aim };
                        options.Add(new Proposal(probe.Status, goals,
                            step.Snapshot(), expected: goals, probe: probe)
                        {
                            TailSeconds = new Dictionary<Aim, long> { [aim] = 0 },
                            Inputs = step.Requirements.Select(r => (r.Object, r.Property)).ToHashSet()
                        });
                    }
                }
            }

            if (reviewingStep.HasValue) reviewingAvailable = options.Any(o => o.Step.Id == reviewingStep);
            candidates?.AddRange(options);
            var chosen = PracticedTrial(options, place) ?? missing;
            chosen.Explanations = explanations.AsReadOnly();
            return chosen;
        }
    }
}
