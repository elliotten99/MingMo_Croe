using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Livelihood
{
    public enum ActionKind { Wait, UseStock, RequestFoodPurchase, OfferWork, CheckClaim }

    // These inputs are a scoped projection supplied by the authorized caller.
    // They carry no inventory, balance or claim write authority.
    public sealed class View
    {
        public string Actor, Holder, Address;
        public int DecisionDay;
        public long Need, Consumed, UsableStock, SpendableSilver, FreeWorkUnits;
    }

    public sealed class Opportunity
    {
        public string Id, Recipient;
        public int ReceivedDay, ValidUntilDay;
        public long Quantity, UnitPrice;
    }

    public sealed class Claim
    {
        public string Id, Creditor;
        public int DueDay;
        public long Principal, PreviouslyKnownRepaid;
    }

    public sealed class Collection
    {
        public FlowPool Transfer;
        public Observation Receipt;
    }

    public sealed class Decision
    {
        public ActionKind Action { get; }
        public string Actor { get; }
        public string Basis { get; }
        public string PriorOutcome { get; }
        public long Units { get; }
        public long FoodGap { get; }

        internal Decision(ActionKind action, string actor, string basis, string outcome, long units, long gap)
        {
            Action = action;
            Actor = actor;
            Basis = basis;
            PriorOutcome = outcome;
            Units = units;
            FoodGap = gap;
        }
    }

    public static class Planner
    {
        public static Decision Decide(View view, Opportunity food = null, Opportunity work = null,
            Claim claim = null, IEnumerable<Collection> collections = null)
        {
            if (view == null || string.IsNullOrWhiteSpace(view.Actor) || string.IsNullOrWhiteSpace(view.Holder)
                || string.IsNullOrWhiteSpace(view.Address) || view.DecisionDay <= 0 || view.Need < 0
                || view.Consumed < 0 || view.Consumed > view.Need || view.UsableStock < 0
                || view.SpendableSilver < 0 || view.FreeWorkUnits < 0)
                throw new ArgumentException("Livelihood requires a valid scoped holder and completed resource inputs.", nameof(view));

            long gap = view.Need - view.Consumed;
            if (gap > 0 && view.UsableStock > 0)
                return new Decision(ActionKind.UseStock, view.Actor, view.Holder, "", Math.Min(gap, view.UsableStock), gap);

            if (gap > 0 && Usable(view, food) && food.UnitPrice > 0)
            {
                long affordable = Math.Min(gap, Math.Min(food.Quantity, view.SpendableSilver / food.UnitPrice));
                if (affordable > 0)
                    return new Decision(ActionKind.RequestFoodPurchase, view.Actor, food.Id, "", affordable, gap);
            }

            string outcome = "";
            if (claim != null && claim.Creditor == view.Holder && !string.IsNullOrEmpty(claim.Id)
                && claim.DueDay > 0 && claim.DueDay <= view.DecisionDay && claim.Principal > 0
                && claim.PreviouslyKnownRepaid >= 0 && claim.PreviouslyKnownRepaid <= claim.Principal)
            {
                var observed = (collections ?? Enumerable.Empty<Collection>())
                    .Where(c => IsReceivedCollection(view, claim, c))
                    .OrderByDescending(c => c.Receipt.Values.N("cumulative_repaid"))
                    .ThenBy(c => c.Receipt.Id, StringComparer.Ordinal)
                    .FirstOrDefault();
                long knownPaid = claim.PreviouslyKnownRepaid;
                if (observed != null && observed.Receipt.Values.N("cumulative_repaid") > knownPaid)
                {
                    knownPaid = observed.Receipt.Values.N("cumulative_repaid");
                    outcome = observed.Receipt.Id;
                }
                if (knownPaid < claim.Principal)
                    return new Decision(ActionKind.CheckClaim, view.Actor, claim.Id, outcome, claim.Principal - knownPaid, gap);
            }

            if (view.FreeWorkUnits > 0 && Usable(view, work))
                return new Decision(ActionKind.OfferWork, view.Actor, work.Id, outcome, Math.Min(work.Quantity, view.FreeWorkUnits), gap);

            return new Decision(ActionKind.Wait, view.Actor, "", outcome, 0, gap);
        }

        private static bool Usable(View view, Opportunity offer)
            => offer != null && !string.IsNullOrEmpty(offer.Id) && offer.Recipient == view.Address
                && offer.ReceivedDay > 0 && offer.ReceivedDay < view.DecisionDay
                && offer.ValidUntilDay >= view.DecisionDay && offer.Quantity > 0;

        private static bool IsReceivedCollection(View view, Claim claim, Collection item)
        {
            var transfer = item?.Transfer;
            var receipt = item?.Receipt;
            if (transfer == null || receipt?.Values == null || string.IsNullOrEmpty(transfer.Id)
                || string.IsNullOrEmpty(receipt.Id) || transfer.Status != "settled" || transfer.Silver <= 0
                || transfer.Destination != view.Holder || transfer.Basis != claim.Id
                || (transfer.Kind != "court_collection" && transfer.Kind != "repayment")
                || receipt.Topic != transfer.Kind + "_settled" || receipt.Status != "received"
                || receipt.Recipient != view.Address || receipt.SourceMonth != transfer.SettledMonth
                || receipt.SourceMonth <= 0 || receipt.ReceivedMonth < receipt.SourceMonth
                || receipt.ReceivedMonth * 30L >= view.DecisionDay)
                return false;

            var data = receipt.Values;
            var repaid = data.N("cumulative_repaid");
            return data.S("claim") == claim.Id && data.S("creditor") == view.Holder
                && data.S("debtor") == transfer.Origin && data.Refs.Contains(transfer.Id)
                && data.N("amount") == transfer.Silver && data.N("principal") == claim.Principal
                && repaid >= transfer.Silver && repaid <= claim.Principal;
        }
    }
}
