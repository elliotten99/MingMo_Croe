using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Methods
    {
        // Keep the same frozen instance across changes of view so feedback
        // cannot be attributed to another mind with the same local handle.
        internal void RecallImitation(Operation snapshot) => learned[snapshot.Id] = snapshot;
    }

    public sealed partial class Resident
    {
        readonly Dictionary<long, Operation> imitations = new Dictionary<long, Operation>();
        readonly Dictionary<long, long?> motionWitnesses = new Dictionary<long, long?>();

        // Keep the provenance after a counterexample. Feedback may still
        // arrive for a retired trial, and must not affect a namesake.
        readonly HashSet<long> imitationHandles = new HashSet<long>();
        string HabitKey(Operation op) => imitationHandles.Contains(op.Id)
            ? "trial/" + op.Id.ToString(CultureInfo.InvariantCulture)
            : "known/" + op.Name;

        // The caller supplies just the changes visible throughout this episode.
        // A demonstrated difference gives no evidence about other ingredients,
        // tolerances, duration of the effect, or the right to perform the work.
        public long? ObserveMotion(long witness, string motion, long seconds,
            IReadOnlyList<(long Object, string Property, long Before, long After)> visible)
        {
            if (witness <= 0 || seconds <= 0 || string.IsNullOrWhiteSpace(motion) ||
                visible == null || visible.Count == 0) return null;
            var changes = visible.OrderBy(c => c.Object).ThenBy(c => c.Property, StringComparer.Ordinal).ToArray();
            bool Matches(Operation op) => op.Name == motion && op.Seconds == seconds &&
                op.Requirements.SequenceEqual(changes.Select(c => (c.Object, c.Property, c.Before, c.Before))) &&
                op.Changes.SequenceEqual(changes.Select(c => (c.Object, c.Property, c.After - c.Before)));

            if (motionWitnesses.TryGetValue(witness, out var prior))
                return prior.HasValue && imitations.TryGetValue(prior.Value, out var previous) &&
                    Matches(previous) ? prior : null;
            motionWitnesses.Add(witness, null);

            var keys = new HashSet<(long, string)>();
            bool understood = false;
            foreach (var c in changes)
            {
                var key = (c.Object, c.Property);
                if (c.Object <= 0 || string.IsNullOrWhiteSpace(c.Property) || !keys.Add(key) ||
                    c.Before < 0 || c.After < 0 || c.Before == c.After ||
                    !seen.TryGetValue(key, out long before) || before != c.Before) return null;
                understood |= RecognizedEffects(c.Property, c.Before, c.After).Count != 0;
            }
            if (!understood) return null;

            foreach (var op in imitations.Values)
                if (Matches(op)) return motionWitnesses[witness] = op.Id;

            while (reserved.Contains(nextOccurrence)) nextOccurrence--;
            var attempt = new Operation(nextOccurrence--, motion, seconds);
            foreach (var c in changes)
                attempt.Require(c.Object, c.Property, c.Before, c.Before)
                    .Change(c.Object, c.Property, c.After - c.Before);
            var snapshot = attempt.Snapshot();
            imitations.Add(snapshot.Id, snapshot);
            imitationHandles.Add(snapshot.Id);
            methods.RecallImitation(snapshot);
            return motionWitnesses[witness] = snapshot.Id;
        }

        void RefreshImitations()
        {
            foreach (var op in imitations.Values)
            {
                if (op.Requirements.All(r => seen.TryGetValue((r.Object, r.Property), out long n) && n == r.Min))
                    methods.RecallImitation(op);
                else methods.Forget(op.Id);
            }
        }

        // Only the actor's own observed counterexample retires the guess.
        // An interruption or an unobserved outcome contributes no such evidence.
        public bool CheckImitation(Proposal own)
        {
            if (own?.Step == null || !imitations.TryGetValue(own.Step.Id, out var op) ||
                !ReferenceEquals(own.Step, op)) return false;
            for (int i = 0; i < op.Changes.Count; i++)
            {
                var c = op.Changes[i];
                if (own.Observed.TryGetValue((c.Object, c.Property), out var actual) &&
                    actual.Before == op.Requirements[i].Min && actual.After - actual.Before != c.Delta)
                {
                    methods.Forget(op.Id);
                    imitations.Remove(op.Id);
                    blocked.Remove(op.Id);
                    return true;
                }
            }
            return false;
        }
    }
}
