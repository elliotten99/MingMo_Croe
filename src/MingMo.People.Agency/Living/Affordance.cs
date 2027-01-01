using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    // Values are exact counts of a named unit. Choose a finer unit before binding
    // if a transformation would otherwise require rounding.
    public sealed class Measure
    {
        public string Part { get; }
        public string Property { get; }
        public string Unit { get; }
        public string Key { get; }

        public Measure(string part, string property, string unit)
        {
            Part = Operation.Text(part);
            Property = Operation.Text(property);
            Unit = Operation.Text(unit);
            Key = FormattableString.Invariant($"measure/{part.Length}:{part}/{property.Length}:{property}/{unit}");
        }
    }

    // Construct one view from local observations and a separate one from actual
    // measurements. Neither view has access to the other, or to an object catalog.
    public sealed class AffordanceView
    {
        private readonly Dictionary<(long, string), long> data = new Dictionary<(long, string), long>();
        private readonly Dictionary<(long, long), bool> contacts = new Dictionary<(long, long), bool>();

        public void See(long obj, Measure measure, long value)
        {
            if (obj <= 0 || value < 0) throw new ArgumentOutOfRangeException();
            Observe(obj, measure.Key, value);
        }

        public void Observe(long obj, string key, long value)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            data[Operation.Key(obj, key)] = value;
        }

        public void Touch(long a, long b, bool touching)
        {
            if (a <= 0 || b <= 0) throw new ArgumentOutOfRangeException();
            contacts[Pair(a, b)] = touching;
        }

        private static (long, long) Pair(long a, long b) => a < b ? (a, b) : (b, a);
        internal bool? Touching(long a, long b) =>
            contacts.TryGetValue(Pair(a, b), out bool value) ? value : (bool?)null;
        internal bool Read((long, string) key, out long value) => data.TryGetValue(key, out value);
        internal IEnumerable<long> Objects => data.Keys.Select(k => k.Item1)
            .Concat(contacts.Keys.SelectMany(k => new[] { k.Item1, k.Item2 })).Distinct();
    }

    public enum FitStatus { Unknown, Incompatible, Ready }

    public sealed class Binding
    {
        internal readonly Affordance Definition;
        public long DefinitionId => Definition.Id;
        public IReadOnlyDictionary<string, long> Objects { get; }
        public FitStatus Status { get; }
        public Operation Step { get; }

        internal Binding(Affordance definition, IReadOnlyDictionary<string, long> objects,
            FitStatus status, Operation step = null)
        {
            Definition = definition;
            Objects = objects;
            Status = status;
            Step = step;
        }
    }

    public sealed partial class Affordance
    {
        public long Id { get; }
        public string Name { get; }
        public long Seconds { get; }
        private readonly List<string> slots = new List<string>();
        private readonly HashSet<(string, string)> aliases = new HashSet<(string, string)>();
        private readonly HashSet<(string, string)> contact = new HashSet<(string, string)>();
        private readonly Dictionary<(string Slot, string Key), (long Min, long Max)> limits =
            new Dictionary<(string, string), (long, long)>();
        private readonly Dictionary<(string Slot, string Key), (long Factor, long Divisor, long Delta)> changes =
            new Dictionary<(string, string), (long, long, long)>();
        private readonly List<(string A, string Left, string B, string Right, bool AtLeast)> fits =
            new List<(string, string, string, string, bool)>();
        private bool frozen;

        public Affordance(long id, string name, long seconds)
        {
            if (id <= 0 || seconds <= 0) throw new ArgumentOutOfRangeException();
            Id = id;
            Name = Operation.Text(name);
            Seconds = seconds;
        }

        private void Edit(params string[] names)
        {
            if (frozen) throw new InvalidOperationException("Cannot alter a bound definition");
            if (names.Any(s => !slots.Contains(s))) throw new ArgumentException("Unknown slot");
        }

        public Affordance Seal()
        {
            if (changes.Count == 0) throw new InvalidOperationException("No change to attempt");
            frozen = true;
            return this;
        }

        public Affordance Slot(string name)
        {
            Edit();
            if (slots.Contains(name)) throw new ArgumentException("Duplicate slot");
            slots.Add(Operation.Text(name));
            return this;
        }

        public Affordance AllowSame(string a, string b)
        {
            Edit(a, b);
            aliases.Add((a, b));
            aliases.Add((b, a));
            return this;
        }

        public Affordance Contact(string a, string b)
        {
            Edit(a, b);
            contact.Add((a, b));
            return this;
        }

        public Affordance Require(string slot, Measure field, long min, long max = long.MaxValue)
        {
            Edit(slot);
            var key = (slot, field.Key);
            if (min < 0) throw new ArgumentOutOfRangeException(nameof(min));
            if (limits.TryGetValue(key, out var prior))
            {
                min = Math.Max(min, prior.Min);
                max = Math.Min(max, prior.Max);
            }
            if (min > max) throw new ArgumentException("Contradictory requirements");
            limits[key] = (min, max);
            return this;
        }

        public Affordance Change(string slot, Measure field, long delta)
        {
            Edit(slot);
            if (delta == 0 || delta == long.MinValue) throw new ArgumentOutOfRangeException(nameof(delta));
            changes.Add((slot, field.Key), (1, 1, delta));
            return this;
        }

        public Affordance Scale(string slot, Measure field, long multiply, long divide)
        {
            Edit(slot);
            if (multiply <= 0 || divide <= 0 || multiply == divide) throw new ArgumentOutOfRangeException();
            long a = multiply, b = divide;
            while (b != 0) (a, b) = (b, a % b);
            changes.Add((slot, field.Key), (multiply / a, divide / a, 0));
            return this;
        }

        // Compare resulting dimensions, including transformations in this step.
        public Affordance Fit(string slot, Measure field, string other, Measure limit, bool atLeast)
        {
            Edit(slot, other);
            if (field.Unit != limit.Unit) throw new ArgumentException("Different units");
            fits.Add((slot, field.Key, other, limit.Key, atLeast));
            return this;
        }

        public Binding Bind(AffordanceView view, long operationId, IReadOnlyDictionary<string, long> objects)
        {
            if (operationId <= 0) throw new ArgumentOutOfRangeException(nameof(operationId));
            if (objects.Count != slots.Count || slots.Any(s => !objects.TryGetValue(s, out long id) || id <= 0))
                throw new ArgumentException("Incomplete object binding");
            Seal();
            var map = new ReadOnlyDictionary<string, long>(slots.ToDictionary(s => s, s => objects[s]));
            Binding Reject() => new Binding(this, map, FitStatus.Incompatible);
            foreach (string a in slots)
                foreach (string b in slots)
                    if (a != b && map[a] == map[b] && !aliases.Contains((a, b))) return Reject();

            bool unknown = false;
            foreach (var pair in contact)
            {
                var touches = view.Touching(map[pair.Item1], map[pair.Item2]);
                if (touches == false) return Reject();
                if (touches == null) unknown = true;
            }

            var bounds = new Dictionary<(long, string), (long Min, long Max)>();
            foreach (var rule in limits)
            {
                var key = (map[rule.Key.Slot], rule.Key.Key);
                var (min, max) = rule.Value;
                if (bounds.TryGetValue(key, out var previous))
                {
                    min = Math.Max(min, previous.Min);
                    max = Math.Min(max, previous.Max);
                }
                if (min > max) return Reject();
                bounds[key] = (min, max);
            }

            var step = new Operation(operationId, Name, Seconds);
            foreach (var rule in bounds)
            {
                if (!view.Read(rule.Key, out long seen)) unknown = true;
                else if (seen < rule.Value.Min || seen > rule.Value.Max) return Reject();
                step.Require(rule.Key.Item1, rule.Key.Item2, rule.Value.Min, rule.Value.Max);
            }

            var changed = new HashSet<(long, string)>();
            var after = new Dictionary<(long, string), long>();
            foreach (var change in changes)
            {
                var key = (map[change.Key.Slot], change.Key.Key);
                if (!changed.Add(key)) return Reject();
                if (!view.Read(key, out long seen)) { unknown = true; continue; }
                var (factor, divisor, delta) = change.Value;
                if (seen % divisor != 0 || seen / divisor > long.MaxValue / factor) return Reject();
                long scaled = checked(seen / divisor * factor);
                if (delta > long.MaxValue - scaled || delta < -scaled) return Reject();
                after[key] = checked(scaled + delta);
                if (after[key] == seen) return Reject();
                step.Require(key.Item1, key.Item2, seen, seen)
                    .Change(key.Item1, key.Item2, checked(after[key] - seen));
            }

            bool Result((long, string) key, out long value)
            {
                if (after.TryGetValue(key, out value)) return true;
                if (!view.Read(key, out value)) return false;
                step.Require(key.Item1, key.Item2, value, value);
                return true;
            }
            foreach (var f in fits)
            {
                if (!Result((map[f.A], f.Left), out long left) || !Result((map[f.B], f.Right), out long right))
                    unknown = true;
                else if (f.AtLeast ? left < right : left > right) return Reject();
            }
            return unknown ? new Binding(this, map, FitStatus.Unknown)
                : new Binding(this, map, FitStatus.Ready, step.Snapshot());
        }

        // Instance IDs are provided by the caller's stable identity mapping.
        // Only successful bindings generate operations. Bind preserves the
        // difference between a missing observation and a known incompatibility.
        public IReadOnlyList<Binding> Expand(AffordanceView view,
            Func<IReadOnlyDictionary<string, long>, long> operationId)
        {
            var result = new List<Binding>();
            var ids = new HashSet<long>();
            var candidates = view.Objects.ToArray();
            var map = new Dictionary<string, long>();
            void Fill(int index)
            {
                if (index == slots.Count)
                {
                    var snapshot = new ReadOnlyDictionary<string, long>(new Dictionary<string, long>(map));
                    long id = operationId(snapshot);
                    var bound = Bind(view, id, snapshot);
                    if (bound.Status != FitStatus.Ready) return;
                    if (!ids.Add(id)) throw new ArgumentException("Duplicate operation identity");
                    result.Add(bound);
                    return;
                }
                string slot = slots[index];
                foreach (long obj in candidates)
                {
                    if (map.Any(p => p.Value == obj && !aliases.Contains((p.Key, slot)))) continue;
                    map.Add(slot, obj);
                    Fill(index + 1);
                    map.Remove(slot);
                }
            }
            Fill(0);
            return result.AsReadOnly();
        }

        // Recompute from the same participants and definition. Only the returned
        // step, never the forecast deltas, describes the verified physical change.
        public Binding Verify(AffordanceView actual, Binding intent)
        {
            if (intent.Definition != this || intent.Status != FitStatus.Ready)
                throw new ArgumentException("Expected a proposal from this definition");
            return Bind(actual, intent.Step.Id, intent.Objects);
        }
    }
}
