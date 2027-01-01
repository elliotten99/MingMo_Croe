using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // Prefer a trial only if it keeps every distinction the other could
        // make. Counting predictions would favour irrelevant extra labels.
        static bool Preserves(Probe candidate, Probe other)
        {
            if (!other.Discriminates) return true;
            if (!candidate.Discriminates || candidate.Motion != other.Motion ||
                candidate.Before != other.Before || candidate.Predicted != other.Predicted) return false;
            // The new outcome partition must refine the old one. If two
            // explanations now predict the same reading, they must have
            // agreed before. Unknown readings cannot separate any pair.
            var readings = candidate.Hypotheses.Where(h => h.Viable)
                .ToDictionary(h => (h.Feature, h.Value, h.Alternative), h => h.Prediction);
            var groups = new Dictionary<long, long>();
            foreach (var h in other.Hypotheses.Where(h => h.Viable && h.Prediction.HasValue))
            {
                if (!readings.TryGetValue((h.Feature, h.Value, h.Alternative), out long? reading) ||
                    !reading.HasValue) return false;
                if (groups.TryGetValue(reading.Value, out long old) && old != h.Prediction.Value) return false;
                groups[reading.Value] = h.Prediction.Value;
            }
            return true;
        }

        Proposal SelectTrial(List<Proposal> options)
        {
            bool Prefer(Proposal a, Proposal b)
            {
                var x = a.Concerns[0];
                var y = b.Concerns[0];
                bool same = x.Key == y.Key;
                if (!same && (x.FromProvision || y.FromProvision || x.Effect != y.Effect ||
                    x.Range != y.Range || x.Property != y.Property || a.Probe.Motion != b.Probe.Motion ||
                    a.Probe.Before != b.Probe.Before || a.Probe.Predicted != b.Probe.Predicted ||
                    closes.GetValueOrDefault((x.Object, x.Property), long.MaxValue) !=
                    closes.GetValueOrDefault((y.Object, y.Property), long.MaxValue))) return false;
                if (!Preserves(a.Probe, b.Probe)) return false;
                long timeA = a.Step.Seconds - Credit(a.Step.Id), timeB = b.Step.Seconds - Credit(b.Step.Id);
                if (timeA > timeB) return false;
                bool cheaper = timeA < timeB;
                // Compare like local inputs on their respective subjects.
                // A separate store remains tied to its actual holder.
                Dictionary<(long, string), long> Expenses(Proposal p) => p.Step.Changes
                    .Where(c => c.Delta < 0 && (c.Object, c.Property) != (p.Probe.Object, p.Probe.Property))
                    .ToDictionary(c => (c.Object == p.Probe.Object ? 0L : c.Object, c.Property), c => -c.Delta);
                var first = Expenses(a);
                var second = Expenses(b);
                foreach (var key in first.Keys.Union(second.Keys))
                {
                    long u = first.GetValueOrDefault(key), v = second.GetValueOrDefault(key);
                    if (u > v) return false;
                    cheaper |= u < v;
                }
                return !Preserves(b.Probe, a.Probe) || same && cheaper;
            }
            return options.SingleOrDefault(a => options.All(b => a == b || Prefer(a, b)));
        }
    }
}
