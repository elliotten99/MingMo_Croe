using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;

internal static class ConditionalTrialChecks
{
    internal static void Run(Action<bool,string> check)
    {
        const string region = "jianghuai";
        var holder = WageGroupCustody.HolderId(region);
        var cutoff = new DecisionReadPoint("local", "close212", 212, 212, DecisionReadPhase.DayClosed);
        var actor = new PersonDecisionContext {
            ActorKind = DecisionActorKind.Group, ActorId = holder, Address = "group:" + holder,
            Day = 213, Resolution = "wage_group", Health = new HealthDecisionInput { PerceivedWorkHours = 0 }
        };
        var notice = new DecisionNotice {
            Id = "shift-letter", Topic = WageWorkDecision.OfferTopic, Source = "region:" + region,
            Recipient = actor.Address, SubjectId = "shift-8", ReferenceId = "shift-8", Status = "received",
            SentDay = 211, ReceivedDay = 212, ThroughDay = 240
        };
        DecisionResult Ask(long limit = 1, long hours = 2, long wage = 1, DecisionReadPoint stamp = null) =>
            WageWorkDecision.ProposeTrial(actor, cutoff, holder, new CommittedDecisionNotice(stamp ?? cutoff, notice),
                region, limit, hours, wage);
        var trial = Ask().Intent;
        check(trial?.WorkHours == 0 && trial.CreatedDay == 213 && trial.ThroughDay == 240 &&
            trial.BusinessKey == notice.ReferenceId && trial.Action == WageWorkDecision.RequestAction &&
            trial.TargetId == notice.Source && trial.PlaceId == region && trial.Approach == "conditional_trial" &&
            trial.BasisIds.SequenceEqual(new[] {notice.Id}) && actor.Health.PerceivedWorkHours == 0 &&
            Ask().Intent.Id == trial.Id, "D212 received, D213 repeatable conditional trial without hours or a reservation");
        check(WageWorkDecision.Select(actor, cutoff, holder, 0, Array.Empty<DecisionOpportunity>(),
            Array.Empty<DecisionReadPoint>(), new[] {new CommittedDecisionNotice(cutoff, notice)},
            Array.Empty<string>()).Reason == "no_free_group_work_hours", "actual work still requires free hours");
        check(Ask(0).Intent == null && Ask(hours:0).Intent == null && Ask(wage:0).Intent == null &&
            Ask(wage:2).Intent == null, "no policy, no work or changed regional terms cannot invite trial");
        notice.Recipient = "group:" + WageGroupCustody.HolderId("other");
        check(Ask().Intent == null, "another holder's letter is not a job option");
        notice.Recipient = actor.Address;
        notice.Response = "withdrawn";
        check(Ask().Intent == null, "withdrawn terms cannot authorize interest");
        notice.Response = "";
        notice.Status = "pending";
        check(Ask().Intent == null, "a pending shift letter is not known");
        notice.Status = "received";
        notice.ThroughDay = 213;
        check(Ask().Intent == null, "no remaining return day prevents a reply");
        notice.ThroughDay = 240;
        actor.Day = 212;
        check(Ask().Intent == null, "no same-cut response");
        actor.Day = 213;
        check(Ask(stamp:new DecisionReadPoint("local","fork",212,212,DecisionReadPhase.DayClosed)).Intent == null,
            "a matching day on a different branch cannot supply the offer");
        actor.Commitment = new DecisionCommitment { Id = "earlier-duty", ThroughDay = 213,
            OpportunityId = "home", IncompatibleActionIds = new[] {notice.SubjectId} };
        check(Ask().Evaluations.Single().Reason == "existing_commitment" && Ask().Intent == null,
            "a prior incompatible commitment can prevent conditional interest");
    }
}
