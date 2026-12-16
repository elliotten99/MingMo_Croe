using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string ShiftReply="group_paid_work_response";
        private static bool IsDailyRecruitment(Observation mail) =>
            mail.Topic==WageWorkDecision.OfferTopic || mail.Topic==ShiftReply;

        // One posting per local task and production period. Delivery dates and
        // retries do not create additional vacancies, responses or wage claims.
        private static string ShiftMailId(string topic,string rid,int month) =>
            Key(topic,rid,WageTask,Number(month));

        private Observation ShiftEnvelope(int day,string rid,Signal signal)
        {
            int month=BusinessMonthForDay(day);
            int due=checked(day+Math.Max(LocalHandoverDays,TravelDays(rid,rid)));
            var terms=signal.Values;
            terms.Numbers[DailyStatusSent]=day;
            terms.Numbers[DailyStatusDue]=due;
            terms.Text["observation_key"]=WageTask;
            return new Observation{Id=ShiftMailId(signal.Topic,rid,month),Source=signal.Sender,
                Recipient=signal.Recipient,Topic=signal.Topic,BatchId=DailyStatusCommit(day),
                SourceMonth=month,DueMonth=BusinessMonthForDay(due),Status="pending",Values=terms};
        }

        // Only a newly committed nonfarm request opens this recruitment window.
        // Preview funded demand without assigning people or touching the wallet.
        private void AdvertiseShifts(int day,ref List<Observation> updates)
        {
            var input=new MonthInput{Day=day,Month=BusinessMonthForDay(day),Opening=WorldSave.Copy(opening),Options=WorldSave.Copy(options),
                State=WorldSave.Copy(state.Domains["nonfarm"])};
            foreach(string rid in opening.Regions.Keys)
            {
                var local=state.Accounts[rid];
                var view=WorldSave.Copy(local);
                input.Accounts.Add(rid,view);
                if(wearEnabled)input.Environment.Row("production/"+rid).Numbers[Continuity.WearClock.Need]=
                    state.Domains[DayFrame].Rows[Continuity.WearClock.Prefix+rid].N("next_need");
                ProjectCottonEarnings(local,view,input,state.SignalPools);
            }
            ShowEarnings(state,input,"nonfarm");
            if(UsesEmployment)ShowOperatingCash(state,input);
            var forecast=new DomainPlan();
            PrivateEmployment.Plan(input,forecast,true,previousOrder:PreviousSpinningOrder);
            foreach(var offer in forecast.Facts)
            {
                var signal=RegionalShiftOffer.Create(offer,day);
                if(signal==null || WorkerGroupLocation(WageHolder(offer.Subject))!=offer.Subject)
                    throw new InvalidOperationException("Spinning notice lacks funded terms or its holder.");
                (updates??=new List<Observation>()).Add(ShiftEnvelope(day,offer.Subject,signal));
            }
        }

        // Read only the producer's own published terms. This proves no
        // delivery to a worker. Each applicant must prove its own exchange.
        private Record PostedShift(string rid,int month,int day)
        {
            string id=ShiftMailId(WageWorkDecision.OfferTopic,rid,month);
            if(!state.SignalPools.TryGetValue(id,out var advert) || advert.Id!=id ||
               advert.Source!="region:"+rid || advert.Recipient!=WorkerFoodInbox(rid) ||
               advert.SourceMonth!=month || advert.Topic!=WageWorkDecision.OfferTopic)return null;
            var t=advert.Values;
            string basis="regional-accounts/"+rid+"/"+Number(month);
            return t.S("payer")==rid && t.S("region")==rid && t.S("recipient")==WageHolder(rid) &&
                t.S("task")==WageTask && t.S("offer")==basis && t.S("business_key")==basis &&
                t.Refs.Count==1 && t.Refs[0]==basis && t.N("as_of")==month &&
                t.N("hours")>0 && t.N("unit_wage")>0 && t.N("valid_until")==month*30L &&
                t.N(DailyStatusSent)>(month-1)*30L && t.N(DailyStatusSent)<day && day<=t.N("valid_until")
                ? t : null;
        }

        // This synthetic limit is the same local policy used by
        // WageLivelihoodRules.Plan. It grants no labour, credit or tenure.
        private const string TrialPolicyBasis="private_employment/trial_workers";
        private long TrialPolicyLimit => options.Parameters["private_employment"].N("trial_workers",1);

        private Observation ChooseShift(int day,string rid,Observation advert)
        {
            if(advert?.Status!="received" || advert.Values.N(DailyStatusReached)!=state.Day ||
               advert.Values.S("received_commit").Length==0 || advert.Recipient!=WorkerFoodInbox(rid) ||
               advert.Source!="region:"+rid || advert.Topic!=WageWorkDecision.OfferTopic ||
               advert.SourceMonth!=BusinessMonthForDay(day) || advert.ReceivedMonth!=advert.SourceMonth)return null;
            var terms=advert.Values;
            string holder=WageHolder(rid);
            if(WorkerGroupLocation(holder)!=rid || terms.S("recipient")!=holder ||
               terms.S("region")!=rid || terms.S("payer")!=rid || terms.S("task")!=WageTask ||
               terms.S("offer")!=terms.S("business_key") || terms.Refs.Count!=1 ||
               terms.Refs[0]!=terms.S("offer") || terms.N("as_of")!=advert.SourceMonth ||
               terms.N("valid_until")!=advert.SourceMonth*30L)return null;
            int through=checked((int)terms.N("valid_until"));
            long limit=TrialPolicyLimit;
            var point=DailyStatusPoint(state.Day,WorldSave.Digest(behaviourKey,state.Day,holder,limit,
                advert.Id,terms.S("offer"),terms.N("hours"),terms.N("unit_wage"),through));
            var basis=PrivateEmployment.VariableWages(options)?GroupWageBasis(rid,day):null;
            if(basis!=null)point=DailyStatusPoint(state.Day,WorldSave.Digest(point.CommitId,basis));
            var received=new DecisionNotice{Id=advert.Id,Status=advert.Status,Topic=advert.Topic,
                Source=advert.Source,Recipient=advert.Recipient,ReferenceId=terms.S("business_key"),
                SubjectId=terms.S("offer"),SentDay=checked((int)terms.N(DailyStatusSent)),
                ReceivedDay=state.Day,ThroughDay=through,Response=terms.S("response")};
            // Never feed last month's allocation or this month's future
            // settlement to the actor. A conditional expression binds zero
            // hours. The current task-specific trial pool clears at execution.
            var actor=new PersonDecisionContext{ActorKind=DecisionActorKind.Group,ActorId=holder,
                Address=advert.Recipient,Day=day,Resolution="wage_group"};
            var notice=new CommittedDecisionNotice(point,received);
            var intent=PrivateEmployment.VariableWages(options)
                ? WageWorkDecision.ProposePostedTrial(actor,point,holder,notice,rid,limit,advert,basis.N("floor")).Intent
                : WageWorkDecision.ProposeTrial(actor,point,holder,notice,rid,limit,terms.N("hours"),terms.N("unit_wage")).Intent;
            if(intent==null)return null;
            if(intent.WorkHours!=0 || intent.ActorAddress!=advert.Recipient || intent.TargetId!=advert.Source ||
               intent.BusinessKey!=received.ReferenceId || !intent.BasisIds.Contains(advert.Id))
                throw new InvalidOperationException("A trial inquiry cannot bind hours or change the offered work.");
            var reply=new Signal{Topic=ShiftReply,Sender=intent.ActorAddress,Recipient=intent.TargetId};
            var v=reply.Values;
            v.Text["business_key"]=intent.BusinessKey;
            v.Text["intent"]=intent.Id;
            v.Text["action"]=intent.Action;
            v.Text["approach"]=intent.Approach;
            v.Text["task"]=WageTask;
            bool declined=intent.Action==WageWorkDecision.DeclineAction;
            v.Text["hour_basis"]=declined?"declined":"conditional_trial_ceiling";
            v.Text["trial_policy"]=TrialPolicyBasis;
            if(PrivateEmployment.VariableWages(options))v.Numbers["unit_wage"]=terms.N("unit_wage");
            v.Numbers["hours"]=declined?0:Math.Min(limit,terms.N("hours"));
            v.Numbers["committed_hours"]=intent.WorkHours;
            v.Numbers["read_day"]=intent.ReadAt.Day;
            v.Numbers["valid_until"]=intent.ThroughDay;
            v.Refs.Add(advert.Id);
            return ShiftEnvelope(day,rid,reply);
        }

        private void StageRegionalRecruitment(int day,ref List<Observation> updates)
        {
            if(!UsesDailyWagePayment || !rules.ContainsKey("nonfarm") ||
               !state.Batches.TryGetValue(state.Month,out var previous))return;
            if(day==previous.CutoffExclusive+1)
            {
                AdvertiseShifts(day,ref updates);
                return;
            }
            int month=BusinessMonthForDay(day);
            foreach(string rid in opening.Regions.Keys)
            {
                if(!state.SignalPools.TryGetValue(ShiftMailId(WageWorkDecision.OfferTopic,rid,month),out var advert))continue;
                state.SignalPools.TryGetValue(ShiftMailId(ShiftReply,rid,month),out var reply);
                var pending=reply??advert;
                if(pending.Status=="pending" && pending.Values.N(DailyStatusDue)<=day)
                {
                    var reached=WorldSave.Copy(pending);
                    if(day<=pending.Values.N("valid_until") && WorkerGroupLocation(WageHolder(rid))==rid)
                        ReachDailyEnvelope(reached,day);
                    else reached.Status="expired";
                    (updates??=new List<Observation>()).Add(reached);
                }
                else if(reply==null)
                {
                    var proposal=ChooseShift(day,rid,advert);
                    if(proposal!=null)(updates??=new List<Observation>()).Add(proposal);
                }
            }
        }

        // Keep failed conditional replies visible in the audit, without
        // claiming the holder has heard about them or assigning lost wages.
        private void JournalLapsedShifts(WorldState draft,List<WageReservation> jobs,List<Fact> journal)
        {
            int month=state.Month+1;
            var planned=new HashSet<string>(jobs.Select(j=>j.Region),StringComparer.Ordinal);
            foreach(string rid in opening.Regions.Keys)
            {
                if(planned.Contains(rid) || !state.SignalPools.TryGetValue(ShiftMailId(ShiftReply,rid,month),out var reply) ||
                   reply.Status!="received" || reply.Recipient!="region:"+rid)continue;
                var local=draft.Accounts[rid];
                var lapse=new Fact{Topic="private_wage_lapsed",Subject=rid,Basis=reply.Values.S("business_key")};
                lapse.Refs.Add(reply.Id);
                lapse.Text["work_intent"]=reply.Values.S("intent");
                lapse.Text["reason"]=local.Fiber<=0?"no_fiber":
                    local.NonfarmWorkers<=0?"no_allocated_labor":"funded_demand_not_renewed";
                lapse.Numbers["as_of"]=month;
                lapse.Numbers["requested_hours"]=reply.Values.N("hours");
                journal.Add(lapse);
            }
        }

        // The producer must have actually received the addressed response
        // before this shift. A willingness statistic cannot substitute for it.
        private long ReadShiftResponse(WageReservation job,int day)
        {
            string rid=job.Region;
            if(!state.SignalPools.TryGetValue(ShiftMailId(WageWorkDecision.OfferTopic,rid,job.Month),out var advert))
                return 0;
            long capacity=RegionalShiftOffer.Read(advert,job.Offer,day);
            if(capacity==0 || !state.SignalPools.TryGetValue(ShiftMailId(ShiftReply,rid,job.Month),out var reply) ||
               reply.Status!="received" || reply.Source!=advert.Recipient || reply.Recipient!=advert.Source ||
               reply.SourceMonth!=job.Month || reply.ReceivedMonth!=job.Month || reply.Topic!=ShiftReply)return 0;
            var v=reply.Values;
            if(v.N("unit_wage",1)!=job.UnitWage || v.S("business_key")!=job.Offer.Basis || v.S("task")!=WageTask ||
               v.S("intent").Length==0 || v.Refs.Count!=1 || v.Refs[0]!=advert.Id ||
               v.N("read_day")!=advert.Values.N(DailyStatusReached) || v.N("read_day")>=v.N(DailyStatusSent) ||
               v.N(DailyStatusSent)>=v.N(DailyStatusDue) || v.N(DailyStatusDue)>v.N(DailyStatusReached) ||
               v.N(DailyStatusReached)>=day || v.S("received_commit").Length==0 ||
               v.N("valid_until")!=advert.Values.N("valid_until") || v.N("valid_until")<day ||
               v.S("trial_policy")!=TrialPolicyBasis || v.N("committed_hours",-1)!=0)return 0;
            if(v.S("action")==WageWorkDecision.DeclineAction && v.S("approach")=="below_floor" &&
               v.S("hour_basis")=="declined" && v.N("hours",-1)==0 && TrialPolicyLimit>0 &&
               PrivateEmployment.VariableWages(options))
            {
                job.Refusal=reply;
                return 0;
            }
            if(v.S("action")!=WageWorkDecision.RequestAction || v.S("approach")!="conditional_trial" ||
               v.S("hour_basis")!="conditional_trial_ceiling" ||
               v.N("hours")<=0 || v.N("hours")>TrialPolicyLimit || v.N("hours")>advert.Values.N("hours"))return 0;
            job.Response=reply;
            return Math.Min(capacity,v.N("hours"));
        }
    }
}
