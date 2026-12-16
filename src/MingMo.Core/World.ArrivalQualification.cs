using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string QualificationReply="arrival_qualification_request";
        private const string QualificationDisposition="arrival_qualification_disposition";

        private const string QualificationAttachment="arrival_qualification_attachment";
        private const string QualificationResult="arrival_qualification_result";
        private const string QualificationChecked="arrival_qualification_checked";

        private static bool ToArrivalOffice(string topic) => topic==QualificationReply || topic==QualificationAttachment;

        private static bool IsQualificationInquiry(string topic) =>
            topic==ArrivalVerification.InquiryTopic || ToArrivalOffice(topic) || topic==QualificationDisposition || topic==QualificationResult;

        // The local institution may act on its OWN dated, funded call. Its
        // original addressee, replies, prices and ledger never leave that case.
        // This is neither an offer to the new group nor a second reservation.
        private bool OwnOpenCall(string rid,int month,int day)
        {
            if(PrivateEmployment.VariableWages(options))return PostedShift(rid,month,day)!=null;
            if(!state.SignalPools.TryGetValue(ShiftMailId(WageWorkDecision.OfferTopic,rid,month),out var call) ||
               call.SourceMonth!=month || call.Source!="region:"+rid || call.Recipient!=WorkerFoodInbox(rid) ||
               call.Topic!=WageWorkDecision.OfferTopic)return false;
            var terms=call.Values;
            return terms.S("region")==rid && terms.S("payer")==rid && terms.S("task")==WageTask &&
                terms.N("as_of")==month && terms.N("hours")>0 && terms.N("unit_wage")==1 &&
                terms.N(DailyStatusSent)>0 && terms.N(DailyStatusSent)<day && day<=terms.N("valid_until");
        }

        private static string InquiryId(FlowPool ticket,int month,string topic)
        {
            string actor=ArrivalAddress(ticket.Id),host="region:"+ticket.Destination;
            return ToArrivalOffice(topic) ? ArrivalMailId(month,actor,host,topic,ticket.Id)
                : ArrivalMailId(month,host,actor,topic,ticket.Id);
        }

        private Observation InquiryEnvelope(int day,FlowPool ticket,Fact group,string topic)
        {
            int month=BusinessMonthForDay(day);
            string actor=ArrivalAddress(ticket.Id),host="region:"+ticket.Destination;
            int due=checked(day+LocalHandoverDays);
            var terms=ArrivalMailValues(ticket,group);
            terms.Text["business_key"]=Key("arrival-qualification-case",ticket.Id,Number(month));
            terms.Text["controller"]=state.Jurisdictions[ticket.Destination].Controller;
            terms.Numbers["through_day"]=checked(month*30);
            terms.Numbers[DailyStatusSent]=day;
            terms.Numbers[DailyStatusDue]=due;
            return new Observation{Id=InquiryId(ticket,month,topic),SourceMonth=month,DueMonth=BusinessMonthForDay(due),
                Source=ToArrivalOffice(topic)?actor:host,Recipient=ToArrivalOffice(topic)?host:actor,
                Topic=topic,BatchId=DailyStatusCommit(day),Values=terms,Status="pending"};
        }

        private void StageQualificationInquiries(int day,DailyArrivalUpdates updates)
        {
            if(!UsesLocalArrivalReports || !UsesDailyWagePayment || state.Month<2)return;
            int month=BusinessMonthForDay(day);
            // One next-day contact cycle per new call, with a bounded set of
            // actual tickets. Nothing waits for the next monthly summary.
            foreach(string rid in opening.Regions.Keys)
            {
                if(!state.SignalPools.TryGetValue(ShiftMailId(WageWorkDecision.OfferTopic,rid,month),out var call))continue;
                long elapsed=day-call.Values.N(DailyStatusSent);
                if(elapsed<1 || day>call.Values.N("valid_until"))continue;
                int first=Math.Max(1,month-ArrivalContactMonths);
                for(int m=first;m<state.Month;m++)
                {
                    if(!state.Batches[m].Facts.TryGetValue(ArrivalGroup,out var groups))continue;
                    foreach(var group in groups.Where(g=>g.Subject==rid))
                    {
                        var ticket=state.FlowPools[group.S("ticket")];
                        var signal=NextQualificationMessage(day,month,ticket,group,elapsed,updates);
                        if(signal!=null)(updates.Mail??=new List<Observation>()).Add(signal);
                    }
                }
            }
        }

        private Observation NextQualificationMessage(int day,int month,FlowPool ticket,Fact group,long elapsed,DailyArrivalUpdates updates)
        {
            string rid=ticket.Destination;
            string actor=ArrivalAddress(ticket.Id),host="region:"+rid;
            state.SignalPools.TryGetValue(InquiryId(ticket,month,ArrivalVerification.InquiryTopic),out var question);
            if(question==null)
            {
                if(elapsed!=1 || day+4+5*LocalHandoverDays>month*30L ||
                    !OwnOpenCall(rid,month,day) || !ArrivalOfficeQualification.MayInquire(state,ticket.Id,rid,day) ||
                    ArrivalStatusArchive(state,ticket,host,actor,QualificationResult).Any())return null;
                // A newly funded call can open its own window after a prior
                // invitation expired. It cannot reopen a decided attachment.
                var priorResult=ArrivalStatusArchive(state,ticket,host,actor,ArrivalVerification.ResultTopic).LastOrDefault();
                if(priorResult!=null && priorResult.Values.S("response")!="verified")return null;
                return InquiryEnvelope(day,ticket,group,ArrivalVerification.InquiryTopic);
            }
            state.SignalPools.TryGetValue(InquiryId(ticket,month,QualificationReply),out var reply);
            state.SignalPools.TryGetValue(InquiryId(ticket,month,QualificationDisposition),out var result);
            state.SignalPools.TryGetValue(InquiryId(ticket,month,QualificationAttachment),out var attachment);
            state.SignalPools.TryGetValue(InquiryId(ticket,month,QualificationResult),out var outcome);
            var prior=outcome??attachment??result??reply??question;
            string controller=question.Values.S("controller");
            bool authorized=CurrentArrivalOffice(state,ticket,controller);
            if(prior.Status=="pending" && prior.Values.N(DailyStatusDue)==day)
            {
                var next=WorldSave.Copy(prior);
                if(authorized && day<=prior.Values.N("through_day") &&
                    prior.Values.S("ticket")==ticket.Id && prior.Values.S("group")==group.Basis &&
                    VisibleArrivalMail(next.Recipient,next))ReachDailyEnvelope(next,day);
                else next.Status="expired";
                return next;
            }
            if(!authorized || outcome!=null || !ArrivalStatusDelivered(state,prior) ||
                day>prior.Values.N("through_day"))return null;
            // The receipt and instruction may arrive in either order.
            if(result!=null && attachment==null)
                return SupplementQualification(day,month,ticket,group,result,null,updates);
            if(prior.Values.N(DailyStatusReached)!=state.Day)return null;
            if(attachment!=null)
                return SupplementQualification(day,month,ticket,group,result,attachment,updates);
            if(reply==null)
            {
                var encounter=ClosedArrivalMail(ticket.SettledMonth,host,actor,ArrivalVerification.OwnArrivalTopic,ticket.Id);
                if(encounter==null)return null;
                var reader=new PersonDecisionContext{ActorKind=DecisionActorKind.Group,ActorId=actor.Substring(6),
                    Address=actor,Day=day,Resolution="arrival_group"};
                var choice=ArrivalVerification.SelectInquiry(reader,ArrivalNoticePoint(question,true),ticket.Id,rid,
                    question,encounter,ArrivalNoticePoint(encounter,true)).Intent;
                if(choice==null)return null;
                if(choice.ActorAddress!=actor || choice.TargetId!=host || choice.Action!=ArrivalVerification.InquiryAction ||
                   choice.WorkHours!=0 || choice.BusinessKey!=question.Values.S("business_key") ||
                   !choice.BasisIds.Contains(question.Id) || !choice.BasisIds.Contains(encounter.Id))
                    throw new InvalidOperationException("Unattributed arrival qualification request.");
                var request=InquiryEnvelope(day,ticket,group,QualificationReply);
                request.Values.Text["intent"]=choice.Id;
                request.Values.Text["action"]=choice.Action;
                request.Values.Refs.AddRange(new[]{question.Id,encounter.Id});
                return request;
            }
            var acknowledgement=InquiryEnvelope(day,ticket,group,QualificationDisposition);
            acknowledgement.Values.Refs.AddRange(new[]{question.Id,reply.Id});
            bool linked=reply.Source==actor && reply.Recipient==host && reply.Values.Refs.Contains(question.Id) &&
                reply.Values.S("action")==ArrivalVerification.InquiryAction &&
                reply.Values.S("business_key")==question.Values.S("business_key") &&
                OwnOpenCall(rid,month,day) && ArrivalOfficeQualification.MayInquire(state,ticket.Id,rid,day);
            acknowledgement.Values.Text["response"]=linked?"attach_to_original_request":"not_current";
            return acknowledgement;
        }

        // Attach by reference to the completed case. Neither the original
        // filing nor the office's first decision may be rewritten.
        private Observation SupplementQualification(int day,int month,FlowPool ticket,Fact group,Observation instruction,
            Observation attachment,DailyArrivalUpdates updates)
        {
            string rid=ticket.Destination,actor=ArrivalAddress(ticket.Id),host="region:"+rid;
            if(instruction.Values.S("response")!="attach_to_original_request" ||
               !ArrivalStatusDelivered(state,instruction))return null;
            var original=ArrivalStatusArchive(state,ticket,host,actor,ArrivalVerification.ResultTopic)
                .LastOrDefault(n=>ArrivalStatusDelivered(state,n));
            if(original==null || original.Values.S("response")!="verified" ||
               !state.SignalPools.TryGetValue(original.Values.S("request"),out var filing) ||
               filing.Source!=actor || filing.Recipient!=host || filing.Topic!=ArrivalRequest ||
               filing.Values.S("original_request")!=original.Values.S("original_request"))return null;
            string initial=filing.Values.S("original_request");
            if(attachment==null)
            {
                // The applicant uses only the two letters in its own inbox.
                if(day+1+2*LocalHandoverDays>instruction.Values.N("through_day") ||
                   Math.Max(original.Values.N(DailyStatusReached),instruction.Values.N(DailyStatusReached))!=state.Day ||
                   ArrivalVerificationContact.Read(state,ticket.Id,original.Id)==null ||
                   instruction.Recipient!=actor || instruction.Source!=host)return null;
                var letter=InquiryEnvelope(day,ticket,group,QualificationAttachment);
                letter.Values.Text["original_request"]=initial;
                letter.Values.Text["request"]=filing.Id;
                letter.Values.Text["qualification_attachment"]=instruction.Id;
                letter.Values.Text["verification"]=original.Values.S("verification");
                letter.Values.Refs.AddRange(new[]{filing.Id,instruction.Id,original.Id});
                if(initial!=filing.Id)letter.Values.Refs.Add(initial);
                return letter;
            }
            if(!OwnOpenCall(rid,month,day) || attachment.Source!=actor || attachment.Recipient!=host ||
               attachment.Values.S("original_request")!=initial || attachment.Values.S("request")!=filing.Id ||
               attachment.Values.S("qualification_attachment")!=instruction.Id ||
               attachment.Values.S("verification")!=original.Values.S("verification") ||
               !attachment.Values.Refs.Contains(instruction.Id) || !attachment.Values.Refs.Contains(original.Id) ||
               !attachment.Values.Refs.Contains(filing.Id) || !attachment.Values.Refs.Contains(initial))return null;
            string proof=original.Values.S("verification");
            if(!state.Domains["public"].Rows.TryGetValue(proof,out var performed))
                performed=RecentArrivalVerifications(state,month).SingleOrDefault(f=>f.Basis==proof);
            if(performed==null || performed.S("ticket")!=ticket.Id || performed.S("original_request")!=initial ||
               performed.N("day")>=day)return null;
            string report=Key("stat",Number(ticket.SettledMonth),"region:"+ticket.Origin,host,"migration_arrived","");
            var now=People.Nature.ResidentArrivalPresence.ReadClosedDay(state,ticket.Id,state.Day,state.Batches[state.Month].Id);
            long people=Math.Min(performed.N("people"),now?.Lower??0);
            var check=ArrivalOfficeQualification.Read(state,ticket.Id,filing.Id,report,people);
            var result=InquiryEnvelope(day,ticket,group,QualificationResult);
            var data=result.Values;
            data.Text["original_request"]=initial;
            data.Text["request"]=filing.Id;
            data.Text["verification"]=original.Values.S("verification");
            data.Refs.AddRange(new[]{filing.Id,attachment.Id,data.S("verification")});
            data.Text["response"]=check.CanReconcile?"reconciled":check.Reason;
            if(!check.CanReconcile)return result;
            string basis=Key(QualificationChecked,ticket.Id,initial);
            var row=new Record();
            row.Text["region"]=rid;
            row.Text["ticket"]=ticket.Id;
            row.Text["controller"]=data.S("controller");
            row.Text["original_request"]=initial;
            row.Text["request"]=filing.Id;
            row.Numbers["day"]=day;
            row.Numbers["carried_qualified_lower"]=check.ReportedLower.Value;
            row.Refs.AddRange(new[]{filing.Id,attachment.Id,instruction.Id,report,data.S("verification")});
            (updates.ArrivalWork??=new SortedDictionary<string,Record>(StringComparer.Ordinal)).Add(basis,row);
            data.Text["qualification_check"]=basis;
            data.Numbers["carried_qualified_lower"]=check.ReportedLower.Value;
            data.Refs.Add(basis);
            return result;
        }
    }
}
