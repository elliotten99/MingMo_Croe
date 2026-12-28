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
            public Fact Offer, Labor, Choice, Agreement;
            public Continuity.Commitment? Deposit;
            public Record Share;
            public People.Nature.ShiftLaborAllocation Allocation;
            public string Region;
            public Observation Response, Refusal;
            public long AcceptedLimit, FundedUnworkedHours;
            public int Month;
            public long WorkedUnits, AvailableFiber, UsableFrames, NonfarmWorkers;
            public long OfferedUnits => Offer.N("hours");
            public long UnitWage => Offer.N("unit_wage");
            public long ReservedSilver => checked(OfferedUnits * UnitWage);
            public long PaidSilver => checked(WorkedUnits * UnitWage);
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

        // The clearing pass may combine several compatible lots in one
        // shipment. Reconcile its buyer-funded remainder with the actual cash
        // spent this period before matching even the first incoming payment.
        private static void ConfirmCottonOutlays(WorldState draft,Batch batch,Dictionary<string,long> materialCost)
        {
            var totals=new Dictionary<string,long>(StringComparer.Ordinal);
            foreach(var id in batch.PostedFlows)
            {
                var lot=draft.FlowPools[id];
                if(lot.Kind!="fiber_trade")continue;
                var buyer=draft.Accounts[lot.Destination];
                long amount=buyer.N(CottonOutlay+id);
                if(amount==0)continue;
                if(amount<0 || amount>lot.Silver || lot.StartMonth!=batch.Month || lot.BatchId!=batch.Id)
                    throw new InvalidOperationException("Unsupported purchase cost");
                totals.TryGetValue(buyer.Id,out long previous);
                totals[buyer.Id]=checked(previous+amount);
                Journal(batch,new Fact { Topic="cotton_outlay_started",Subject=buyer.Id,Basis=id,
                    Numbers={["outlay_silver"]=amount,["price_paid"]=lot.Silver} });
            }
            if(totals.Count!=materialCost.Count || totals.Any(t=>!materialCost.TryGetValue(t.Key,out long paid)||paid!=t.Value))
                throw new InvalidOperationException("Unmatched cotton outlay");
        }

        private long CoverCottonOutlay(WorldState draft,Batch batch,FlowPool payment,long proceeds,
            Dictionary<string,long> materialCost)
        {
            string rid=payment.Destination;
            if(!UsesEmployment)
            {
                materialCost.TryGetValue(rid,out var outstanding);
                long offset=Math.Min(outstanding,proceeds);
                materialCost[rid]=outstanding-offset;
                return offset;
            }
            if(proceeds==0)return 0;
            var holder=draft.Accounts[rid];
            long left=proceeds;
            // FIFO is by dispatch period and then shipment ID, never by
            // dictionary insertion order or lexicographic month number.
            var lots=holder.Numbers.Keys.Where(k=>k.StartsWith(CottonOutlay,StringComparison.Ordinal))
                .Select(k=>draft.FlowPools[k.Substring(CottonOutlay.Length)])
                .OrderBy(p=>p.StartMonth).ThenBy(p=>p.Id,StringComparer.Ordinal).ToArray();
            foreach(var lot in lots)
            {
                string key=CottonOutlay+lot.Id;
                long before=holder.N(key);
                if(lot.Kind!="fiber_trade" || lot.Destination!=rid || lot.StartMonth>batch.Month ||
                    before<=0 || before>lot.Silver)
                    throw new InvalidOperationException("Unbacked cotton outlay");
                long take=Math.Min(left,before);
                ChargeShare(holder,key,take);
                Journal(batch,new Fact { Topic="cotton_outlay_applied",Subject=rid,
                    Basis=Key("cotton-offset",payment.Id,lot.Id),Refs={payment.Id,lot.Id},
                    Numbers={["before_silver"]=before,["applied_silver"]=take,["after_silver"]=before-take} });
                left-=take;
                if(left==0)break;
            }
            return proceeds-left;
        }

        private void CottonProceeds(WorldState draft,Batch batch,Dictionary<string,long> materialCost)
        {
            if(!PrivateWorkEnabled)return;
            if(UsesEmployment)
            {
                var seen=new HashSet<string>(StringComparer.Ordinal);
                foreach(string id in batch.SettledFlows)
                {
                    var pay=draft.FlowPools[id];
                    if(pay.Kind=="payment" && (pay.Status!="settled" || pay.SettledMonth!=batch.Month || !seen.Add(pay.Basis)))
                        throw new InvalidOperationException("Duplicate or unsettled remittance");
                }
                ConfirmCottonOutlays(draft,batch,materialCost);
            }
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
                long offset=CoverCottonOutlay(draft,batch,pay,pay.Silver,materialCost);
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

        private List<WageReservation> ReservePrivateWork(WorldState draft,MonthInput input,DomainPlan environment,Dictionary<string,IndustryCapacity> capacities,WorldState previousClose)
        {
            var result=new List<WageReservation>();
            if(!PrivateWorkEnabled)return result;
            var policy=options.Parameters["private_employment"];
            if(policy.N("payment_enabled",1)!=1)return result;
            foreach(var rid in opening.Regions.Keys)
                ProjectCottonEarnings(draft.Accounts[rid],input.Accounts[rid],input,state.SignalPools);
            ShowEarnings(draft,input,"nonfarm");
            if(UsesEmployment)ShowOperatingCash(draft,input);
            var demand=new DomainPlan();
            if(UsesDailyWagePayment && PrivateEmployment.VariableWages(options))
                PrivateEmployment.Plan(input,demand,false,id=>PostedShift(id,input.Month,input.Day));
            else PrivateEmployment.Plan(input,demand);
            foreach(var offer in demand.Facts)
            {
                string rid=offer.Subject;
                if(!opening.Regions.ContainsKey(rid)||offer.Topic!="private_wage_offer"||offer.S("employer")!=rid||
                   offer.S("group")!=WageGroup||offer.S("task")!=WageTask||offer.N("unit_wage")<=0||
                   offer.N("as_of")!=input.Month||offer.N("hours")<=0||result.Any(r=>r.Region==rid))
                    throw new InvalidOperationException("Invalid regional spinning offer");
                var stop=policy.N("stop_new/"+rid);
                if(stop>0&&input.Month>=stop)throw new InvalidOperationException("New paid shifts suspended");
                var local=draft.Accounts[rid];
                var view=input.Accounts[rid];
                long free=Math.Max(0,local.Silver-local.WorkingCapital-Math.Max(2,local.Need/3));
                if(EarnedLivelihood || UsesEmployment)free=Math.Max(0,free-DueCash(draft,rid,input.Month));
                var job=new WageReservation{Offer=offer,Region=rid,Month=input.Month};
                if(job.ReservedSilver>free)throw new InvalidOperationException("Proposed wages exceed free producer cash");
                long left=job.ReservedSilver;
                foreach(var id in offer.Refs.Distinct(StringComparer.Ordinal))
                {
                    if(UsesEmployment && id=="capital/"+offer.Basis)
                    {
                        if(left<=0 || left!=offer.N("own_capital") || left>UntaggedCapital(local))
                            throw new InvalidOperationException("Unmatched reservation against operating cash");
                        job.Funds.Add(id,left);
                        left=0;
                        continue;
                    }
                    if(!state.SignalPools.TryGetValue(id,out var proof)||proof.Status!="received"||
                        proof.Recipient!="region:"+rid||!(proof.Topic=="fiber_paid"||EarnedLivelihood&&(proof.Topic=="trade_paid"||proof.Topic=="merchant_payment_received"))||proof.ReceivedMonth>=input.Month||
                        proof.Values.S("origin")!=rid||!proof.Values.Refs.Any(p=>state.FlowPools.TryGetValue(p,out var flow)&&
                            flow.Kind=="payment"&&flow.Status=="settled"&&flow.Destination==rid&&(flow.UnderlyingFiber>0||EarnedLivelihood&&flow.UnderlyingGrain>0)))
                        throw new InvalidOperationException("A spinning offer requires its own received sale proceeds");
                    long backing=view.N("earned_wage_receipt/"+id);
                    if(backing<=0 || backing>proof.Values.N("silver"))
                        throw new InvalidOperationException("Wage funding exceeds the received remittance.");
                    long used=Math.Min(left,backing);
                    if(used>0){job.Funds.Add(id,used);left-=used;}
                }
                if(left!=0)throw new InvalidOperationException("Referenced cotton proceeds cannot fund this offer");
                if(UsesWorldDay && !ApproveWageDeposit(job,local,input.Day,free))continue;
                local.Silver-=job.ReservedSilver;
                view.Silver-=job.ReservedSilver;
                job.Labor=environment.Facts.SingleOrDefault(f=>f.Topic=="private_wage_labor_available"&&f.Subject==rid);
                long willing=0;
                if(job.Labor!=null)
                {
                    if(job.Labor.S("worker_group")!=WageGroup||job.Labor.S("task")!=WageTask||
                       job.Labor.N("as_of")!=input.Month||job.Labor.N("workers")<0||job.Labor.N("workers")>local.NonfarmWorkers)
                        throw new InvalidOperationException("Invalid willing local spinning labour");
                    willing=job.Labor.N("workers");
                }
                job.AvailableFiber=local.Fiber;
                job.UsableFrames=capacities[rid].Frames;
                job.NonfarmWorkers=local.NonfarmWorkers;
                if(UsesDailyWagePayment)
                {
                    job.AcceptedLimit=ReadShiftResponse(job,input.Day);
                    if(job.Labor!=null)willing=ReadWillingShift(job);
                }
                job.WorkedUnits=UsesDailyWagePayment
                    ? People.Livelihood.RegionalShiftOffer.SelectWork(offer,local,draft.Accounts[WageHolder(rid)],
                        job.Funds,job.Response,job.Allocation,job.AvailableFiber,job.UsableFrames,input.Day)
                    : Math.Min(job.OfferedUnits,Math.Min(willing,Math.Min(job.AvailableFiber,job.UsableFrames)));
                if(job.WorkedUnits>willing)throw new InvalidOperationException("A shift exceeded its current willing workforce.");
                if(UsesDailyWagePayment)
                    job.FundedUnworkedHours=People.Livelihood.RegionalShiftOffer.ValidatePlacement(
                        offer,local,draft.Accounts[WageHolder(rid)],job.Funds,job.WorkedUnits,
                        job.AvailableFiber,job.UsableFrames,input.Day);
                if(UsesEmployment && UsesDailyWagePayment)ChooseEmployment(job,input,view,previousClose);
                else view.NonfarmWorkers-=job.WorkedUnits;
                view.Fiber-=job.WorkedUnits;
                Add(view,"contracted_spinning_frames",job.WorkedUnits);
                result.Add(job);
            }
            return result;
        }

        private static void MergePaidOutput(DomainPlan plan,List<WageReservation> jobs)
        {
            foreach(var job in jobs.Where(j=>j.WorkedUnits>0))
            {
                var v=plan.Industry[job.Region];
                checked { v.FiberUsed+=job.WorkedUnits;v.YarnProduced+=job.WorkedUnits;v.WorkersUsed+=job.WorkedUnits; }
                var local=plan.State.Rows[job.Region];
                Add(local,"labor_granted",job.WorkedUnits);Add(local,"labor_used",job.WorkedUnits);
            }
        }

        private static Fact WageEntry(WageReservation job,string topic)
        {
            var f=new Fact{Topic=topic,Subject=job.Region,Basis=Key("private-work",job.Region,Number(job.Month),WageTask)};
            f.Text["employer"]=job.Region;f.Text["recipient"]=WageHolder(job.Region);
            f.Text["worker_group"]=WageGroup;f.Text["task"]=WageTask;
            f.Numbers["as_of"]=job.Month;f.Numbers["term_end"]=job.Month;f.Numbers["unit_wage"]=job.UnitWage;
            f.Refs.Add(job.Offer.Basis);
            if(job.Labor!=null)f.Refs.Add(job.Labor.Basis);
            f.Refs.AddRange(job.Funds.Keys);
            if(job.Response!=null && job.Share==null)
            {
                f.Refs.Add(job.Response.Id);
                f.Refs.Add(job.Response.Values.Refs.Single());
                f.Text["work_intent"]=job.Response.Values.S("intent");
                f.Numbers["accepted_limit"]=job.AcceptedLimit;
            }
            return f;
        }

        private void SettlePrivateWork(WorldState draft,List<WageReservation> jobs,List<Fact> journal)
        {
            if(UsesDailyWagePayment)
                JournalLapsedShifts(draft,jobs,journal);
            foreach(var job in jobs)
            {
                if(job.Choice!=null)journal.Add(job.Choice);
                var reserved=WageEntry(job,"private_wage_reserved");
                job.Deposit?.Stamp(reserved,CloseAt(job.Month*30L),job.ReservedSilver);
                reserved.Numbers["reserved_silver"]=job.ReservedSilver;reserved.Numbers["offered_hours"]=job.OfferedUnits;
                foreach(var part in job.Funds)reserved.Numbers["funding/"+part.Key]=part.Value;
                if(UsesDailyWagePayment)
                {
                    reserved.Numbers["cloth_unmet"]=job.Offer.N("cloth_unmet");
                    reserved.Numbers["yarn_needed"]=job.Offer.N("yarn_needed");
                    reserved.Numbers["available_fiber"]=job.AvailableFiber;
                    reserved.Numbers["usable_frames"]=job.UsableFrames;
                    reserved.Numbers["accepted_limit"]=job.AcceptedLimit;
                    // A funded gap is not an offer to a different group.
                    reserved.Numbers["funded_unworked_hours"]=job.FundedUnworkedHours;
                    var allocation=job.Allocation;
                    reserved.Text["allocation_reason"]=allocation?.Reason??"no_willingness_record";
                    reserved.Text["allocation_identity"]=allocation?.Identity??"no_work";
                    reserved.Numbers["eligible_hours"]=allocation?.Total??0;
                    reserved.Numbers["trial_available"]=allocation?.Trial??0;
                    reserved.Numbers["renewal_available"]=allocation?.Renewal??0;
                    reserved.Numbers["distinct_trial"]=allocation?.DistinctTrial??0;
                    reserved.Numbers["unidentified_trial"]=allocation?.UnidentifiedTrial??0;
                }
                journal.Add(reserved);
                var holder=draft.Accounts[job.Region];
                if(job.WorkedUnits>0)
                {
                    var paid=WageEntry(job,"private_wage_settled");
                    long left=job.PaidSilver;
                    var ordered=PrivateEmployment.VariableWages(options)
                        ? job.Funds.OrderBy(p=>job.Offer.Refs.IndexOf(p.Key))
                        : job.Funds.OrderBy(p=>p.Key=="capital/"+job.Offer.Basis);
                    foreach(var part in ordered)
                    {
                        long used=Math.Min(part.Value,left);
                        if(used>0)
                        {
                            if(part.Key=="capital/"+job.Offer.Basis && UsesEmployment)
                            {
                                paid.Numbers["funding/"+part.Key]=used;
                                left-=used;
                                if(left==0)break;
                                continue;
                            }
                            long raw=Math.Min(used,holder.N(CottonIncome+part.Key));
                            if(raw>0)ChargeShare(holder,CottonIncome+part.Key,raw);
                            if(used>raw)ChargeShare(holder,GeneralIncome+part.Key,used-raw);
                            paid.Numbers["funding/"+part.Key]=used;left-=used;
                        }
                    }
                    if(left!=0)throw new InvalidOperationException("Paid work exceeds its cash reservation");
                    paid.Numbers["worked_hours"]=job.WorkedUnits;paid.Numbers["paid_silver"]=job.PaidSilver;
                    paid.Numbers["fiber_used"]=job.WorkedUnits;paid.Numbers["output_units"]=job.WorkedUnits;
                    // Natural settlements have posted; this month's physical departures clear later.
                    paid.Numbers["resident_migration_out_at_pay"]=holder.MigrationOut;
                    paid.Numbers["resident_deaths_at_pay"]=holder.Deaths;
                    if(job.Share!=null)
                    {
                        PayTrial(draft,job,paid,journal);
                        reserved.Text["recipient"]=paid.S("recipient");
                        reserved.Text["worker_group"]="arrival_trial";
                        reserved.Text["allocation_reason"]="consenting_ticket_trial";
                        reserved.Text["allocation_identity"]=job.Share.S("share_key");
                        reserved.Numbers["accepted_limit"]=job.Share.N("people");
                        reserved.Numbers["eligible_hours"]=Math.Min(job.Share.N("people"),job.Choice.N("conditional_workers"));
                        reserved.Numbers["trial_available"]=reserved.N("eligible_hours");
                        reserved.Numbers["renewal_available"]=0;
                        reserved.Numbers["distinct_trial"]=reserved.N("eligible_hours");
                        reserved.Numbers["unidentified_trial"]=0;
                        reserved.Refs.Add(job.Share.S("notice"));
                    }
                    else
                    {
                        var recipients=draft.Accounts[WageHolder(job.Region)];
                        recipients.Silver=checked(recipients.Silver+job.PaidSilver);
                        if(UsesDailyWagePayment)BindPaidWork(job,reserved,paid);
                        if(EarnedLivelihood)
                        {
                            recipients.Text["last_wage_basis"]=paid.Basis;
                            // The wallet retains older earnings. This permission covers only
                            // the latest paid shift; trial willingness proves no continuity.
                            if(UsesDailyWagePayment || UsesWorldDay)
                                recipients.Numbers[WageGroupCustody.Unspent]=paid.N("paid_silver");
                            recipients.Numbers["last_wage_month"]=job.Month;
                            recipients.Numbers["last_wage_hours"]=job.WorkedUnits;
                            if(PrivateEmployment.VariableWages(options))
                            {
                                recipients.Numbers[WageGroupCustody.Total]=job.PaidSilver;
                                recipients.Numbers[WageGroupCustody.Rate]=job.UnitWage;
                            }
                            recipients.Numbers["last_wage_migration_out"]=holder.MigrationOut;
                            recipients.Numbers["last_wage_deaths"]=holder.Deaths;
                        }
                        journal.Add(paid);
                    }
                }
                long unused=job.ReservedSilver-job.PaidSilver;
                if(unused>0)
                {
                    holder.Silver=checked(holder.Silver+unused);
                    var released=WageEntry(job,"private_wage_released");released.Numbers["released_silver"]=unused;
                    if(UsesDailyWagePayment)released.Text["reason"]=job.Refusal!=null?"declined_price":
                        job.Response==null?"no_received_applicable_response":
                        job.WorkedUnits==0 && job.UsableFrames==0?"no_usable_frames":
                        job.WorkedUnits==0?(job.Choice?.S("reason")??"no_proved_free_trial"):"unused_reservation";
                    journal.Add(released);
                }
            }
        }
    }
}
