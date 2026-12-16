using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Decisions
{
    [Flags]
    public enum DecisionCadence
    {
        None = 0, Immediate = 1, Routine = 2, Deliberation = 4, Reflection = 8,
        All = Immediate | Routine | Deliberation | Reflection
    }

    public enum DecisionActivity { Active, LowFrequency, Dormant }

    [Flags]
    public enum DecisionTrigger
    {
        None = 0, Urgent = 1, ObligationDue = 2, RoutineDue = 4,
        DeliberationDue = 8, RelevantDelivery = 16, ReflectionDue = 32
    }

    public static class DecisionSchedule
    {
        // The caller owns the clock and configured due dates. Activity never cancels
        // an obligation, an emergency, or the delivery of its underlying record.
        public static DecisionCadence Due(DecisionActivity activity, DecisionTrigger triggers)
        {
            var due = DecisionCadence.None;
            if ((triggers & DecisionTrigger.Urgent) != 0) due |= DecisionCadence.Immediate;
            if ((triggers & DecisionTrigger.ObligationDue) != 0 ||
                activity == DecisionActivity.Active && (triggers & DecisionTrigger.RoutineDue) != 0)
                due |= DecisionCadence.Routine;
            if ((triggers & DecisionTrigger.RelevantDelivery) != 0 ||
                activity != DecisionActivity.Dormant && (triggers & DecisionTrigger.DeliberationDue) != 0)
                due |= DecisionCadence.Deliberation;
            if (activity != DecisionActivity.Dormant && (triggers & DecisionTrigger.ReflectionDue) != 0)
                due |= DecisionCadence.Reflection;
            return due;
        }

        internal static bool IsSingleCadence(DecisionCadence cadence) =>
            cadence == DecisionCadence.Immediate || cadence == DecisionCadence.Routine ||
            cadence == DecisionCadence.Deliberation || cadence == DecisionCadence.Reflection;
    }

    public enum ObservedIntentResult { Unspecified, Fulfilled, Failed, PartiallyFulfilled }
    public enum ExperienceInterpretation { Uncertain, OtherObstacle, Setback }

    // An input projection from the authoritative result owner. The interpreter
    // neither produces nor alters this result, even when it interprets it wrongly.
    public sealed class PersonOutcomeEvidence
    {
        public string FactId { get; set; } = "";
        public string IntentId { get; set; } = "";
        public string ActorId { get; set; } = "";
        public string AuthorityAddress { get; set; } = "";
        public int OccurredDay { get; set; }
        public ObservedIntentResult Result { get; set; }
        // Actual hours and responsibility come from settlement, never the requested shift.
        public int ActualWorkHours { get; set; }
        public string ResponsibleActorId { get; set; } = "";
    }

    public sealed class PersonMemory
    {
        internal PersonMemory(string owner, PersonActionIntent intent, PersonOutcomeEvidence outcome, DecisionNotice notice,
            DecisionReadPoint knownAt, ExperienceInterpretation interpretation, int confidence)
        {
            OwnerId = owner; OwnerAddress = notice.Recipient; FactId = outcome.FactId; ReceiptId = notice.Id;
            OccurredDay = outcome.OccurredDay; KnownOnDay = notice.ReceivedDay; KnownAt = knownAt;
            IntentId = intent.Id; TargetId = intent.TargetId; Action = intent.Action;
            Skill = intent.Capability; Origin = intent.ReadAt;
            bool matched = notice.ReferenceId == intent.Id && notice.Source == intent.TargetId &&
                intent.CreatedDay <= outcome.OccurredDay && outcome.OccurredDay <= intent.ThroughDay;
            if (matched && Action == WageWorkDecision.RequestAction)
            {
                if (notice.Response == "worked" && outcome.ActualWorkHours > 0 &&
                    outcome.ActualWorkHours <= intent.WorkHours &&
                    (outcome.Result == ObservedIntentResult.Fulfilled ||
                     outcome.Result == ObservedIntentResult.PartiallyFulfilled))
                    WorkedHours = outcome.ActualWorkHours;
                EmployerDefault = notice.Response == "default" && outcome.Result == ObservedIntentResult.Failed &&
                    outcome.ResponsibleActorId == TargetId && outcome.ActualWorkHours == 0;
            }
            Joined = matched && Action == PersonContinuity.JoinWorkshop && notice.Response == "joined" &&
                outcome.Result == ObservedIntentResult.Fulfilled;
            ObservedResult = outcome.Result; Interpretation = interpretation; Confidence = confidence;
        }

        public string IntentId { get; }
        public string TargetId { get; }
        public string Action { get; }
        public string Skill { get; }
        public DecisionReadPoint Origin { get; }
        public int WorkedHours { get; }
        public bool EmployerDefault { get; }
        public bool Joined { get; }
        public string OwnerId { get; }
        public string OwnerAddress { get; }
        public DecisionReadPoint KnownAt { get; }
        public string FactId { get; }
        public string ReceiptId { get; }
        public int OccurredDay { get; }
        public int KnownOnDay { get; }
        public ObservedIntentResult ObservedResult { get; }
        public ExperienceInterpretation Interpretation { get; }
        public int Confidence { get; }
    }

    public sealed class MethodFailure
    {
        internal MethodFailure(string opportunityId, string outcomeId)
        { OpportunityId = opportunityId; OutcomeId = outcomeId; }
        public string OpportunityId { get; }
        public string OutcomeId { get; }
    }

    public sealed class PersonContinuityResult
    {
        internal PersonContinuityResult(DecisionCommitment nextCommitment, PersonMemory memory)
        { NextCommitment = nextCommitment; Memory = memory; }
        public DecisionCommitment NextCommitment { get; }
        public PersonMemory Memory { get; }
    }

    public sealed class ReflectionPolicy
    {
        public int MinimumDistinctEvents { get; set; }
        public int EvidenceSpanDays { get; set; }
        public int CooldownDays { get; set; }
        public int MinimumConfidence { get; set; }
        public int MaximumRiskAversion { get; set; }
    }

    public sealed class PersonalityRevision
    {
        internal PersonalityRevision(string actor, int day, int previous, IReadOnlyList<PersonMemory> basis)
        {
            ActorId = actor; Day = day; PreviousRiskAversion = previous; RiskAversion = previous + 1;
            FactIds = Array.AsReadOnly(basis.Select(m => m.FactId).ToArray());
            ReceiptIds = Array.AsReadOnly(basis.Select(m => m.ReceiptId).ToArray());
        }

        public const string Rules = "person-reflection/1";
        public string ActorId { get; }
        public int Day { get; }
        public int PreviousRiskAversion { get; }
        public int RiskAversion { get; }
        public IReadOnlyList<string> FactIds { get; }
        public IReadOnlyList<string> ReceiptIds { get; }
    }

    public static partial class PersonContinuity
    {
        public static PersonContinuityResult AfterOutcome(PersonDecisionContext context, PersonActionIntent intent,
            PersonOutcomeEvidence outcome, ExperienceInterpretation interpretation, int confidence) =>
            AfterOutcome(context, intent, outcome, interpretation, confidence, null);

        internal static PersonContinuityResult AfterOutcome(PersonDecisionContext context, PersonActionIntent intent,
            PersonOutcomeEvidence outcome, ExperienceInterpretation interpretation, int confidence,
            Func<string, DecisionReadPoint> receiptCut)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            var current = DecisionCutoff.CopyCommitment(context.Commitment);
            if (intent == null || outcome == null || context.ActorId != intent.ActorId || context.ActorId != outcome.ActorId ||
                context.ActorKind != intent.ActorKind || context.Address != intent.ActorAddress || !PersonDecision.HasDecisionAddress(context) ||
                context.ActorKind == DecisionActorKind.Group && (context.ReadAt == null || intent.ReadAt == null) ||
                context.ReadAt != null && (intent.ReadAt == null || context.ReadAt.WorldKey != intent.ReadAt.WorldKey ||
                    context.ReadAt.Version < intent.ReadAt.Version) || intent.Id != outcome.IntentId ||
                string.IsNullOrWhiteSpace(outcome.FactId) || string.IsNullOrWhiteSpace(outcome.AuthorityAddress) ||
                outcome.OccurredDay < intent.CreatedDay || outcome.OccurredDay > context.Day ||
                outcome.Result != ObservedIntentResult.Failed && outcome.Result != ObservedIntentResult.Fulfilled &&
                    outcome.Result != ObservedIntentResult.PartiallyFulfilled ||
                !Enum.IsDefined(typeof(ExperienceInterpretation), interpretation) || confidence < 0 || confidence > 100)
                return new PersonContinuityResult(current, null);

            var receipt = context.Notices.Where(n => PersonDecision.Delivered(context, n) &&
                n.Topic == "intent_outcome" && n.SubjectId == outcome.FactId && n.Source == outcome.AuthorityAddress &&
                n.SentDay >= outcome.OccurredDay).OrderBy(n => n.ReceivedDay).ThenBy(n => n.Id, StringComparer.Ordinal).FirstOrDefault();
            if (receipt == null) return new PersonContinuityResult(current, null);
            var knownAt = receiptCut?.Invoke(receipt.Id);
            if (context.ReadAt != null && knownAt == null) return new PersonContinuityResult(current, null);
            var memory = context.ActorKind == DecisionActorKind.Person ?
                new PersonMemory(context.ActorId, intent, outcome, receipt, knownAt, interpretation, confidence) : null;
            if (outcome.Result != ObservedIntentResult.Failed || current == null || current.Id.Length == 0 ||
                current.GoalId.Length == 0 || current.GoalId != intent.GoalId || context.Day > current.ThroughDay ||
                (current.OpportunityId.Length > 0 && current.OpportunityId != intent.OpportunityId) ||
                current.FailedMethods.Any(f => f.OpportunityId == intent.OpportunityId || f.OutcomeId == outcome.FactId))
                return new PersonContinuityResult(current, memory);
            var failure = new MethodFailure(intent.OpportunityId, outcome.FactId);
            var next = new DecisionCommitment {
                Id = current.Id, GoalId = current.GoalId, ThroughDay = current.ThroughDay,
                ContinuationPriority = current.ContinuationPriority,
                IncompatibleActionIds = Array.AsReadOnly(current.IncompatibleActionIds.ToArray()),
                FailedMethods = Array.AsReadOnly(current.FailedMethods.Concat(new[] { failure }).ToArray())
            };
            return new PersonContinuityResult(next, memory);
        }

        public static PersonalityRevision Reflect(PersonDecisionContext context, IEnumerable<PersonMemory> memories,
            ReflectionPolicy policy, int lastRevisionDay) => Reflect(context, memories, policy, lastRevisionDay, null);

        internal static PersonalityRevision Reflect(PersonDecisionContext context, IEnumerable<PersonMemory> memories,
            ReflectionPolicy policy, int lastRevisionDay, Func<DecisionReadPoint, bool> hasCommit)
        {
            if (context == null || policy == null || memories == null) throw new ArgumentNullException();
            if (policy.MinimumDistinctEvents < 2 || policy.EvidenceSpanDays < 1 || policy.CooldownDays < 1 ||
                policy.MinimumConfidence < 0 || policy.MinimumConfidence > 100)
                throw new ArgumentException("Reflection policy requires distinct evidence, a span, and cooldown.");
            if (context.ActorKind != DecisionActorKind.Person || !PersonDecision.IsPersonAddress(context.Address) ||
                (context.AllowedCadences & DecisionCadence.Reflection) == 0 || lastRevisionDay < 0 ||
                lastRevisionDay > context.Day || lastRevisionDay > 0 && context.Day - lastRevisionDay < policy.CooldownDays ||
                context.RiskAversion >= policy.MaximumRiskAversion)
                return null;
            var eligible = memories.Where(m => m != null && m.OwnerId == context.ActorId && m.OwnerAddress == context.Address &&
                // A day-only legacy memory belongs to an unbound caller. A
                // committed memory requires the exact delivery in this lineage.
                (m.KnownAt == null ? context.ReadAt == null : hasCommit?.Invoke(m.KnownAt) == true) &&
                m.ObservedResult == ObservedIntentResult.Failed && m.Interpretation == ExperienceInterpretation.Setback &&
                m.Confidence >= policy.MinimumConfidence && m.OccurredDay > lastRevisionDay &&
                m.KnownOnDay <= context.Day)
                .GroupBy(m => m.FactId, StringComparer.Ordinal)
                .Select(g => g.OrderBy(m => m.KnownOnDay).ThenBy(m => m.ReceiptId, StringComparer.Ordinal).First())
                .OrderBy(m => m.OccurredDay).ThenBy(m => m.FactId, StringComparer.Ordinal).ToArray();
            if (eligible.Length < policy.MinimumDistinctEvents ||
                eligible[eligible.Length - 1].OccurredDay - eligible[0].OccurredDay < policy.EvidenceSpanDays)
                return null;
            return new PersonalityRevision(context.ActorId, context.Day, context.RiskAversion, eligible);
        }
    }
}
