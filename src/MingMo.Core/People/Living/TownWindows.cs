using System;
using System.Collections.Generic;
using System.Linq;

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

    public sealed partial class TownOpening
    {
        internal readonly Dictionary<long, CompletionWindow> Windows = new Dictionary<long, CompletionWindow>();
        internal readonly List<(long At, long Person, long Window)> Inspections =
            new List<(long, long, long)>();

        public void Track(CompletionWindow window) => Windows.Add(window.Id, window);
        public void InspectWindow(long at, long person, long window) => Inspections.Add((at, person, window));
    }

    public sealed partial class TownAudit
    {
        public IReadOnlyList<WindowRecord> ClosedWindows => town.ClosedWindows.Values.ToArray();
    }

    internal sealed partial class Town
    {
        internal readonly Dictionary<long, WindowRecord> ClosedWindows = new Dictionary<long, WindowRecord>();
        readonly Dictionary<long, long> timely = new Dictionary<long, long>();
        readonly Dictionary<(long Actor, long Operation), HashSet<CompletionWindow>> windows =
            new Dictionary<(long, long), HashSet<CompletionWindow>>();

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
                var person = people[visit.Person];
                InspectAt(visit.At, () =>
                {
                    if (person.Away || person.Blind || person.Body?.Alive == false || person.Place != sites[w.Object] ||
                        !ClosedWindows.TryGetValue(w.Id, out var outcome)) return;
                    // A local reading of the posted outcome reveals no unseen deadline or claim.
                    var entry = FormattableString.Invariant($"window/{w.Id}=") + (outcome.Lost ? "lost" : "met");
                    if (!person.Seen.Contains(entry)) person.Seen.Add(entry);
                });
            }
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
