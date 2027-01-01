using System;
using System.Collections.Generic;
using System.Linq;
using Quantities = System.Collections.Generic.Dictionary<(long Object, string Property), long>;
using Bounds = System.Collections.Generic.Dictionary<(long Object, string Property), (long Min, long Max)>;

namespace MingMo.People.Agency.Living
{
    // Property keys carry the measured unit. Normalize the bounds once
    // on that property's non-negative integer scale, without rounding.
    public readonly struct QuantityRange : IEquatable<QuantityRange>
    {
        public long Min { get; }
        public long Max { get; }

        public QuantityRange(long? lower, long? upper, bool includeLower = true, bool includeUpper = true)
        {
            if (lower < 0 || upper < 0 || !includeLower && lower == long.MaxValue ||
                !includeUpper && upper == 0) throw new ArgumentOutOfRangeException();
            Min = lower.HasValue ? lower.Value + (includeLower ? 0 : 1) : 0;
            Max = upper.HasValue ? upper.Value - (includeUpper ? 0 : 1) : long.MaxValue;
            if (Min > Max) throw new ArgumentException("Empty range of discrete quantities");
        }

        public bool Contains(long amount) => Min <= amount && amount <= Max;
        public bool Equals(QuantityRange other) => Min == other.Min && Max == other.Max;
        public override bool Equals(object obj) => obj is QuantityRange other && Equals(other);
        public override int GetHashCode() => (Min, Max).GetHashCode();
        public static bool operator ==(QuantityRange a, QuantityRange b) => a.Equals(b);
        public static bool operator !=(QuantityRange a, QuantityRange b) => !a.Equals(b);
    }

    public sealed class Aim
    {
        internal Aim(long obj, string property, long target, string effect, bool minimum = false)
            : this(obj, property, new QuantityRange(target, minimum ? (long?)null : target), effect)
        {
            FromProvision = minimum;
        }

        internal Aim(long obj, string property, QuantityRange range, string effect)
        {
            Object = obj;
            Property = property;
            Range = range;
            Effect = effect;
        }

        public long Object { get; }
        public string Property { get; }
        public long Target => Range.Min;
        public bool Minimum => FromProvision || Range.Max == long.MaxValue && Range.Min != Range.Max;
        public QuantityRange Range { get; }
        public (long From, long Until)? Period { get; internal set; }
        internal bool FromProvision { get; }
        internal bool Undertaken { get; set; }
        internal Compensation Payment { get; set; }
        internal (long Object, string Property, string Effect, QuantityRange Range, (long, long)? Period) Key =>
            (Object, Property, Effect, Range, Period);
        public bool Reached(long amount) => Range.Contains(amount);
        public string Effect { get; }
    }

    // A learned operation binds each condition and change to its own local object.
    // Ability to propose it is independent of permission to carry it out.
    public sealed partial class Operation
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

        // This particular change is temporary. The world and the observer
        // can each have their own version of the operation and its duration.
        private Dictionary<(long, string), long> durations;

        public Operation Lasts(long obj, string property, long seconds)
        {
            if (frozen) throw new InvalidOperationException("Learned operation is immutable");
            if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (!changes.Any(c => c.Object == obj && c.Property == property))
                throw new ArgumentException("A duration must refer to a change of this operation");
            if (spent != null && spent.Contains((obj, property))) throw new ArgumentException("A spent seal cannot expire");
            (durations ??= new Dictionary<(long, string), long>()).Add(Key(obj, property), seconds);
            return this;
        }

        internal bool HasDurations => durations != null;

        public long? Lifetime(long obj, string property) =>
            durations != null && durations.TryGetValue((obj, property), out long seconds) ? seconds : (long?)null;

        // One-use state belongs to the concrete object. Both the actor and
        // the world can check it; a new attempt id cannot restore the seal.
        private HashSet<(long, string)> spent;
        public Operation UseOnce(long obj, string unused)
        {
            Require(obj, unused, 1, 1).Change(obj, unused, -1);
            (spent ??= new HashSet<(long, string)>()).Add((obj, unused));
            return this;
        }

