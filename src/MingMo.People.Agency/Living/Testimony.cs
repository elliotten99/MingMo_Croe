using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed class Observation
    {
        public long SeenAt { get; }
        public long Amount { get; }

        internal Observation(long at, long amount)
        {
            SeenAt = at;
            Amount = amount;
        }

        internal string Words => FormattableString.Invariant(
            $"我在第{SeenAt / 86400 + 1}日{SeenAt / 3600 % 24:D2}时{SeenAt / 60 % 60:D2}分{SeenAt % 60:D2}秒亲眼见到的是{Amount}。");
    }

    public sealed partial class Listener
    {
        internal bool HeardPersonally(HearingRecord heard) =>
            memory.TryGetValue(heard.Id, out var local) && local == heard;
    }

    public sealed partial class Resident
    {
        // A remembered quantity may have been supplied by a story or by a
        // bodily sensation. Neither entitles its owner to claim eyewitness status.
        readonly Dictionary<(long Object, string Property), Observation> sights =
            new Dictionary<(long, string), Observation>();
        readonly Dictionary<(long Other, long Object, string Property), HearingRecord> reports =
            new Dictionary<(long, long, string), HearingRecord>();

        public void RecordSight(long at, long obj, string property, long amount)
        {
            if (at < 0 || amount < 0) throw new ArgumentOutOfRangeException();
            var key = Operation.Key(obj, property);
            if (sights.TryGetValue(key, out var prior) && prior.SeenAt > at) return;
            if (prior != null && prior.SeenAt < at)
            {
                if (prior.Amount != amount) changingInputs[key] = at;
                else changingInputs.Remove(key);
            }
            sights[key] = new Observation(at, amount);
        }

        public Utterance Report(long id, long to, long now, long obj, string property, long? reference = null)
        {
            if (id <= 0 || to <= 0 || to == Person || reference <= 0 || reference == id ||
                !sights.TryGetValue((obj, property), out var sight) || sight.SeenAt > now ||
                !(Language.Description(obj) is string name)) return null;
            return new Utterance(sight, id, Person, to, now, Saying.Report, obj, name, property,
                reference: reference);
        }

        // Preserve each witness's account independently. A recent retelling
        // of an old observation cannot override a more recent inspection.
        public bool HearObservation(HearingRecord heard)
        {
            if (heard?.Observation == null || heard.Kind != Saying.Report || !heard.Complete ||
                heard.ListenerId != Person || heard.Speaker == Person || !(heard.Target is long obj) ||
                !Language.HeardPersonally(heard)) return false;
            var key = (heard.Speaker, obj, heard.Action);
            if (reports.TryGetValue(key, out var prior) &&
                prior.Observation.SeenAt >= heard.Observation.SeenAt) return false;
            reports[key] = heard;
            return true;
        }

        public bool HasTimeToCheck(long now, long seconds) => now >= 0 && seconds > 0 &&
            free.Any(span => span.From <= now && seconds <= span.Until - now);

        // A rejected alternative must not divert time from the selected
        // work. Include preparations on the retained routes, not co-products.
        static HashSet<(long, string)> InputsFor(IEnumerable<Route> routes)
        {
            var inputs = new HashSet<(long, string)>();
            foreach (var route in routes)
                foreach (var step in route.Steps)
                {
                    foreach (var r in step.Requirements)
                        if (r.Min > 0 || r.Max < long.MaxValue) inputs.Add((r.Object, r.Property));
                    foreach (var c in step.Changes)
                        if (c.Delta < 0) inputs.Add((c.Object, c.Property));
                }
            return inputs;
        }

        public IReadOnlyList<(long Object, string Property)> Disputed(Proposal intent)
        {
            if (reports.Count == 0) return Array.Empty<(long, string)>();
            var disputed = new HashSet<(long Object, string Property)>();
            foreach (var heard in reports.Values)
            {
                var key = (heard.Target.Value, heard.Action);
                var report = heard.Observation;
                if (!seen.TryGetValue(key, out long old) || report.Amount == old ||
                    sights.TryGetValue(key, out var sight) && sight.SeenAt >= report.SeenAt) continue;
                bool relevant = intent.Step != null
                    ? intent.Concerns.Any(a => (a.Object, a.Property) == key) || intent.Inputs?.Contains(key) == true
                    : methods.CaresAboutChange(heard.Action, old, report.Amount) ||
                        methods.ConcernsUse(intent.Concerns, key);
                if (relevant) disputed.Add(key);
            }
            return disputed.OrderBy(k => k.Object).ThenBy(k => k.Property, StringComparer.Ordinal)
                .ToList().AsReadOnly();
        }
    }

    public sealed partial class Methods
    {
        internal bool CaresAboutChange(string property, long before, long after) =>
            experiences.Any(e => e.Property == property && values.Contains(e.Effect) &&
                e.Range.Contains(before) && !e.Range.Contains(after));

        // Follow only personally known inputs, including earlier preparations.
        // A co-product is not evidence that it is needed to perform the work.
        internal bool ConcernsUse(IReadOnlyList<Aim> concerns, (long, string) item)
        {
            var pending = new Queue<(long, string, bool)>();
            var visited = new HashSet<(long, string, bool)>();
            foreach (var aim in concerns)
            {
                var key = (aim.Object, aim.Property);
                if (view.TryGetValue(key, out long n) && !aim.Reached(n))
                    pending.Enqueue((aim.Object, aim.Property, n < aim.Range.Min));
            }
            while (pending.Count > 0)
            {
                var (obj, property, more) = pending.Dequeue();
                if ((obj, property) == item) return true;
                if (!visited.Add((obj, property, more))) continue;
                foreach (var op in Repeatable)
                {
                    if (!op.Changes.Any(c => c.Object == obj && c.Property == property &&
                        (c.Delta > 0) == more)) continue;
                    foreach (var r in op.Requirements)
                    {
                        // The result itself is not a new prerequisite. In
                        // particular, reducing a gap does not create a need
                        // for techniques that would make it larger.
                        if ((r.Object, r.Property) == (obj, property)) continue;
                        if (r.Min > 0) pending.Enqueue((r.Object, r.Property, true));
                        if (r.Max < long.MaxValue) pending.Enqueue((r.Object, r.Property, false));
                    }
                    foreach (var c in op.Changes)
                        if (c.Delta < 0 && (c.Object, c.Property) != (obj, property))
                            pending.Enqueue((c.Object, c.Property, true));
                }
            }
            return false;
        }
    }
}
