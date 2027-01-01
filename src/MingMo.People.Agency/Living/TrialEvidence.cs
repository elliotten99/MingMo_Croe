using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Probe
    {
        // Relative to the subject, a separate supply remains a separate
        // input. Neither the world handle nor this particular object is
        // the technique. Keep co-located expenditures together.
        internal string PracticeKey { get; private set; }
        internal void DescribePractice(Operation step)
        {
            string Number(long n) => n.ToString(CultureInfo.InvariantCulture);
            string Field(string s) => Number(s.Length) + ":" + s;
            var inputs = step.Changes.Where(c => c.Delta < 0 && (c.Object, c.Property) != (Object, Property))
                .GroupBy(c => c.Object).Select(group =>
                    (group.Key == Object ? "s" : "e") + Field(string.Concat(group
                        .OrderBy(c => c.Property, StringComparer.Ordinal)
                        .Select(c => Field(c.Property) + Number(c.Delta) + "/"))));
            PracticeKey = "practice/" + Field(Motion) + Field(Property) + Number(Before) + "/" +
                Number(Predicted) + "/" + string.Concat(inputs.OrderBy(s => s, StringComparer.Ordinal));
        }
    }

    public sealed partial class Resident
    {
        readonly object trialOwner = new object();

        // Each contrast already records the actual readings. Keep just one
        // copy of each conditional forecast for this question, never the
        // proposal, probe, or its growing witness and counterexample lists.
        readonly Dictionary<(string Motion, string Property, long Before, long Predicted),
            List<(IReadOnlyDictionary<string, long> Conditions, long Alternative)>> forecasts =
            new Dictionary<(string, string, long, long), List<(IReadOnlyDictionary<string, long>, long)>>();

        void RememberBranches(Probe probe)
        {
            var key = (probe.Motion, probe.Property, probe.Before, probe.Predicted);
            if (!forecasts.TryGetValue(key, out var branches))
                forecasts.Add(key, branches = new List<(IReadOnlyDictionary<string, long>, long)>());
            foreach (var h in probe.Hypotheses)
                if (!branches.Any(b => b.Alternative == h.Alternative && h.Matches(b.Conditions)))
                    branches.Add((h.Conditions, h.Alternative));
        }

        internal bool Tried(Proposal own, long source, out bool effective)
        {
            effective = false;
            if (own?.Probe == null || own.MotionOwner != trialOwner || own.MotionWitness != source ||
                !own.MotionEffective.HasValue) return false;
            effective = own.MotionEffective.Value;
            return true;
        }
    }
}
