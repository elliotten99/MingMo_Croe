using System;
using System.Linq;
using MingMo.Core.People.Decisions;

internal static class ArrivalStatusRedeliveryChecks
{
    internal static void Run(Action<bool, string> require)
    {
        Exercise(require, 11, "mid-month");
        Exercise(require, 29, "cross-month");
    }

    private static void Exercise(Action<bool, string> require, int firstDay, string scenario)
    {
        const string ticket = "original-arrival";
        const string change = "original-arrival/change";
        const string originalRequest = "original-request";
        const string firstInquiry = "first-inquiry";
        const string office = "region:host";
        const string address = "group:arrival/original-arrival";

        DecisionReadPoint At(string id, long version, int day, DecisionReadPhase phase = DecisionReadPhase.DayClosed) =>
            new DecisionReadPoint("status-redelivery", id, version, day, phase);
        var originalAt = At("original-request-sent", 1, firstDay - 3);
        var inquiryAt = At("copy-inquiry-sent", 2, firstDay);
        var reachedAt = At("copy-inquiry-acknowledged", 3, firstDay + 1);
        var p1 = At("receipt-day-p1", 4, firstDay + 3, DecisionReadPhase.P1Committed);
        var receivedAt = At("receipt-day-p2", 5, firstDay + 3, DecisionReadPhase.P2Committed);
        var otherBranch = At("other-receive", 5, firstDay + 3, DecisionReadPhase.P2Committed);
        var retryAt = At("retry-day", 6, firstDay + 4);
        var lateAt = At("later-receive", 7, firstDay + 5);
        var baseHistory = new[] {originalAt, inquiryAt, reachedAt};
        var history = baseHistory.Append(p1).Append(receivedAt).ToArray();
        var latestHistory = history.Append(retryAt).ToArray();

        CommittedDecisionNotice Note(DecisionReadPoint at, string id = "copy",
            string recipient = address, string reference = change, string prior = firstInquiry,
            string status = "received", string topic = ArrivalStatusFollowup.CopyResultTopic) =>
            new CommittedDecisionNotice(at, new DecisionNotice {
                Id = id, Source = office, Recipient = recipient, Topic = topic, SubjectId = ticket,
                ReferenceId = reference, PriorReceiptId = prior, Status = status, Response = "performed",
                SentDay = firstDay + 2, ReceivedDay = at.Day, ThroughDay = at.Day
            });

        DecisionResult Decide(DecisionReadPoint cut, DecisionReadPoint[] ancestors,
            CommittedDecisionNotice[] received = null, bool acknowledged = true, bool authority = true, bool posted = false) =>
            ArrivalStatusFollowup.SelectDeliveryRetry(new PersonDecisionContext {
                    ActorKind = DecisionActorKind.Group, ActorId = "arrival/original-arrival",
                    Address = address, Day = cut.Day, Resolution = "arrival_group"
                }, cut, ticket, change, office, "host", originalRequest, originalAt, firstInquiry, inquiryAt,
                acknowledged ? reachedAt : null, firstDay + 4, firstDay + 5, authority, posted, ancestors,
                received ?? Array.Empty<CommittedDecisionNotice>());

        var actual = Note(receivedAt);
        var before = Decide(p1, baseHistory, new[] {actual});
        var receivedToday = Decide(receivedAt, baseHistory.Append(p1).ToArray(), new[] {actual});
        var ordinary = Decide(retryAt, history, new[] {actual, actual});
        var missing = Decide(retryAt, history);
        require(before.Reason == "outside_status_receipt_redelivery_window" && before.Intent == null &&
            receivedToday.Reason == "status_receipt_copy_received" && ordinary.Reason == "status_receipt_copy_received" &&
            ordinary.Intent == null && missing.Intent?.Action == ArrivalStatusFollowup.RetryAction &&
            missing.Intent.BusinessKey == change && missing.Intent.OpportunityId == firstInquiry &&
            missing.Intent.BasisIds.SequenceEqual(new[] {originalRequest}) && missing.Intent.WorkHours == 0,
            scenario + " valid copy closes at its actual phase; without delivery only a timed redelivery can be chosen");

        require(new[] { Note(receivedAt, recipient: "region:host"), Note(otherBranch),
                Note(receivedAt, prior: "other-inquiry"), Note(receivedAt, reference: "other-case"),
                Note(receivedAt, status: "withheld"), Note(lateAt) }
            .All(invalid => Decide(retryAt, history, new[] {invalid}).Intent?.Id == missing.Intent.Id),
            scenario + " wrong address, scope, lineage or unreceived copy cannot change the same choice");

        require(Decide(retryAt, history, acknowledged: false).Intent == null &&
            Decide(retryAt, history, new[] {actual}, acknowledged: false).Reason == "status_receipt_copy_received" &&
            Decide(retryAt, history, authority: false).Intent == null &&
            Decide(retryAt, history, posted: true).Intent == null &&
            Decide(lateAt, latestHistory, new[] {Note(lateAt, id: "late"), actual}, posted: true)
                .Reason == "status_receipt_copy_received",
            scenario + " unconfirmed and already posted inquiries do not repeat, but an actual copy can still close");

        var lateOriginal = Note(lateAt, id: "original-result", prior: originalRequest, topic: ArrivalStatusFollowup.ResultTopic);
        require(Decide(lateAt, latestHistory, new[] {lateOriginal}, acknowledged: false, posted: true)
                .Reason == "original_status_result_received",
            scenario + " the genuine original can close the commitment without a redelivery");
    }
}
