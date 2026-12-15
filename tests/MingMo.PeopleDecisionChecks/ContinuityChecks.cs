using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;

internal static class ContinuityChecks
{
    internal static void Run(Action<bool,string> require)
    {
        const string goal = "support-household";
        var older = Option("carter", "person/b", goal, 10);
        var fallback = Option("mender", "person/c", goal, 7);
        var unrelated = Option("sing", "person/d", "recreation", 8);
        var opportunities = new[] { older, fallback, unrelated };
        var subject = new PersonDecisionContext { ActorId = "person/a", Address = "person:a", Day = 10,
            Resolution = "synthetic-person", Health = new HealthDecisionInput { PerceivedWorkHours = 4, PerceivedStamina = 3 },
            Commitment = new DecisionCommitment { Id = "keep-home", GoalId = goal, OpportunityId = older.Id,
                ThroughDay = 90, ContinuationPriority = 4 } };
        subject.AllowedCadences = DecisionSchedule.Due(DecisionActivity.LowFrequency, DecisionTrigger.DeliberationDue);
        var first = PersonDecision.Select(subject, opportunities).Intent;
        require(first?.OpportunityId == older.Id && first.GoalId == goal, "day 10 chooses a real means for the existing goal");
        var actual = Outcome(first, "work-failed-1", 11);
        var receipt = OutcomeReceipt(actual, "msg-1", 14);
        subject.Notices = new[] { receipt };
        subject.Day = 13;
        var unseen = PersonContinuity.AfterOutcome(subject, first, actual, ExperienceInterpretation.Setback, 80);
        require(unseen.Memory == null && PersonDecision.Select(subject, opportunities).Intent.OpportunityId == older.Id,
            "real failed outcome cannot affect intent before the subject receives it");
        subject.Day = 14;
        receipt.Recipient = "person:b";
        require(PersonContinuity.AfterOutcome(subject, first, actual, ExperienceInterpretation.Setback, 80).Memory == null,
            "an outcome delivered to somebody else cannot create a private memory");
        receipt.Recipient = "person:a";
        var known = PersonContinuity.AfterOutcome(subject, first, actual, ExperienceInterpretation.Setback, 80);
        var priorCommitment = subject.Commitment;
        subject.Commitment = known.NextCommitment;
        var next = PersonDecision.Select(subject, opportunities.Reverse()).Intent;
        require(known.Memory.ObservedResult == ObservedIntentResult.Failed && known.Memory.FactId == actual.FactId &&
            known.Memory.Confidence == 80 && known.Memory.KnownOnDay == 14 &&
            priorCommitment.OpportunityId == older.Id && priorCommitment.FailedMethods.Count == 0 &&
            next?.OpportunityId == fallback.Id && next.TargetId == "person/c" && next.GoalId == goal &&
            next.BasisIds.Contains("work-failed-1") && next.BasisIds.Contains("keep-home"),
            "delivered result changes next action and target while keeping the goal and prior record");
        var replay = PersonContinuity.AfterOutcome(subject, first, actual, ExperienceInterpretation.Setback, 80);
        require(replay.NextCommitment.FailedMethods.Count == 1 && actual.Result == ObservedIntentResult.Failed &&
            PersonDecision.Select(subject, opportunities).Intent.Id == next.Id,
            "duplicate receipt neither rewrites the result nor blocks another method");

        var second = Outcome(next, "work-failed-2", 45);
        var secondNote = OutcomeReceipt(second, "msg-2", 47);
        subject.Notices = new[] { secondNote };
        subject.Day = 47;
        var revisedMethod = PersonContinuity.AfterOutcome(subject, next, second, ExperienceInterpretation.Setback, 90);
        var interpretedDifferently = PersonContinuity.AfterOutcome(subject, next, second, ExperienceInterpretation.OtherObstacle, 90);
        require(revisedMethod.Memory.ObservedResult == interpretedDifferently.Memory.ObservedResult &&
            interpretedDifferently.Memory.Interpretation == ExperienceInterpretation.OtherObstacle,
            "subjective explanation does not modify the objective result");
        var policy = new ReflectionPolicy { MinimumDistinctEvents = 2, EvidenceSpanDays = 20,
            CooldownDays = 30, MinimumConfidence = 75, MaximumRiskAversion = 3 };
        var memories = new[] { revisedMethod.Memory, known.Memory };
        require(PersonContinuity.Reflect(subject, memories, policy, 0) == null,
            "activity and decision due mask can defer noncritical reflection");
        subject.AllowedCadences = DecisionSchedule.Due(DecisionActivity.LowFrequency, DecisionTrigger.ReflectionDue);
        require(PersonContinuity.Reflect(subject, new[] { known.Memory, known.Memory }, policy, 0) == null &&
            PersonContinuity.Reflect(subject, new[] { known.Memory, interpretedDifferently.Memory }, policy, 0) == null,
            "duplicate and differently understood events cannot imitate sustained evidence");
        var revision = PersonContinuity.Reflect(subject, memories, policy, 0);
        require(revision?.PreviousRiskAversion == 0 && revision.RiskAversion == 1 &&
            revision.FactIds.SequenceEqual(new[] {"work-failed-1", "work-failed-2"}) && subject.RiskAversion == 0,
            "spaced known setbacks propose a bounded traceable revision");
        require(PersonContinuity.Reflect(subject, memories.Reverse(), policy, 46) == null,
            "cooldown and already-used experience prevent repeated revisions");
        var successor = new PersonDecisionContext { ActorId = "person/heir", Address = "person:heir", Day = 47,
            Resolution = "synthetic-person", AllowedCadences = DecisionCadence.Reflection, Notices = subject.Notices };
        require(PersonContinuity.Reflect(successor, memories, policy, 0) == null &&
            PersonContinuity.AfterOutcome(successor, next, second, ExperienceInterpretation.Setback, 90).Memory == null,
            "private received history and personality do not transfer to another identity");
        var routine = DecisionTrigger.Urgent | DecisionTrigger.ObligationDue | DecisionTrigger.RoutineDue |
            DecisionTrigger.DeliberationDue | DecisionTrigger.ReflectionDue;
        require(DecisionSchedule.Due(DecisionActivity.Active, routine) == DecisionCadence.All &&
            DecisionSchedule.Due(DecisionActivity.Dormant, routine) == (DecisionCadence.Immediate | DecisionCadence.Routine) &&
            DecisionSchedule.Due(DecisionActivity.Dormant, DecisionTrigger.RelevantDelivery) == DecisionCadence.Deliberation,
            "activity changes exploration and reflection without dropping emergency or due duties");
        var riskTrial = Option("high-pay", "person/z", goal, 12);
        riskTrial.Risk = 6;
        subject.Commitment = null;
        subject.AllowedCadences = DecisionCadence.Deliberation;
        require(PersonDecision.Select(subject, new[] { riskTrial, fallback }).Intent.OpportunityId == riskTrial.Id,
            "before revision the actor keeps the higher return choice");
        subject.RiskAversion = revision.RiskAversion;
        require(PersonDecision.Select(subject, new[] { fallback, riskTrial }).Intent.OpportunityId == fallback.Id,
            "adopted authorized revision changes next feasible choice");

        var group = new PersonDecisionContext { ActorKind = DecisionActorKind.Group, ActorId = "wage:region:textile_workers",
            Address = "group:wage:region:textile_workers", Day = 47, Resolution = "resident-group",
            Health = new HealthDecisionInput { PerceivedWorkHours = 3, PerceivedStamina = 3 } };
        var groupIntent = PersonDecision.Select(group, new[] { fallback }).Intent;
        require(groupIntent?.ActorId == group.ActorId && groupIntent.ActorKind == DecisionActorKind.Group &&
            PersonContinuity.Reflect(group, memories, policy, 0) == null,
            "group uses its own stable address without per-member memory");
        group.Address = "group:wage:other:textile_workers";
        bool acceptsOtherGroup = true;
        try { PersonDecision.Select(group, new[] { fallback }); }
        catch (ArgumentException) { acceptsOtherGroup = false; }
        require(!acceptsOtherGroup, "group cannot use another holder's address");
        BoundReflection(require, policy, older);
    }

