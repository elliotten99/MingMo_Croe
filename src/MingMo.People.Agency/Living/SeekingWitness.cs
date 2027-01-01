using System;
using System.Collections.Generic;
using System.Linq;
using Bounds = System.Collections.Generic.Dictionary<(long Object, string Property), (long Min, long Max)>;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        readonly Dictionary<(long Other, long Object, string Property), long> askedAbout =
            new Dictionary<(long, long, string), long>();

        // The host supplies a person now encountered, never that person's
        // whereabouts in the past, current view, or ability to answer.
        public IReadOnlyList<(long Object, string Property)> QuestionsFor(long other, long now, Aim need)
        {
            if (other <= 0 || other == Person || need == null || !HasTimeToCheck(now, 3))
                return Array.Empty<(long, string)>();
            var questions = new List<(long Object, string Property)>();
            foreach (var key in methods.QuestionInputs(need, blocked))
            {
                if (Language.Description(key.Object) == null) continue;
                var topic = (other, key.Object, key.Property);
                if (!Language.WouldAsk(other, key.Property) && !reports.ContainsKey(topic)) continue;
                long lastLook = sights.TryGetValue(key, out var sight) ? sight.SeenAt : -1;
                if (lastLook >= now || askedAbout.TryGetValue(topic, out long asked) && lastLook <= asked)
                    continue;
                questions.Add(key);
            }
            return questions.OrderBy(q => q.Object).ThenBy(q => q.Property, StringComparer.Ordinal)
                .ToList().AsReadOnly();
        }

        // A report is not a fresh personal inspection. Its receipt cannot
        // reopen a question about the very same impression.
        public void RememberInquiry(Utterance own)
        {
            if (own == null || !own.Complete || own.Speaker != Person || own.Kind != Saying.Inquire ||
                own.At > long.MaxValue - own.Parts.Count) return;
            var topic = (own.To, own.Target, own.Action);
            long end = own.At + own.Parts.Count;
            if (!askedAbout.TryGetValue(topic, out long earlier) || earlier < end) askedAbout[topic] = end;
        }
    }

    public sealed partial class Methods
    {
        // Trace a concrete unsatisfied input through known preparations.
        // A missing measurement is for inspection, not an old impression.
        internal IEnumerable<(long Object, string Property)> QuestionInputs(Aim need,
            IReadOnlyDictionary<long, Operation> blocked)
        {
            var target = (need.Object, need.Property);
            if (!view.TryGetValue(target, out long current) || need.Reached(current) ||
                !need.Undertaken && !values.Contains(need.Effect) ||
                !need.FromProvision && need.Payment == null &&
                !experiences.Contains((need.Effect, need.Property, need.Range))) yield break;

            var pending = new Queue<(long Object, string Property, long Min, long Max)>();
            var visited = new HashSet<(long, string, bool)>();
            var found = new HashSet<(long, string)>();
            pending.Enqueue((need.Object, need.Property, need.Range.Min, need.Range.Max));
            while (pending.Count != 0)
            {
                var (obj, property, min, max) = pending.Dequeue();
                var key = (obj, property);
                bool more = view[key] < min;
                if (!visited.Add((obj, property, more))) continue;
                var goal = new Bounds { [key] = (min, max) };
                foreach (var op in Repeatable)
                {
                    if (blocked.ContainsKey(op.Id) ||
                        !op.Changes.Any(c => (c.Object, c.Property) == key && (c.Delta > 0) == more)) continue;
                    var prior = Before(op, goal, out _);
                    if (prior == null) continue;
                    var gaps = prior.Where(p => view[p.Key] < p.Value.Min || view[p.Key] > p.Value.Max)
                        .Take(2).ToArray();
                    if (gaps.Length != 1 || gaps[0].Key == target || gaps[0].Key == key) continue;
                    var gap = gaps[0];
                    if (found.Add(gap.Key)) yield return gap.Key;
                    pending.Enqueue((gap.Key.Object, gap.Key.Property, gap.Value.Min, gap.Value.Max));
                }
            }
        }
    }
}
