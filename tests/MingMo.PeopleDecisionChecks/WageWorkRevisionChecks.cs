using System;
using System.Linq;
using MingMo.Core.People.Decisions;

internal static class WageWorkRevisionChecks
{
    internal static void Run(Action<bool, string> require)
    {
        const string holder = "wage:nanjing:textile_workers";
        const string address = "group:" + holder;
        const string employer = "private:nanjing:workshop";
        var corrected = new DecisionReadPoint("world", "correction", 1, 12, DecisionReadPhase.DayClosed);
        var second = new DecisionReadPoint("world", "second", 2, 13, DecisionReadPhase.DayClosed);
        var delayed = new DecisionReadPoint("world", "late-original", 3, 14, DecisionReadPhase.DayClosed);
        var now = new DecisionReadPoint("world", "now", 4, 15, DecisionReadPhase.DayClosed);
        var actor = new PersonDecisionContext {
            ActorKind = DecisionActorKind.Group, ActorId = holder, Address = address, Day = 15,
            Resolution = "wage_group", Health = new HealthDecisionInput { PerceivedWorkHours = 2 }
        };

        CommittedDecisionNotice Offer(DecisionReadPoint at, string id, string terms, string business, int through = 16) =>
            new CommittedDecisionNotice(at, new DecisionNotice {
                Id = id, Topic = WageWorkDecision.OfferTopic, Source = employer, Recipient = address,
                SubjectId = terms, ReferenceId = business, Status = "received",
                SentDay = 10, ReceivedDay = at.Day, ThroughDay = through
            });
        DecisionOpportunity Job(string terms, string business, string notice, int value) => new DecisionOpportunity {
            Id = terms, BusinessKey = business, Action = WageWorkDecision.RequestAction, TargetId = employer,
            PlaceId = "nanjing", Approach = "new_paid_work", WorkHours = 1, Utility = value,
            FromDay = 15, ThroughDay = 16, RequiredNoticeId = notice, NoticeTopic = WageWorkDecision.OfferTopic,
            NoticeSource = employer, NoticeSubjectId = terms, NoticeReferenceId = business
        };

        var a1 = Offer(delayed, "late-delivery-a", "terms-a1", "weave-a");
        var a2 = Offer(corrected, "delivery-correction-a", "terms-a2", "weave-a");
        var b1 = Offer(second, "delivery-b", "terms-b1", "weave-b");
        var revA1 = new WageWorkOfferRevision(employer, "weave-a", "terms-a1", 1);
        var revA2 = new WageWorkOfferRevision(employer, "weave-a", "terms-a2", 2, "terms-a1");
        var revB1 = new WageWorkOfferRevision(employer, "weave-b", "terms-b1", 1);
        var revisions = new[] {revA1, revA2, revB1};
        var choices = new[] {
            Job("terms-a1", "weave-a", a1.Notice.Id, 99), Job("terms-a2", "weave-a", a2.Notice.Id, 20),
            Job("terms-b1", "weave-b", b1.Notice.Id, 10)
        };
        DecisionResult Select(CommittedDecisionNotice[] mail, WageWorkOfferRevision[] versions,
            DecisionOpportunity[] jobs = null, string[] unavailable = null) => WageWorkDecision.Select(actor,
                now, holder, 2, jobs ?? choices, new[] {corrected, second, delayed},
                mail, unavailable ?? Array.Empty<string>(), versions);

        var unordered = new[] {b1, a1, a2};
        var both = Select(unordered, revisions);
        require(both.Intent?.OpportunityId == "terms-a2" &&
            both.Evaluations.Select(e => e.OpportunityId).SequenceEqual(new[] {"terms-a2", "terms-b1"}) &&
            Select(unordered.Reverse().ToArray(), revisions.Reverse().ToArray(), choices.Reverse().ToArray())
                .Intent?.Id == both.Intent.Id,
            "two different employer matters survive reversed order, but the late old terms do not");
        require(Select(new[] {a2, b1}, revisions).Intent?.Id == both.Intent.Id &&
            Select(new[] {a1, b1}, revisions).Intent?.OpportunityId == "terms-a1",
            "known correction can arrive before the original; an undelivered correction cannot decide");
        var resent = Offer(delayed, "resend-a2", "terms-a2", "weave-a");
        require(Select(unordered.Append(resent).ToArray(), revisions.Append(revA2).ToArray(),
                choices.Append(Job("terms-a2", "weave-a", resent.Notice.Id, 20)).ToArray())
                .Intent?.Id == both.Intent.Id &&
            Select(unordered.Append(resent).ToArray(), revisions, unavailable: new[] {"weave-a"})
                .Intent?.BusinessKey == "weave-b",
            "same terms retransmission keeps one matter and a submitted matter cannot be chosen again");
        var mistaken = new WageWorkOfferRevision(employer, "weave-a", "terms-a2", 2, "terms-b1");
        require(Select(unordered, new[] {revA1, mistaken, revB1}).Evaluations
                .Select(e => e.OpportunityId).SequenceEqual(new[] {"terms-a1", "terms-b1"}),
            "a correction referring across matters cannot replace either legitimate set of terms");
        require(Select(new[] {a1, Offer(corrected, a2.Notice.Id, "terms-a2", "weave-a", through: 14), b1},
                revisions).Intent?.BusinessKey == "weave-b",
            "expired corrected terms do not revive the late old version or suppress the other matter");

        var paid = new CommittedDecisionNotice(now, new DecisionNotice {
            Id = "paid-a", Topic = WageWorkDecision.OutcomeTopic, Source = employer, Recipient = address,
            SubjectId = "terms-a1", ReferenceId = "weave-a", PriorReceiptId = a1.Notice.Id,
            Status = "received", Response = "paid", SentDay = 14, ReceivedDay = 15, ThroughDay = 14
        });
        require(Select(unordered.Append(paid).ToArray(), revisions).Intent?.BusinessKey == "weave-b",
            "evidence of actual prior payment closes the whole versioned matter even after that notice expires");
    }
}
