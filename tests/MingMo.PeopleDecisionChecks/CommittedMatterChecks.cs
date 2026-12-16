using System;
using System.Linq;
using MingMo.Core.People.Decisions;

internal static class CommittedMatterChecks
{
    internal static void Run(Action<bool, string> require)
    {
        const string office = "region:host";
        const string group = "group:arrival/original-ticket";
        const string topic = "arrival_status_review_offer";
        var old = new DecisionReadPoint("world", "old", 1, 12, DecisionReadPhase.DayClosed);
        var corrected = new DecisionReadPoint("world", "corrected", 2, 13, DecisionReadPhase.DayClosed);
        var lateCopy = new DecisionReadPoint("world", "late", 3, 14, DecisionReadPhase.DayClosed);
        var cut = new DecisionReadPoint("world", "cut", 4, 15, DecisionReadPhase.DayClosed);
        var actor = new PersonDecisionContext { ActorKind = DecisionActorKind.Group, ActorId = "arrival/original-ticket",
            Address = group, Day = cut.Day, Resolution = "arrival_group" };
        CommittedDecisionNotice Notice(DecisionReadPoint at, string id, string terms, string key,
            string response = "allowed", string destination = group, int through = 16,
            string originalTopic = topic) => new CommittedDecisionNotice(at, new DecisionNotice {
                Id = id, Source = office, Recipient = destination, Topic = originalTopic, SubjectId = terms,
                ReferenceId = key, Response = response, SentDay = 11, ReceivedDay = at.Day,
                ThroughDay = through, Status = "received"
            });

        var booking = Notice(old, "old-delivery", "meeting-terms-1", "review-a");
        var refused = Notice(corrected, "refusal-delivery", "meeting-terms-2", "review-a", "refused", through: 14);
        var delayed = Notice(lateCopy, "late-delivery", "meeting-terms-1", "review-a");
        var sibling = Notice(lateCopy, "other-delivery", "meeting-b-terms", "review-b");
        var revisions = new[] {
            new CommittedMatterRevision(office, "review-a", "meeting-terms-1", 1),
            new CommittedMatterRevision(office, "review-a", "meeting-terms-2", 2, "meeting-terms-1"),
            new CommittedMatterRevision(office, "review-b", "meeting-b-terms", 1)
        };
        var raw = new[] {delayed, sibling, booking, refused};
        var ancestors = new[] {old, corrected, lateCopy};
        var bound = DecisionCutoff.Bind(actor, cut, cut, ancestors, raw);
        var heads = CommittedMatter.Read(bound, topic, raw.Reverse(), revisions);
        require(heads[(office,"review-a")].Response == "refused" &&
            !heads[(office,"review-a")].Allows("meeting-terms-1", "allowed", cut.Day) &&
            heads[(office,"review-b")].Allows("meeting-b-terms", "allowed", cut.Day),
            "non-work refusal freezes the original matter even after the refusal window and leaves its sibling available");

        var wrong = Notice(corrected, "wrong-destination", "meeting-terms-2", "review-a", "refused", destination: "region:host");
        var wrongTopic = Notice(corrected, "wrong-topic", "meeting-terms-2", "review-a", "refused", originalTopic: "group_paid_work_offer");
        var filtered = raw.Where(n => n != refused).Append(wrong).Append(wrongTopic).ToArray();
        var nonMatching = CommittedMatter.Read(DecisionCutoff.Bind(actor, cut, cut, ancestors, filtered), topic, filtered, revisions);
        require(nonMatching[(office,"review-a")].ReceiptId == "old-delivery" &&
            nonMatching[(office,"review-a")].Allows("meeting-terms-1", "allowed", cut.Day),
            "neither the region inbox nor a different domain topic can supply the group's correction");

        var scoped = new[] {
            Notice(old, "a-v1", "v1", "review-a"),
            Notice(corrected, "a-v2", "v2", "review-a"),
            Notice(lateCopy, "b-v1", "v1", "review-b")
        };
        var scopedRevisions = new[] {
            new CommittedMatterRevision(office, "review-a", "v1", 1),
            new CommittedMatterRevision(office, "review-a", "v2", 2, "v1"),
            new CommittedMatterRevision(office, "review-b", "v1", 1)
        };
        var independent = CommittedMatter.Read(DecisionCutoff.Bind(actor, cut, cut, ancestors, scoped),
            topic, scoped, scopedRevisions);
        require(independent[(office,"review-a")].ReceiptId == "a-v2" &&
            !independent[(office,"review-a")].Allows("v1", "allowed", cut.Day) &&
            independent[(office,"review-b")].Allows("v1", "allowed", cut.Day),
            "the same issuer can correct a local version id shared by two independent matters");

        var inconsistent = Notice(lateCopy, "mutated-copy", "meeting-terms-1", "review-a", through: 19);
        var disputed = filtered.Append(inconsistent).ToArray();
        var conflict = CommittedMatter.Read(DecisionCutoff.Bind(actor, cut, cut, ancestors, disputed), topic, disputed, revisions);
        require(conflict[(office,"review-a")].SubjectId == null &&
            conflict[(office,"review-b")].Allows("meeting-b-terms", "allowed", cut.Day),
            "same revision with contradictory validity is unavailable without blocking another matter");
    }
}
