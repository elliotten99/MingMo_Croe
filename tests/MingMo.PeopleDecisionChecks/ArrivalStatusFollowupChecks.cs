using System;
using System.Linq;
using MingMo.Core.People.Decisions;

internal static class ArrivalStatusFollowupChecks
{
    internal static void Run(Action<bool, string> require)
    {
        const string ticket = "original-arrival";
        const string change = "original-arrival/change";
        const string request = "original-request";
        const string office = "region:host";
        const string group = "group:arrival/original-arrival";
        var posted = new DecisionReadPoint("world", "posted", 1, 41, DecisionReadPhase.DayClosed);
        var closed = new DecisionReadPoint("world", "prior", 2, 48, DecisionReadPhase.DayClosed);
        var cut = new DecisionReadPoint("world", "query", 3, 49, DecisionReadPhase.DayClosed);
        var later = new DecisionReadPoint("world", "later", 4, 50, DecisionReadPhase.DayClosed);
        var actor = new PersonDecisionContext { ActorKind = DecisionActorKind.Group, ActorId = "arrival/original-arrival",
            Address = group, Day = cut.Day, Resolution = "arrival_group" };

        CommittedDecisionNotice Receipt(DecisionReadPoint at, string id = "original-result",
            string recipient = group, string business = change, string prior = request,
            string response = "performed", string status = "received", string source = office,
            int sent = 47) => new CommittedDecisionNotice(at, new DecisionNotice {
                Id = id, Source = source, Recipient = recipient, Topic = ArrivalStatusFollowup.ResultTopic,
                SubjectId = ticket, ReferenceId = business, PriorReceiptId = prior, Response = response,
                Status = status, SentDay = sent, ReceivedDay = at.Day, ThroughDay = at.Day
            });

        DecisionResult Select(CommittedDecisionNotice[] mail, bool authorized = true, bool already = false,
            int start = 49, int through = 52, bool own = true) => ArrivalStatusFollowup.Select(
                actor, cut, ticket, change, office, "host", request, own ? posted : null, start, through,
                authorized, already, new[] {posted, closed}, mail);

        var noResult = Select(Array.Empty<CommittedDecisionNotice>());
        var actual = Receipt(closed);
        require(noResult.Intent?.Action == ArrivalStatusFollowup.RequestAction &&
            noResult.Intent.GoalId == "obtain_original_status_result" && noResult.Intent.WorkHours == 0 &&
            noResult.Intent.BusinessKey == change && noResult.Intent.OpportunityId == request &&
            noResult.Intent.BasisIds.SequenceEqual(new[] {request}) && actor.Commitment == null &&
            Select(new[] {actual}).Reason == "original_status_result_received",
            "received performed status satisfies the same group's commitment and suppresses a copy request");

        require(new[] {
                Receipt(later), Receipt(closed, recipient: "region:host"), Receipt(closed, prior: "other-request"),
                Receipt(closed, business: "other-change"), Receipt(closed, source: "region:elsewhere"),
                Receipt(closed, status: "pending"), Receipt(closed, response: "not_performed"),
                Receipt(closed, sent: 40)
            }.All(note => Select(new[] {note}).Intent?.Id == noResult.Intent.Id),
            "undelivered, premature, other-case and wrongly addressed outcomes cannot resolve the commitment");

        require(Select(new[] {actual, actual, Receipt(cut, id: "same-case-copy")}).Intent == null &&
            Select(Array.Empty<CommittedDecisionNotice>(), already: true).Reason == "status_receipt_copy_already_requested",
            "repeated actual outcomes and an already posted copy request do not start a new obligation");

        require(Select(Array.Empty<CommittedDecisionNotice>(), authorized: false).Intent == null &&
            Select(Array.Empty<CommittedDecisionNotice>(), start: 50).Intent == null &&
            Select(Array.Empty<CommittedDecisionNotice>(), start: 45, through: 48).Intent == null &&
            Select(Array.Empty<CommittedDecisionNotice>(), own: false).Intent == null,
            "current authority, proven original request and the configured follow-up window are mandatory");
    }
}
