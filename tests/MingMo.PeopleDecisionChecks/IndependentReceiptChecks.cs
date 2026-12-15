using System;
using System.Linq;
using MingMo.Core.People.Decisions;

internal static class IndependentReceiptChecks
{
    internal static void Run(Action<bool, string> require)
    {
        const string holder = "wage:jianghuai:textile_workers";
        const string address = "group:" + holder;
        const string payer = "region:jianghuai", seller = "region:jianghuai";
        const string quoteTopic = "worker_food_offer", paymentTopic = "wage_group_pay_received";
        const string payId = "salary-received", quoteId = "grain-quote";
        const string payBasis = "private-work/jianghuai/1", quoteBasis = "local-grain/jianghuai/1";
        var quotedAt = new DecisionReadPoint("world", "D29-closed", 1, 29, DecisionReadPhase.DayClosed);
        var paidAt = new DecisionReadPoint("world", "D30-closed", 2, 30, DecisionReadPhase.DayClosed);
        var early = new DecisionReadPoint("world", "D31-early", 3, 31, DecisionReadPhase.P1Committed);
        var deliveredAt = new DecisionReadPoint("world", "D31-delivered", 4, 31, DecisionReadPhase.P2Committed);
        var divergent = new DecisionReadPoint("world", "D31-another-branch", 4, 31, DecisionReadPhase.P2Committed);

        PersonDecisionContext Holder() => new PersonDecisionContext {
            ActorId = holder, Address = address, ActorKind = DecisionActorKind.Group, Day = 31, Resolution = "wage_group"
        };
        var quote = new CommittedDecisionNotice(quotedAt, new DecisionNotice {
            Id = quoteId, Source = seller, Recipient = address, Topic = quoteTopic, SubjectId = holder,
            ReferenceId = quoteBasis, SentDay = 28, ReceivedDay = 29, ThroughDay = 33, Status = "received"
        });
        CommittedDecisionNotice Payment(DecisionReadPoint at, string recipient = address, string reference = payBasis,
            string source = payer, int through = 31, string status = "received") => new CommittedDecisionNotice(at,
                new DecisionNotice {Id = payId, Source = source, Recipient = recipient, Topic = paymentTopic,
                    SubjectId = holder, ReferenceId = reference, SentDay = 30, ReceivedDay = at.Day,
                    ThroughDay = through, Status = status});
        DecisionOpportunity Purchase(DecisionNoticeRequirement second) => new DecisionOpportunity {
            Id = "buy-grain", Action = "request_wage_group_food", TargetId = seller, PlaceId = "jianghuai",
            Approach = "buy_from_legal_quote", FromDay = 31, ThroughDay = 33, Utility = 2,
            RequiredNoticeId = quoteId, NoticeSource = seller, NoticeTopic = quoteTopic,
            NoticeSubjectId = holder, NoticeReferenceId = quoteBasis, AdditionalNotice = second
        };
        var needBoth = Purchase(new DecisionNoticeRequirement(payId, payer, paymentTopic, holder, payBasis));
        var existingStock = new DecisionOpportunity { Id = "use-grain", Action = "use_wage_group_stock", TargetId = holder,
            PlaceId = "jianghuai", Approach = "own_stock", FromDay = 31, ThroughDay = 33, Utility = 1 };
        var prior = new[] {quotedAt, paidAt, early};
        var payment = Payment(deliveredAt);
        DecisionResult Select(DecisionReadPoint cut, DecisionReadPoint[] ancestors,
            CommittedDecisionNotice[] mail, params DecisionOpportunity[] options) => DecisionCutoff.Bind(
                Holder(), cut, cut, ancestors, mail).Select(cut, options);

        var both = Select(deliveredAt, prior, new[] {quote, payment}, needBoth).Intent;
        require(both?.Action == "request_wage_group_food" && both.ThroughDay == 31 &&
            both.BasisIds.SequenceEqual(new[] {quoteId, payId}) &&
            both.Id == Select(deliveredAt, prior, new[] {payment, quote, payment}, needBoth).Intent.Id,
            "two independent current receipts enter one choice and set its earliest deadline");

        require(Select(early, prior.Take(2).ToArray(), new[] {quote, payment}, needBoth, existingStock)
                .Intent?.Action == existingStock.Action &&
            Select(deliveredAt, prior, new[] {payment}, needBoth).Intent == null &&
            Select(deliveredAt, prior, new[] {quote}, needBoth, existingStock).Intent?.Action == existingStock.Action,
            "previous-month payment and current-day pending knowledge cannot authorize the new wage purchase without both receipts");

        require(new[] { Payment(divergent), Payment(deliveredAt, recipient: "region:jianghuai"),
                Payment(deliveredAt, reference: "other-wage"), Payment(deliveredAt, source: "region:elsewhere"),
                Payment(deliveredAt, through: 30), Payment(deliveredAt, status: "withheld") }
            .All(missing => Select(deliveredAt, prior, new[] {quote, missing}, needBoth).Intent == null),
            "wrong branch, recipient, payer, settlement, deadline or undelivered wage receipt cannot change the choice");

        var sameEvidence = Purchase(new DecisionNoticeRequirement(quoteId, seller, quoteTopic, holder, quoteBasis));
        var unbound = Holder();
        unbound.Notices = new[] {quote.Notice, payment.Notice};
        require(Select(deliveredAt, prior, new[] {quote}, sameEvidence).Intent == null &&
            PersonDecision.Select(unbound, new[] {needBoth}).Intent == null &&
            Select(deliveredAt, prior, new[] {quote}, Purchase(null)).Intent?.ThroughDay == 33,
            "a repeated primary or unbound receipt is not independent; the original one-receipt path remains compatible");
    }
}
