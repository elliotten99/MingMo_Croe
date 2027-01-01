using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    internal sealed partial class Town
    {
        // A visible difference that another event could account for is
        // not a clean demonstration, including a simultaneous expiry.
        void MarkInterference(long obj, string property)
        {
            foreach (var work in people.Values.Select(p => p.Work).Concat(completed))
            {
                if (work == null) continue;
                if (work.Rule.Changes.Any(c => c.Object == obj && c.Property == property) ||
                    work.Rule.Requirements.Any(r => r.Object == obj && r.Property == property) ||
                    work.Proposal.Probe is Probe probe && probe.Object == obj && probe.Property == property)
                    work.Replaced = true;
                else if (work.Openings != null)
                    foreach (var reading in work.Openings.Values) reading.Remove((obj, property));
            }
        }

        // The actor has chosen a movement and participants, not a physical
        // outcome. A missing or ambiguous realization still costs the attempt.
        Process TestMotion(Inhabitant actor, Proposal intent, out bool fits)
        {
            var probe = intent.Probe;
            var selected = intent.Step.Changes.Select(c => c.Object)
                .Concat(intent.Step.Requirements.Select(r => r.Object)).ToHashSet();
            var actual = new AffordanceView();
            foreach (var q in Quantities)
                if (selected.Contains(q.Key.Object)) actual.Observe(q.Key.Object, q.Key.Property, q.Value);
            foreach (var pair in contacts)
                if (selected.Contains(pair.Key.A) && selected.Contains(pair.Key.B))
                    actual.Touch(pair.Key.A, pair.Key.B, pair.Value);

            IEnumerable<Process> Applicable()
            {
                foreach (var entry in motions)
                {
                    if (entry.Value != probe.Motion) continue;
                    if (rules.TryGetValue(entry.Key, out var concrete))
                    {
                        var rule = concrete.Rule;
                        if (concrete.Site != actor.Place || !Holds(rule)) continue;
                        var parts = rule.Changes.Select(c => c.Object)
                            .Concat(rule.Requirements.Select(r => r.Object));
                        if (selected.SetEquals(parts)) yield return concrete;
                        continue;
                    }
                    var generic = patterns[entry.Key];
                    if (generic.Site != actor.Place) continue;
                    long local = 0;
                    foreach (var binding in generic.Pattern.Expand(actual, _ => checked(++local)))
                    {
                        if (!selected.SetEquals(binding.Objects.Values)) continue;
                        var applied = generic.Pattern.Bind(actual, entry.Key, binding.Objects);
                        yield return new Process { Site = generic.Site, Authority = generic.Authority,
                            Rule = applied.Step };
                    }
                }
            }

            var candidates = Applicable().Take(2).ToArray();
            fits = candidates.Length == 1;
            if (fits) return candidates.Single();
            // This placeholder is always denied. No hypothetical deltas are
            // installed in the world, even on an interrupted or resumed try.
            return new Process { Site = actor.Place, Rule = new Operation(intent.Step.Id,
                probe.Motion, intent.Step.Seconds) };
        }

        void ObserveTest(Work work, Inhabitant actor, long now)
        {
            var probe = work.Proposal.Probe;
            if (probe != null)
            {
                // A trial can consume the input yet leave the tested property
                // untouched. Only a present observer can verify that result.
                if (actor.Body?.Alive != false && !actor.Blind && actor.Watched.Contains(probe.Object) &&
                    !work.Rule.Changes.Any(c => c.Object == probe.Object && c.Property == probe.Property) &&
                    Quantities.TryGetValue((probe.Object, probe.Property), out long amount))
                    Notice(actor, (probe.Object, probe.Property), amount, own: work.Replaced ? null : work.Proposal, at: now);
            }
            if (work.Openings != null && work.Openings.TryGetValue(actor, out var opening) &&
                !work.Replaced && actor.Body?.Alive != false && !actor.Blind && work.Began == work.From &&
                now - work.From == work.Rule.Seconds && work.Participants.All(actor.Watched.Contains) &&
                motions.TryGetValue(work.Kind, out var motion))
                actor.Mind.ObserveOwnMotion(work.Proposal, work.Id, motion, now - work.From, opening);
        }
    }
}
