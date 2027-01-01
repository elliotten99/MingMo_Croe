using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    // One observer's experience. No clock, promises or objective outcomes are consulted.
    public sealed class Customs
    {
        private sealed class Evidence
        {
            // Historical contrasts survive a later local exception. Recovery
            // at the affected site must use fresh evidence of its own.
            internal long? FirstSuccess;
            internal bool Repeated;
            internal long? Fresh;
            private Dictionary<string, long> departures;
            internal bool Established;
            internal bool Dormant;
            internal bool Failed;

            internal void Confirm(long day)
            {
                departures = null;
                Failed = false;
                if (!FirstSuccess.HasValue) FirstSuccess = day;
                else if (day > FirstSuccess.Value) Repeated = true;
                if (!Fresh.HasValue) Fresh = day;
                else if (day > Fresh.Value)
                {
                    Established = true;
                    Dormant = false;
                }
            }

            internal void Suspend(bool failed)
            {
                Fresh = null;
                departures = null;
                Established = false;
                Dormant = true;
                Failed = failed;
            }

            internal void Retract(string alternative) => departures?.Remove(alternative);

            internal void Depart(long day, string alternative)
            {
                departures ??= new Dictionary<string, long>();
                if (!departures.TryGetValue(alternative, out var first)) departures.Add(alternative, day);
                else if (day > first) Suspend(false);
            }
        }

        private readonly HashSet<long> witnessed = new HashSet<long>();
        private readonly Dictionary<(string Trigger, string Purpose, string Role, long Place, string Method), Evidence>
            history = new Dictionary<(string, string, string, long, string), Evidence>();

        // effective is the actor's own verified result. A deadline passing or a
        // promise changing state supplies no evidence about the physical method.
        public bool Record(long source, long day, string trigger, string purpose, string role,
            long place, string method, bool? effective, bool autonomous = true,
            bool present = true, bool blocked = false, bool automatic = false, bool deliberate = false)
        {
            if (source <= 0 || day < 0 || place <= 0) throw new ArgumentOutOfRangeException();
            Operation.Text(trigger);
            Operation.Text(purpose);
            Operation.Text(role);
            Operation.Text(method);
            if (!Witness(source) || !present || blocked || !autonomous || !effective.HasValue ||
                (automatic && effective.Value)) return false;
            Observe(day, trigger, purpose, role, place, method, effective.Value, deliberate);
            return true;
        }

        internal bool HasWitness(long source) => witnessed.Contains(source);

        // A receipt is witnessed once, even when the person tested its
        // effects against several concerns at the same time.
        internal bool Witness(long source)
        {
            if (source <= 0) throw new ArgumentOutOfRangeException(nameof(source));
            return witnessed.Add(source);
        }

        internal void Observe(long day, string trigger, string purpose, string role,
            long place, string method, bool effective, bool deliberate)
            => Observe(day, trigger, purpose, role, place, method, effective,
                deliberate && effective ? Recall(trigger, purpose, role, place) : Array.Empty<string>());

        // A voluntary switch is not a counterexample. One verified recovery
        // dispels the last failure, but does not yet re-establish a custom.
        internal bool Avoids(string trigger, string purpose, string role, long place, string method)
            => history.TryGetValue((trigger, purpose, role, place, method), out var item) && item.Failed;

        internal void Observe(long day, string trigger, string purpose, string role,
            long place, string method, bool effective, IReadOnlyCollection<string> displaced)
        {
            Evidence Local(string name)
            {
                var key = (trigger, purpose, role, place, name);
                if (!history.TryGetValue(key, out var entry)) history.Add(key, entry = new Evidence());
                return entry;
            }

            if (!effective)
            {
                Local(method).Suspend(true);
                // A failed replacement can no longer use an earlier success
                // to displace the old practice on its first retry.
                foreach (var entry in history)
                    if (entry.Key.Trigger == trigger && entry.Key.Purpose == purpose &&
                        entry.Key.Role == role && entry.Key.Place == place)
                        entry.Value.Retract(method);
                return;
            }

            // The choice was made at the opening, possibly days before this
            // outcome. Do not infer a comparison with every method known now.
            if (displaced != null)
                foreach (string old in displaced)
                    if (old != method && !Local(old).Dormant) Local(old).Depart(day, method);
            Local(method).Confirm(day);
        }

        public IReadOnlyList<string> Recall(string trigger, string purpose, string role, long place)
        {
            var choices = new List<string>();
            var observations = history.Where(x => x.Key.Trigger == trigger && x.Key.Purpose == purpose &&
                (x.Key.Role == role || x.Key.Place == place) &&
                x.Value.FirstSuccess.HasValue);
            foreach (var group in observations.GroupBy(x => x.Key.Method))
            {
                history.TryGetValue((trigger, purpose, role, place, group.Key), out var local);
                if (local?.Dormant == true) continue;
                // Each entry represents one actual role/place pairing. Hold one
                // variable fixed and contrast two different values of the other.
                if (local?.Established == true ||
                    Contrast(group.Where(x => x.Key.Role == role).Select(x => x.Value)) ||
                    Contrast(group.Where(x => x.Key.Place == place).Select(x => x.Value)))
                    choices.Add(group.Key);
            }
            return choices.AsReadOnly();
        }

        private static bool Contrast(IEnumerable<Evidence> samples)
        {
            var entries = samples.ToArray();
            return entries.Length >= 2 && (entries.Any(e => e.Repeated) ||
                entries.Any(e => e.FirstSuccess != entries[0].FirstSuccess));
        }
    }
}
