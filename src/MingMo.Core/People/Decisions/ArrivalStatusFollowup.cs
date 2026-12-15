using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Decisions
{
    public static class ArrivalStatusFollowup
    {
        public const string ResultTopic = "arrival_status_review_result";
        public const string RequestAction = "request_arrival_status_receipt_copy";
        // Used only in the decision projection of an authenticated copy.
        public const string CopyResultTopic = "arrival_status_receipt_copy_result";
        public const string RetryAction = "request_arrival_status_receipt_redelivery";

        // The caller supplies the group's own submitted request and a lawful
        // window to obtain its existing result. No new review is proposed.
        public static DecisionResult Select(PersonDecisionContext actor, DecisionReadPoint cut,
            string ticket, string change, string localOffice, string host, string originalRequestId,
            DecisionReadPoint originalRequestAt, int fromDay, int throughDay, bool authorityCurrent,
            bool requestAlreadyPosted, IEnumerable<DecisionReadPoint> committedAncestors,
            IEnumerable<CommittedDecisionNotice> received)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (actor.ActorKind != DecisionActorKind.Group || actor.PlayerControlled ||
                string.IsNullOrWhiteSpace(ticket) || string.IsNullOrWhiteSpace(change) ||
                string.IsNullOrWhiteSpace(localOffice) || actor.Address == localOffice ||
                string.IsNullOrWhiteSpace(host) || fromDay < 1 || throughDay < fromDay)
                throw new ArgumentException("A receipt follow-up requires the original group, matter, office and window.");

            var notices = received.ToArray();
            var pendingReceipt = new DecisionCommitment {
                Id = originalRequestId, GoalId = "obtain_original_status_result",
                OpportunityId = originalRequestId, ThroughDay = throughDay
            };
            var context = DecisionCutoff.Bind(actor, cut, cut, committedAncestors, notices, pendingReceipt);
            if (string.IsNullOrWhiteSpace(originalRequestId) || !context.HasCommit(originalRequestAt))
                return Hold("original_status_request_unproven");

            if (HasResult(context, notices, ticket, change, localOffice, ResultTopic, originalRequestId, originalRequestAt))
                return Hold("original_status_result_received");
            if (!authorityCurrent) return Hold("status_receipt_copy_no_current_authority");
            if (requestAlreadyPosted) return Hold("status_receipt_copy_already_requested");
            if (actor.Day < fromDay || actor.Day > throughDay)
                return Hold("outside_status_receipt_copy_window");

            return context.Select(cut, new[] { new DecisionOpportunity {
                Id = pendingReceipt.OpportunityId, BusinessKey = change, GoalId = pendingReceipt.GoalId,
                Action = RequestAction, TargetId = localOffice, PlaceId = host, Approach = "ask_for_original_receipt",
                FromDay = fromDay, ThroughDay = throughDay
            } });
        }

        // The World supplies the group's own inquiry and its lawful delivery
        // evidence. A missing receipt shows no outcome, success or loss.
        public static DecisionResult SelectDeliveryRetry(PersonDecisionContext actor, DecisionReadPoint cut,
            string ticket, string change, string localOffice, string host, string originalRequestId,
            DecisionReadPoint originalRequestAt, string firstInquiryId, DecisionReadPoint firstInquiryAt,
            DecisionReadPoint firstInquiryReachedAt, int retryFromDay, int retryThroughDay, bool authorityCurrent,
            bool retryAlreadyPosted, IEnumerable<DecisionReadPoint> committedAncestors,
            IEnumerable<CommittedDecisionNotice> received)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (actor.ActorKind != DecisionActorKind.Group || actor.PlayerControlled ||
                string.IsNullOrWhiteSpace(ticket) || string.IsNullOrWhiteSpace(change) ||
                string.IsNullOrWhiteSpace(localOffice) || actor.Address == localOffice ||
                string.IsNullOrWhiteSpace(host) || retryFromDay < 1 || retryThroughDay < retryFromDay)
                throw new ArgumentException("Redelivery requires the original group, matter, office and window.");

            var notices = received.ToArray();
            var pendingReceipt = new DecisionCommitment {
                Id = originalRequestId, GoalId = "obtain_original_status_result",
                OpportunityId = firstInquiryId, ThroughDay = retryThroughDay
            };
            var context = DecisionCutoff.Bind(actor, cut, cut, committedAncestors, notices, pendingReceipt);
            if (string.IsNullOrWhiteSpace(originalRequestId) || !context.HasCommit(originalRequestAt))
                return Hold("original_status_request_unproven");
            if (HasResult(context, notices, ticket, change, localOffice, ResultTopic, originalRequestId, originalRequestAt))
                return Hold("original_status_result_received");
            if (string.IsNullOrWhiteSpace(firstInquiryId) || firstInquiryId == originalRequestId ||
                !context.HasCommit(firstInquiryAt) || firstInquiryAt.Version <= originalRequestAt.Version)
                return Hold("status_receipt_copy_not_sent");
            bool inquiryReached = context.HasCommit(firstInquiryReachedAt) && firstInquiryReachedAt.Version > firstInquiryAt.Version;
            if (HasResult(context, notices, ticket, change, localOffice, CopyResultTopic,
                    firstInquiryId, inquiryReached ? firstInquiryReachedAt : firstInquiryAt))
                return Hold("status_receipt_copy_received");
            if (!inquiryReached) return Hold("status_receipt_copy_inquiry_delivery_unproven");
            if (!authorityCurrent) return Hold("status_receipt_copy_no_current_authority");
            if (retryAlreadyPosted) return Hold("status_receipt_redelivery_already_requested");
            if (actor.Day < retryFromDay || actor.Day > retryThroughDay || actor.Day <= firstInquiryReachedAt.Day)
                return Hold("outside_status_receipt_redelivery_window");

            return context.Select(cut, new[] { new DecisionOpportunity {
                Id = pendingReceipt.OpportunityId, BusinessKey = change, GoalId = pendingReceipt.GoalId,
                Action = RetryAction, TargetId = localOffice, PlaceId = host, Approach = "ask_to_redeliver_original_receipt",
                FromDay = retryFromDay, ThroughDay = retryThroughDay
            } });
        }

        private static bool HasResult(CommittedDecisionContext context, IEnumerable<CommittedDecisionNotice> notices,
            string ticket, string change, string office, string topic, string priorId, DecisionReadPoint priorAt) =>
            notices.Any(row => context.Knows(row) && row.Commit.Version > priorAt.Version &&
                row.Notice.Topic == topic && row.Notice.Source == office && row.Notice.SubjectId == ticket &&
                row.Notice.ReferenceId == change && row.Notice.PriorReceiptId == priorId &&
                row.Notice.Response == "performed" && row.Notice.SentDay >= priorAt.Day);

        private static DecisionResult Hold(string reason) =>
            new DecisionResult(null, reason, Array.Empty<CandidateEvaluation>());
    }
}
