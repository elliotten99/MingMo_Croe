using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private void WorkerKnowledge(MonthInput input)
        {
            if(!EarnedLivelihood)return;
            foreach(var k in state.Known.Where(k=>k.Value.Topic=="worker_food_offer"&&k.Value.Source==k.Value.Recipient))
                input.Known.Add(k.Key,WorldSave.Copy(k.Value));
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
                var quote=bid.Refs.Select(id=>Received(id,"worker_food_offer","region:"+rid,b.Month))
                    .FirstOrDefault(o=>o!=null&&o.Source==o.Recipient&&o.Values.S("seller")==rid&&
                        o.Values.S("buyer")==group.Id&&o.Values.N("valid_until")>=b.Month);
                long price=offer.N("unit_price");
                var priorHolder=b.OpeningBalances[group.Id];
                long last=priorHolder.N("last_wage_month");
                if(last<=0||last>=b.Month||PaidGroupPresent(priorHolder,seller)<=0||!bid.Refs.Contains(priorHolder.S("last_wage_basis")))continue;
                if(quote==null||price>bid.N("max_unit_price")||price>quote.Values.N("unit_price")||
                    !state.Batches.TryGetValue((int)last,out var old)||!old.Facts.TryGetValue("settlement",out var prior))continue;
                var pay=prior.SingleOrDefault(f=>f.Topic=="private_wage_settled"&&f.Subject==rid&&
                    f.S("recipient")==group.Id&&f.N("paid_silver")==priorHolder.N("last_wage_hours")&&f.Basis==priorHolder.S("last_wage_basis"));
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
                long oldStock=Math.Max(0,b.OpeningBalances[rid].Grain-(b.Regions[rid].Consumed-usedByGroup)-outgoing-
                    b.Provisions.Where(p=>p.Region==rid).Sum(p=>p.Grain));
                long available=Math.Min(oldStock,seller.Grain);
                if(d.Assets.TryGetValue(rid+"/granary",out var warehouse))
                    available=Math.Min(available,warehouse.UsableCapacity);
                long units=Math.Min(Math.Min(offer.N("grain"),quote.Values.N("grain")),Math.Min(bid.N("grain"),Math.Max(0,available-reserved)));
                units=Math.Min(1,Math.Min(units,Math.Min(group.Silver,b.OpeningBalances[group.Id].Silver)/price));
                if(units<=0)continue;
                long silver=checked(units*price);
                group.Silver-=silver;seller.Silver=checked(seller.Silver+silver);
                seller.Grain-=units;group.Grain=checked(group.Grain+units);
                // A local wage-group purchase has no supplementary wholesale-profit
                // right. Its supplier receives the actual silver exactly once.
                TakeCommercialStock(seller,"grain",units);
                var f=new Fact{Topic="worker_food_purchased",Subject=rid,Basis=Key("group-purchase",rid,Number(b.Month))};
                f.Text["buyer"]=group.Id;f.Text["seller"]=rid;f.Numbers["as_of"]=b.Month;
                f.Numbers["grain"]=units;f.Numbers["silver"]=silver;f.Numbers["unit_price"]=price;
                f.Numbers["reserved_grain"]=reserved;f.Numbers["seller_available_before"]=available;
                f.Refs.AddRange(new[]{quote.Id,pay.Basis,bid.Basis,offer.Basis});Journal(b,f);
            }
        }
    }
}
