using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;
using System.Numerics;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string TrialGrain="daily_trial_food";
        private const string MonthlyTrialSales="monthly_trial_sales";

        // This is an invitation to trade locally, not a debit or a grant. It is
        // quoted in person after other users of this period's stocks have cleared.
        private void QuoteTrialFood(WorldState draft,Batch batch)
        {
            if(!WorkerBuys)return;
            foreach(var wallet in draft.Accounts.Values.Where(IsBeneficiary))
            {
                if(wallet.S("custody_status")!="" && wallet.S("custody_status")!="resident")continue;
                bool first=wallet.N("day")==batch.CutoffExclusive;
                if(!first && (wallet.S("custody_status")!="resident" || wallet.Silver<=0 ||
                    wallet.N("acquired_day")>0 || wallet.Grain>0))continue;
                var seller=draft.Accounts[TrialSite(wallet)];
                long reserve=RetailReserve(draft,seller);
                long free=Math.Max(0,seller.Grain-reserve);
                // Same synthetic price schedule as the regional worker market.
                long price=free>checked(2*seller.Need)?1:2;
                var quote=new Fact{Topic="employment_food_quote",Subject=seller.Id,
                    Basis=Key("trial-food",wallet.S("agreement"),Number(batch.Month)),Refs={wallet.S("agreement"),wallet.S("received_in_person")},
                    Text={["recipient"]=wallet.Id},Numbers={["day"]=batch.CutoffExclusive,
                    ["through_day"]=batch.CutoffExclusive+1,["unit_price"]=price,
                    ["grain"]=Math.Min(1,free),["protected_grain"]=reserve}};
                Journal(batch,quote);
                wallet.Text["food_quote"]=quote.Basis;
                wallet.Numbers["food_quote_day"]=batch.CutoffExclusive;
                wallet.Text["food_seller"]=seller.Id;
                wallet.Numbers["food_price"]=price;
                wallet.Numbers["food_offered"]=quote.N("grain");
            }
        }

        private long RetailReserve(WorldState s,Account seller)
        {
            var profile=opening.Regions[seller.Id];
            long inbound=s.FlowPools.Values.Where(p=>p.Kind=="migration" && p.Destination==seller.Id &&
                p.Status=="in_transit").Sum(p=>p.People);
            long ration=Math.Max(1,(profile.NeedPerMonth+profile.People-1)/profile.People);
            return checked(seller.Need*profile.SaleReserveMonths+inbound*ration+
                seller.N(StockBook+"grain/restricted/units"));
        }

        // Prior observations and physical access constrain a choice. Holding
        // funds, taking delivery and eating are deliberately separate effects.
        internal static Record TrialFoodAction(Account wallet,Account seller,int day,long available,long need,
            long referenceNeed,long denominator)
        {
            if(day<1 || denominator<=0 || need<0 || referenceNeed<0 || available<0)
                throw new InvalidOperationException("Broken trial ration window");
            var support=BeneficiaryCoverage(wallet,seller,day-1);
            long present=support.Joint((PopulationAxis.Residence,"local")).Lower;
            var row=new Record { Text={["recipient"]=wallet.Id,["choice"]="wait",["site"]=seller.Id},
                Numbers={["day"]=day,["grain_eaten"]=0,["grain_bought"]=0,["silver_spent"]=0,
                    ["present"]=present,["carry"]=0} };
            if(present==0 || TrialSite(wallet)!=seller.Id)row.Text["reason"]="presence_unknown";
            else if(support.Joint((PopulationAxis.Residence,"local"),
                (PopulationAxis.Knowledge,"pay_received_in_person")).Lower==0)row.Text["reason"]="receipt_unknown";
            else if(wallet.Grain>0 && wallet.S("grain_site",seller.Id)!=seller.Id)row.Text["reason"]="grain_elsewhere";
            else if(wallet.Grain>0 && wallet.N("acquired_day")>0 && wallet.N("acquired_day")<day)
            {
                long carry=wallet.N("trial_present")==present?wallet.N("trial_carry"):0;
                if(carry<0 || carry>=denominator)throw new InvalidOperationException("Invalid beneficiary remainder");
                var due=BigInteger.DivRem((BigInteger)present*referenceNeed+carry,denominator,out var rest);
                long eaten=Math.Min(need,Math.Min(wallet.Grain,(long)due));
                row.Numbers["carry"]=(long)rest;
                row.Numbers["grain_eaten"]=eaten;
                row.Text["choice"]=eaten>0?"eat":"wait";
                row.Text["reason"]=eaten>0?"owned_ration":"not_yet_due";
            }
            else
            {
                long price=wallet.N("food_price");
                if(!QuoteDue(wallet,day) || wallet.S("food_seller",seller.Id)!=seller.Id ||
                   wallet.S("food_quote")=="" || wallet.N("food_offered")<=0 ||
                   available<=0 || price<=0)row.Text["reason"]="no_accessible_stock";
                else if(wallet.Silver<price)
                {
                    row.Text["choice"]="save";
                    row.Text["reason"]="unaffordable";
                }
                else if(wallet.Grain>0 || wallet.N("acquired_day")>0 || referenceNeed==0)
                {
                    row.Text["choice"]="save";
                    row.Text["reason"]="already_supplied";
                }
                else
                {
                    row.Text["choice"]="buy";
                    row.Text["reason"]="first_local_provision";
                    row.Numbers["silver_spent"]=price;
                    row.Numbers["grain_bought"]=1;
                }
            }
            return row;
        }

        private long PrepareTrialFood(Account seller,IEnumerable<Account> wallets,int day,long need,
            long referenceNeed,long denominator,RationPosting posting,out long sold)
        {
            long eaten=0,credit=0;
            sold=0;
            foreach(var wallet in wallets)
            {
                bool first=QuoteDue(wallet,day);
                if(!first && wallet.Grain==0)continue;
                long available=first && WorkerBuys ? Math.Max(0,seller.Grain-need-RetailReserve(state,seller)-sold) : 0;
                var row=TrialFoodAction(wallet,seller,day,available,need-eaten,referenceNeed,denominator);
                if(UsesWorldDay && row.N("silver_spent")>0 && !ApproveTrialPurchase(wallet,seller,row,day))
                {
                    row.Numbers["silver_spent"]=row.Numbers["grain_bought"]=0;
                    row.Text["choice"]="wait";
                    row.Text["reason"]="no_purchase_authority";
                }
                eaten=checked(eaten+row.N("grain_eaten"));
                sold=checked(sold+row.N("grain_bought"));
                credit=checked(credit+row.N("silver_spent"));
                if(credit>long.MaxValue-seller.Silver)throw new OverflowException();
                (posting.TrialFood??=new SortedDictionary<string,Record>(StringComparer.Ordinal)).Add(wallet.Id,row);
            }
            return eaten;
        }

        private static void ApplyTrialFood(SortedDictionary<string,Account> accounts,Account seller,RationPosting posting)
        {
            if(posting.TrialFood==null)return;
            foreach(var pair in posting.TrialFood)
            {
                var wallet=accounts[pair.Key];
                var row=pair.Value;
                wallet.Numbers["trial_present"]=row.N("present");
                wallet.Numbers["trial_carry"]=row.N("carry");
                if(!QuoteDue(wallet,row.N("day")) && row.N("grain_eaten")==0)continue;
                wallet.Silver-=row.N("silver_spent");
                seller.Silver+=row.N("silver_spent");
                wallet.Grain+=row.N("grain_bought")-row.N("grain_eaten");
                if(row.N("grain_bought")>0)
                {
                    wallet.Numbers["acquired_day"]=row.N("day");
                    wallet.Text["grain_site"]=seller.Id;
                }
                // At most one purchase of one unit. No second acquisition can
                // displace the original beneficiary or its evidence.
                string prefix=row.N("grain_eaten")>0?"meal/":"provision/";
                foreach(var v in row.Numbers)wallet.Numbers[prefix+v.Key]=v.Value;
                foreach(var v in row.Text)wallet.Text[prefix+v.Key]=v.Value;
            }
        }

        private static void JournalTrialFood(WorldState draft,int month,List<Fact> journal)
        {
            foreach(var w in draft.Accounts.Values.Where(a=>a.S("account_type")=="employment_beneficiary"))
                foreach(string prefix in new[]{"provision/","meal/"})
                {
                    long day=w.N(prefix+"day");
                    if(day<=(month-1)*30L || day>month*30L)continue;
                    var fact=new Fact { Topic="employment_food_choice",Subject=w.S(prefix+"site",w.Location),
                        Basis=Key("trial-food-choice",w.Id,Number(day)),
                        Text={["recipient"]=w.Id,["choice"]=w.S(prefix+"choice"),["reason"]=w.S(prefix+"reason")},
                        Refs={w.S("agreement"),w.S("received_in_person")} };
                    if(w.S("food_quote")!="")fact.Refs.Add(w.S("food_quote"));
                    foreach(string field in new[]{"day","silver_spent","grain_bought","grain_eaten","present"})
                        fact.Numbers[field]=w.N(prefix+field);
                    journal.Add(fact);
                }
        }
    }
}
