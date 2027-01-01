using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    // A personal inference. Even "Alone" may reflect unnoticed help.
    public enum PracticeJudgment { Unknown, Observed, Assisted, Alone, Transferred, Failed }

    public sealed partial class Resident
    {
        sealed class PracticeEvidence
        {
            internal bool Saw;
            internal PracticeJudgment Result;
            internal long? FirstBefore;
            internal readonly Dictionary<string, long> Traits = new Dictionary<string, long>();

            // ResumeAt restores this very view. A local setback qualifies
            // one's judgment here without erasing successes elsewhere.
            internal readonly HashSet<object> Setbacks = new HashSet<object>();

            internal void Succeeded(object view, bool aided, long before, Contrast episode)
            {
                if (aided)
                {
                    if (!FirstBefore.HasValue) Result = PracticeJudgment.Assisted;
                    return;
                }

                Setbacks.Remove(view);
                // A new handle, day, place, or previously unseen trait does
                // not show that a condition actually changed. Compare only
                // readings known in two successful personal trials.
                FirstBefore ??= before;
                bool changed = FirstBefore != before;
                if (episode != null)
                    foreach (var reading in episode.Traits)
                    {
                        if (Traits.TryGetValue(reading.Key, out long prior))
                            changed |= prior != reading.Value;
                        else Traits.Add(reading.Key, reading.Value);
                    }
                if (Result != PracticeJudgment.Transferred)
                    Result = changed ? PracticeJudgment.Transferred : PracticeJudgment.Alone;
            }
        }

        readonly HashSet<long> aidedAttempts = new HashSet<long>();
        readonly Dictionary<(string Motion, string Property, string Effect), PracticeEvidence> practice =
            new Dictionary<(string, string, string), PracticeEvidence>();

        PracticeEvidence PracticeFor(string motion, string property, string effect)
        {
            var key = (motion, property, effect);
            if (!practice.TryGetValue(key, out var item)) practice.Add(key, item = new PracticeEvidence());
            return item;
        }

        public PracticeJudgment Judgment(string motion, string property, string effect = null)
        {
            PracticeEvidence item;
            if (effect == null)
            {
                var known = practice.Where(p => p.Key.Motion == motion && p.Key.Property == property)
                    .Take(2).ToArray();
                if (known.Length != 1) return PracticeJudgment.Unknown;
                item = known[0].Value;
            }
            else if (!practice.TryGetValue((motion, property, effect), out item))
                return PracticeJudgment.Unknown;
            if (item.Setbacks.Contains(seen)) return PracticeJudgment.Failed;
            return item.Result == PracticeJudgment.Unknown && item.Saw ? PracticeJudgment.Observed : item.Result;
        }

        readonly Dictionary<(long, string), string> recognizedMotions =
            new Dictionary<(long, string), string>();

        string PerceivedMotion(Proposal proposal)
        {
            var name = (proposal.Step.Id, proposal.Step.Name);
            if (proposal.PracticedMotion != null)
                return recognizedMotions[name] = proposal.PracticedMotion;
            if (proposal.Probe != null) return proposal.Probe.Motion;
            return recognizedMotions.TryGetValue(name, out var motion) ? motion : proposal.Step.Name;
        }

        // The attempt cost time but did not run to completion. The person
        // can reconsider their confidence without inferring a physical cause.
        void RecordSetback(Proposal proposal, long place)
        {
            var route = new Route(new[] { proposal.Step }, proposal.Step.Seconds);
            foreach (var aim in ExpectedEffects(proposal))
            {
                // A remote goal can be the reason for this opening without
                // being an effect the actor expected to achieve in this step.
                if (!proposal.Concerns.Contains(aim) || proposal.Expected.Contains(aim))
                    PracticeFor(PerceivedMotion(proposal), aim.Property, aim.Effect).Setbacks.Add(seen);

                // Pause only familiar sequences that use the failed opening.
                // Each act in Sequence has an explicit length prefix.
                string prefix = Sequence(aim, route, proposal.Probe);
                foreach (string path in RecallPractice(aim, place))
                    if (path.StartsWith(prefix, System.StringComparison.Ordinal))
                        interruptedPractice.Add((aim.Object, aim.Property, aim.Effect, role, place, path));
            }
        }

        // A longer route can include a recognizable effect of its own.
        // Only the actor's observed change can substantiate that step;
        // neither the plan nor success of a later step can substitute.
        void RecordIntermediate(Proposal proposal, bool aided)
        {
            if (aided && proposal.MotionOwner == trialOwner) aidedAttempts.Add(proposal.MotionWitness);
            foreach (var change in proposal.Step.Changes)
            {
                var key = (change.Object, change.Property);
                if (!proposal.Observed.TryGetValue(key, out var reading) ||
                    !seen.TryGetValue(key, out long now) || now != reading.After) continue;

                var results = RecognizedEffects(change.Property, reading.Before, reading.After);
                bool inRange = change.Delta > 0 ? reading.Before <= long.MaxValue - change.Delta
                    : reading.Before >= -change.Delta;
                var predicted = inRange ? RecognizedEffects(change.Property, reading.Before,
                    reading.Before + change.Delta) : System.Array.Empty<string>();
                foreach (string effect in results.Union(predicted))
                {
                    if (proposal.Concerns.Any(goal => goal.Object == change.Object &&
                        goal.Property == change.Property && goal.Effect == effect)) continue;
                    var meaning = methods.Interpretation(change.Object, effect);
                    if (meaning != null)
                        RecordHandsOn(proposal, meaning, results.Contains(effect), aided);
                }
            }
        }

        void RecordHandsOn(Proposal proposal, Aim aim, bool effective, bool aided)
        {
            if (!proposal.Observed.TryGetValue((aim.Object, aim.Property), out var change)) return;
            string motion = PerceivedMotion(proposal);
            var item = PracticeFor(motion, aim.Property, aim.Effect);
            if (!effective)
            {
                item.Setbacks.Add(seen);
                return;
            }
            Contrast episode = null;
            if (proposal.MotionOwner == trialOwner &&
                contrasts.TryGetValue((motion, aim.Property, change.Before), out var examples))
                episode = examples.LastOrDefault(c => c.Witness == proposal.MotionWitness && c.Object == aim.Object);
            item.Succeeded(seen, aided, change.Before, episode);
        }
    }
}
