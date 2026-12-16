using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string WageFoodOutcome="wage_group_food_outcome";

        private DecisionReadPoint CommittedWageReadPoint(Batch batch) =>
            new DecisionReadPoint(behaviourKey,batch.Id,UsesDailyWagePayment?batch.CutoffExclusive:batch.Month,
                batch.CutoffExclusive,DecisionReadPhase.DayClosed);

        private CommittedDecisionNotice ReceivedWages(WageHolding holding,Fact paid,DecisionReadPoint cut,int throughDay)
        {
            string id=WagePaymentMailId(paid);
            if(!state.SignalPools.TryGetValue(id,out var mail) || mail.Status!="received" ||
               mail.Values.N(DailyStatusReached)<=0 || mail.Values.S("received_commit").Length==0)return null;
            var reached=DailyStatusPoint(checked((int)mail.Values.N(DailyStatusReached)),mail.Values.S("received_commit"));
            return WagePaymentNotice.Read(state,holding,id,reached,cut,throughDay);
        }

        private static bool IsGroupFoodRequest(Fact row) =>
            row.Topic=="worker_food_bid" || row.Topic=="worker_food_use";

        private void ChooseWorkerGroupFood(MonthInput input,DomainPlan natural)
        {
            if(!WorkerGroupDelivery)return;
            natural.Facts.RemoveAll(f=>f.Topic=="wage_group_food_decision");
            if(!state.Batches.TryGetValue(state.Month,out var lastBatch))
            {
                natural.Facts.RemoveAll(IsGroupFoodRequest);
                return;
            }
            var authorized=new List<Fact>();
            string dayCommit=UsesDailyWagePayment?ClosedDayReference():"";
            foreach(var rid in opening.Regions.Keys)
            {
                string holder=WageHolder(rid);
                var wallet=input.Accounts[holder];
                long paidMonth=wallet.N("last_wage_month");
                if(paidMonth<=0 || paidMonth>state.Month || !state.Batches.TryGetValue((int)paidMonth,out var past) ||
                   !past.Facts.TryGetValue("settlement",out var settlements))continue;
                var pay=settlements.SingleOrDefault(f=>f.Topic=="private_wage_settled" && f.Subject==rid &&
                    f.S("recipient")==holder && f.Basis==wallet.S("last_wage_basis"));
                if(pay==null)continue;
                var holding=WageGroupCustody.ReadHolding(rid,input.Month,input.Accounts[rid],wallet,UsesDailyWagePayment);
                var candidates=WageGroupOpportunities.Read(holding,input,natural,pay);
                var cut=CommittedWageReadPoint(lastBatch);
                if(UsesDailyWagePayment)
                {
                    string delivered=state.SignalPools.TryGetValue(WagePaymentMailId(pay),out var knownPay) &&
                        knownPay.Status=="received" && knownPay.Recipient==holding.Address?knownPay.Id:"";
                    // A different holder's withheld mail must not change this actor's intent identity.
                    cut=DailyStatusPoint(state.Day,WorldSave.Digest(behaviourKey,state.Day,holder,delivered.Length==0?0:holding.SpendableSilver,
                        holding.Grain,holding.PresentPaidWorkers,pay.Basis,delivered,
                        candidates.Select(candidate=>candidate.Request).ToArray()));
                }
                var notices=new List<CommittedDecisionNotice>();
                var ancestors=new SortedDictionary<long,DecisionReadPoint>();
                var proposed=new List<DecisionOpportunity>
                {
                    new DecisionOpportunity { Id=Key("wage-food-wait",holder,Number(input.Month)),Action="wait",
                        TargetId=holder,PlaceId=rid,Approach="no_purchase",FromDay=cut.Day,ThroughDay=input.Day }
                };
                var intents=new Dictionary<string,(WageOpportunity Opportunity,string PaymentReceipt)>(StringComparer.Ordinal);
                bool wageReceiptMissing=false;
                foreach(var opportunity in candidates)
                {
                    if(!IsGroupFoodRequest(opportunity.Request))continue;
                    if(UsesDailyWagePayment && opportunity.Request.Topic=="worker_food_use" &&
                       wallet.S(WorkerFoodPayBasis)!=pay.Basis)continue;
                    string id=opportunity.Request.Basis;
                    var option=new DecisionOpportunity { Id=id,BusinessKey=id,Action=opportunity.Action,
                        TargetId=opportunity.Target,PlaceId=rid,Approach="own_wage_holder",FromDay=cut.Day,
                        ThroughDay=input.Day,Utility=1 };
                    if(opportunity.Notice!=null)
                    {
                        if(!state.Batches.TryGetValue(opportunity.Notice.ReceivedMonth,out var noticeBatch))continue;
                        var delivered=CommittedWageReadPoint(noticeBatch);
                        var projected=DecisionCutoff.ProjectWageFoodOffer(opportunity.Notice,holder,rid,id,delivered);
                        if(projected==null || projected.Notice.ThroughDay<input.Day)continue;
                        if(delivered.Version<cut.Version)ancestors[delivered.Version]=delivered;
                        notices.Add(projected);
                        option.RequiredNoticeId=projected.Notice.Id;
                        option.NoticeSource=projected.Notice.Source;
                        option.NoticeTopic=projected.Notice.Topic;
                    }
                    string paymentReceipt="";
                    if(UsesDailyWagePayment && opportunity.Request.Topic=="worker_food_bid")
                    {
                        if(!wallet.Numbers.ContainsKey(WageGroupCustody.Unspent))continue;
                        var payment=ReceivedWages(holding,pay,cut,input.Day);
                        if(payment==null)
                        {
                            wageReceiptMissing=true;
                            continue;
                        }
                        var proof=payment.Notice;
                        option.AdditionalNotice=new DecisionNoticeRequirement(proof.Id,proof.Source,proof.Topic,
                            proof.SubjectId,proof.ReferenceId);
                        if(payment.Commit.Version<cut.Version)ancestors[payment.Commit.Version]=payment.Commit;
                        notices.Add(payment);
                        paymentReceipt=proof.Id;
                    }
                    proposed.Add(option);
                    intents.Add(id,(opportunity,paymentReceipt));
                    if(opportunity.Request.Topic!="worker_food_use" || holding.Grain<=0)continue;
                    var confirmation=CommittedStockReceipt(holder,rid,holding.Grain,opportunity.Request,input.Day,cut,ancestors);
                    if(confirmation==null)continue;
                    option.Confirmation=confirmation;
                    notices.Add(confirmation.Receipt);
                }
                var actor=new PersonDecisionContext { ActorId=holder,ActorKind=DecisionActorKind.Group,
                    Address=WorkerFoodInbox(rid),Day=cut.Day,Resolution="wage_group" };
                var selection=DecisionCutoff.Bind(actor,cut,cut,ancestors.Values,notices).Select(cut,proposed);
                var intent=selection.Intent;
                bool chose=intent!=null && intents.ContainsKey(intent.OpportunityId);
                long units=0;
                if(chose)
                {
                    var accepted=intents[intent.OpportunityId];
                    var request=WorldSave.Copy(accepted.Opportunity.Request);
                    request.Text.Remove("payment_receipt");
                    units=Math.Min(request.N("grain"),accepted.Opportunity.Units);
                    if(accepted.PaymentReceipt.Length>0)
                        request.Text["payment_receipt"]=accepted.PaymentReceipt;
                    request.Numbers["grain"]=units;
                    request.Text["group_intent"]=intent.Id;
                    request.Text["business_key"]=intent.BusinessKey;
                    authorized.Add(request);
                }

                var audit=new Fact { Topic="wage_group_food_decision",Subject=rid,
                    Basis=Key("wage-group-decision",holder,Number(input.Month)) };
                audit.Text["holder"]=holder;
                audit.Text["action"]=intent?.Action??"wait";
                audit.Text["read_commit"]=UsesDailyWagePayment?dayCommit:cut.CommitId;
                if(UsesDailyWagePayment) audit.Text["decision_projection"]=cut.CommitId;
                audit.Text["read_precision"]=UsesDailyWagePayment?"closed_day":"closed_month";
                if(wageReceiptMissing && !chose) audit.Text["reason"]="wage_payment_receipt_unavailable";
                audit.Numbers["read_day"]=cut.Day;
                audit.Numbers["settlement_day"]=input.Day;
                audit.Numbers["units_requested"]=units;
                if(UsesDailyWagePayment)
                    audit.Numbers["pay_available"]=holding.SpendableSilver;
                audit.Refs.Add(pay.Basis);
                if(chose) audit.Refs.AddRange(intent.BasisIds);
                if(intent!=null)
                {
                    audit.Text["intent"]=intent.Id;
                    audit.Text["approach"]=intent.Approach;
                }
                natural.Facts.Add(audit);
            }

            // Even a valid-looking domain request cannot skip the registered
            // holder's choice. Replace all submissions with admitted copies.
            natural.Facts.RemoveAll(IsGroupFoodRequest);
            natural.Facts.AddRange(authorized);
        }

        private WageFoodConfirmation CommittedStockReceipt(string holder,string region,long stock,
            Fact nextUse,int executionDay,DecisionReadPoint cut,SortedDictionary<long,DecisionReadPoint> ancestors)
        {
            var candidates=state.Known.Values.Where(o=>o.Topic==WageFoodOutcome && o.Recipient==WorkerFoodInbox(region) &&
                o.SourceMonth>0 && o.SourceMonth>=state.Month-2 && o.ReceivedMonth<=state.Month &&
                o.Values.Refs.Count==1).OrderByDescending(o=>o.SourceMonth).ThenBy(o=>o.Id,StringComparer.Ordinal);
            foreach(var receipt in candidates)
            {
                if(!state.Batches.TryGetValue(receipt.SourceMonth,out var occurred) ||
                   !state.Batches.TryGetValue(receipt.ReceivedMonth,out var arrived) ||
                   !occurred.Facts.TryGetValue("settlement",out var settlements) ||
                   !occurred.Facts.TryGetValue("environment",out var environmental))continue;
                var purchase=settlements.SingleOrDefault(f=>f.Topic=="worker_food_purchased" &&
                    f.Subject==region && f.Basis==receipt.Values.Refs[0]);
                if(purchase==null)continue;
                var prior=environmental.SingleOrDefault(f=>f.Topic=="wage_group_food_decision" &&
                    f.Subject==region && f.S("intent")==purchase.S("group_intent"));
                // Does this holding still come from the identified acquisition?
                // Leave the matching rules for the letter and decision to INT.
                bool moved=false;
                for(int m=receipt.SourceMonth+1;m<=state.Month;m++)
                    if(state.Batches[m].Facts.TryGetValue("settlement",out var later) &&
                       later.Any(f=>f.Subject==region && (f.Topic=="worker_food_purchased" || f.Topic=="worker_food_consumed")))
                    {
                        moved=true;
                        break;
                    }
                if(moved)continue;
                var read=CommittedWageReadPoint(arrived);
                var bound=WageFoodContinuation.Project(receipt,purchase,prior,nextUse,stock,region,holder,
                    CommittedWageReadPoint(occurred),read,executionDay);
                if(bound==null)continue;
                if(read.Version<cut.Version)ancestors[read.Version]=read;
                return bound;
            }
            return null;
        }

        private static void RetainWorkerChoice(Fact fulfilled,Fact request)
        {
            if(request.S("group_intent").Length==0)return;
            fulfilled.Text["group_intent"]=request.S("group_intent");
            fulfilled.Text["business_key"]=request.S("business_key");
            string payment=request.S("payment_receipt");
            if(payment.Length>0)fulfilled.Refs.Add(payment);
        }

        private void PublishWorkerFoodOutcomes(WorldState draft,Batch batch)
        {
            if(!WorkerGroupDelivery || !batch.Facts.TryGetValue("settlement",out var rows))return;
            foreach(var fact in rows.Where(f=>(f.Topic=="worker_food_purchased" || f.Topic=="worker_food_consumed") &&
                         f.S("group_intent").Length>0 && f.N("grain")>0))
            {
                string holder=WageHolder(fact.Subject);
                var values=new Record();
                values.Text["buyer"]=holder;
                values.Text["intent"]=fact.S("group_intent");
                values.Text["business_key"]=fact.S("business_key");
                values.Text["observation_key"]=fact.Topic;
                values.Numbers["as_of"]=batch.Month;
                values.Numbers["grain"]=fact.N("grain");
                values.Numbers["silver"]=fact.N("silver");
                values.Refs.Add(fact.Basis);
                AddSignal(draft,batch,new Signal { Topic=WageFoodOutcome,Sender="region:"+fact.Subject,
                    Recipient=WorkerFoodInbox(fact.Subject),Lag=1,Values=values },true);
            }
        }
    }
}