        public Operation Snapshot()
        {
            var copy = new Operation(Id, Name, Seconds) { frozen = true };
            copy.requirements.AddRange(requirements);
            copy.changes.AddRange(changes);
            if (spent != null) copy.spent = new HashSet<(long, string)>(spent);
            if (durations != null) copy.durations = new Dictionary<(long, string), long>(durations);
            return copy;
        }
    }

    public sealed class Route
    {
        internal Route(IEnumerable<Operation> steps, long seconds)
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
    public sealed partial class Methods
    {
        private readonly Quantities view = new Quantities();
        private readonly HashSet<string> values = new HashSet<string>();
        private readonly HashSet<(string Effect, string Property, QuantityRange Range)> experiences =
            new HashSet<(string, string, QuantityRange)>();
        private readonly Dictionary<long, Operation> learned = new Dictionary<long, Operation>();

        public void See(long obj, string property, long amount)
        {
            if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            view[Operation.Key(obj, property)] = amount;
        }

        public void Hide(long obj, string property) => view.Remove(Operation.Key(obj, property));
        public void Value(string effect) => values.Add(Operation.Text(effect));

        public void Experience(string effect, string property, long amount) =>
            Experience(effect, property, new QuantityRange(amount, amount));

        public void Experience(string effect, string property, QuantityRange range) =>
            experiences.Add((Operation.Text(effect), Operation.Text(property), range));

        // A measured fit or ratio describes one binding of the current view.
        // Its delta needs a new measurement before a further application.
        private readonly HashSet<long> measured = new HashSet<long>();
        public void Learn(Operation op)
        {
            measured.Remove(op.Id);
            learned[op.Id] = op.Snapshot();
        }

        internal void LearnMeasured(Operation op)
        {
            Learn(op);
            measured.Add(op.Id);
        }

        public void Forget(long id)
        {
            measured.Remove(id);
            learned.Remove(id);
        }

        internal IEnumerable<Operation> Repeatable => learned.Values.Where(op => !measured.Contains(op.Id));

        public IReadOnlyList<Aim> Concerns() => Concerns(null);
        internal IReadOnlyList<Aim> Concerns(IReadOnlyDictionary<(long, string), long> expiring) =>
            (from benefit in experiences
             where values.Contains(benefit.Effect)
             from seen in view
             where seen.Key.Property == benefit.Property && (!benefit.Range.Contains(seen.Value) ||
                 expiring != null && expiring.ContainsKey(seen.Key))
             select new Aim(seen.Key.Object, benefit.Property, benefit.Range, benefit.Effect)).ToArray();

        private sealed class Visit
        {
            internal Bounds Needs;
            internal Visit Earlier;
            internal Visit OutsideRun;
            internal ((long, string) Key, long Gap) Cause;
        }

        // Compare the outstanding conditions on this branch with an earlier
        // use of the very same operation. Exchanging two empty vessels and
        // returning to the same or greater deficits makes no progress.
        private bool Closer(Bounds previous, Bounds current)
        {
            foreach (var pair in previous)
            {
                long seen = view[pair.Key];
                var old = pair.Value;
                if (!current.TryGetValue(pair.Key, out var next)) next = (0L, long.MaxValue);
                // An already met requirement can loosen. That may permit
                // a preparation that spends the original stock elsewhere.
                if (old.Min <= seen && seen <= old.Max)
                {
                    if (next.Min <= seen && seen <= next.Max &&
                        (next.Min < old.Min || next.Max > old.Max)) return true;
                    continue;
                }
                if (seen < old.Min ? next.Min < old.Min : next.Max > old.Max) return true;
            }
            return false;
        }

        // Regress every requirement and side effect per occurrence. Each
        // branch remembers its own earlier uses. The explicit stack also
        // handles long runs of a small repeated movement.
        public IReadOnlyList<Route> Plans(Aim aim, long availableSeconds) =>
            Plans(aim, availableSeconds, false);

        // An accepted favour belongs to this deliberation. It cannot be
        // transferred to someone else by reusing the proposed aim.
        internal IReadOnlyList<Route> Plans(Aim aim, long availableSeconds, bool undertaken)
        {
            if (availableSeconds < 0) throw new ArgumentOutOfRangeException(nameof(availableSeconds));
            var routes = new List<Route>();
            if (aim == null || (!values.Contains(aim.Effect) && !undertaken) ||
                (!aim.FromProvision && !experiences.Contains((aim.Effect, aim.Property, aim.Range))) ||
                !view.TryGetValue((aim.Object, aim.Property), out long current) ||
                aim.Reached(current) || availableSeconds == 0) return routes;

            var operations = learned.Values.ToArray();
            var steps = new Stack<(Operation Step, Bounds After)>();
            var uses = new Dictionary<long, Stack<Visit>>();
            var pending = new Stack<(Bounds Needs, long Left, int Index)>();
            var goal = new Bounds { [(aim.Object, aim.Property)] =
                (aim.Range.Min, aim.Range.Max) };
            pending.Push((goal, availableSeconds, 0));
            while (pending.Count > 0)
            {
                var (needs, left, index) = pending.Pop();
                if (index == 0 && needs.All(n => view[n.Key] >= n.Value.Min && view[n.Key] <= n.Value.Max))
                {
                    if (!CanSkipWork(steps))
                        routes.Add(new Route(steps.Select(s => s.Step), availableSeconds - left));
                    index = operations.Length;
                }
                if (index == operations.Length)
                {
                    if (steps.Count != 0) uses[steps.Pop().Step.Id].Pop();
                    continue;
                }
                pending.Push((needs, left, index + 1));
                var op = operations[index];
                if (op.Seconds > left) continue;
                if (!uses.TryGetValue(op.Id, out var usesHere))
                    uses.Add(op.Id, usesHere = new Stack<Visit>());
                var prior = usesHere.Count == 0 ? null : usesHere.Peek();
                var before = Before(op, needs, out var cause);
                if (before == null) continue;
                if (prior != null)
                {
                    // Testing just the latest visit misses longer exchange
                    // cycles. Keep incomparable observations on this branch.
                    if (measured.Contains(op.Id)) continue;
                    var test = prior;
                    while (test != null)
                    {
                        // Along a run that shrinks the same gap, every
                        // earlier use in that run had a larger gap too.
                        if (test.Cause.Key == cause.Key && test.Cause.Gap > cause.Gap)
                            test = test.OutsideRun;
                        else if (Closer(test.Needs, needs)) test = test.Earlier;
                        else break;
                    }
                    if (test != null) continue;
                }
                var outsideRun = prior != null && prior.Cause.Key == cause.Key && prior.Cause.Gap > cause.Gap
                    ? prior.OutsideRun : prior;
                usesHere.Push(new Visit { Needs = needs, Earlier = prior, Cause = cause, OutsideRun = outsideRun });
                steps.Push((op, needs));
                pending.Push((before, left - op.Seconds, 0));
            }
            return routes;
        }

        // Each After describes every condition for the remaining steps.
        // If an earlier state already admits that suffix, the intervening
        // work can be omitted, even when it spans several different moves.
        private bool CanSkipWork(Stack<(Operation Step, Bounds After)> steps)
        {
            if (steps.Count < 2) return false;
            var history = new List<Quantities>();
            var current = new Quantities();
            var span = new Bounds();
            long At(Quantities state, (long, string) key) =>
                state.TryGetValue(key, out long value) ? value : view[key];

            foreach (var (step, after) in steps)
            {
                history.Add(current);
                // Bound the prior states first. This avoids scanning a long
                // history on every pour while the water is steadily rising.
                // Only one complete state can actually justify a shortcut.
                bool possible = true;
                foreach (var pair in after)
                {
                    if (!span.TryGetValue(pair.Key, out var range)) range = (view[pair.Key], view[pair.Key]);
                    if (range.Max < pair.Value.Min || range.Min > pair.Value.Max)
                    {
                        possible = false;
                        break;
                    }
                }
                if (possible && history.Any(state => after.All(pair =>
                {
                    long amount = At(state, pair.Key);
                    return amount >= pair.Value.Min && amount <= pair.Value.Max;
                }))) return true;

                current = new Quantities(current);
                foreach (var c in step.Changes)
                {
                    var key = (c.Object, c.Property);
                    long amount = checked(At(current, key) + c.Delta);
                    current[key] = amount;
                    if (!span.TryGetValue(key, out var range)) range = (view[key], view[key]);
                    span[key] = (Math.Min(amount, range.Min), Math.Max(amount, range.Max));
                }
            }
            return false;
        }

        private static long Gap(long seen, (long Min, long Max) bound, long delta)
        {
            return Math.Max(0L, delta > 0 ? bound.Min - seen : seen - bound.Max);
        }

        // Number of uses needed if this operation alone closes the gap.
        // It is a relevance check. Every use must still satisfy Before.
        private long UsesToCloseGap(Operation source, Bounds needs)
        {
            long count = 0;
            foreach (var change in source.Changes)
            {
                var key = (change.Object, change.Property);
                if (!needs.TryGetValue(key, out var target)) continue;
                long gap = Gap(view[key], target, change.Delta);
                if (gap > 0) count = Math.Max(count, 1 + (gap - 1) / Math.Abs(change.Delta));
            }
            return count;
        }

        // A step that closes one gap can consume the stock or free space
        // needed by a later step. The first refill or clearing may therefore
        // matter even when the container is ready right now.
        private bool CanRestoreCondition(Operation op, Bounds needs)
        {
            foreach (var reset in op.Changes)
            {
                var key = (reset.Object, reset.Property);
                if (!needs.TryGetValue(key, out var bound)) continue;
                long seen = view[key];
                // Only the bound in the direction of consumption matters
                // here. Earlier steps can cross the other bound on the way.
                long room = reset.Delta > 0 ? seen - bound.Min : bound.Max - seen;
                foreach (var source in learned.Values)
                foreach (var cost in source.Changes)
                {
                    if ((cost.Object, cost.Property) != key || (cost.Delta > 0) == (reset.Delta > 0))
                        continue;
                    // Different preparations can draw on the same reserve.
                    // This upper bound may include alternative sources. It
                    // only admits a search branch, never a plan on its own.
                    long amount = Math.Abs(cost.Delta);
                    long uses = UsesToCloseGap(source, needs);
                    if (uses > room / amount) return true;
                    room -= uses * amount;
                }
            }
            return false;
        }

        private Bounds Before(Operation op, Bounds needs, out ((long, string) Key, long Gap) cause)
        {
            cause = default;
            var before = new Bounds(needs);
            bool contributes = false;
            foreach (var c in op.Changes)
            {
                var key = (c.Object, c.Property);
                if (!view.TryGetValue(key, out long seen)) return null;
                if (!needs.TryGetValue(key, out var range)) range = (0, long.MaxValue);
                else if (!contributes)
                {
                    long gap = Gap(seen, range, c.Delta);
                    if (gap > 0)
                    {
                        cause = (key, gap);
                        contributes = true;
                    }
                }

                // Intersect the possible result with representable quantities
                // before subtracting the signed change. Unknown never means zero.
                long min = Math.Max(range.Min, c.Delta);
                long max = Math.Min(range.Max, checked(long.MaxValue + Math.Min(0L, c.Delta)));
                if (min > max) return null;
                before[key] = (checked(min - c.Delta), checked(max - c.Delta));
            }
            if (!contributes && !CanRestoreCondition(op, needs)) return null;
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
