using System.Linq;

namespace MingMo.Core.People.Livelihood
{
    public static class WageFoodLot
    {
        // This checks custody of a retained purchase. It does not authorize a new
        // wage, purchase, notice, or extra debit to the daily ration.
        public static bool IsBackedByClosedPay(WorldState committed, Account region, Account workers, int actionDay)
        {
            if (actionDay <= 1 || committed.Day != actionDay - 1 || workers.Grain <= 0 ||
                workers.Location != region.Id || workers.Id != "wage:" + region.Id + ":" + WageLivelihoodRules.Group)
                return false;

            long acquired = workers.N("worker_owned_food_day");
            string purchaseBasis = workers.S("worker_owned_food_basis");
            string payBasis = workers.S("worker_owned_food_pay_basis");
            if (acquired <= 0 || acquired > committed.Day || acquired % 30 != 0 ||
                purchaseBasis.Length == 0 || payBasis.Length == 0)
                return false;

            int purchaseMonth = (int)(acquired / 30);
            if (!committed.Batches.TryGetValue(purchaseMonth, out var purchaseBatch) ||
                purchaseBatch.Month != purchaseMonth || purchaseBatch.CutoffExclusive != acquired ||
                !purchaseBatch.OpeningBalances.TryGetValue(workers.Id, out var opening) ||
                opening.Id != workers.Id || opening.Location != region.Id || opening.Grain != 0 ||
                opening.S("last_wage_basis") != payBasis)
                return false;

            var purchase = FindSettlement(purchaseBatch, "worker_food_purchased", region.Id, purchaseBasis);
            if (purchase == null || purchase.N("as_of") != purchaseMonth ||
                purchase.S("buyer") != workers.Id || purchase.S("seller") != region.Id ||
                !purchase.Refs.Contains(payBasis) || purchase.N("grain") < workers.Grain)
                return false;

            long price = purchase.N("unit_price");
            long silver = purchase.N("silver");
            if (price <= 0 || silver <= 0 || silver / price != purchase.N("grain") || silver % price != 0)
                return false;

            if (opening.Numbers.ContainsKey(WageGroupCustody.Rate) &&
                (silver > opening.N(WageGroupCustody.Unspent) || silver > opening.Silver - opening.WorkingCapital))
                return false;

            // The pre-purchase wallet identifies the original wage month even
            // when a later job has changed the current wallet's latest payout.
            long payMonth = opening.N("last_wage_month");
            if (payMonth <= 0 || payMonth >= purchaseMonth ||
                !committed.Batches.TryGetValue((int)payMonth, out var payBatch) ||
                payBatch.Month != payMonth || payBatch.CutoffExclusive != payMonth * 30)
                return false;

            var pay = FindSettlement(payBatch, "private_wage_settled", region.Id, payBasis);
            long hours = workers.N("worker_owned_food_pay_present");
            return pay != null && pay.N("as_of") == payMonth && pay.S("recipient") == workers.Id &&
                pay.S("worker_group") == WageLivelihoodRules.Group && pay.S("task") == WageLivelihoodRules.Task &&
                hours > 0 && hours == opening.N("last_wage_hours") && hours == pay.N("worked_hours") &&
                WageGroupCustody.Anchored(opening, pay) && hours == pay.N("fiber_used") && hours == pay.N("output_units") &&
                MatchesExitCut(workers, opening, pay, "exits", "migration_out") &&
                MatchesExitCut(workers, opening, pay, "deaths", "deaths");
        }

        private static Fact FindSettlement(Batch batch, string topic, string region, string basis)
        {
            if (!batch.Facts.TryGetValue("settlement", out var rows))
                return null;
            var matches = rows.Where(f => f.Topic == topic && f.Subject == region && f.Basis == basis).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        private static bool MatchesExitCut(Account workers, Account opening, Fact pay, string lotKey, string cutoff)
        {
            return pay.Numbers.TryGetValue("resident_" + cutoff + "_at_pay", out var observed) &&
                opening.Numbers.TryGetValue("last_wage_" + cutoff, out var prior) &&
                workers.Numbers.TryGetValue("worker_owned_food_pay_" + lotKey, out var frozen) &&
                frozen >= 0 && frozen == prior && frozen == observed;
        }
    }
}
