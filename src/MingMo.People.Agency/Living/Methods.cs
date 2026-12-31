using System;
using System.Collections.Generic;
using System.Linq;
using Quantities = System.Collections.Generic.Dictionary<(long Object, string Property), long>;
using Bounds = System.Collections.Generic.Dictionary<(long Object, string Property), (long Min, long Max)>;

namespace MingMo.People.Agency.Living
{
    public sealed class Aim
    {
        internal Aim(long obj, string property, long target, string effect)
        {
            Object = obj;
            Property = property;
            Target = target;
            Effect = effect;
        }

        public long Object { get; }
        public string Property { get; }
        public long Target { get; }
        public string Effect { get; }
    }

    // A learned operation binds each condition and change to its own local object.
    // Ability to propose it is independent of permission to carry it out.
    public sealed class Operation
    {
        private readonly List<(long Object, string Property, long Min, long Max)> requirements =
            new List<(long, string, long, long)>();
        private readonly List<(long Object, string Property, long Delta)> changes =
            new List<(long, string, long)>();
        private bool frozen;

        public Operation(long id, string name, long seconds)
        {
            if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
            if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            Id = id;
            Name = Text(name);
            Seconds = seconds;
            Requirements = requirements.AsReadOnly();
            Changes = changes.AsReadOnly();
        }

        public long Id { get; }
        public string Name { get; }
        public long Seconds { get; }
        public IReadOnlyList<(long Object, string Property, long Min, long Max)> Requirements { get; }
        public IReadOnlyList<(long Object, string Property, long Delta)> Changes { get; }

        internal static string Text(string value) => !string.IsNullOrWhiteSpace(value)
            ? value : throw new ArgumentException("Missing property, effect or operation name");

        internal static (long, string) Key(long obj, string property) =>
            obj > 0 ? (obj, Text(property)) : throw new ArgumentOutOfRangeException(nameof(obj));

        public Operation Require(long obj, string property, long min, long max = long.MaxValue)
        {
            if (frozen) throw new InvalidOperationException("Learned operation is immutable");
            Key(obj, property);
            if (min < 0 || max < min) throw new ArgumentOutOfRangeException(nameof(min));
            requirements.Add((obj, property, min, max));
            return this;
        }

        public Operation Change(long obj, string property, long delta)
        {
            if (frozen) throw new InvalidOperationException("Learned operation is immutable");
            Key(obj, property);
            if (delta == 0 || delta == long.MinValue) throw new ArgumentOutOfRangeException(nameof(delta));
            if (changes.Any(c => c.Object == obj && c.Property == property))
                throw new ArgumentException("Supply one net change per object and property");
            changes.Add((obj, property, delta));
            return this;
        }

        public Operation Snapshot()
        {
            var copy = new Operation(Id, Name, Seconds) { frozen = true };
            copy.requirements.AddRange(requirements);
            copy.changes.AddRange(changes);
            return copy;
        }
    }

    public sealed class Route
    {
        internal Route(Stack<Operation> steps, long seconds)
        {
            Steps = Array.AsReadOnly(steps.ToArray());
            Seconds = seconds;
        }

        public Operation First => Steps[0];
        public IReadOnlyList<Operation> Steps { get; }
        public long Seconds { get; }
    }

    // One person's observations and causal knowledge only. The caller supplies
    // first-hand experience separately from the current view of each object.
    public sealed class Methods
    {
        private readonly Quantities view = new Quantities();
        private readonly HashSet<string> values = new HashSet<string>();
        private readonly HashSet<(string Effect, string Property, long Amount)> experiences =
            new HashSet<(string, string, long)>();
        private readonly Dictionary<long, Operation> learned = new Dictionary<long, Operation>();

        public void See(long obj, string property, long amount)
        {
            if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            view[Operation.Key(obj, property)] = amount;
        }

        public void Hide(long obj, string property) => view.Remove(Operation.Key(obj, property));
        public void Value(string effect) => values.Add(Operation.Text(effect));

        public void Experience(string effect, string property, long amount)
        {
            if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            experiences.Add((Operation.Text(effect), Operation.Text(property), amount));
        }

        public void Learn(Operation op) => learned[op.Id] = op.Snapshot();
        public void Forget(long id) => learned.Remove(id);

        public IReadOnlyList<Aim> Concerns() =>
            (from benefit in experiences
             where values.Contains(benefit.Effect)
             from seen in view
             where seen.Key.Property == benefit.Property && seen.Value != benefit.Amount
             select new Aim(seen.Key.Object, benefit.Property, benefit.Amount, benefit.Effect)).ToArray();

        // Work backwards from a difference. For each proposed last action, derive
        // the ranges needed immediately before it, including all side effects.
        // A bound occurrence is considered once per route. After a real attempt
        // planning starts anew with the actor's updated observations.
        public IReadOnlyList<Route> Plans(Aim aim, long availableSeconds) => Plans(aim, availableSeconds, false);

        internal IReadOnlyList<Route> Plans(Aim aim, long availableSeconds, bool forecast)
        {
            if (availableSeconds < 0) throw new ArgumentOutOfRangeException(nameof(availableSeconds));
            var routes = new List<Route>();
            if (aim == null || !values.Contains(aim.Effect) ||
                (!forecast && !experiences.Contains((aim.Effect, aim.Property, aim.Target))) ||
                !view.TryGetValue((aim.Object, aim.Property), out long current) ||
                current == aim.Target || availableSeconds == 0) return routes;

            var steps = new Stack<Operation>();
            var used = new HashSet<long>();
            void Search(Bounds needs, long left)
            {
                if (needs.All(n => view[n.Key] >= n.Value.Min && view[n.Key] <= n.Value.Max))
                {
                    routes.Add(new Route(steps, checked(availableSeconds - left)));
                    return;
                }
                foreach (var op in learned.Values)
                {
                    if (op.Seconds > left || used.Contains(op.Id)) continue;
                    var before = Before(op, needs);
                    if (before == null) continue;
                    steps.Push(op);
                    used.Add(op.Id);
                    Search(before, checked(left - op.Seconds));
                    used.Remove(op.Id);
                    steps.Pop();
                }
            }
            Search(new Bounds { [(aim.Object, aim.Property)] = (aim.Target, aim.Target) }, availableSeconds);
            return routes;
        }

        private Bounds Before(Operation op, Bounds needs)
        {
            var before = new Bounds(needs);
            bool contributes = false;
            foreach (var c in op.Changes)
            {
                var key = (c.Object, c.Property);
                if (!view.TryGetValue(key, out long seen)) return null;
                if (!needs.TryGetValue(key, out var range)) range = (0, long.MaxValue);
                else if ((seen < range.Min && c.Delta > 0) || (seen > range.Max && c.Delta < 0))
                    contributes = true;

                // Intersect the possible result with representable quantities
                // before subtracting the signed change. Unknown never means zero.
                long min = Math.Max(range.Min, c.Delta);
                long max = Math.Min(range.Max, checked(long.MaxValue + Math.Min(0L, c.Delta)));
                if (min > max) return null;
                before[key] = (checked(min - c.Delta), checked(max - c.Delta));
            }
            if (!contributes) return null;
            foreach (var r in op.Requirements)
            {
                var key = (r.Object, r.Property);
                if (!view.ContainsKey(key)) return null;
                if (!before.TryGetValue(key, out var range)) range = (0, long.MaxValue);
                long min = Math.Max(range.Min, r.Min);
                long max = Math.Min(range.Max, r.Max);
                if (min > max) return null;
                before[key] = (min, max);
            }
            return before;
        }
    }
}
