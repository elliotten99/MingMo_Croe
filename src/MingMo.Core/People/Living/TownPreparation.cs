using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    public sealed partial class TownAudit
    {
        // Direct edges between completed receipts. Follow them back through
        // intermediate work to distinguish the finisher from the preparers.
        public IReadOnlyList<long> PreparedBy(long attempt) =>
            town.Dependencies.TryGetValue(attempt, out var inputs) ? inputs.ToArray() : Array.Empty<long>();

        public PracticeJudgment Judgment(long person, string motion, string property, string effect = null) =>
            town.Person(person).Mind.Judgment(motion, property, effect);
    }

    // A requirement concerns a level, not a particular unit of fungible
    // stock. Keep the changes that established that level. Undoing progress
    // removes the crossed levels, and a fresh measurement has no author.
    internal sealed class Preparation
    {
        sealed class Level
        {
            internal long Current;
            // The lower and upper bounds can have different authors.
            // Raising from one to three, then trimming back to two, leaves
            // both the raiser and the trimmer relevant to an exact fit.
            internal readonly Stack<(long Before, long Attempt)> Raised = new Stack<(long, long)>();
            internal readonly Stack<(long Before, long Attempt)> Lowered = new Stack<(long, long)>();

            internal void Read(long after, long source)
            {
                if (after == Current) return;
                if (source == 0)
                {
                    Raised.Clear();
                    Lowered.Clear();
                }
                else if (after > Current)
                {
                    while (Lowered.Count > 0 && Lowered.Peek().Before <= after) Lowered.Pop();
                    Raised.Push((Current, source));
                }
                else
                {
                    while (Raised.Count > 0 && Raised.Peek().Before >= after) Raised.Pop();
                    Lowered.Push((Current, source));
                }
                Current = after;
            }
        }

        readonly Dictionary<(long, string), Level> levels = new Dictionary<(long, string), Level>();

        internal void Read((long, string) key, long amount, long source = 0)
        {
            if (!levels.TryGetValue(key, out var item))
                levels.Add(key, new Level { Current = amount });
            else item.Read(amount, source);
        }

        internal HashSet<long> Inputs(Operation step, IReadOnlyList<Aim> aims, bool imitation = false)
        {
            var sources = new HashSet<long>();
            void Need((long, string) key, long min, long max)
            {
                if (!levels.TryGetValue(key, out var level) || level.Current < min || level.Current > max) return;
                if (min != 0)
                    foreach (var change in level.Raised)
                        if (change.Before < min) sources.Add(change.Attempt);
                if (max != long.MaxValue)
                    foreach (var change in level.Lowered)
                        if (change.Before > max) sources.Add(change.Attempt);
            }
            foreach (var r in step.Requirements)
            {
                if (imitation && r.Min == r.Max && step.Changes.Any(c =>
                    c.Object == r.Object && c.Property == r.Property)) continue;
                Need((r.Object, r.Property), r.Min, r.Max);
            }
            foreach (var c in step.Changes)
            {
                var key = (c.Object, c.Property);
                if (c.Delta < 0) Need(key, -c.Delta, long.MaxValue);
                else Need(key, 0, long.MaxValue - c.Delta);
                // Two people can also contribute successive increments
                // to one result without using a separate intermediate.
                foreach (var goal in aims)
                {
                    if (key != (goal.Object, goal.Property)) continue;
                    if (c.Delta > 0 && goal.Range.Min > c.Delta)
                        Need(key, goal.Range.Min - c.Delta, long.MaxValue);
                    if (c.Delta < 0 && goal.Range.Max < long.MaxValue + c.Delta)
                        Need(key, 0, goal.Range.Max - c.Delta);
                }
            }
            return sources;
        }
    }

    internal sealed partial class Town
    {
        readonly Preparation physical = new Preparation();
        internal readonly Dictionary<long, long[]> Dependencies = new Dictionary<long, long[]>();

        void TracePreparation(Work work)
        {
            var actor = people[work.Actor];
            var goals = actor.Mind.ExpectedEffects(work.Proposal);
            var prior = physical.Inputs(work.Rule, goals);
            if (prior.Count != 0) Dependencies.Add(work.Id, prior.OrderBy(id => id).ToArray());
            // Never pass the physical recipe or its dependency graph to a
            // resident. A bystander can notice only a change on a watched
            // object. Their own account of the recipe may omit that input.
            work.HelpNoticed = actor.Readings.Inputs(work.Proposal.Step, goals,
                actor.Mind.RepeatingObservation(work.Proposal))
                .Any(id => Results[id].Actor != actor.Id);
        }
    }
}
