using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string GeneralIncome="commercial_proceeds/";
        private const string StockBook="merchandise/";
        private bool EarnedLivelihood => options.Parameters.TryGetValue("earned_livelihood",out var p)&&p.N("enabled")==1;
        private bool WorkerBuys => EarnedLivelihood && options.Parameters["earned_livelihood"].N("grain_purchase_enabled",1)==1;

        private void CheckCommercialCustody(WorldState d)
        {
            if(!EarnedLivelihood)return;
            foreach(var a in d.Accounts.Values)
            {
                foreach(string item in new[]{"grain","fiber"})
                {
                    long marked=0;
                    foreach(string bucket in new[]{"restricted","unverified","business"})
                    {
                        string prefix=StockBook+item+"/"+bucket+"/";
                        long units=a.N(prefix+"units"),cost=a.N(prefix+"cost");
                        if(units<0||cost<0||units==0&&cost!=0)throw new InvalidOperationException("Unsupported remaining merchandise cost");
                        marked=checked(marked+units);
                    }
                    if(marked>(item=="grain"?a.Grain:a.Fiber))throw new InvalidOperationException("Merchandise book exceeds physical stock");
                }
                long earnings=a.Numbers.Where(k=>k.Key.StartsWith(CottonIncome,StringComparison.Ordinal)||
                    k.Key.StartsWith(GeneralIncome,StringComparison.Ordinal)).Sum(k=>k.Value);
                if(earnings>a.Silver-a.WorkingCapital)throw new InvalidOperationException("Operating proceeds exceed unrestricted cash");
            }
        }

        private static void Journal(Batch batch,Fact entry)
        {
            if(!batch.Facts.TryGetValue("settlement",out var rows))batch.Facts["settlement"]=rows=new List<Fact>();
            rows.Add(entry);
        }

        private static long DueCash(WorldState d,string id,int month)
        {
            if(d.Domains.TryGetValue(DayFrame,out var frame))return KnownDueCash(d,frame,id);
            return checked(d.Credits.Values.Where(c=>c.Borrower==id&&c.DueMonth<=month)
                .Sum(c=>Math.Max(0,c.Principal-c.Repaid-c.InRepayment))+
                d.RentClaims.Values.Where(r=>r.Payer==id&&r.DueMonth<=month).Sum(r=>Math.Max(0,r.Assessed-r.Paid-r.InPayment)));
        }

        // Only actual acquisitions enter the inventory cost book. Pooled bought goods
        // leave at their proportional historical cost, rounded up until the final unit.
        // A mixed-purpose financed purchase stays ineligible for wages in its entirety.
        private static void PrepareDailyGrainCost(Account source,long absorbed,SortedDictionary<string,long> posting)
        {
            if(absorbed==0)return;
            var scratch=new Account { Id=source.Id };
            foreach(string bucket in new[]{"restricted","unverified","business"})
            {
                string prefix=StockBook+"grain/"+bucket+"/";
                foreach(string unit in new[]{"units","cost"})
                    if(source.Numbers.TryGetValue(prefix+unit,out var amount))scratch.Numbers.Add(prefix+unit,amount);
            }
            TakeCommercialStock(scratch,"grain",absorbed);
            // ChargeShare drops a zero. Persist a zero in the prepared write
            // set so the same key can be dropped on commit, never left stale.
            foreach(string bucket in new[]{"restricted","unverified","business"})
            {
                string prefix=StockBook+"grain/"+bucket+"/";
                foreach(string unit in new[]{"units","cost"})
                    if(source.Numbers.ContainsKey(prefix+unit))posting[prefix+unit]=scratch.N(prefix+unit);
            }
        }

        private static Fact TakeCommercialStock(Account a,string item,long units,bool commercialSale=false,bool recordProductionEvidence=false)
        {
            var row=new Fact{Topic="sale_inventory_basis",Subject=a.Id};
            row.Text["commodity"]=item;
            long remaining=units;
            foreach(string bucket in new[]{"restricted","unverified","business"})
            {
                if(commercialSale&&item=="fiber"&&bucket=="restricted")continue;
                string prefix=StockBook+item+"/"+bucket+"/";
                long count=a.N(prefix+"units"),value=a.N(prefix+"cost");
                long take=Math.Min(remaining,count);
                if(take==0)continue;
                long cost=(long)(((BigInteger)value*take+count-1)/count);
                if(item=="fiber")WithdrawFiberEvidence(a,prefix,bucket,take,count,recordProductionEvidence?row:null);
                ChargeShare(a,prefix+"units",take);
                ChargeShare(a,prefix+"cost",cost);
                row.Numbers[bucket+"_units"]=take;row.Numbers[bucket+"_cost"]=cost;
                remaining-=take;
            }
            row.Numbers["unpriced_units"]=remaining;
            return row;
        }

        // Separate a cash outlay from the carrying price of the acquired stock.
        // The outlay only limits future attributable own-crop earnings. The
        // dispatch already moved the money. It must never debit cash again.
        private const string CottonOutlay=StockBook+"cotton_outlay/";

        private void RecordSale(WorldState d,Batch batch,FlowPool pool,long units,long silver,long restricted,long ownEarningsSpent)
        {
            if(UsesEmployment && PrivateWorkEnabled && pool.Kind=="fiber_trade")
            {
                long ordinary=OwnCashSpent(silver,restricted);
                long uncredited=OwnCashSpent(ordinary,ownEarningsSpent);
                if(uncredited>0)
                {
                    var owner=d.Accounts[pool.Destination];
                    string key=CottonOutlay+pool.Id;
                    if(pool.StartMonth!=batch.Month||pool.BatchId!=batch.Id||
                        checked(owner.N(key)+uncredited)>pool.Silver)
                        throw new InvalidOperationException("Cotton outlay does not match its dispatch");
                    Add(owner,key,uncredited);
                }
            }
            if(!EarnedLivelihood)return;
            if(!IsTrade(pool.Kind))
            {
                if(pool.Grain>0)TakeCommercialStock(d.Accounts[pool.Origin],"grain",units);
                if(pool.Fiber>0)TakeCommercialStock(d.Accounts[pool.Origin],"fiber",units);
                return;
            }
            string item=pool.Kind=="fiber_trade"?"fiber":"grain";
            var row=TakeCommercialStock(d.Accounts[pool.Origin],item,units,true);
            row.Basis=pool.Id;row.Numbers["price_paid"]=silver;
            row.Numbers["working_capital"]=restricted;
            row.Text["buyer"]=pool.Destination;
            string purchase=restricted>0?"restricted":PortMerchant(pool.Destination)||ownEarningsSpent==silver?"business":"unverified";
            row.Numbers["bought_"+purchase+"_units"]=units;
            row.Numbers["bought_"+purchase+"_cost"]=silver;
            var earlier=batch.Facts.TryGetValue("settlement",out var prior)?
                prior.SingleOrDefault(f=>f.Topic==row.Topic&&f.Basis==row.Basis):null;
            if(earlier==null)Journal(batch,row);
            else foreach(var pair in row.Numbers)Add(earlier,pair.Key,pair.Value);
        }

        private static Fact ShippedBasis(WorldState d,FlowPool goods)
        {
            if(goods.StartMonth>d.Month && TryDailySaleBasis(d,goods,out var basis))return basis;
            if(!d.Batches.TryGetValue(goods.StartMonth,out var batch)||!batch.Facts.TryGetValue("settlement",out var rows))
                throw new InvalidOperationException("Missing dispatched merchandise cost basis");
            return rows.Single(f=>f.Topic=="sale_inventory_basis"&&f.Basis==goods.Id);
        }

        private void ReceiveCommercialStock(WorldState d,FlowPool pool)
        {
            if(!EarnedLivelihood)return;
            var row=ShippedBasis(d,pool);
            var holder=d.Accounts[pool.Destination];
            foreach(string bucket in new[]{"business","restricted","unverified"})
            {
                long quantity=row.N("bought_"+bucket+"_units");
                if(quantity==0)continue;
                string prefix=StockBook+row.S("commodity")+"/"+bucket+"/";
                long cost=row.N("bought_"+bucket+"_cost");
                if(ProductionAttributionEnabled&&pool.Fiber>0)NoteFiberPurchase(holder,prefix,pool,quantity,cost);
                Add(holder,prefix+"units",quantity);Add(holder,prefix+"cost",cost);
            }
        }

        private void ReceiveEarnedReturn(WorldState d,Batch b,FlowPool payment,Dictionary<string,long> materialCost)
        {
            var goods=d.FlowPools[payment.Basis];var basis=ShippedBasis(d,goods);
            string rid=payment.Destination;
            if(goods.Origin!=rid||goods.Destination!=payment.Origin||goods.Silver!=payment.Silver||
               goods.Grain!=payment.UnderlyingGrain||goods.Fiber!=payment.UnderlyingFiber)
                throw new InvalidOperationException("Remittance differs from the actual sale");
            var holder=d.Accounts[rid];
            bool merchant=PortMerchant(goods.Origin)||PortMerchant(goods.Destination);
            string topic=merchant?"merchant_payment_received":goods.Fiber>0?"fiber_paid":"trade_paid";
            string key=Key("stat",Number(b.Month),"region:"+d.Accounts[payment.Origin].Location,
                "region:"+holder.Location,topic,merchant?Key(goods.Origin,goods.Destination):"");
            var note=d.SignalPools[key];
            if(!note.Values.Refs.Contains(payment.Id))throw new InvalidOperationException("Unmatched sale remittance");
            long units=checked(goods.Grain+goods.Fiber);
            long business=(long)((BigInteger)payment.Silver*basis.N("business_units")/units);
            long cost=basis.N("business_cost");
            long loss=Math.Max(0,cost-business),gain=Math.Max(0,business-cost);
            string lossKey="unrecovered_commercial_loss";
            if(loss>0)Add(holder,lossKey,loss-UseDatedIncome(holder,GeneralIncome,loss));
            long recovered=Math.Min(holder.N(lossKey),gain);
            if(recovered>0)ChargeShare(holder,lossKey,recovered);
            long net=gain-recovered;
            if(net>0)Add(holder,GeneralIncome+key,net);
            // Initial and locally harvested cotton belongs to the original textile
            // profile. Purchased or restricted fibre never falls into this residual.
            long cotton=goods.Fiber>0?(long)((BigInteger)payment.Silver*basis.N("unpriced_units")/units):0;
            long cover=CoverCottonOutlay(d,b,payment,cotton,materialCost);
            if(cotton>cover)Add(holder,CottonIncome+key,cotton-cover);
            var f=new Fact{Topic="commodity_margin_settled",Subject=rid,Basis=payment.Id};
            f.Refs.Add(goods.Id);f.Refs.Add(key);f.Text["commodity"]=basis.S("commodity");
            f.Numbers["actual_silver"]=payment.Silver;f.Numbers["verified_sales"]=business;
            f.Numbers["cost_basis"]=cost;f.Numbers["realized_loss"]=loss;f.Numbers["loss_recovered"]=recovered;
            f.Numbers["net_earnings"]=net;f.Numbers["original_cotton_proceeds"]=cotton-cover;
            if(UsesEmployment)f.Numbers["cotton_outlay_covered"]=cover;
            f.Numbers["restricted_units"]=basis.N("restricted_units"); Journal(b,f);
        }

        private long UseDatedIncome(Account holder,string prefix,long amount)
        {
            if(amount==0)return 0;
            long left=amount;
            foreach(string key in holder.Numbers.Keys.Where(k=>k.StartsWith(prefix,StringComparison.Ordinal))
                .OrderBy(k=>ReceiptMonth(k.Substring(prefix.Length))).ThenBy(k=>k,StringComparer.Ordinal).ToArray())
            {
                long debit=Math.Min(left,holder.N(key));ChargeShare(holder,key,debit);left-=debit;
                if(left==0)break;
            }
            return amount-left;
        }

        private int ReceiptMonth(string id)
        {
            // Same-batch clearing may include both a gain and a subsequent loss.
            return state.SignalPools.TryGetValue(id,out var note)?note.SourceMonth:state.Month+1;
        }

        private void ShowEarnings(WorldState d,MonthInput input,string domain)
        {
            if(!EarnedLivelihood)return;
            foreach(var id in d.Accounts.Keys.Where(id=>domain=="economy"?PortMerchant(id):opening.Regions.ContainsKey(id)))
            {
                var actual=d.Accounts[id];var view=input.Accounts[id];
                string local="region:"+actual.Location;
                var visible=new HashSet<string>(input.Known.Values.Where(r=>r.Recipient==local).Select(r=>r.Id),StringComparer.Ordinal);
                long total=0;
                foreach(var n in actual.Numbers.Where(k=>k.Key.StartsWith(GeneralIncome,StringComparison.Ordinal)))
                {
                    string rid=n.Key.Substring(GeneralIncome.Length);
                    if(!state.SignalPools.TryGetValue(rid,out var r)||r.Status!="received"||r.ReceivedMonth>=input.Month||
                       r.Recipient!=local||r.Values.S("origin")!=id)continue;
                    if(visible.Add(r.Id))input.Known.Add("retained-commercial-source/"+r.Id,WorldSave.Copy(r));
                    Add(view,(domain=="economy"?"earned_receipt/":"earned_wage_receipt/")+r.Id,n.Value);
                    total=checked(total+n.Value);
                }
                long due=DueCash(d,id,input.Month);
                view.Numbers["due_cash_reserve"]=due;
                string budget=domain=="economy"?"earned_reinvestment_budget":"earned_wage_budget";
                view.Numbers[budget]=Math.Min(checked(view.N(budget)+total),Math.Max(0,actual.Silver-actual.WorkingCapital-due-(domain=="nonfarm"?Math.Max(2,actual.Need/3):0)));
            }
        }

        private bool AllowReinvestment(WorldState d,Batch batch,Claim c)
        {
            var p=c.Order;
            if(p.Purpose!="port_reinvestment")return true;
            if(!EarnedLivelihood||!PortMerchant(p.Destination)||p.Kind!="trade"||
               !batch.Facts.TryGetValue("economy",out var records))return false;
            var buyer=d.Accounts[p.Destination];
            var fact=records.SingleOrDefault(f=>f.Topic=="merchant_reinvestment_authorized"&&f.Subject==buyer.Id&&f.Basis==p.Basis);
            if(fact==null||fact.S("supplier")!=p.Origin||!fact.Refs.Contains(p.Authorization))return false;
            var sources=new List<(Observation Note,long Amount)>();
            foreach(var row in fact.Numbers.Where(k=>k.Key.StartsWith("funding/",StringComparison.Ordinal)))
            {
                string id=row.Key.Substring(8);
                var r=Received(id,"merchant_payment_received","region:"+buyer.Location,batch.Month);
                if(r==null||r.Values.S("origin")!=buyer.Id||!fact.Refs.Contains(id)||row.Value<=0||
                    row.Value>buyer.N(GeneralIncome+id))return false;
                sources.Add((r,row.Value));
            }
            var ordered=sources.OrderBy(x=>x.Note.SourceMonth).ThenBy(x=>x.Note.Id,StringComparer.Ordinal).ToList();
            var policy=opening.Regions[buyer.Location].S("port_merchant_policy","turnover");
            long reserve=Economy.PortReserve(opening.PrivateHolders[buyer.Id],policy);
            if(ordered.Count==0||ordered[0].Note.Id!=p.Basis||sources.Sum(x=>x.Amount)>p.Silver||
                p.Silver>Math.Max(0,buyer.Silver-buyer.WorkingCapital-DueCash(d,buyer.Id,batch.Month)-reserve))return false;
            c.Reinvestment=ordered.Select(x=>new KeyValuePair<string,long>(x.Note.Id,x.Amount)).ToList();
            return true;
        }

        private static void FundReinvestments(WorldState draft,Batch b,List<Claim> claims)
        {
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var c in claims.Where(v=>v.Done>0&&v.Reinvestment!=null))
            {
                var holder=draft.Accounts[c.Payer];
                if(!seen.Add(holder.Id))throw new InvalidOperationException("Overlapping reinvestment sources at one merchant");
                long paid=checked(c.Done*c.Silver);
                var f=new Fact{Topic="merchant_reinvestment_settled",Subject=holder.Id,Basis=c.Order.Basis};
                f.Text["supplier"]=c.Order.Origin;f.Numbers["paid_silver"]=paid;
                f.Refs.Add(c.Order.Authorization);
                foreach(var source in c.Reinvestment)
                {
                    long take=Math.Min(paid-c.Invested,source.Value);
                    if(take==0)break;
                    ChargeShare(holder,GeneralIncome+source.Key,take);c.Invested+=take;
                    f.Numbers["funding/"+source.Key]=take;f.Refs.Add(source.Key);
                }
                f.Numbers["earned_silver"]=c.Invested;f.Numbers["other_capital"]=paid-c.Invested;Journal(b,f);
            }
        }
    }
}
