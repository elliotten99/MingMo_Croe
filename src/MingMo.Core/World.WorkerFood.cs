using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string WorkerOwnedGrainDay="worker_owned_food_day";
        private const string WorkerOwnedGrainBasis="worker_owned_food_basis";
        private const string WorkerFoodFraction="worker_owned_food_fraction";
        private const string WorkerFoodFractionPresent="worker_owned_food_fraction_present";
        private const string WorkerFoodPayBasis="worker_owned_food_pay_basis";
        private const string WorkerFoodPayCount="worker_owned_food_pay_present";
        private const string WorkerFoodPayExits="worker_owned_food_pay_exits";
        private const string WorkerFoodPayDeaths="worker_owned_food_pay_deaths";

        private bool WorkerGroupDelivery => EarnedLivelihood &&
            options.Parameters["earned_livelihood"].N("worker_group_delivery_enabled")==1;

        private string WorkerFoodInbox(string region) =>
            WorkerGroupDelivery ? "group:"+WageHolder(region) : "region:"+region;

        private string WorkerGroupLocation(string holder)
        {
            if(WorkerGroupDelivery && state.Accounts.TryGetValue(holder,out var account) &&
               opening.Regions.ContainsKey(account.Location) && holder==WageHolder(account.Location))
                return account.Location;
            return null;
        }

        private Signal RouteWorkerFoodPublication(Batch batch,Signal signal)
        {
            if(!WorkerGroupDelivery || signal.Topic!="worker_food_offer")return signal;
            string region=signal.Values.S("seller");
            string holder=WageHolder(region);
            if(WorkerGroupLocation(holder)!=region || signal.Values.Refs.Count!=1 ||
               !batch.Facts["economy"].Any(f=>f.Topic==signal.Topic && f.Subject==region &&
                   f.S("buyer")==holder && f.Basis==signal.Values.Refs[0]))
                throw new InvalidOperationException("A direct worker offer needs a real local wage holder and seller's offer");
            var direct=WorldSave.Copy(signal);
            direct.Recipient=WorkerFoodInbox(region);
            return direct;
        }

        private void WorkerKnowledge(MonthInput input)
        {
            if(!EarnedLivelihood)return;
            foreach(var item in state.Known)
            {
                var known=item.Value;
                string region=known.Values.S("seller");
                if(known.Topic=="worker_food_offer" && known.Source=="region:"+region &&
                   known.Recipient==WorkerFoodInbox(region) && known.Values.S("buyer")==WageHolder(region))
                    input.Known.Add(item.Key,WorldSave.Copy(known));
            }
        }

        private static void VerifyWorker(Account group,Fact fact,int month)
        {
            if(fact.S("buyer")!=group.Id||fact.S("worker_group")!=WageGroup||fact.N("as_of")!=month||
               fact.N("grain")<0)throw new InvalidOperationException("Invalid worker food request");
        }

        private static long PaidGroupPresent(Account receipt,Account residents)
        {
            long moved=residents.MigrationOut-receipt.N("last_wage_migration_out");
            long dead=residents.Deaths-receipt.N("last_wage_deaths");
            if(moved<0||dead<0)throw new InvalidOperationException("Reversed population exit counters");
            return Math.Min(residents.People,Math.Max(0,receipt.N("last_wage_hours")-moved-dead));
        }

        private static long PrepareWageShare(Account region,Account workers,int day,long dailyNeed,
            long referenceNeed,long denominator,RationPosting posting,out long present)
        {
            present=0;
            long acquired=workers.N(WorkerOwnedGrainDay);
            if(workers.Grain<=0 || acquired<=0 || acquired>=day ||
               workers.Location!=region.Id || workers.S(WorkerOwnedGrainBasis).Length==0 ||
               workers.S(WorkerFoodPayBasis).Length==0)return 0;
            long moved=region.MigrationOut-workers.N(WorkerFoodPayExits);
            long dead=region.Deaths-workers.N(WorkerFoodPayDeaths);
            long count=workers.N(WorkerFoodPayCount);
            long carry=workers.N(WorkerFoodFraction);
            if(moved<0 || dead<0 || count<=0 || carry<0 || carry>=denominator)
                throw new InvalidOperationException("Invalid wage food custody or population cut");
            // Immigration cannot replace departed members of this paid lot.
            long stillHere=count-Math.Min(count,moved);
            stillHere-=Math.Min(stillHere,dead);
            present=Math.Min(region.People,stillHere);
            long eligible=0;
            if(present!=workers.N(WorkerFoodFractionPresent))carry=0;
            if(present>0)
            {
                var numerator=(BigInteger)referenceNeed*present+carry;
                eligible=(long)BigInteger.DivRem(numerator,denominator,out var remainder);
                carry=(long)remainder;
            }
            else carry=0;
            long used=Math.Min(workers.Grain,Math.Min(dailyNeed,eligible));
            posting.WageHolder=workers.Id;
            if(used>0)posting.WageSource=workers.S(WorkerOwnedGrainBasis);
            posting.WageGrain=workers.Grain-used;
            posting.WageCarry=carry;
            return used;
        }

        private void JournalDailyWorkerFood(Account account,int month,List<Fact> journal)
        {
            long consumed=account.N(MonthWageRations);
            if(consumed<=0)return;
            var fact=new Fact { Topic="worker_food_consumed",Subject=account.Id,
                Basis=Key("daily-group-ration-month",account.Id,Number(month)) };
            fact.Text["holder"]=WageHolder(account.Id);
            fact.Text["settlement_precision"]="daily_consumption_month_summary";
            fact.Numbers["as_of"]=month;
            fact.Numbers["grain"]=consumed;
            fact.Numbers["regional_consumed"]=account.N(MonthUsed);
            journal.Add(fact);
        }

        private long UseWorkerFood(WorldState d,string rid,DomainPlan env,int month,List<Fact> journal)
        {
            if(!EarnedLivelihood)return 0;
            var use=env.Facts.SingleOrDefault(f=>f.Topic=="worker_food_use"&&f.Subject==rid);
            if(use==null)return 0;
            var group=d.Accounts[WageHolder(rid)];
            VerifyWorker(group,use,month);
            long units=Math.Min(1,Math.Min(PaidGroupPresent(group,d.Accounts[rid]),Math.Min(group.Grain,Math.Min(use.N("grain"),env.Regions[rid].Consumed))));
            if(units==0)return 0;
            // The population and its entire ration were posted exactly once in Post.
            // Substitute the group's own opening stock for this part of that ration.
            group.Grain-=units;d.Accounts[rid].Grain=checked(d.Accounts[rid].Grain+units);
            var f=new Fact{Topic="worker_food_consumed",Subject=rid,Basis=Key("group-ration",rid,Number(month))};
            f.Text["holder"]=group.Id;f.Numbers["as_of"]=month;f.Numbers["grain"]=units;
            f.Numbers["regional_consumed"]=env.Regions[rid].Consumed;
            RetainWorkerChoice(f,use);
            f.Refs.Add(use.Basis);f.Refs.AddRange(use.Refs);journal.Add(f);
            return units;
        }

        private void VerifyFoodPublication(Batch b,string domain,Signal s)
        {
            string rid=s.Values.S("seller");
            if(!EarnedLivelihood||domain!="economy"||!opening.Regions.ContainsKey(rid)||s.Sender!="region:"+rid||
                s.Recipient!=s.Sender||s.Values.S("buyer")!=WageHolder(rid)||s.Values.N("as_of")!=b.Month||
                s.Values.N("unit_price")<1||s.Values.N("grain")<=0||s.Values.N("valid_until")!=b.Month+3||
                !b.Facts["economy"].Any(f=>f.Topic=="worker_food_offer"&&f.Subject==rid&&f.S("seller")==rid&&
                    f.N("as_of")==b.Month&&f.N("unit_price")==s.Values.N("unit_price")&&f.N("grain")==s.Values.N("grain")))
                throw new InvalidOperationException("Unknown seller or unsupported local grain offer");
        }

        private void SettleWorkerFood(WorldState d,Batch b,DomainPlan natural,DomainPlan market)
        {
            if(!WorkerBuys)return;
            foreach(var rid in opening.Regions.Keys)
            {
                var bid=natural.Facts.SingleOrDefault(f=>f.Subject==rid&&f.Topic=="worker_food_bid");
                var offer=market.Facts.SingleOrDefault(f=>f.Subject==rid&&f.Topic=="worker_food_offer");
                if(bid==null||offer==null)continue;
                var group=d.Accounts[WageHolder(rid)];var seller=d.Accounts[rid];
                VerifyWorker(group,bid,b.Month);
                if(offer.S("seller")!=rid||offer.N("as_of")!=b.Month||offer.N("grain")<0||
                    offer.N("unit_price")<=0)throw new InvalidOperationException("Invalid grain sale consent");
                var quote=bid.Refs.Select(id=>Received(id,"worker_food_offer",WorkerFoodInbox(rid),b.Month))
                    .FirstOrDefault(o=>o!=null&&o.Source=="region:"+rid&&o.Values.S("seller")==rid&&
                        o.Values.S("buyer")==group.Id&&o.Values.N("valid_until")>=b.Month);
                long price=offer.N("unit_price");
                var priorHolder=b.OpeningBalances[group.Id];
                long last=priorHolder.N("last_wage_month");
                if(last<=0||last>=b.Month||PaidGroupPresent(priorHolder,seller)<=0||!bid.Refs.Contains(priorHolder.S("last_wage_basis")))continue;
                if(quote==null||price>bid.N("max_unit_price")||price>quote.Values.N("unit_price")||
                    !state.Batches.TryGetValue((int)last,out var old)||!old.Facts.TryGetValue("settlement",out var prior))continue;
                var pay=prior.SingleOrDefault(f=>f.Topic=="private_wage_settled"&&f.Subject==rid&&
                    WageGroupCustody.Anchored(priorHolder,f));
                long riskMonth=bid.N("risk_month");
                if(pay==null||riskMonth<1||riskMonth>=b.Month||b.Month-riskMonth>3||
                   !state.Batches.TryGetValue((int)riskMonth,out var risk)||
                   risk.Regions[rid].Need<=risk.Regions[rid].Consumed||
                   !bid.Refs.Contains("region_environment_settled/"+rid+"/"+Number(riskMonth))||
                   b.OpeningBalances[group.Id].Grain>0)continue;
                var region=opening.Regions[rid];
                long ration=Math.Max(1,(region.NeedPerMonth+Math.Max(1,region.People)-1)/Math.Max(1,region.People));
                long arrivals=d.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Destination==rid&&p.Status=="in_transit").Sum(p=>p.People);
                long reserved=checked(seller.Need*region.SaleReserveMonths+arrivals*ration);
                long outgoing=b.PostedFlows.Select(id=>d.FlowPools[id]).Where(p=>p.Origin==rid).Sum(p=>p.Grain);
                long usedByGroup=b.Facts.TryGetValue("settlement",out var entries)?
                    entries.Where(f=>f.Topic=="worker_food_consumed"&&f.Subject==rid).Sum(f=>f.N("grain")):0;
                var openingGrain=b.OpeningBalances[rid];
                long publicRations=UsesDailyHouseholdFood?openingGrain.N(MonthPublicRations):b.Regions[rid].Consumed-usedByGroup;
                long startStock=UsesDailyHouseholdFood?openingGrain.N(MonthOpeningGrain):openingGrain.Grain;
                long oldStock=Math.Max(0,startStock-publicRations-openingGrain.N(MonthlyTrialSales)-outgoing-
                    b.Provisions.Where(p=>p.Region==rid).Sum(p=>p.Grain));
                if(gardenSites.Contains(rid))
                    oldStock=Math.Max(0,oldStock-reservedDay.Rows[Continuity.GardenClock.Plot(rid)].N("month_seed"));
                if(sowingEnabled)oldStock=Math.Max(0,oldStock-reservedDay.Rows[Continuity.SowingClock.Row+rid].N("month_seed"));
                long available=Math.Min(oldStock,seller.Grain);
                if(d.Assets.TryGetValue(rid+"/granary",out var warehouse))
                    available=Math.Min(available,warehouse.UsableCapacity);
                long units=Math.Min(Math.Min(offer.N("grain"),quote.Values.N("grain")),Math.Min(bid.N("grain"),Math.Max(0,available-reserved)));
                long budget=Math.Min(group.Silver,priorHolder.Silver);
                if(UsesDailyWagePayment)
                {
                    // The bid can only debit its own opening pay source. A new
                    // payment posted today is not yet spendable by this request.
                    if(!priorHolder.Numbers.ContainsKey(WageGroupCustody.Unspent) ||
                       bid.S("payment_receipt")!=WagePaymentMailId(pay))continue;
                    var share=WageGroupCustody.ReadHolding(rid,b.Month,seller,priorHolder,true);
                    if(ReceivedWages(share,pay,DailyStatusPoint(state.Day,ClosedDayReference()),b.CutoffExclusive)==null)
                        continue;
                    budget=Math.Min(budget,share.SpendableSilver);
                }
                units=Math.Min(1,Math.Min(units,budget/price));
                if(units<=0)continue;
                long silver=checked(units*price);
                Continuity.Commitment? purchase=null;
                if(UsesWorldDay)
                {
                    purchase=GroupPurchase(b,natural,bid,offer,quote,pay,seller,group,priorHolder,silver);
                    if(!purchase.HasValue)continue;
                }
                if((UsesDailyWagePayment || UsesWorldDay) && group.S("last_wage_basis")==pay.Basis)
                {
                    long remaining=group.N(WageGroupCustody.Unspent)-silver;
                    if(remaining<0)throw new InvalidOperationException("Wage share spent twice.");
                    group.Numbers[WageGroupCustody.Unspent]=remaining;
                }
                group.Silver-=silver;seller.Silver=checked(seller.Silver+silver);
                seller.Grain-=units;group.Grain=checked(group.Grain+units);
                // A local wage-group purchase has no supplementary wholesale-profit
                // right. Its supplier receives the actual silver exactly once.
                TakeCommercialStock(seller,"grain",units);
                var f=new Fact{Topic="worker_food_purchased",Subject=rid,Basis=Key("group-purchase",rid,Number(b.Month))};
                f.Text["buyer"]=group.Id;f.Text["seller"]=rid;f.Numbers["as_of"]=b.Month;
                f.Numbers["grain"]=units;f.Numbers["silver"]=silver;f.Numbers["unit_price"]=price;
                f.Numbers["reserved_grain"]=reserved;f.Numbers["seller_available_before"]=available;
                purchase?.Stamp(f,CloseAt(b.CutoffExclusive),silver);
                RetainWorkerChoice(f,bid);
                f.Refs.AddRange(new[]{quote.Id,pay.Basis,bid.Basis,offer.Basis});
                if(UsesDailyHouseholdFood)
                {
                    group.Numbers[WorkerOwnedGrainDay]=b.CutoffExclusive;
                    group.Text[WorkerOwnedGrainBasis]=f.Basis;
                    group.Text[WorkerFoodPayBasis]=pay.Basis;
                    group.Numbers[WorkerFoodPayCount]=priorHolder.N("last_wage_hours");
                    group.Numbers[WorkerFoodPayExits]=priorHolder.N("last_wage_migration_out");
                    group.Numbers[WorkerFoodPayDeaths]=priorHolder.N("last_wage_deaths");
                    group.Numbers[WorkerFoodFraction]=0;
                    group.Numbers[WorkerFoodFractionPresent]=0;
                }
                Journal(b,f);
            }
        }
    }
}
