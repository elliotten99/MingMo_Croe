using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Decisions
{
    // Deliberation on a person's own projection, never a World settlement.
    public static class PersonalAgenda
    {
        // Bind a standing interest to each noticed subject. Personal
        // knowledge keys use subject:property, with a single final property.
        public static IReadOnlyList<PersonalConcern> Notice(AgendaState state,
            IEnumerable<PersonalConcern> interests)
        {
            var patterns = interests.OrderBy(i => i.Id, StringComparer.Ordinal)
                .ToLookup(i => i.Cue, StringComparer.Ordinal);
            var activated = new List<PersonalConcern>();
            foreach (var entry in state.Knowledge.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                int split = entry.Key.LastIndexOf(':');
                if (split <= 0 || string.IsNullOrWhiteSpace(entry.Value)) continue;
                string subject = entry.Key.Substring(0, split);
                foreach (var interest in patterns[entry.Key.Substring(split + 1)])
                {
                    if (string.IsNullOrWhiteSpace(interest.Id) || interest.Id.Contains(":") ||
                        string.IsNullOrWhiteSpace(interest.Goal) || interest.Goal.Contains(":"))
                        throw new ArgumentException("Interest needs a local id and a property");
                    activated.Add(new PersonalConcern {
                        Id = interest.Id + ":" + subject, Cue = entry.Key, Goal = subject + ":" + interest.Goal,
                        Importance = interest.Importance, Hesitation = interest.Hesitation,
                        Resolve = interest.Resolve, ContinuationResistance = interest.ContinuationResistance,
                        DueDay = interest.DueDay
                    });
                }
            }
            return activated;
        }

        public static AgendaDecision Think(PersonDecisionContext actor, AgendaState state,
            IEnumerable<PersonalConcern> concerns, IEnumerable<KnownMethod> methods, int thoughtBudget = 32) =>
            Deliberate(actor, state, concerns, methods, thoughtBudget, null);

        internal static AgendaDecision Deliberate(PersonDecisionContext actor, AgendaState state,
            IEnumerable<PersonalConcern> concerns, IEnumerable<KnownMethod> methods, int thoughtBudget,
            CommittedDecisionContext observer)
        {
            if (actor.ActorKind != DecisionActorKind.Person || actor.Day < 1 || thoughtBudget < 0)
                throw new ArgumentException("Invalid resident or deliberation window");
            var next = state.Copy(actor.ActorId);
            var result = new AgendaDecision(next);
            if (actor.PlayerControlled) return result;
            actor = actor.ForAgenda();

            var repertoire = methods.Where(m => PersonalContacts.Available(m, observer))
                .OrderBy(m => m.Id, StringComparer.Ordinal).ToArray();
            if (repertoire.Any(m => string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.Effect) ||
                string.IsNullOrWhiteSpace(m.SourceId) || m.Hours < 0 || m.Risk < 0 ||
                m.Requires.Any(string.IsNullOrWhiteSpace)) ||
                repertoire.Select(m => m.Id).Distinct(StringComparer.Ordinal).Count() != repertoire.Length)
                throw new ArgumentException("Each learned operation needs a unique identity, effect and source");

            var known = new HashSet<string>(state.Knowledge.Where(p => !string.IsNullOrWhiteSpace(p.Value))
                .Select(p => p.Key), StringComparer.Ordinal);
            var active = new List<PersonalConcern>();
            foreach (var c in concerns)
            {
                if (string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Goal) ||
                    string.IsNullOrWhiteSpace(c.Cue) || c.Importance < 0 || c.Resolve < 0 || c.Hesitation < 0 || c.ContinuationResistance < 0)
                    throw new ArgumentException("Invalid concern");
                if (!known.Contains(c.Cue)) continue;
                result.Reasons.Add(c.Id, "displaced");
                if (known.Contains(c.Goal))
                {
                    result.Reasons[c.Id] = "satisfied";
                    next.WaitingSince.Remove(c.Id);
                    continue;
                }
                if (!next.WaitingSince.ContainsKey(c.Id)) next.WaitingSince.Add(c.Id, actor.Day);
                active.Add(c);
            }

            // Time spent waiting breaks ties. Urgency can attract attention
            // without overcoming reluctance to actually begin.
            foreach (var c in active.OrderByDescending(c => c.DueDay > 0 && c.DueDay <= actor.Day)
                .ThenByDescending(c => c.Importance).ThenBy(c => next.WaitingSince[c.Id])
                .ThenBy(c => c.Id, StringComparer.Ordinal))
            {
                int resistance = state.Progress.ContainsKey(c.Goal) ? c.ContinuationResistance : c.Hesitation;
                if (resistance > c.Resolve)
                {
                    result.Reasons[c.Id] = "deferred";
                    continue;
                }
                string why = FindPlan(actor, c, known, repertoire, result, thoughtBudget);
                result.Reasons[c.Id] = why;
                if (result.Intent != null)
                {
                    next.WaitingSince.Remove(c.Id);
                    break;
                }
            }
            return result;
        }

        // Restrict the search to potential prerequisites of this particular
        // goal. An imagined intermediate result exists only within one path.
        private static string FindPlan(PersonDecisionContext actor, PersonalConcern concern,
            HashSet<string> known, KnownMethod[] repertoire, AgendaDecision result, int budget)
        {
            var producers = repertoire.ToLookup(m => m.Effect, StringComparer.Ordinal);
            var needed = new HashSet<string>(StringComparer.Ordinal);
            var missing = new Queue<string>();
            missing.Enqueue(concern.Goal);
            while (missing.Count > 0)
            {
                string key = missing.Dequeue();
                if (known.Contains(key) || !needed.Add(key)) continue;
                foreach (var m in producers[key])
                    foreach (var requirement in m.Requires) missing.Enqueue(requirement);
            }
            var candidates = repertoire.Where(m => needed.Contains(m.Effect) &&
                !result.Next.Setbacks.ContainsKey(m.Id)).ToArray();
            var paths = new Queue<KnownMethod[]>();
            paths.Enqueue(Array.Empty<KnownMethod>());
            string reason = "no_method";
            while (paths.Count > 0)
            {
                var prefix = paths.Dequeue();
                bool Has(string key) => known.Contains(key) || prefix.Any(step => step.Effect == key);
                foreach (var method in candidates)
                {
                    if (Has(method.Effect) || !method.Requires.All(Has)) continue;
                    if (result.Considered >= budget) return "thought_limit";
                    result.Considered++;
                    var path = prefix.Append(method).ToArray();
                    if (method.Effect != concern.Goal)
                    {
                        paths.Enqueue(path);
                        continue;
                    }
                    // Competing recipes can share a goal. Reject any path
                    // that prepends work needed only by a different recipe.
                    if (!AllStepsNeeded(path, concern.Goal)) continue;
                    // Only the first step is proposed. Later steps must be
                    // rediscovered after a real observation, on a new cut.
                    var first = path[0];
                    var option = first.Propose(concern, actor.Day);
                    if (first.Introduction != null) PersonalContacts.Bind(option, first.Introduction.Notice);
                    var vote = PersonDecision.Select(actor, new[] { option });
                    if (vote.Intent == null) { reason = "unavailable"; continue; }
                    if (vote.Evaluations.Single().Score < 0) { reason = "deferred"; continue; }
                    result.Intent = vote.Intent;
                    result.Plan = path.Select(m => m.Id).ToArray();
                    result.Basis = path.Select(m => m.SourceId).Concat(path.SelectMany(m => m.Requires)
                        .Append(concern.Cue).Where(known.Contains).Select(k => result.Next.Knowledge[k]))
                        .Concat(vote.Intent.BasisIds).Distinct(StringComparer.Ordinal)
                        .OrderBy(k => k, StringComparer.Ordinal).ToArray();
                    result.Next.PendingEffects[vote.Intent.Id] = first.Effect;
                    return "selected";
                }
            }
            return reason;
        }

        private static bool AllStepsNeeded(KnownMethod[] path, string goal)
        {
            var required = new HashSet<string>(StringComparer.Ordinal) { goal };
            for (int i = path.Length - 1; i >= 0; i--)
            {
                if (!required.Remove(path[i].Effect)) return false;
                required.UnionWith(path[i].Requires);
            }
            return true;
        }

        // The caller supplies a real outcome. Knowledge requires an
        // unambiguous delivery to this resident referring to this attempt.
        public static AgendaState Observe(PersonDecisionContext actor, AgendaState state,
            PersonActionIntent intent, PersonOutcomeEvidence outcome) =>
            ReadOutcome(actor, state, intent, outcome, null);

        internal static AgendaState ReadOutcome(PersonDecisionContext actor, AgendaState state,
            PersonActionIntent intent, PersonOutcomeEvidence outcome, Func<string,DecisionReadPoint> receiptCut)
        {
            var next = state.Copy(actor.ActorId);
            if (intent == null || outcome == null || !next.PendingEffects.TryGetValue(intent.Id, out var effect))
                return next;
            // Filter before continuity chooses the earliest receipt; a
            // misaddressed reference must not hide a later correction.
            var notices = actor.Notices.Where(n => PersonDecision.Delivered(actor, n))
                .GroupBy(n => n.Id, StringComparer.Ordinal)
                .Where(g => g.All(n => DecisionCutoff.SameNotice(n, g.First())))
                .Select(g => g.First()).Where(n => n.ReferenceId == intent.Id &&
                    (outcome.Result != ObservedIntentResult.Fulfilled || n.Response == effect)).ToArray();
            var reader = new PersonDecisionContext {
                ActorId = actor.ActorId, ActorKind = actor.ActorKind, Address = actor.Address,
                Day = actor.Day, ReadAt = actor.ReadAt, Notices = notices
            };
            var observed = PersonContinuity.AfterOutcome(reader, intent, outcome, ExperienceInterpretation.Uncertain, 0, receiptCut);
            var memory = observed.Memory;
            if (memory == null) return next;
            next.PendingEffects.Remove(intent.Id);
            // Completion of the action alone says nothing about the
            // hypothesized result. The reply must report that exact effect.
            if (memory.ObservedResult == ObservedIntentResult.Fulfilled)
            {
                next.Knowledge[effect] = memory.ReceiptId;
                if (effect != intent.GoalId) next.Progress[intent.GoalId] = memory.ReceiptId;
                else next.Progress.Remove(intent.GoalId);
            }
            else if (memory.ObservedResult == ObservedIntentResult.Failed)
                next.Setbacks[intent.OpportunityId] = memory.ReceiptId;
            return next;
        }
    }
}
