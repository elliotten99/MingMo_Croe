using System;
using System.Linq;
using MingMo.Core.People.Decisions;

internal static class WageWorkDecisionChecks
{
    internal static void Run(Action<bool, string> require)
    {
        const string holder = "wage:nanjing:textile_workers";
        const string address = "group:" + holder;
        const string employer = "region:nanjing";
        var oldCut = new DecisionReadPoint("world", "old", 1, 8, DecisionReadPhase.DayClosed);
        var payCut = new DecisionReadPoint("world", "pay", 2, 10, DecisionReadPhase.DayClosed);
        var currentCut = new DecisionReadPoint("world", "current", 3, 12, DecisionReadPhase.DayClosed);
        var nextCut = new DecisionReadPoint("world", "future", 4, 13, DecisionReadPhase.DayClosed);
        var actor = new PersonDecisionContext {
            ActorKind = DecisionActorKind.Group, ActorId = holder, Address = address, Day = 12,
            Resolution = "wage_group", Health = new HealthDecisionInput { PerceivedWorkHours = 2 }
        };
        CommittedDecisionNotice Notice(DecisionReadPoint at, string topic, string id, string job, string business,
            string prior = "", string response = "", string recipient = address, string source = employer,
            string status = "received", int through = 16) => new CommittedDecisionNotice(at, new DecisionNotice {
                Id = id, Topic = topic, Source = source, Recipient = recipient, SubjectId = job, ReferenceId = business,
                PriorReceiptId = prior, Response = response, Status = status, SentDay = at.Day - 1,
                ReceivedDay = at.Day, ThroughDay = through
            });
        DecisionOpportunity Job(string id, string key, string offer, int value, string approach = "new_paid_work") =>
            new DecisionOpportunity {
                Id = id, BusinessKey = key, Action = WageWorkDecision.RequestAction, PlaceId = "nanjing",
                TargetId = employer, Approach = approach, WorkHours = 2, Utility = value, FromDay = 12, ThroughDay = 15,
                RequiredNoticeId = offer, NoticeTopic = WageWorkDecision.OfferTopic,
                NoticeSource = employer, NoticeSubjectId = id, NoticeReferenceId = key
            };
        var options = new[] {
            Job("old", "old/work", "old-offer", 4), Job("alternative", "new/work", "new-offer", 5),
            Job("renew", "renew/work", "renew-offer", 20, WageWorkDecision.RenewalApproach)
        };
        var oldOffer = Notice(oldCut, WageWorkDecision.OfferTopic, "old-offer", "old", "old/work");
        var alternative = Notice(currentCut, WageWorkDecision.OfferTopic, "new-offer", "alternative", "new/work");
        var renewal = Notice(currentCut, WageWorkDecision.OfferTopic, "renew-offer", "renew", "renew/work", prior: "result");
        var paid = Notice(payCut, WageWorkDecision.OutcomeTopic, "result", "old", "old/work", "old-offer", "paid");
        var refused = Notice(payCut, WageWorkDecision.OutcomeTopic, "result", "old", "old/work", "old-offer", "refused");
        var baseNotices = new[] {oldOffer, alternative, renewal};
        DecisionResult Select(CommittedDecisionNotice[] receipts, long free = 2, string payee = holder,
            string[] closed = null, DecisionOpportunity[] candidates = null) =>
            WageWorkDecision.Select(actor, currentCut, payee, free, candidates ?? options,
                new[] {oldCut, payCut}, receipts, closed ?? Array.Empty<string>());

        var withPay = baseNotices.Append(paid).ToArray();
        var selected = Select(withPay).Intent;
        require(Select(baseNotices).Intent?.BusinessKey == "new/work" && selected?.BusinessKey == "renew/work" &&
            selected.Action == WageWorkDecision.RequestAction && selected.BasisIds.Contains("renew-offer"),
            "direct knowledge of prior payment unlocks independent funded renewal instead of alternative");
        require(Select(baseNotices.Append(refused).ToArray()).Intent?.BusinessKey == "new/work" &&
            Select(new[] {oldOffer, refused}, candidates: new[] {options[0]}).Intent == null,
            "a received refusal closes its own offer and leaves genuinely independent work open");
        require(Select(withPay, free: 1).Intent == null && Select(withPay, payee: "region:nanjing").Intent == null,
            "already occupied hours or wrong wage ownership cannot authorize work");
        require(new[] {
                Notice(nextCut, WageWorkDecision.OutcomeTopic, "result", "old", "old/work", "old-offer", "paid"),
                Notice(payCut, WageWorkDecision.OutcomeTopic, "result", "old", "old/work", "old-offer", "paid", recipient: "region:nanjing"),
                Notice(payCut, WageWorkDecision.OutcomeTopic, "result", "old", "old/work", "old-offer", "paid", status: "pending"),
                Notice(payCut, WageWorkDecision.OutcomeTopic, "result", "old", "different-work", "old-offer", "paid"),
                Notice(payCut, WageWorkDecision.OutcomeTopic, "result", "old", "old/work", "old-offer", "paid", source: "region:elsewhere"),
                Notice(payCut, WageWorkDecision.OutcomeTopic, "result", "old", "old/work", "old-offer", "paid", through: 11)
            }.All(invalid => Select(baseNotices.Append(invalid).ToArray()).Intent?.BusinessKey == "new/work"),
            "future, regional, pending, other-job, other-employer or expired payment cannot unlock renewal");
        var additionalPay = Notice(payCut, WageWorkDecision.OutcomeTopic, "result-copy", "old", "old/work", "old-offer", "paid");
        var additionalOffer = Notice(currentCut, WageWorkDecision.OfferTopic, "renew-offer-copy", "renew", "renew/work", prior: "result-copy");
        var repeated = withPay.Append(paid).Append(additionalPay).Append(additionalOffer).Reverse().ToArray();
        var reissued = options.Append(Job("renew", "renew/work", "renew-offer-copy", 20,
            WageWorkDecision.RenewalApproach)).Reverse().ToArray();
        require(Select(repeated, candidates: reissued).Intent?.Id == selected.Id &&
            Select(withPay, closed: new[] {"renew/work"}).Intent?.BusinessKey == "new/work",
            "repeated receipts preserve the decision and already claimed work cannot be chosen again");
        require(new[] {
                Notice(currentCut, WageWorkDecision.OfferTopic, "new-offer", "alternative", "new/work", recipient: "region:nanjing"),
                Notice(currentCut, WageWorkDecision.OfferTopic, "new-offer", "alternative", "new/work", through: 11)
            }.All(invalid => Select(new[] {invalid}).Intent == null),
            "regional or expired job notices never become the group's current offer");
    }
}
