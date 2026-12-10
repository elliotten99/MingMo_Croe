using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // These amounts identify the remaining, realised cotton-sale share of an
        // existing holder's silver. They are never added to monetary conservation.
        private const string CottonIncome = "cotton_proceeds/";
        private const string WageGroup = "textile_workers";
        private const string WageTask = "cotton_spinning";
        private bool PrivateWorkEnabled => options.Parameters.TryGetValue("private_employment",out var policy) && policy.N("enabled")==1;
        private static string WageHolder(string rid) => "wage:"+rid+":"+WageGroup;

        private sealed class WageReservation
        {
            public Fact Offer, Labor;
            public string Region;
            public int Month;
            public long Reserved, Worked;
            public readonly SortedDictionary<string,long> Funds=new SortedDictionary<string,long>(StringComparer.Ordinal);
        }

        private void OpenWageHolders()
        {
            if(!PrivateWorkEnabled) return;
            foreach(var rid in opening.Regions.Keys)
            {
                var id=WageHolder(rid);
                state.Accounts.Add(id,new Account{Id=id,Location=rid,Polity=state.Accounts[rid].Polity});
            }
        }

        private static void ChargeShare(Account holder,string key,long amount)
        {
            long remainder=checked(holder.N(key)-amount);
            if(remainder<0)throw new InvalidOperationException("Cotton proceeds spent twice");
            if(remainder==0)holder.Numbers.Remove(key);
            else holder.Numbers[key]=remainder;
        }

        // Other cash payments spend attributable proceeds first. A later unrelated
        // credit or a working-capital loan cannot replenish an exhausted sale.
        private long UseCottonCash(Account holder,long amount)
        {
            if(!PrivateWorkEnabled||amount==0)return 0;
            long left=amount;
            foreach(var key in holder.Numbers.Keys.Where(k=>k.StartsWith(CottonIncome,StringComparison.Ordinal))
                        .OrderBy(k=>state.SignalPools[k.Substring(CottonIncome.Length)].SourceMonth)
                        .ThenBy(k=>k,StringComparer.Ordinal).ToArray())
            {
                long paid=Math.Min(left,holder.N(key));
                ChargeShare(holder,key,paid);
                left-=paid;
                if(left==0)break;
            }
            return amount-left;
        }

        private void CottonProceeds(WorldState draft,Batch batch,Dictionary<string,long> materialCost)
        {
            if(!PrivateWorkEnabled)return;
            foreach(var id in batch.SettledFlows)
            {
                var pay=draft.FlowPools[id];
                if(EarnedLivelihood&&pay.Kind=="payment"){ReceiveEarnedReturn(draft,batch,pay,materialCost);continue;}
                if(pay.Kind!="payment"||pay.UnderlyingFiber<=0||!opening.Regions.ContainsKey(pay.Destination))continue;
                var goods=draft.FlowPools[pay.Basis];
                if(goods.Kind!="fiber_trade"||goods.Origin!=pay.Destination||goods.Destination!=pay.Origin||
                   pay.UnderlyingFiber!=goods.Fiber||pay.Silver!=goods.Silver)
                    throw new InvalidOperationException("Unmatched cotton sale settlement");
                string rid=pay.Destination;
                var key=Key("stat",Number(batch.Month),"region:"+pay.Origin,"region:"+rid,"fiber_paid","");
                var notice=draft.SignalPools[key];
                if(!notice.Values.Refs.Contains(pay.Id))throw new InvalidOperationException("Missing cotton remittance reference");
                materialCost.TryGetValue(rid,out var outstanding);
                long offset=Math.Min(outstanding,pay.Silver);
                materialCost[rid]=outstanding-offset;
                if(pay.Silver>offset)Add(draft.Accounts[rid],CottonIncome+key,pay.Silver-offset);
            }

        }

        // Visible records are only the producer's own previously delivered remittances
        // that still back positive cash. A newer market report need not repeat them.
        internal static void ProjectCottonEarnings(Account actual,Account view,MonthInput input,
            IReadOnlyDictionary<string,Observation> ledger)
        {
            var shown=new HashSet<string>(input.Observations("region:"+actual.Id,"fiber_paid")
                .Select(o=>o.Id),StringComparer.Ordinal);
            foreach(var part in actual.Numbers.Where(v=>v.Key.StartsWith(CottonIncome,StringComparison.Ordinal)))
            {
                string id=part.Key.Substring(CottonIncome.Length);
                if(!ledger.TryGetValue(id,out var note)||note.Status!="received"||note.ReceivedMonth<=0||
                   note.ReceivedMonth>=input.Month||note.SourceMonth>=note.ReceivedMonth||
                   note.Topic!="fiber_paid"||note.Recipient!="region:"+actual.Id||note.Values.S("origin")!=actual.Id)
                    continue;
                if(part.Value<=0||part.Value>note.Values.N("silver"))throw new InvalidOperationException("Unbacked cotton income");
                if(shown.Add(id))input.Known.Add("retained-wage-source/"+id,WorldSave.Copy(note));
                view.Numbers["earned_wage_receipt/"+id]=part.Value;
                Add(view,"earned_wage_budget",part.Value);
            }
        }

        internal static long OwnCashSpent(long silver,long earmarked)
        {
            if(earmarked<0||earmarked>silver)throw new InvalidOperationException("Invalid earmarked share of purchase");
            return silver-earmarked;
        }

        private List<WageReservation> ReservePrivateWork(WorldState draft,MonthInput input,DomainPlan environment,Dictionary<string,IndustryCapacity> capacities)
        {
            var result=new List<WageReservation>();
            if(!PrivateWorkEnabled)return result;
            var policy=options.Parameters["private_employment"];
            if(policy.N("payment_enabled",1)!=1)return result;
            foreach(var rid in opening.Regions.Keys)
                ProjectCottonEarnings(draft.Accounts[rid],input.Accounts[rid],input,state.SignalPools);
            ShowEarnings(draft,input,"nonfarm");
            var demand=new DomainPlan();
            PrivateEmployment.Plan(input,demand);
            foreach(var offer in demand.Facts)
            {
                string rid=offer.Subject;
                if(!opening.Regions.ContainsKey(rid)||offer.Topic!="private_wage_offer"||offer.S("employer")!=rid||
                   offer.S("group")!=WageGroup||offer.S("task")!=WageTask||offer.N("unit_wage")!=1||
                   offer.N("as_of")!=input.Month||offer.N("hours")<=0||result.Any(r=>r.Region==rid))
                    throw new InvalidOperationException("Invalid regional spinning offer");
                var stop=policy.N("stop_new/"+rid);
                if(stop>0&&input.Month>=stop)throw new InvalidOperationException("New paid shifts suspended");
                var local=draft.Accounts[rid];
                var view=input.Accounts[rid];
                long free=Math.Max(0,local.Silver-local.WorkingCapital-Math.Max(2,local.Need/3));
                if(EarnedLivelihood)free=Math.Max(0,free-DueCash(draft,rid,input.Month));
                if(offer.N("hours")>free)throw new InvalidOperationException("Proposed wages exceed free producer cash");
                var job=new WageReservation{Offer=offer,Region=rid,Month=input.Month,Reserved=offer.N("hours")};
                long left=job.Reserved;
                foreach(var id in offer.Refs.Distinct(StringComparer.Ordinal))
                {
                    if(!state.SignalPools.TryGetValue(id,out var proof)||proof.Status!="received"||
                        proof.Recipient!="region:"+rid||!(proof.Topic=="fiber_paid"||EarnedLivelihood&&(proof.Topic=="trade_paid"||proof.Topic=="merchant_payment_received"))||proof.ReceivedMonth>=input.Month||
                        proof.Values.S("origin")!=rid||!proof.Values.Refs.Any(p=>state.FlowPools.TryGetValue(p,out var flow)&&
                            flow.Kind=="payment"&&flow.Status=="settled"&&flow.Destination==rid&&(flow.UnderlyingFiber>0||EarnedLivelihood&&flow.UnderlyingGrain>0)))
                        throw new InvalidOperationException("A spinning offer requires its own received sale proceeds");
                    long used=Math.Min(left,view.N("earned_wage_receipt/"+id));
                    if(used>0){job.Funds.Add(id,used);left-=used;}
                }
                if(left!=0)throw new InvalidOperationException("Referenced cotton proceeds cannot fund this offer");
                local.Silver-=job.Reserved;
                view.Silver-=job.Reserved;
                job.Labor=environment.Facts.SingleOrDefault(f=>f.Topic=="private_wage_labor_available"&&f.Subject==rid);
                long willing=0;
                if(job.Labor!=null)
                {
                    if(job.Labor.S("worker_group")!=WageGroup||job.Labor.S("task")!=WageTask||
                       job.Labor.N("as_of")!=input.Month||job.Labor.N("workers")<0||job.Labor.N("workers")>local.NonfarmWorkers)
                        throw new InvalidOperationException("Invalid willing local spinning labour");
                    willing=job.Labor.N("workers");
                }
                job.Worked=Math.Min(job.Reserved,Math.Min(willing,Math.Min(local.Fiber,capacities[rid].Frames)));
                view.NonfarmWorkers-=job.Worked;
                view.Fiber-=job.Worked;
                view.Numbers["contracted_spinning_frames"]=job.Worked;
                result.Add(job);
            }
            return result;
        }

        private static void MergePaidOutput(DomainPlan plan,List<WageReservation> jobs)
        {
            foreach(var job in jobs.Where(j=>j.Worked>0))
            {
                var v=plan.Industry[job.Region];
                checked { v.FiberUsed+=job.Worked;v.YarnProduced+=job.Worked;v.WorkersUsed+=job.Worked; }
                var local=plan.State.Rows[job.Region];
                Add(local,"labor_granted",job.Worked);Add(local,"labor_used",job.Worked);
            }
        }

        private static Fact WageEntry(WageReservation job,string topic)
        {
            var f=new Fact{Topic=topic,Subject=job.Region,Basis=Key("private-work",job.Region,Number(job.Month),WageTask)};
            f.Text["employer"]=job.Region;f.Text["recipient"]=WageHolder(job.Region);
            f.Text["worker_group"]=WageGroup;f.Text["task"]=WageTask;
            f.Numbers["as_of"]=job.Month;f.Numbers["term_end"]=job.Month;f.Numbers["unit_wage"]=1;
            f.Refs.Add(job.Offer.Basis);
            if(job.Labor!=null)f.Refs.Add(job.Labor.Basis);
            f.Refs.AddRange(job.Funds.Keys);
            return f;
        }

        private void SettlePrivateWork(WorldState draft,List<WageReservation> jobs,List<Fact> journal)
        {
            foreach(var job in jobs)
            {
                var reserved=WageEntry(job,"private_wage_reserved");
                reserved.Numbers["reserved_silver"]=job.Reserved;reserved.Numbers["offered_hours"]=job.Reserved;
                foreach(var part in job.Funds)reserved.Numbers["funding/"+part.Key]=part.Value;
                journal.Add(reserved);
                var holder=draft.Accounts[job.Region];
                if(job.Worked>0)
                {
                    var paid=WageEntry(job,"private_wage_settled");
                    long left=job.Worked;
                    foreach(var part in job.Funds)
                    {
                        long used=Math.Min(part.Value,left);
                        if(used>0)
                        {
                            long raw=Math.Min(used,holder.N(CottonIncome+part.Key));
                            if(raw>0)ChargeShare(holder,CottonIncome+part.Key,raw);
                            if(used>raw)ChargeShare(holder,GeneralIncome+part.Key,used-raw);
                            paid.Numbers["funding/"+part.Key]=used;left-=used;
                        }
                    }
                    if(left!=0)throw new InvalidOperationException("Paid work exceeds its cash reservation");
                    var recipients=draft.Accounts[WageHolder(job.Region)];
                    recipients.Silver=checked(recipients.Silver+job.Worked);
                    paid.Numbers["worked_hours"]=job.Worked;paid.Numbers["paid_silver"]=job.Worked;
                    paid.Numbers["fiber_used"]=job.Worked;paid.Numbers["output_units"]=job.Worked;
                    // Natural settlements have posted; this month's physical departures clear later.
                    paid.Numbers["resident_migration_out_at_pay"]=holder.MigrationOut;
                    paid.Numbers["resident_deaths_at_pay"]=holder.Deaths;
                    if(EarnedLivelihood)
                    {
                        recipients.Text["last_wage_basis"]=paid.Basis;
                        recipients.Numbers["last_wage_month"]=job.Month;
                        recipients.Numbers["last_wage_hours"]=job.Worked;
                        recipients.Numbers["last_wage_migration_out"]=holder.MigrationOut;
                        recipients.Numbers["last_wage_deaths"]=holder.Deaths;
                    }
                    journal.Add(paid);
                }
                long unused=job.Reserved-job.Worked;
                if(unused>0)
                {
                    holder.Silver=checked(holder.Silver+unused);
                    var released=WageEntry(job,"private_wage_released");released.Numbers["released_silver"]=unused;
                    journal.Add(released);
                }
            }
        }
    }
}
