using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // One local purse. These terms are a synthetic small-lot scenario, not
    // estimates of historical silver prices, quality or population shares.
    // Only the signed unit, purpose and amount leave this buyer calculation.
    internal static class ClothDemand
    {
        internal const long CostBasis = 4;
        internal const long Bond = 1;
        internal const int MemoryDays = 90;

        internal static void Decide(int day, Account local, Record cash, Record policy, Record diary,
            Record[] letters, Record[] purchases, long ordered, bool selling)
        {
            long need = cash.N(WearClock.Need,TradeRules.Need(local.People));
            var use = TradeRules.Demand(need,local.Cloth,0,0,ordered);
            long available = cash.N("available_cash");
            long reserve = Math.Max(2,local.Need/3);
            bool optional = use.Unmet == 0;
            bool provisionFirst=local.Grain<cash.N("review_requirement");
            diary.Numbers["deferred_for_food"]=optional && provisionFirst?1:0;
            long limit = optional && provisionFirst ? 0 : optional ? TradeRules.OptionalBudget(available,0,reserve,use.Unmet,2500,
                local.Shortfall>0 ? 0 : 10000) : Math.Max(0,available-reserve);
            long authorized = Math.Min(limit,policy.N("spending_limit",limit));
            long demand = optional ? (need>0 && local.Cloth==need && ordered==0 ? 1 : 0) : use.ToOrder;
            if(selling)demand=0;
            diary.Numbers["selling"]=selling?1:0;
            diary.Numbers["unmet"]=use.Unmet;
            diary.Numbers["ordered"]=ordered;
            diary.Numbers["to_order"]=demand;
            diary.Numbers["day"]=day;
            diary.Text["tier"]=optional?"L3":"L1";
            var options = new List<TradeOption>();
            var selected = new Dictionary<string,Record>(StringComparer.Ordinal);
            int already = purchases.Count(p=>p.N("accepted_day")>(day-1)/30*30);
            var observations = new List<TradeReference>();
            long start=policy.N("opening_reference",7);
            if(start>0)observations.Add(new TradeReference("opening/"+local.Id,ReferenceKind.Opening,
                new TradePrice(start),1,0,MemoryDays));
            foreach(var p in purchases.Where(p=>Ordinary(p.S("grade"))))
                observations.Add(new TradeReference(p.S("version"),ReferenceKind.Sale,
                    new TradePrice(p.N("total")),1,p.N("accepted_day"),checked(p.N("accepted_day")+MemoryDays)));
            var generic = letters.Where(x=>Ordinary(x.S("grade"))).OrderBy(x=>x.N("total"))
                .ThenBy(x=>x.S("version"),StringComparer.Ordinal).FirstOrDefault();
            if(generic!=null)observations.Add(new TradeReference(generic.S("version"),ReferenceKind.Quote,
                new TradePrice(generic.N("total")),1,generic.N("heard_day"),generic.N("close_day")));
            var reference = TradeRules.Reference(observations,day);
            var source=observations.Where(x=>x.Received<day && x.Expires>=day && x.Price==reference)
                .OrderBy(x=>x.Kind).ThenByDescending(x=>x.Received).FirstOrDefault();
            diary.Text["reference_kind"]=source?.Kind.ToString()??"None";
            diary.Text["reference_source"]=source?.Id??"";
            diary.Numbers["reference_received"]=source?.Received??0;
            diary.Numbers["reference_expires"]=source?.Expires??0;
            // Different makers of the same grade have separate histories.
            // Compare delivered terms for each firm offer in the same purse.
            foreach(var letter in letters.OrderBy(x=>x.N("total")).ThenBy(x=>x.N("days"))
                .ThenBy(x=>x.S("seller"),StringComparer.Ordinal))
            {
                string grade=letter.S("grade");
                bool upgrade=!Ordinary(grade);
                string version=upgrade ? letter.S("version") : grade;
                if(optional && !upgrade || selected.ContainsKey(version))continue;
                long known=policy.N("recognizes",1)==1 ? CraftRules.Known(diary,letter) : 0;
                TradePrice? willing=null;
                if(reference.HasValue)
                {
                    var first=TradeRules.Willingness(reference.Value,upgrade?600:0,optional && upgrade?400:0,
                        10000,10000,0,known,0,3000);
                    willing=TradeRules.Marginal(first,optional?1000:0,already,1)[0];
                }
                options.Add(new TradeOption(version,new TradePrice(letter.N("total")),willing,upgrade?1:0,1));
                selected.Add(version,letter);
            }
            var choice=TradeRules.Choose(options,demand,authorized);
            diary.Text["result"]=choice.Status.ToString();
            if(choice.Status!=TradeStatus.Filled)return;

            var chosen=selected[choice.Item];
            var goods=chosen.N("ask");
            var terms=new TradeLot(1,CostBasis,goods,retail:false);
            var buyer=new TradeBuyer(local.Id,available,authorized,goods,chosen.N("fee"),
                new[] { options.Single(x=>x.Item==choice.Item).Willing.Value });
            var sale=TradeRules.Settle(terms,new[]{buyer});
            if(sale.Status!=TradeStatus.Filled)
            {
                diary.Text["result"]=sale.Status.ToString();
                return;
            }
            long held=checked(sale.Payments[local.Id]+buyer.Fees);
            if(held!=chosen.N("total") || held>authorized)throw new InvalidOperationException("Invalid escrow");
            cash.Numbers["available_cash"]=available-held;
            chosen.Text["tier"]=diary.S("tier");
            chosen.Numbers["escrow"]=held;
            chosen.Numbers["ordered_day"]=day;
            diary.Text["result"]="Ordered";
            diary.Text["last_order"]=chosen.S("version");
        }

        internal static bool Ordinary(string grade) => grade=="coarse" || grade=="unknown";
    }
}
