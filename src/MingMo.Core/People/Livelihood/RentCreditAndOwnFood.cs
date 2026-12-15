using System;
using System.Linq;

namespace MingMo.Core.People.Livelihood
{
    public sealed class RentCreditOpportunity
    {
        internal RentCreditOpportunity(Observation terms, RentOutcome rent, long limit)
        {
            Terms = terms.Id; RentReceipt = rent.Receipt;
            Lender = rent.Holder; Borrower = terms.Values.S("borrower"); Limit = limit;
        }

        public string Lender { get; }
        public string Borrower { get; }
        public string Terms { get; }
        public string RentReceipt { get; }
        public long Limit { get; }
    }

    public static class RentCredit
    {
        // Read an existing scoped terms decision backed by actual rent.
        // No application, loan, principal, income or public authority is produced.
        public static RentCreditOpportunity ReadTerms(Opening opening, PrivateHolder title, Account purse,
            RentOutcome realizedRent, Observation addressedTerms, int year, int month)
        {
            var terms = addressedTerms?.Values;
            if (opening == null || title == null || purse == null || realizedRent == null || terms == null
                || year < 1627 || year > 1644 || month <= 0
                || year != opening.StartYear + (opening.StartMonth - 2L + month) / 12 || purse.Id != title.Id || purse.Location != title.Region
                || purse.WorkingCapital < 0 || purse.WorkingCapital > purse.Silver
                || (title.Role != "land_title" && title.Role != "land_heir") || title.Id != realizedRent.Holder
                || !opening.PrivateHolders.TryGetValue(title.Id, out var authority)
                || authority.Region != title.Region || authority.Role != title.Role
                || addressedTerms.Topic != "credit_terms" || addressedTerms.Status != "received"
                || string.IsNullOrEmpty(addressedTerms.Id)
                || addressedTerms.Source != "region:" + title.Region || addressedTerms.Recipient != addressedTerms.Source
                || addressedTerms.SourceMonth <= realizedRent.ReceivedMonth
                || addressedTerms.ReceivedMonth <= addressedTerms.SourceMonth || addressedTerms.ReceivedMonth >= month
                || month - addressedTerms.SourceMonth > 3
                || terms.S("facility") != "rent_funded_seasonal_working_capital"
                || terms.S("lender") != title.Id || terms.S("borrower") != title.Region
                || terms.N("as_of") != addressedTerms.SourceMonth
                || !terms.Refs.Contains(realizedRent.Receipt)
                || !OpeningEvidence.SeasonalWorkingCreditAllowed(opening, title.Region, year))
                return null;
            long limit = Math.Min(terms.N("limit"), purse.Silver - purse.WorkingCapital - 1);
            return limit > 0 ? new RentCreditOpportunity(addressedTerms, realizedRent, limit) : null;
        }
    }

    public sealed class OwnFoodOutcome
    {
        internal OwnFoodOutcome(string holder, string batch, int month, long produced, long pooledStock)
        {
            Holder = holder; Batch = batch; Month = month;
            ProducedIntoStock = produced; OwnStockAtCutoff = pooledStock;
        }

        public string Holder { get; }
        public string Batch { get; }
        public int Month { get; }
        public long ProducedIntoStock { get; }
        public long OwnStockAtCutoff { get; }
    }

    public sealed class OwnStockOpportunity
    {
        internal OwnStockOpportunity(OwnFoodOutcome origin, long maximumRation)
        {
            Holder = origin.Holder; Basis = origin.Batch;
            Month = origin.Month + 1; MaximumRation = maximumRation;
        }

        public string Holder { get; }
        public string Basis { get; }
        public int Month { get; }
        public long MaximumRation { get; }
    }

    public static class OwnFood
    {
        // An opportunity for the existing regional ration. The caller must
        // supply its remaining authorized need and the original holder.
        public static OwnStockOpportunity OfferStock(OwnFoodOutcome origin, string holder,
            int month, long remainingRation)
        {
            if (origin == null || holder != origin.Holder || month != origin.Month + 1L || remainingRation <= 0)
                return null;
            long maximum = Math.Min(origin.OwnStockAtCutoff, remainingRation);
            return maximum > 0 ? new OwnStockOpportunity(origin, maximum) : null;
        }

        // This records local nonfarm food reaching its original public bulk
        // account. It neither creates a private share nor assigns a meal's
        // origin once food has mixed in the region's pooled stock.
        public static OwnFoodOutcome ReadCommitted(string holder, Batch completed, Batch next)
        {
            if (completed == null || next == null || string.IsNullOrEmpty(holder)
                || completed.Month < 1 || string.IsNullOrEmpty(completed.Id)
                || next.Month != completed.Month + 1L || next.PreviousBatch != completed.Id
                || !next.OpeningBalances.TryGetValue(holder, out var nextOpening)
                || nextOpening.Id != holder || nextOpening.Location != holder || nextOpening.Grain < 0
                || !completed.OpeningBalances.TryGetValue(holder, out var before)
                || !completed.Regions.ContainsKey(holder) || !completed.Industry.TryGetValue(holder, out var industry)
                || industry.FoodDelivered <= 0
                || industry.FoodInputs.Any(p => (p.Key != "fish" && p.Key != "livestock") || p.Value < 0
                    || !industry.SectorUsed.TryGetValue(p.Key, out long used) || used < p.Value)
                || industry.FoodInputs.Values.Sum() != industry.FoodDelivered
                || nextOpening.IndustryFoodProduced - before.IndustryFoodProduced != industry.FoodDelivered)
                return null;
            return new OwnFoodOutcome(holder, completed.Id, completed.Month, industry.FoodDelivered, nextOpening.Grain);
        }
    }
}
