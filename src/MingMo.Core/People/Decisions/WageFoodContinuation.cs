using System;
using System.Linq;

namespace MingMo.Core.People.Decisions
{
    // The confirmation describes a prior purchase. No stock, credit, or future
    // permission is attached to it. Current custody remains a settlement input.
    public sealed class WageFoodConfirmation
    {
        internal WageFoodConfirmation(string holder, string region, string purchaseId, string priorIntentId,
            string priorBusinessKey, string nextOpportunityId, CommittedDecisionNotice receipt)
        {
            Holder = holder; Region = region; PurchaseId = purchaseId; PriorIntentId = priorIntentId;
            PriorBusinessKey = priorBusinessKey; NextOpportunityId = nextOpportunityId; Receipt = receipt;
            ReceiptId = receipt.Notice.Id;
        }

        public string Holder { get; }
        public string Region { get; }
        public string PurchaseId { get; }
        public string PriorIntentId { get; }
        public string PriorBusinessKey { get; }
        public string NextOpportunityId { get; }
        public CommittedDecisionNotice Receipt { get; }
        public string ReceiptId { get; }

        internal bool Applies(PersonDecisionContext actor, DecisionOpportunity opportunity) =>
            actor.ReadAt != null && actor.ActorKind == DecisionActorKind.Group && actor.ActorId == Holder &&
            opportunity.Id == NextOpportunityId && opportunity.TargetId == Holder && opportunity.PlaceId == Region &&
            opportunity.Action == "use_wage_group_stock" &&
            (opportunity.BusinessKey.Length == 0 || opportunity.BusinessKey == NextOpportunityId) &&
            actor.ReceiptCommittedAt?.Invoke(ReceiptId, Receipt.Commit) == true &&
            actor.Notices.Any(n => n.Id == ReceiptId && n.Recipient == actor.Address &&
                n.Source == "region:" + Region && n.Topic == "wage_group_food_outcome" &&
                n.SubjectId == opportunity.Id && n.ReceivedDay == Receipt.Commit.Day &&
                PersonDecision.Delivered(actor, n) && n.ThroughDay >= actor.Day);
    }

    public static class WageFoodContinuation
    {
        // currentUse and currentOwnedGrain are the still legal World/custody
        // projection. The caller proves that no intervening stock event broke
        // the identification of this acquisition. Do not infer units from a letter.
        public static WageFoodConfirmation Project(Observation row, Fact purchase, Fact priorDecision,
            Fact currentUse, long currentOwnedGrain, string region, string holder,
            DecisionReadPoint occurredAt, DecisionReadPoint receivedAt, int executionDay)
        {
            if (row?.Values == null || purchase == null || priorDecision == null || currentUse == null ||
                occurredAt == null || receivedAt == null || currentOwnedGrain < 1 ||
                string.IsNullOrWhiteSpace(region) || holder != "wage:" + region + ":" + WageLivelihoodRules.Group)
                return null;
            string intent = purchase.S("group_intent"), key = purchase.S("business_key");
            long units = purchase.N("grain"), paid = purchase.N("silver");
            if (purchase.Topic != "worker_food_purchased" || purchase.Subject != region ||
                purchase.S("buyer") != holder || purchase.S("seller") != region || units < currentOwnedGrain || paid < 1 ||
                string.IsNullOrWhiteSpace(intent) || string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(purchase.Basis) ||
                !purchase.Refs.Contains(key) || priorDecision.Topic != "wage_group_food_decision" ||
                priorDecision.Subject != region || priorDecision.S("holder") != holder ||
                priorDecision.S("action") != "request_wage_group_food" || priorDecision.S("intent") != intent ||
                priorDecision.N("settlement_day") != occurredAt.Day || priorDecision.N("units_requested") < units)
                return null;
            if (string.IsNullOrWhiteSpace(row.Id) || row.Status != "received" || row.Source != "region:" + region ||
                row.Recipient != "group:" + holder || row.Topic != "wage_group_food_outcome" ||
                row.BatchId != occurredAt.CommitId || row.SourceMonth < 1 || row.DueMonth < row.SourceMonth ||
                row.ReceivedMonth < row.DueMonth || row.SourceMonth * 30L != occurredAt.Day ||
                row.ReceivedMonth * 30L != receivedAt.Day || occurredAt.WorldKey != receivedAt.WorldKey ||
                occurredAt.Phase != DecisionReadPhase.DayClosed || receivedAt.Phase != DecisionReadPhase.DayClosed ||
                occurredAt.Version > receivedAt.Version || occurredAt.Version == receivedAt.Version && !occurredAt.Same(receivedAt) ||
                row.Values.N("as_of") != row.SourceMonth || purchase.N("as_of") != row.SourceMonth ||
                row.Values.S("buyer") != holder || row.Values.S("observation_key") != purchase.Topic ||
                row.Values.S("intent") != intent || row.Values.S("business_key") != key ||
                row.Values.N("grain") != units || row.Values.N("silver") != paid ||
                row.Values.Refs.Count != 1 || row.Values.Refs[0] != purchase.Basis)
                return null;
            if (currentUse.Topic != "worker_food_use" || currentUse.Subject != region ||
                currentUse.S("buyer") != holder || currentUse.N("grain") <= 0 ||
                string.IsNullOrWhiteSpace(currentUse.Basis) || currentUse.Basis == key ||
                currentUse.N("as_of") * 30L != executionDay || executionDay <= receivedAt.Day)
                return null;
            var receipt = new CommittedDecisionNotice(receivedAt, new DecisionNotice {
                Id = row.Id, Source = row.Source, Recipient = row.Recipient, Topic = row.Topic, SubjectId = currentUse.Basis,
                SentDay = occurredAt.Day, ReceivedDay = receivedAt.Day, ThroughDay = executionDay, Status = "received"
            });
            return new WageFoodConfirmation(holder, region, purchase.Basis, intent, key, currentUse.Basis, receipt);
        }
    }
}
