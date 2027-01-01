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
            internal long? FirstDeparture;
            internal bool Established;
            internal bool Dormant;

            internal void Confirm(long day)
            {
                FirstDeparture = null;
                if (!FirstSuccess.HasValue) FirstSuccess = day;
                else if (day > FirstSuccess.Value) Repeated = true;
                if (!Fresh.HasValue) Fresh = day;
                else if (day > Fresh.Value)
                {
                    Established = true;
                    Dormant = false;
                }
            }

            internal void Suspend()
            {
                Fresh = null;
                FirstDeparture = null;
                Established = false;
                Dormant = true;
            }

            internal void Depart(long day)
            {
                if (!FirstDeparture.HasValue) FirstDeparture = day;
                else if (day > FirstDeparture.Value) Suspend();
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

        // A receipt is witnessed once, even when the person tested its
        // effects against several concerns at the same time.
        internal bool Witness(long source)
        {
            if (source <= 0) throw new ArgumentOutOfRangeException(nameof(source));
            return witnessed.Add(source);
        }

        internal void Observe(long day, string trigger, string purpose, string role,
            long place, string method, bool effective, bool deliberate)
        {
            Evidence Local(string name)
            {
                var key = (trigger, purpose, role, place, name);
                if (!history.TryGetValue(key, out var entry)) history.Add(key, entry = new Evidence());
                return entry;
            }

            if (!effective)
            {
                Local(method).Suspend();
                return;
            }

            // Only a deliberate, effective alternative is evidence of leaving
            // another available method. Forced substitutions do not count.
            if (deliberate)
                foreach (string old in Recall(trigger, purpose, role, place))
                    if (old != method) Local(old).Depart(day);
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
