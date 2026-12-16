using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Livelihood
{
    // Amounts and evidence for an economic option. INT chooses; World must
    // revalidate the original domain request and the counterparty's consent.
    public sealed class WageOpportunity
    {
        internal WageOpportunity(string action, string target, long units, long unitPrice, Fact request, Observation known)
        {
            Action = action; Target = target; Units = units; UnitPrice = unitPrice;
            Request = WorldSave.Copy(request); Notice = WorldSave.Copy(known);
        }

        public string Action { get; }
        public string Target { get; }
        public long Units { get; }
        public long UnitPrice { get; }
        public Fact Request { get; }
        public Observation Notice { get; }
    }

    public static class WageGroupOpportunities
    {
        // The claimed opportunities come from the existing domain planners.
        // No new household need, funded job, balance, or payoff is inferred.
        public static IReadOnlyList<WageOpportunity> Read(
            WageHolding holding, MonthInput input, DomainPlan livelihood, Fact paid,
            Fact employerOffer = null, Observation addressedWorkOffer = null)
        {
            if (holding == null || input == null || livelihood == null)
                throw new ArgumentNullException(nameof(livelihood));
            if (holding.Month != input.Month)
                throw new ArgumentException("Wage custody must use the same planning cutoff.", nameof(input));
            var options = new List<WageOpportunity>();
            if (holding.PresentPaidWorkers <= 0 || !IsActualPay(holding, paid))
                return options;
            int month = input.Month;
            string rid = holding.Region;
            var requests = livelihood.Facts.Where(f => f.Subject == rid && f.N("as_of") == month);
            var use = requests.SingleOrDefault(f => f.Topic == "worker_food_use" && f.S("buyer") == holding.Holder);
            if (use != null && holding.Grain > 0 && livelihood.Regions.TryGetValue(rid, out var region)
                && region.Consumed > 0 && use.N("grain") > 0)
            {
                long units = Math.Min(1, Math.Min(use.N("grain"), Math.Min(holding.Grain, region.Consumed)));
                options.Add(new WageOpportunity("use_wage_group_stock", holding.Holder, units, 0, use, null));
            }

            var bid = requests.SingleOrDefault(f => f.Topic == "worker_food_bid" && f.S("buyer") == holding.Holder);
            if (bid != null && holding.Grain == 0 && bid.Refs.Contains(holding.PayBasis)
                && bid.N("risk_month") > 0 && bid.N("risk_month") < month && month - bid.N("risk_month") <= 3
                && bid.N("grain") > 0)
            {
                string inbox = WageGroupCustody.FoodInbox(input, rid, holding.Holder);
                var known = input.Observations(inbox, "worker_food_offer").SingleOrDefault(o =>
                    bid.Refs.Contains(o.Id) && WageGroupCustody.FoodQuote(o, rid, holding.Holder, inbox, month));
                if (known != null && holding.SpendableSilver >= known.Values.N("unit_price")
                    && known.Values.N("unit_price") <= bid.N("max_unit_price"))
                {
                    options.Add(new WageOpportunity("request_wage_group_food", rid, 1,
                        known.Values.N("unit_price"), bid, known));
                }
            }

            var willing = requests.SingleOrDefault(f => f.Topic == "private_wage_labor_available"
                && f.S("worker_group") == WageLivelihoodRules.Group && f.S("task") == WageLivelihoodRules.Task);
            if (willing != null && willing.Refs.Contains(holding.PayBasis)
                && IsAddressedWork(holding, month, employerOffer, addressedWorkOffer))
            {
                long hours = Math.Min(holding.PresentPaidWorkers, Math.Min(willing.N("renewal_willing_lower_bound"),
                    Math.Min(employerOffer.N("hours"), addressedWorkOffer.Values.N("hours"))));
                if (hours > 0) options.Add(new WageOpportunity("renew_wage_group_work", rid, hours,
                    employerOffer.N("unit_wage"), willing, addressedWorkOffer));
            }
            return options.AsReadOnly();
        }

        private static bool IsActualPay(WageHolding holding, Fact pay)
            => pay != null && pay.Topic == "private_wage_settled" && pay.Basis == holding.PayBasis
                && pay.Subject == holding.Region && pay.S("recipient") == holding.Holder
                && pay.S("worker_group") == WageLivelihoodRules.Group && pay.S("task") == WageLivelihoodRules.Task
                && pay.N("as_of") == holding.PayMonth && pay.N("worked_hours") == holding.PaidHours
                && pay.N("unit_wage", 1) == holding.UnitWage
                && WageGroupCustody.Matches(holding.PaidHours, holding.UnitWage, pay.N("paid_silver"))
                && pay.N("output_units") == holding.PaidHours;

        private static bool IsAddressedWork(WageHolding holding, int month, Fact offer, Observation notice)
            => offer != null && offer.Topic == "private_wage_offer" && offer.Subject == holding.Region
                && offer.S("employer") == holding.Region && offer.S("group") == WageLivelihoodRules.Group
                && offer.S("task") == WageLivelihoodRules.Task && offer.N("as_of") == month && offer.N("unit_wage") > 0
                && notice?.Values != null && notice.Topic == "private_wage_offer" && notice.Recipient == holding.Address
                && notice.Source == "region:" + holding.Region && notice.Status == "received"
                && notice.SourceMonth > 0 && notice.ReceivedMonth >= notice.SourceMonth && notice.ReceivedMonth < month
                && notice.Values.S("recipient") == holding.Holder && notice.Values.N("valid_until") == month
                && notice.Values.N("unit_wage") == offer.N("unit_wage") && notice.Values.Refs.Contains(offer.Basis);
    }
}
