using System;

namespace MingMo.Core.People.Livelihood
{
    public sealed class RentOutcome
    {
        internal RentOutcome(RentAccount claim, FlowPool payment, Observation receipt)
        {
            Holder = claim.Payee; Payer = claim.Payer; Claim = claim.Id;
            Flow = payment.Id; Receipt = receipt.Id; SettledMonth = payment.SettledMonth; ReceivedMonth = receipt.ReceivedMonth;
            SilverAlreadyCredited = payment.Silver;
            KnownOutstanding = claim.Assessed - receipt.Values.N("paid");
        }

        public string Holder { get; }
        public string Payer { get; }
        public string Claim { get; }
        public string Flow { get; }
        public string Receipt { get; }
        public int SettledMonth { get; }
        public int ReceivedMonth { get; }
        public long SilverAlreadyCredited { get; }
        public long KnownOutstanding { get; }
    }

    public static class TenureRent
    {
        // Project the actual claimant's legal outcome. The source is the old
        // local envelope, which explicitly identifies the legal payee. Do not
        // publish it to a named person or treat the reported silver as new cash.
        public static RentOutcome ReadOwnReceipt(PrivateHolder holder, Account purse, RentAccount claim,
            FlowPool payment, Observation receipt, int month)
        {
            var values = receipt?.Values;
            if (holder == null || purse == null || claim == null || payment == null || values == null
                || string.IsNullOrEmpty(holder.Id) || string.IsNullOrEmpty(holder.Region)
                || string.IsNullOrEmpty(claim.Id) || string.IsNullOrEmpty(payment.Id) || string.IsNullOrEmpty(receipt.Id)
                || purse.Id != holder.Id || purse.Location != holder.Region || holder.Id != claim.Payee
                || holder.Region != claim.Region || claim.Payer == claim.Payee
                || payment.Origin != claim.Payer || payment.Destination != claim.Payee
                || payment.Basis != claim.Id || payment.Kind != "rent" || payment.Purpose != "land_rent"
                || payment.Status != "settled" || payment.Silver <= 0 || payment.SettledMonth <= 0
                || receipt.Topic != "rent_settled" || receipt.Status != "received"
                || receipt.SourceMonth != payment.SettledMonth || receipt.ReceivedMonth < receipt.SourceMonth
                || receipt.ReceivedMonth >= month || receipt.Source != "region:" + holder.Region
                || receipt.Recipient != receipt.Source || values.S("obligation_id") != claim.Id
                || values.S("payee") != holder.Id || values.S("payer") != claim.Payer
                || values.S("region") != holder.Region || !values.Refs.Contains(payment.Id)
                || values.N("amount") != payment.Silver || values.N("paid") < payment.Silver
                || values.N("paid") > claim.Paid || values.N("paid") > claim.Assessed)
                return null;
            return new RentOutcome(claim, payment, receipt);
        }
    }
}
