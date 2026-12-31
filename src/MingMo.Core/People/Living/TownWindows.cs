using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    // World-side cut. A person's own estimate is supplied separately to Background.
    public sealed class CompletionWindow
    {
        public long Id { get; }
        public long Actor { get; }
        public long Operation { get; }
        public long Object { get; }
        public string Property { get; }
        public long Target { get; }
        public long From { get; }
        public long Until { get; }
        public bool StillRequired { get; }

        public CompletionWindow(long id, long actor, long operation, long obj, string property,
            long target, long until, bool stillRequired = false, long from = 0)
        {
            if (id <= 0 || actor <= 0 || operation <= 0 || obj <= 0 || from < 0 || until <= from || target < 0 || string.IsNullOrWhiteSpace(property))
                throw new ArgumentException("Invalid window");
            Id = id;
            Actor = actor;
            Operation = operation;
            Object = obj;
            Property = property;
            Target = target;
            From = from;
            Until = until;
            StillRequired = stillRequired;
        }
    }

    public sealed class WindowRecord
    {
        public long Id { get; }
        public long At { get; }
        public long? Attempt { get; }
        public bool Lost { get; }
        internal WindowRecord(CompletionWindow window, long? attempt, long actual)
        {
            Id = window.Id;
            At = window.Until;
            Attempt = attempt;
            Lost = !attempt.HasValue || (window.StillRequired && actual != window.Target);
        }
    }

    // A physical requirement has no designated actor or method. Equal endpoints
    // ask for the settled value at that second, otherwise require [From, Until).
    public sealed class ConditionWindow
    {
        public long Id { get; }
        public long Object { get; }
        public string Property { get; }
        public QuantityRange Range { get; }
        public long From { get; }
        public long Until { get; }

        public ConditionWindow(long id, long obj, string property, long target, long from, long until)
            : this(id, obj, property, new QuantityRange(target, target), from, until) { }

        public ConditionWindow(long id, long obj, string property, QuantityRange range, long from, long until)
        {
            if (id <= 0 || obj <= 0 || string.IsNullOrWhiteSpace(property) ||
                from < 0 || until < from) throw new ArgumentException("Invalid condition");
            Id = id;
            Object = obj;
            Property = property;
            Range = range;
            From = from;
            Until = until;
        }
    }

    public sealed class ConditionRecord
    {
        public long Id { get; }
        public long At { get; }
        public long? FirstUnmetAt { get; }
        public bool Lost => FirstUnmetAt.HasValue;

        internal ConditionRecord(ConditionWindow window, long? firstUnmetAt)
        {
            Id = window.Id;
            At = window.Until;
            FirstUnmetAt = firstUnmetAt;
        }
    }

    public sealed partial class TownOpening
    {
        internal readonly Dictionary<long, CompletionWindow> Windows = new Dictionary<long, CompletionWindow>();
        internal readonly List<(long At, long Person, long Window)> Inspections =
            new List<(long, long, long)>();

        public void Track(CompletionWindow window) => Windows.Add(window.Id, window);
        public void InspectWindow(long at, long person, long window) => Inspections.Add((at, person, window));

        internal readonly Dictionary<long, ConditionWindow> Conditions = new Dictionary<long, ConditionWindow>();
        internal readonly List<(long At, long Person, long Condition)> ConditionInspections =
            new List<(long, long, long)>();

        public void Track(ConditionWindow window) => Conditions.Add(window.Id, window);
        public void InspectCondition(long at, long person, long condition) =>
            ConditionInspections.Add((at, person, condition));
    }

    public sealed partial class TownAudit
    {
        public IReadOnlyList<WindowRecord> ClosedWindows => town.ClosedWindows.Values.ToArray();
        public IReadOnlyList<ConditionRecord> ClosedConditions => town.ClosedConditions.Values.ToArray();
    }

    internal sealed partial class Town
    {
        internal readonly Dictionary<long, WindowRecord> ClosedWindows = new Dictionary<long, WindowRecord>();
        readonly Dictionary<long, long> timely = new Dictionary<long, long>();
        readonly Dictionary<(long Actor, long Operation), HashSet<CompletionWindow>> windows =
            new Dictionary<(long, long), HashSet<CompletionWindow>>();
        internal readonly Dictionary<long, ConditionRecord> ClosedConditions = new Dictionary<long, ConditionRecord>();
        readonly Dictionary<(long Object, string Property), HashSet<ConditionWindow>> activeConditions =
            new Dictionary<(long, string), HashSet<ConditionWindow>>();
        readonly HashSet<(long Object, string Property)> changedConditions = new HashSet<(long, string)>();
        readonly Dictionary<long, long> firstUnmet = new Dictionary<long, long>();
        readonly List<ConditionWindow> closingConditions = new List<ConditionWindow>();

        void RegisterWindows(TownOpening input)
        {
            foreach (var w in input.Windows.Values)
            {
                if (!people.ContainsKey(w.Actor) || !Quantities.ContainsKey((w.Object, w.Property)) ||
                    !(rules.ContainsKey(w.Operation) || patterns.ContainsKey(w.Operation)))
                    throw new ArgumentException("Unknown window participant or effect");
                var key = (w.Actor, w.Operation);
                if (!windows.TryGetValue(key, out var active))
                    windows.Add(key, active = new HashSet<CompletionWindow>());
                active.Add(w);
                // Publish has posted all completions through this second.
                // A closing-state requirement also sees changes arriving at the cut.
                Schedule(w.Until, () =>
                {
                    active.Remove(w);
                    long? attempt = timely.TryGetValue(w.Id, out var id) ? id : (long?)null;
                    ClosedWindows.Add(w.Id, new WindowRecord(w, attempt, Quantities[(w.Object, w.Property)]));
                    timely.Remove(w.Id);
                });
            }
            foreach (var visit in input.Inspections)
            {
                var w = input.Windows[visit.Window];
                InspectOutcome(visit.At, visit.Person, w.Object, FormattableString.Invariant($"window/{w.Id}="),
                    () => ClosedWindows.TryGetValue(w.Id, out var outcome) ? outcome.Lost : (bool?)null);
            }
            foreach (var w in input.Conditions.Values)
            {
                var key = (w.Object, w.Property);
                if (!Quantities.ContainsKey(key)) throw new ArgumentException("Unknown condition property");
                Schedule(w.From, () =>
                {
                    if (!activeConditions.TryGetValue(key, out var active))
                        activeConditions.Add(key, active = new HashSet<ConditionWindow>());
                    active.Add(w);
                    changedConditions.Add(key);
                });
                Schedule(w.Until, () => closingConditions.Add(w));
            }
            foreach (var visit in input.ConditionInspections)
            {
                var w = input.Conditions[visit.Condition];
                InspectOutcome(visit.At, visit.Person, w.Object, FormattableString.Invariant($"condition/{w.Id}="),
                    () => ClosedConditions.TryGetValue(w.Id, out var outcome) ? outcome.Lost : (bool?)null);
            }
        }

        void InspectOutcome(long at, long personId, long obj, string prefix, Func<bool?> read)
        {
            var person = people[personId];
            InspectAt(at, () =>
            {
                if (person.Away || person.Blind || person.Body?.Alive == false || person.Place != sites[obj] ||
                    !(read() is bool lost)) return;
                // Local inspection reveals the posted outcome only.
                var entry = prefix + (lost ? "lost" : "met");
                if (!person.Seen.Contains(entry)) person.Seen.Add(entry);
            });
        }

        void ConditionChanged(long obj, string property)
        {
            var key = (obj, property);
            if (activeConditions.ContainsKey(key)) changedConditions.Add(key);
        }

        // Quantities are constant between writes. Sample opening and changed
        // properties only, after all writes at this World second have settled.
        void SampleConditions(long now)
        {
            foreach (var key in changedConditions)
            {
                long actual = Quantities[key];
                foreach (var w in activeConditions[key])
                    if ((now < w.Until || w.From == w.Until) && !w.Range.Contains(actual))
                        firstUnmet.TryAdd(w.Id, now);
            }
            changedConditions.Clear();
            foreach (var w in closingConditions)
            {
                var key = (w.Object, w.Property);
                var active = activeConditions[key];
                active.Remove(w);
                if (active.Count == 0) activeConditions.Remove(key);
                long? missed = firstUnmet.TryGetValue(w.Id, out var at) ? at : (long?)null;
                ClosedConditions.Add(w.Id, new ConditionRecord(w, missed));
                firstUnmet.Remove(w.Id);
            }
            closingConditions.Clear();
        }

        WorkReceipt RecordCompletion(WorkReceipt receipt)
        {
            if ((receipt.Outcome == Result.Done || receipt.Outcome == Result.UnauthorizedUse) &&
                windows.TryGetValue((receipt.Actor, receipt.Operation), out var active))
                foreach (var w in active)
                    // A past effect cannot satisfy the next interval. A
                    // completion on their common boundary belongs to the
                    // interval that just ended.
                    if (w.From < receipt.Until && receipt.Until <= w.Until &&
                        receipt.Changes.Any(c => c.Object == w.Object &&
                        c.Property == w.Property && c.After == w.Target && c.Before != c.After))
                        timely.TryAdd(w.Id, receipt.Attempt);
            return receipt;
        }
    }
}
