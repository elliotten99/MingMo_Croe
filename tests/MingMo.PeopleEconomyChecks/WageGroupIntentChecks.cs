#if PM_ECO_LINK_INT
using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;

internal static partial class Program
{
    // Calls the unchanged INT selector. The mapping is test-only until CORE
    // can submit the chosen original domain request against its real cutoff.
    private static void SharedSelection(WageHolding holding, WageOpportunity option)
    {
        int day = holding.Month * 30;
        var observed = option.Notice;
        string seller = "group:fixture-market";
        var target = new DecisionOpportunity
        {
            Id = option.Request.Basis, Action = option.Action, TargetId = option.Target, PlaceId = holding.Region,
            Approach = "existing-worker-market", GoalId = "keep-household-provisioned", FromDay = day, ThroughDay = day,
            RequiredNoticeId = observed.Id, NoticeTopic = observed.Topic, NoticeSource = observed.Source,
            ConsentAddress = seller, ConsentSubjectId = option.Request.Basis, Utility = 10
        };
        var delivered = new DecisionNotice
        {
            Id = observed.Id, Topic = observed.Topic, Source = observed.Source, Recipient = observed.Recipient,
            SubjectId = target.Id, Status = observed.Status, SentDay = observed.SourceMonth * 30,
            ReceivedDay = observed.ReceivedMonth * 30, ThroughDay = (int)observed.Values.N("valid_until") * 30
        };
        // Independent consent carried by the integration fixture, not by the quote.
        var consent = new DecisionNotice
        {
            Id = "fixture/current-seller-consent", Source = seller, Recipient = holding.Address,
            Topic = "consent_reply", SubjectId = target.Id, Status = "received", SentDay = day, ReceivedDay = day,
            ThroughDay = day, Response = "accepted"
        };
        var actor = new PersonDecisionContext
        {
            ActorKind = DecisionActorKind.Group, ActorId = holding.Holder, Address = holding.Address, Day = day,
            Resolution = "L1-wage-group", Notices = new[] { delivered, consent }
        };
        var accepted = PersonDecision.Select(actor, new[] { target });
        Check(accepted.Intent?.Action == option.Action && accepted.Intent.BasisIds.Contains(observed.Id),
            "INT alone selects a scoped group's affordable economic option, with the original quote kept as evidence.");
        consent.Response = "refused";
        Check(PersonDecision.Select(actor, new[] { target }).Evaluations.Single().Reason == "counterparty_refused",
            "The same scope and budget cannot make a seller accept.");
        consent.Response = "accepted";
        delivered.Recipient = "person:fixture";
        Check(PersonDecision.Select(actor, new[] { target }).Evaluations.Single().Reason == "required_notice_unknown",
            "The same quote visible to an unrelated actor is not knowledge of the wage holder.");
    }
}
#endif
