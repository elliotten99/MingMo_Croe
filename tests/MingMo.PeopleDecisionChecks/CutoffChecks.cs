using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;

internal static class CutoffChecks
{
    internal static void Run(Action<bool,string> require)
    {
        var closed = new DecisionReadPoint("run-1", "d44-close", 100, 44, DecisionReadPhase.DayClosed);
        var p1 = new DecisionReadPoint("run-1", "d45-p1", 101, 45, DecisionReadPhase.P1Committed);
        var p2 = new DecisionReadPoint("run-1", "d45-p2", 102, 45, DecisionReadPhase.P2Committed);
        var otherBranch = new DecisionReadPoint("run-1", "other-d44", 100, 44, DecisionReadPhase.DayClosed);
        var actor = Actor(45);
        var opportunity = Buy();
        var inTime = new CommittedDecisionNotice(closed, Quote(44, "person:a"));
        var after = new CommittedDecisionNotice(p2, Quote(45, "person:a"));
        var normal = Bind(actor, closed, new[] { inTime }).Select(closed, new[] { opportunity }).Intent;
        var tooEarly = Bind(actor, p1, new[] { after }, closed).Select(p1, new[] { opportunity }).Intent;
        var alreadyTooEarly = Bind(actor, closed, new[] { after }).Select(closed, new[] { opportunity }).Intent;
        require(normal?.ReadAt.CommitId == closed.CommitId && normal.BasisIds.Contains("food-quote") &&
            tooEarly == null && alreadyTooEarly == null, "P1 and P2 precommit cannot see their own pending delivery");
        var tomorrow = Actor(46);
        require(Bind(tomorrow, p2, new[] { after }, closed, p1).Select(p2, new[] { opportunity }).Intent != null,
            "next day can use the actually committed P2 receipt");
        var actor2 = Actor(45);
        var misplaced = new CommittedDecisionNotice(closed, Quote(44, "person:other"));
        var forgedLineage = new CommittedDecisionNotice(otherBranch, Quote(44, "person:a"));
        require(Bind(actor2, p1, new[] { misplaced, forgedLineage }, closed).Select(p1, new[] { opportunity }).Intent == null,
            "wrong recipient or same-number divergent commit keeps the offer unknown");

        actor.Notices = new[] { inTime.Notice };
        var frozen = Bind(actor, closed, new[] { inTime });
        actor.Health.PerceivedWorkHours = 0;
        inTime.Notice.Recipient = "person:other";
        require(frozen.Select(closed, new[] { opportunity }).Intent.Id == normal.Id,
            "mutations outside the bound projection cannot change its existing decision cut");
        require(Throws(() => DecisionCutoff.Bind(Actor(45), closed, p1, Array.Empty<DecisionReadPoint>(),
                    Array.Empty<CommittedDecisionNotice>())) &&
            Throws(() => frozen.Select(p1, new[] { opportunity })),
            "actor facts and new economic opportunities cannot mix cuts");

        var historical = Actor(45);
        historical.Resolution = "historical-person";
        var historicRead = Bind(historical, closed, new[] { new CommittedDecisionNotice(closed, Quote(44,"person:a")) });
        var historicIntent = historicRead.Select(closed, new[] { opportunity }).Intent;
        require(historicIntent.OpportunityId == normal.OpportunityId && historicIntent.BusinessKey == normal.BusinessKey &&
            historicIntent.Id != normal.Id &&
            Bind(historical, closed, Array.Empty<CommittedDecisionNotice>()).Select(closed, new[] { opportunity }).Intent == null,
            "a historical portrayal neither supplies knowledge nor changes the underlying business key");
        historical.PlayerControlled = true;
        historical.Permissions = new[] { new DecisionPermission { Id = "control", ActorId = "person:a", Scope = "control:user",
            TargetId = "buy", FromDay = 45, ThroughDay = 45 } };
        var command = new PlayerDecisionCommand { ControllerId = "user", PermissionId = "control",
            ActorId = "person:other", OpportunityId = "buy" };
        require(Bind(historical, closed, new[] { new CommittedDecisionNotice(closed, Quote(44,"person:a")) })
            .Select(closed, new[] { opportunity }, command).Intent == null, "a player command cannot steer another identity");

        const string holding = "wage:songjiang:textile_workers";
        var monthly = new DecisionReadPoint("run-2", "month-4-close", 4, 120, DecisionReadPhase.DayClosed);
        var group = new PersonDecisionContext { ActorKind = DecisionActorKind.Group, ActorId = holding,
            Address = "group:" + holding, Resolution = "resident-group", Day = 121,
            Health = new HealthDecisionInput { PerceivedWorkHours = 2 } };
        var row = new Observation { Id = "raw-food", Source = "region:songjiang", Recipient = "region:songjiang",
            Topic = "worker_food_offer", Status = "received", SourceMonth = 3, ReceivedMonth = 4 };
        row.Values.Text["seller"] = "songjiang"; row.Values.Text["buyer"] = holding;
        row.Values.Numbers["as_of"] = 3; row.Values.Numbers["grain"] = 1; row.Values.Numbers["unit_price"] = 2;
        row.Values.Numbers["valid_until"] = 5;
        require(DecisionCutoff.ProjectWageFoodOffer(row, holding, "songjiang", "buy", monthly) == null,
            "regional receipt naming a group remains a regional receipt");
        row.Recipient = group.Address;
        var scoped = DecisionCutoff.ProjectWageFoodOffer(row, holding, "songjiang", "buy", monthly);
        var groupPurchase = Buy();
        groupPurchase.FromDay = 121; groupPurchase.ThroughDay = 151;
        groupPurchase.RequiredNoticeId = row.Id; groupPurchase.NoticeTopic = row.Topic; groupPurchase.NoticeSource = row.Source;
        groupPurchase.GoalId = "feed-group";
        group.Commitment = new DecisionCommitment { Id = "food-goal", GoalId = "feed-group", OpportunityId = "buy", ThroughDay = 150 };
        var groupIntent = Bind(group, monthly, new[] { scoped }).Select(monthly, new[] { groupPurchase }).Intent;
        require(groupIntent?.BasisIds.Contains(row.Id) == true && groupIntent.ThroughDay == 150,
            "an explicitly delivered group receipt is usable only from its actual month-close stamp");
        var midMonth = new DecisionReadPoint("run-2", "not-month-close", 4, 119, DecisionReadPhase.DayClosed);
        require(DecisionCutoff.ProjectWageFoodOffer(row, holding, "songjiang", "buy", midMonth) == null,
            "a monthly receipt cannot be projected to an earlier day");

        group.Day = 124;
        var later = new DecisionReadPoint("run-2", "d123-close", 5, 123, DecisionReadPhase.DayClosed);
        var outcomeReceipt = new DecisionNotice { Id = "empty-store", Topic = "intent_outcome", SubjectId = "failure-1",
            SentDay = 122, ReceivedDay = 123, ThroughDay = 130, Recipient = group.Address, Source = "region:songjiang", Status = "received" };
        var knownFailure = new CommittedDecisionNotice(later, outcomeReceipt);
        var outcome = new PersonOutcomeEvidence { FactId = "failure-1", ActorId = holding, IntentId = groupIntent.Id,
            AuthorityAddress = "region:songjiang", Result = ObservedIntentResult.Failed, OccurredDay = 122 };
        var result = Bind(group, later, new[] { knownFailure }, monthly).AfterOutcome(groupIntent, outcome,
            ExperienceInterpretation.OtherObstacle, 80);
        require(result.Memory == null && result.NextCommitment.GoalId == "feed-group" &&
            result.NextCommitment.FailedMethods.Single().OutcomeId == outcome.FactId,
            "the group's committed failure changes the ongoing method without private per-member memories");
        require(Bind(group, later, new[] { knownFailure }).AfterOutcome(groupIntent, outcome,
            ExperienceInterpretation.OtherObstacle, 80).NextCommitment.FailedMethods.Count == 0,
            "a delivered result cannot change a method from another lineage");
    }

    private static CommittedDecisionContext Bind(PersonDecisionContext c, DecisionReadPoint point,
        CommittedDecisionNotice[] notices, params DecisionReadPoint[] ancestors) =>
        DecisionCutoff.Bind(c, point, point, ancestors, notices);

    private static PersonDecisionContext Actor(int day) => new PersonDecisionContext {
        ActorId = "person/a", Address = "person:a", Day = day, Resolution = "local-person",
        Health = new HealthDecisionInput { PerceivedWorkHours = 2 }
    };

    private static DecisionOpportunity Buy() => new DecisionOpportunity { Id = "buy", BusinessKey = "same-grain-transaction",
        Action = "propose_purchase", TargetId = "seller", PlaceId = "market", Approach = "known_offer",
        FromDay = 45, ThroughDay = 46, WorkHours = 1, RequiredNoticeId = "food-quote", NoticeTopic = "food_offer", NoticeSource = "seller" };

    private static DecisionNotice Quote(int received, string recipient) => new DecisionNotice {
        Id = "food-quote", Recipient = recipient, Source = "seller", Topic = "food_offer", SubjectId = "buy",
        SentDay = 44, ReceivedDay = received, ThroughDay = 46, Status = "received"
    };

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (ArgumentException) { return true; }
    }
}
