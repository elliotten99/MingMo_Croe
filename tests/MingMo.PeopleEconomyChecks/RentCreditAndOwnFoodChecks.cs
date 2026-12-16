using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Livelihood;

internal static partial class Program
{
    private static void RentCreditAndOwnFood()
    {
        var options = new WorldOptions { StartYear = 1640, Seed = 0, HistoryEnabled = false };
        var world = Game.Open(options);
        world.AdvanceTo(360);
        var state = world.State;
        var opening = Geography.Create(options);
        var seasonal = (from terms in state.SignalPools.Values
                        where terms.Topic == "credit_terms" && terms.Status == "received"
                            && terms.ReceivedMonth < state.Month && terms.Values.N("limit") > 0
                            && terms.Values.S("facility") == "rent_funded_seasonal_working_capital"
                        let lender = terms.Values.S("lender")
                        where opening.PrivateHolders.ContainsKey(lender)
                        from id in terms.Values.Refs
                        where state.SignalPools.ContainsKey(id)
                        let rentReceipt = state.SignalPools[id]
                        where rentReceipt.Topic == "rent_settled" && rentReceipt.Status == "received"
                            && rentReceipt.Values.S("payee") == lender
                        from fId in rentReceipt.Values.Refs
                        where state.FlowPools.ContainsKey(fId)
                        let rent = state.FlowPools[fId]
                        where rent.Kind == "rent" && rent.Status == "settled" && rent.Destination == lender
                            && rent.Silver == rentReceipt.Values.N("amount")
                        orderby terms.ReceivedMonth, terms.Id
                        select new { terms, lender, rentReceipt, rent }).FirstOrDefault();
        Check(seasonal != null, "The fixed short world must produce an actual rent-backed private terms decision.");
        int month = seasonal.terms.ReceivedMonth + 1;
        var purse = state.Batches[month].OpeningBalances[seasonal.lender];
        var title = opening.PrivateHolders[seasonal.lender];
        var paid = TenureRent.ReadOwnReceipt(title, purse, state.RentClaims[seasonal.rent.Basis],
            seasonal.rent, seasonal.rentReceipt, month);
        var offer = RentCredit.ReadTerms(opening, title, purse, paid, seasonal.terms, 1640, month);
        Check(offer?.Limit > 0 && offer.Terms == seasonal.terms.Id && offer.RentReceipt == seasonal.rentReceipt.Id,
            "The actual date, lawful holder, received rent and original choice determine the real bounded option.");
        var heir = opening.PrivateHolders["private:" + title.Region + ":land_heir"];
        Check(RentCredit.ReadTerms(opening, heir, state.Batches[month].OpeningBalances[heir.Id], paid,
            seasonal.terms, 1640, month) == null, "The potential successor cannot pledge the original holder's rent.");
        Check(RentCredit.ReadTerms(opening, title, purse, paid, seasonal.terms, 1640, month - 1) == null
            && RentCredit.ReadTerms(opening, title, purse, paid, seasonal.terms, 1645, month) == null,
            "Unreceived terms and a different legal period cannot be read as present authority.");
        var loans = state.FlowPools.Values.Where(f => f.Kind == "loan" && f.Origin == seasonal.lender
            && f.Destination == title.Region && f.StartMonth >= month).ToArray();
        Check(loans.Length == 0, "The ordinary thin witness does not treat a live limit as an advance or income.");
        Console.WriteLine($"Rent-backed choice {offer.Terms}, {offer.Lender}→{offer.Borrower}, own rent {paid.SilverAlreadyCredited}, limit {offer.Limit}, actual advances {loans.Length} through M{state.Month}");

        var witness = (from batch in state.Batches.Values
                       where batch.Month < state.Month
                       let after = state.Batches[batch.Month + 1]
                       from holder in batch.Industry.Keys
                       let proof = OwnFood.ReadCommitted(holder, batch, after)
                       where proof != null && proof.OwnStockAtCutoff == proof.ProducedIntoStock
                            && after.Regions[holder].Produced == 0 && after.Regions[holder].Consumed > 0
                       orderby after.Month, holder
                       select new { batch, after, holder, proof }).FirstOrDefault();
        Check(witness != null, "The fixed ordinary window must show a pooled meal whose opening stock equals its last local output.");
        var next = witness.after.Regions[witness.holder];
        Check(next.Consumed <= witness.proof.OwnStockAtCutoff
            && OwnFood.ReadCommitted("private:" + witness.holder + ":land_title", witness.batch,
                witness.after) == null,
            "Next consumption is bounded by physically available own goods and confers no private allocation.");
        var stock = OwnFood.OfferStock(witness.proof, witness.holder, witness.after.Month, 1);
        Check(stock?.MaximumRation == 1 && stock.Basis == witness.batch.Id
            && OwnFood.OfferStock(witness.proof, "private:"+witness.holder+":land_title",
                witness.after.Month, 1) == null
            && OwnFood.OfferStock(witness.proof, witness.holder, witness.after.Month + 1, 1) == null,
            "A scoped option only uses the authorized group remainder at the genuine cutoff.");
        Console.WriteLine($"Own food {witness.holder} M{witness.batch.Month} produced {witness.proof.ProducedIntoStock}, M{witness.after.Month} real regional ration {next.Consumed}");
    }
}