    private static void BoundReflection(Action<bool,string> require, ReflectionPolicy policy, DecisionOpportunity option)
    {
        var first = new DecisionReadPoint("reflection", "first-intent", 1, 10, DecisionReadPhase.DayClosed);
        var firstReceipt = new DecisionReadPoint("reflection", "first-receipt", 2, 14, DecisionReadPhase.DayClosed);
        var second = new DecisionReadPoint("reflection", "second-intent", 3, 15, DecisionReadPhase.DayClosed);
        var early = new DecisionReadPoint("reflection", "current-p1", 4, 47, DecisionReadPhase.P1Committed);
        var received = new DecisionReadPoint("reflection", "current-p2", 5, 47, DecisionReadPhase.P2Committed);
        var alternate = new DecisionReadPoint("reflection", "other-p2", 5, 47, DecisionReadPhase.P2Committed);
        var nextDay = new DecisionReadPoint("reflection", "next-day", 6, 48, DecisionReadPhase.DayClosed);
        CommittedDecisionContext At(DecisionReadPoint cut, DecisionReadPoint[] ancestors,
            CommittedDecisionNotice[] notices = null, string address = "person:a") => DecisionCutoff.Bind(
                new PersonDecisionContext { ActorId = "person/a", Address = address, Day = cut.Day,
                    Resolution = "synthetic-person", AllowedCadences = DecisionCadence.All,
                    Health = new HealthDecisionInput { PerceivedWorkHours = 4, PerceivedStamina = 3 } },
                cut, cut, ancestors, notices ?? Array.Empty<CommittedDecisionNotice>());
        var history = new[] {first, firstReceipt, second, early};
        var origin = At(first, Array.Empty<DecisionReadPoint>()).Select(first, new[] {option}).Intent;
        var initial = Outcome(origin, "bound-first-setback", 11);
        var initialNote = new CommittedDecisionNotice(firstReceipt, OutcomeReceipt(initial, "bound-first-mail", 14));
        var m1 = At(firstReceipt, new[] {first}, new[] {initialNote})
            .AfterOutcome(origin, initial, ExperienceInterpretation.Setback, 90).Memory;
        var followup = At(second, new[] {first, firstReceipt}).Select(second, new[] {option}).Intent;
        var latest = Outcome(followup, "bound-second-setback", 45);
        var latestNote = new CommittedDecisionNotice(received, OutcomeReceipt(latest, "bound-second-mail", 47));
        var m2 = At(received, history, new[] {latestNote})
            .AfterOutcome(followup, latest, ExperienceInterpretation.Setback, 90).Memory;
        var both = new[] {m1, m2};
        bool earlyReflected = At(early, history.Take(3).ToArray()).Reflect(both, policy, 0) != null;
        bool alternateReflected = At(alternate, history).Reflect(both, policy, 0) != null;
        bool otherAddressReflected = At(received, history, address: "person:other-address").Reflect(both, policy, 0) != null;
        require(m1 != null && m2 != null && !earlyReflected && !alternateReflected && !otherAddressReflected,
            $"received private memories cannot leak (early={earlyReflected}, alternate={alternateReflected}, other-address={otherAddressReflected})");

        var later = At(nextDay, history.Append(received).ToArray());
        var revision = later.Reflect(new[] {m2, m1, m2}, policy, 0);
        require(revision?.FactIds.SequenceEqual(new[] {initial.FactId, latest.FactId}) == true &&
            later.Reflect(new[] {m2, m2}, policy, 0) == null,
            "a later cut of the same recipient may reflect without re-delivery or duplicate facts");
    }

    private static DecisionOpportunity Option(string id, string target, string goal, int utility) =>
        new DecisionOpportunity { Id = id, TargetId = target, GoalId = goal, Action = "offer_work", PlaceId = "market",
            Approach = id, FromDay = 10, ThroughDay = 90, Utility = utility, WorkHours = 2,
            MinimumStamina = 1, Cadence = DecisionCadence.Deliberation };

    private static PersonOutcomeEvidence Outcome(PersonActionIntent intent, string factId, int day) =>
        new PersonOutcomeEvidence { FactId = factId, IntentId = intent.Id, ActorId = intent.ActorId,
            AuthorityAddress = "office:work-clearing", OccurredDay = day, Result = ObservedIntentResult.Failed };

    private static DecisionNotice OutcomeReceipt(PersonOutcomeEvidence outcome, string id, int received) =>
        new DecisionNotice { Id = id, Source = outcome.AuthorityAddress, Recipient = "person:a", Topic = "intent_outcome",
            Status = "received", SubjectId = outcome.FactId, SentDay = outcome.OccurredDay, ReceivedDay = received,
            ThroughDay = received + 2 };
}
