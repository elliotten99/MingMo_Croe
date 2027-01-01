using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    // A prediction, recorded before any physical check. Witnesses identify
    // supporting episodes, never an operation definition or a permission.
    public sealed class Probe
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
        public long Witness => Witnesses[0];

        internal Probe(string motion, Aim aim, long before, long predicted, bool confirmed,
            Dictionary<string, long> features, IEnumerable<long> support, IEnumerable<long> failures,
            string status, Dictionary<string, long> common, IEnumerable<string> unresolved, IEnumerable<long> conflicts)
        {
            Motion = motion;
            Object = aim.Object;
            Property = aim.Property;
            Before = before;
            Predicted = predicted;
            Confirmed = confirmed;
            Status = status;
            CommonFeatures = new ReadOnlyDictionary<string, long>(common);
            UnresolvedFeatures = Array.AsReadOnly(unresolved.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            Conflicts = Array.AsReadOnly(conflicts.OrderBy(x => x).ToArray());
            Features = new ReadOnlyDictionary<string, long>(features);
            Witnesses = Array.AsReadOnly(support.OrderBy(x => x).ToArray());
            Counterexamples = Array.AsReadOnly(failures.OrderBy(x => x).ToArray());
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

        public void ObserveOwnMotion(Proposal own, long witness, string motion, long seconds)
        {
            if (own?.Step == null || witness <= 0 || seconds <= 0 ||
                string.IsNullOrWhiteSpace(motion) || own.Observed.Count == 0) return;
            RememberContrast(witness, motion, seconds, own.Observed.Select(x =>
                (x.Key.Item1, x.Key.Item2, x.Value.Before, x.Value.After)).ToArray(), true);
        }

        void RememberContrast(long witness, string motion, long seconds,
            IReadOnlyList<(long Object, string Property, long Before, long After)> changes, bool own)
        {
            if (!recordedMotions.Add(witness)) return;
            foreach (var c in changes)
            {
                if (!MatchesSight(c.Object, c.Property, own ? c.After : c.Before)) continue;
                var key = (motion, c.Property, c.Before);
                if (!contrasts.TryGetValue(key, out var examples))
                {
                    // A failure can be witnessed before the first success.
                    if (!methods.RecognizesField(c.Property)) continue;
                    contrasts.Add(key, examples = new List<Contrast>());
                }
                var traits = sights.Where(x => x.Key.Object == c.Object &&
                    MatchesSight(c.Object, x.Key.Property, x.Value.Amount) &&
                    !changes.Any(y => y.Object == c.Object && y.Property == x.Key.Property))
                    .ToDictionary(x => x.Key.Property, x => x.Value.Amount);
                var costs = changes.Where(x => x.After < x.Before &&
                    (x.Object != c.Object || x.Property != c.Property))
                    .ToDictionary(x => (x.Object == c.Object ? 0L : x.Object, x.Property),
                        x => x.Before - x.After);
                examples.Add(new Contrast { Witness = witness, Object = c.Object, After = c.After,
                    Seconds = seconds, Own = own, Traits = traits, Costs = costs });
            }
        }

        // A conjunction of equalities must hold on every positive example
        // and contradict each observed failure on at least one known field.
        // Unknown is never a contradiction. No inferred numeric thresholds.
        Probe Explain(Aim aim, string motion, long before, long prediction,
            Contrast[] support, Contrast[] failures)
        {
            if (support.All(s => s.Object == aim.Object)) return null;
            var common = support.SelectMany(s => s.Traits).Distinct()
                .Where(t => support.All(s => s.Traits.TryGetValue(t.Key, out long v) && v == t.Value))
                .ToDictionary(t => t.Key, t => t.Value);
            bool Differs(Contrast f, KeyValuePair<string, long> t) =>
                f.Traits.TryGetValue(t.Key, out long v) && v != t.Value;
            var possible = common.Where(t => failures.Length == 0 || failures.Any(f => Differs(f, t))).ToArray();
            var shared = possible.Where(t => MatchesSight(aim.Object, t.Key, t.Value)).ToDictionary(t => t.Key, t => t.Value);
            var conflicts = failures.Where(f => !shared.Any(t => Differs(f, t))).ToArray();
            var unresolved = common.Keys.Where(k => !failures.Any(f =>
                f.Traits.TryGetValue(k, out long v) && v != common[k]));

            // Trying a strict subset tests whether omitted traits matter.
            // Even a replicated pattern is tentative outside its observed scope.
            bool confirmed = shared.Count > 0 && conflicts.Length == 0 && shared.Count == possible.Length && support.Any(s => s.Own) &&
                support.Select(s => s.Object).Distinct().Skip(1).Any();
            string status = failures.Any(f => !common.Any(t => Differs(f, t))) ? "conflict" :
                conflicts.Length > 0 ? "not_distinguished" : shared.Count == 0 ? "no_shared_feature" :
                confirmed ? "transfer" : "probe";
            return new Probe(motion, aim, before, prediction, confirmed, shared,
                support.Select(s => s.Witness), failures.Select(f => f.Witness), status,
                common, unresolved, conflicts.Select(f => f.Witness));
        }

        Proposal Explore(long now, long until, Aim[] aims, Dictionary<Aim, long> needs)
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
                        if (blocked.ContainsKey(id) || seconds - Credit(id) > limit - now) continue;
                        var step = new Operation(id, motion, seconds)
                            .Require(aim.Object, property, before, before)
                            .Change(aim.Object, property, group.Key - before);
                        foreach (var t in probe.Features) step.Require(aim.Object, t.Key, t.Value, t.Value);
                        // Reserve in thought the largest witnessed loss of each
                        // resource, including losses when the outcome failed.
                        var costs = examples.SelectMany(s => s.Costs).GroupBy(c => c.Key)
                            .Select(g => (Object: g.Key.Object == 0 ? aim.Object : g.Key.Object,
                                g.Key.Property, Cost: g.Max(c => c.Value))).ToArray();
                        if (costs.Any(c => c.Object == aim.Object && c.Property == property ||
                            !seen.TryGetValue((c.Object, c.Property), out long n) || n < c.Cost) ||
                            costs.GroupBy(c => (c.Object, c.Property)).Any(g => g.Count() > 1)) continue;
                        foreach (var c in costs)
                            step.Require(c.Object, c.Property, c.Cost).Change(c.Object, c.Property, -c.Cost);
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

            // A cheaper trial cannot settle a choice between different ends.
            // With one end, require strict dominance, never a weighted score.
            bool Cheaper(Proposal a, Proposal b)
            {
                if (a.Concerns[0].Key != b.Concerns[0].Key) return false;
                long timeA = a.Step.Seconds - Credit(a.Step.Id), timeB = b.Step.Seconds - Credit(b.Step.Id);
                if (timeA > timeB) return false;
                bool less = timeA < timeB;
                var expenses = a.Step.Changes.Concat(b.Step.Changes)
                    .Select(c => (c.Object, c.Property)).Distinct();
                foreach (var item in expenses)
                {
                    if (item == (a.Probe.Object, a.Probe.Property)) continue;
                    long Cost(Operation op) => -op.Changes.SingleOrDefault(c =>
                        (c.Object, c.Property) == item).Delta;
                    long x = Cost(a.Step), y = Cost(b.Step);
                    if (x > y) return false;
                    less |= x < y;
                }
                return less;
            }
            if (reviewingStep.HasValue) reviewingAvailable = options.Any(o => o.Step.Id == reviewingStep);
            var chosen = options.SingleOrDefault(a => options.All(b => a == b || Cheaper(a, b))) ?? missing;
            chosen.Explanations = explanations.AsReadOnly();
            return chosen;
        }
    }
}
