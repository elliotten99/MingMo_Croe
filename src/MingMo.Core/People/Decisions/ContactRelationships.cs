using System;

namespace MingMo.Core.People.Decisions
{
    public enum ContactPerformance { Unknown, Fulfilled, Unfulfilled }

    // This is a projection of completed settlement, supplied by its owner.
    // Same-site presence, office fund approval and a reply are not performance.
    public sealed class ContactPerformanceEvidence
    {
        public string FactId { get; set; } = "";
        public string BusinessKey { get; set; } = "";
        public string RequestIntentId { get; set; } = "";
        public string RequesterId { get; set; } = "";
        public string RespondentId { get; set; } = "";
        public string AuthorityAddress { get; set; } = "";
        public string ResponsibleActorId { get; set; } = "";
        public long ActualUnits { get; set; }
        public ContactPerformance Status { get; set; }
        public DecisionReadPoint OccurredAt { get; set; }
    }

    // Directional latest view. World or its archive owns facts, delivery and
    // unsettled obligations. This row keeps one current value and two references.
    public sealed class ContactRelationship
    {
        internal ContactRelationship(ContactParty from, ContactParty to, int trust, DecisionReadPoint lastCommit,
            DecisionReadPoint knownAt, string fact, string receipt)
        {
            From = from; To = to; Trust = trust; LastCommit = lastCommit; KnownAt = knownAt;
            FactId = fact; ReceiptId = receipt;
        }

        public ContactParty From { get; }
        public ContactParty To { get; }
        public int Trust { get; }
        public DecisionReadPoint LastCommit { get; }
        public DecisionReadPoint KnownAt { get; }
        public string FactId { get; }
        public string ReceiptId { get; }

        public KnownRelationship ForDecision(CommittedDecisionContext observer) =>
            observer != null && From.Matches(observer) && observer.HasCommit(LastCommit) && observer.HasCommit(KnownAt)
                ? ProjectKnownRelationship() : null;

        internal KnownRelationship ProjectKnownRelationship() => new KnownRelationship {
            ActorId = From.ActorId, TargetId = To.ActorId, Trust = Trust, BasisId = FactId, DeliveredContact = this
        };
    }

    public static class ContactRelationships
    {
        public const string OutcomeTopic = "contact_outcome";

        public static ContactRelationship Apply(CommittedDecisionContext observer, BilateralRequest request,
            ContactPerformanceEvidence actual, CommittedDecisionNotice delivery, ContactRelationship prior,
            int fulfillmentIncrease, int accountableFailureDecrease, int limit)
        {
            if (observer == null || request == null) throw new ArgumentNullException();
            if (fulfillmentIncrease < 0 || accountableFailureDecrease < 0 || limit < 1)
                throw new ArgumentOutOfRangeException(nameof(limit));
            bool fromRequester = request.Requester.Matches(observer);
            bool fromRespondent = request.Respondent.Matches(observer);
            if (!fromRequester && !fromRespondent) return prior;
            var from = fromRequester ? request.Requester : request.Respondent;
            var to = fromRequester ? request.Respondent : request.Requester;
            if (prior != null && (!prior.From.Matches(observer) || prior.To.ActorId != to.ActorId ||
                prior.To.Address != to.Address || prior.To.Kind != to.Kind || !observer.HasCommit(prior.LastCommit) ||
                !observer.HasCommit(prior.KnownAt)))
                throw new ArgumentException("A relationship projection belongs to one direction.");
            if (from.Kind != to.Kind || actual?.OccurredAt == null || delivery == null ||
                !observer.HasCommit(request.Intent.ReadAt) || !observer.HasCommit(actual.OccurredAt) ||
                !observer.Knows(delivery) || delivery.Commit.Version < actual.OccurredAt.Version ||
                actual.OccurredAt.Day < request.Intent.CreatedDay || actual.BusinessKey != request.BusinessKey ||
                actual.RequestIntentId != request.Intent.Id ||
                actual.RequesterId != request.Requester.ActorId || actual.RespondentId != request.Respondent.ActorId ||
                string.IsNullOrWhiteSpace(actual.FactId) || string.IsNullOrWhiteSpace(actual.AuthorityAddress) ||
                prior != null && (prior.FactId == actual.FactId || prior.LastCommit.Version >= actual.OccurredAt.Version))
                return prior;
            var n = delivery.Notice;
            if (n.Source != actual.AuthorityAddress || n.Recipient != from.Address || n.Topic != OutcomeTopic ||
                n.SubjectId != request.BusinessKey || n.ReferenceId != actual.FactId || n.SentDay < actual.OccurredAt.Day ||
                n.Response != (actual.Status == ContactPerformance.Fulfilled ? "fulfilled" : "unfulfilled"))
                return prior;

            int change = actual.Status == ContactPerformance.Fulfilled && actual.ActualUnits > 0
                ? fulfillmentIncrease
                : from.Kind == DecisionActorKind.Person && actual.Status == ContactPerformance.Unfulfilled &&
                    actual.ActualUnits == 0 && actual.ResponsibleActorId == to.ActorId ? -accountableFailureDecrease : 0;
            if (change == 0) return prior;
            int trust = (int)Math.Max(-limit, Math.Min(limit, (long)(prior?.Trust ?? 0) + change));
            return new ContactRelationship(from, to, trust, actual.OccurredAt, delivery.Commit, actual.FactId, n.Id);
        }
    }
}
