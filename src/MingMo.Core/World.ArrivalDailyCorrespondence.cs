using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string DailyStatusSent="sent_day";
        private const string DailyStatusDue="due_day";
        private const string DailyStatusReached="received_day";
        private const int LocalHandoverDays=1;

        private static bool IsDailyArrivalStatusMail(Observation mail) =>
            (mail.Topic==LocalArrivalContact || mail.Topic==ArrivalClosed || IsArrivalStatusCopy(mail) || IsArrivalStatusMail(mail.Topic) ||
                mail.Topic==ArrivalRequest || mail.Topic==ArrivalVerification.ResultTopic || IsQualificationInquiry(mail.Topic)) &&
            mail.Values.N(DailyStatusSent)>0;

        private static int BusinessMonthForDay(int day) => checked((day-1)/30+1);

        private sealed class ArrivalCopyCase
        {
            internal FlowPool Ticket;
            internal Observation Original;
            internal int FromDay, InquiryThroughDay, DeliveryThroughDay;
            internal string Address => Original.Source;
            internal string Office => Original.Recipient;
            internal string Change => Original.Values.S("change");
            internal string Id(string topic,int attempt) =>
                Key("daily-arrival-correspondence",Ticket.Id,Change,topic,Number(attempt));
        }

        private IEnumerable<ArrivalCopyCase> DailyArrivalCopyCases(int day)
        {
            // Only arrival cohorts with an open copy window can affect this day.
            int month=BusinessMonthForDay(day);
            for(int deadline=month-5;deadline<=month-1;deadline++)
            {
                if(!state.Batches.TryGetValue(deadline-ArrivalContactMonths,out var arrived) ||
                   !arrived.Facts.TryGetValue(ArrivalGroup,out var groups))continue;
                int inquireThrough=checked((deadline+2)*30);
                int deliveryThrough=checked((deadline+5)*30);
                if(day>deliveryThrough)continue;
                foreach(var group in groups)
                {
                    var ticket=state.FlowPools[group.S("ticket")];
                    string address=ArrivalAddress(ticket.Id), office="region:"+ticket.Destination;
                    int transit=Math.Max(LocalHandoverDays,TravelDays(ticket.Destination,ticket.Destination));
                    int from=checked(deadline*30+transit+1);
                    if(day<from)continue;
                    var original=ArrivalStatusArchive(state,ticket,address,office,ArrivalStatusRequest).SingleOrDefault();
                    if(original==null || !TryOriginalStatusRequest(state,ticket,original.Id,out _))continue;
                    yield return new ArrivalCopyCase{Ticket=ticket,Original=original,FromDay=from,
                        InquiryThroughDay=inquireThrough,DeliveryThroughDay=deliveryThrough};
                }
            }
        }

        private sealed class DailyArrivalUpdates
        {
            internal List<Observation> Mail;
            internal SortedDictionary<string,Record> OfficeQueue;
            internal SortedDictionary<string,Record> ArrivalWork;
        }

        private DailyArrivalUpdates PrepareDailyArrivalStatusMail(int day,WorldState authority)
        {
            if(!UsesDailyArrivalReview)return null;
            var changes=new DailyArrivalUpdates();
            StageDailyTitleAppearance(day,authority,ref changes.Mail);
            StageDailyWagePaymentMail(day,authority,ref changes.Mail);
            StageRegionalRecruitment(day,ref changes.Mail);
            if(UsesEmployment && UsesDailyWagePayment)StageTrialContact(day,changes);
            StageArrivalResults(day,changes);
            if(UsesLocalArrivalReports)StageDailyVerification(day,authority,changes);
            StageQualificationInquiries(day,changes);
            StageDailyStatusReview(day,authority,ref changes.Mail);
            StageDailyArrivalOfficeQueue(day,authority,changes);
            if(state.Month<ArrivalContactMonths+1)return changes;
            foreach(var c in DailyArrivalCopyCases(day))
            {
                state.SignalPools.TryGetValue(c.Id(ArrivalStatusCopyHandover,0),out var ownHandover);
                FinishDailyArrivalDelivery(day,authority,c,ownHandover,ref changes.Mail);
                for(int attempt=0;attempt<2;attempt++)
                {
                    state.SignalPools.TryGetValue(c.Id(ArrivalStatusCopyRequest,attempt),out var inquiry);
                    state.SignalPools.TryGetValue(c.Id(ArrivalStatusResult,attempt),out var reply);
                    if(reply==null && UsesEmployment)
                        state.SignalPools.TryGetValue(c.Id(ArrivalClosed,attempt),out reply);
                    FinishDailyArrivalDelivery(day,authority,c,inquiry,ref changes.Mail);
                    FinishDailyArrivalDelivery(day,authority,c,reply,ref changes.Mail);
                    if(reply==null && inquiry?.Status=="received" && inquiry.Values.N(DailyStatusReached)<day &&
                       ArrivalStatusCopyAuthority(authority,c.Ticket,c.Original))
                    {
                        var result=BuildDailyArrivalCopy(day,c,inquiry,attempt);
                        if(result!=null)(changes.Mail??=new List<Observation>()).Add(result);
                    }
                }
                if(day>c.InquiryThroughDay)continue;
                var action=ChooseDailyArrivalInquiry(day,c);
                if(action!=null && ArrivalStatusCopyAuthority(authority,c.Ticket,c.Original))
                    (changes.Mail??=new List<Observation>()).Add(action);
            }
            return changes;
        }

        private void StageDailyStatusReview(int day,WorldState authority,ref List<Observation> updates)
        {
            int month=BusinessMonthForDay(day);
            foreach(var verified in RecentArrivalVerifications(state,month))
            {
                var ticket=state.FlowPools[verified.S("ticket")];
                string address=ArrivalAddress(ticket.Id), office="region:"+ticket.Destination;
                var offer=ArrivalStatusArchive(state,ticket,office,address,ArrivalStatusReview.OfferTopic).SingleOrDefault();
                if(offer!=null && IsDailyArrivalStatusMail(offer) && offer.Status=="pending" &&
                   offer.Values.N(DailyStatusDue)<=day)
                {
                    var delivered=WorldSave.Copy(offer);
                    if(day<=ArrivalStatusDeadline(ticket)*30L && ArrivalStatusCopyAuthority(authority,ticket,offer) &&
                       state.Batches.TryGetValue(offer.SourceMonth,out var batch) && batch.Id==offer.BatchId &&
                       batch.CutoffExclusive==offer.Values.N(DailyStatusSent) && offer.Values.Refs.Contains(verified.Basis))
                        ReachDailyEnvelope(delivered,day);
                    else delivered.Status="expired";
                    (updates??=new List<Observation>()).Add(delivered);
                    continue; // The participant sees the new receipt only at the next cut.
                }
                if(!ArrivalStatusDelivered(state,offer))continue;
                string key=ArrivalMailId(month,address,office,ArrivalStatusRequest,ticket.Id);
                if(!state.SignalPools.TryGetValue(key,out var request))
                    request=ArrivalStatusArchive(state,ticket,address,office,ArrivalStatusRequest).SingleOrDefault();
                if(request!=null)
                {
                    var result=ArrivalStatusArchive(state,ticket,office,address,ArrivalStatusResult).SingleOrDefault();
                    if(result!=null && IsDailyArrivalStatusMail(result) && result.Status=="pending" &&
                       result.Values.N(DailyStatusDue)<=day)
                    {
                        var delivered=WorldSave.Copy(result);
                        if(day<=(ArrivalStatusDeadline(ticket)+1)*30L &&
                           ArrivalStatusCopyAuthority(authority,ticket,request) &&
                           SameStatusResult(state,ticket,request,result))
                            ReachDailyEnvelope(delivered,day);
                        else delivered.Status="expired";
                        (updates??=new List<Observation>()).Add(delivered);
                    }
                    if(IsDailyArrivalStatusMail(request) && request.Status=="pending" &&
                       request.Values.N(DailyStatusDue)<=day)
                    {
                        var delivered=WorldSave.Copy(request);
                        if(day<=ArrivalStatusDeadline(ticket)*30L && ArrivalStatusCopyAuthority(authority,ticket,request) &&
                           authority.Jurisdictions[ticket.Destination].ControllerSince<=offer.SourceMonth)
                            ReachDailyEnvelope(delivered,day);
                        else delivered.Status="expired";
                        (updates??=new List<Observation>()).Add(delivered);
                    }
                    continue;
                }
                // A new request needs at least one delivery day before the
                // original docket closes. Prior pending receipts still mature.
                if(day+LocalHandoverDays>ArrivalStatusDeadline(ticket)*30L)continue;
                var choice=SelectArrivalStatus(authority,ticket,verified,offer,office,address,day);
                if(choice==null)continue;
                int due=checked(day+LocalHandoverDays);
                choice.Numbers[DailyStatusSent]=day;
                choice.Numbers[DailyStatusDue]=due;
                choice.Text["source_day_commit"]=DailyStatusCommit(day);
                (updates??=new List<Observation>()).Add(new Observation{Id=key,Source=address,Recipient=office,
                    Topic=ArrivalStatusRequest,BatchId=choice.S("source_day_commit"),SourceMonth=month,
                    DueMonth=BusinessMonthForDay(due),Status="pending",Values=choice});
            }
        }

        private void SendDailyOriginalStatusResult(WorldState draft,Batch batch,FlowPool ticket,Record data)
        {
            string host="region:"+ticket.Destination, address=ArrivalAddress(ticket.Id);
            string id=ArrivalMailId(batch.Month,host,address,ArrivalStatusResult,ticket.Id);
            int due=checked(batch.CutoffExclusive+LocalHandoverDays);
            data.Numbers[DailyStatusSent]=batch.CutoffExclusive;
            data.Numbers[DailyStatusDue]=due;
            // The original result keeps its original work batch, not a replacement
            // daily fulfillment record. Only the delivery calendar changes.
            draft.SignalPools.Add(id,new Observation{Id=id,Source=host,Recipient=address,Topic=ArrivalStatusResult,
                BatchId=batch.Id,SourceMonth=batch.Month,DueMonth=BusinessMonthForDay(due),Status="pending",Values=data});
        }

        private void ReachDailyEnvelope(Observation reached,int day)
        {
            reached.Status="received";
            reached.ReceivedMonth=BusinessMonthForDay(day);
            reached.Values.Numbers[DailyStatusReached]=day;
            reached.Values.Text["received_commit"]=DailyStatusCommit(day);
        }

        private void FinishDailyArrivalDelivery(int day,WorldState authority,ArrivalCopyCase c,Observation pending,
            ref List<Observation> updates)
        {
            if(pending==null || !IsDailyArrivalStatusMail(pending) || pending.Status!="pending" ||
               pending.Values.N(DailyStatusDue)>day)return;
            var reached=WorldSave.Copy(pending);
            if(day<=c.DeliveryThroughDay && ArrivalStatusCopyAuthority(authority,c.Ticket,c.Original))
            {
                ReachDailyEnvelope(reached,day);
                if(pending.Topic==ArrivalStatusCopyRequest && pending.Id==c.Id(ArrivalStatusCopyRequest,0))
                {
                    var certificate=new Record();
                    certificate.Text["ticket"]=certificate.Text["observation_key"]=c.Ticket.Id;
                    certificate.Text["region"]=c.Ticket.Destination;
                    certificate.Text["change"]=c.Change;
                    certificate.Text["inquiry"]=pending.Id;
                    certificate.Numbers["handover_day"]=day;
                    certificate.Refs.Add(pending.Id);
                    var notice=NewDailyArrivalEnvelope(day,c,ArrivalStatusCopyHandover,0,c.Office,c.Address,certificate);
                    if(notice!=null)(updates??=new List<Observation>()).Add(notice);
                }
            }
            else reached.Status="expired";
            (updates??=new List<Observation>()).Add(reached);
        }

        private Observation BuildDailyArrivalCopy(int day,ArrivalCopyCase c,Observation inquiry,int attempt)
        {
            Record data;
            string topic=ArrivalStatusResult;
            if(attempt==0)
            {
                var result=ArrivalStatusArchive(state,c.Ticket,c.Office,c.Address,ArrivalStatusResult)
                    .SingleOrDefault(note=>SameStatusResult(state,c.Ticket,c.Original,note));
                // The desk can reissue its recorded closure even if the
                // applicant never received it. No second review is charged.
                if(result==null && UsesEmployment)
                {
                    result=ArrivalStatusArchive(state,c.Ticket,c.Office,c.Address,ArrivalClosed)
                        .SingleOrDefault(note=>MatchesClosure(state,c.Ticket,c.Original,note));
                    topic=ArrivalClosed;
                }
                if(result==null)return null;
                data=WorldSave.Copy(result.Values);
                if(topic==ArrivalClosed)data.Text["original_closure"]=result.Id;
                data.Text["original_request"]=c.Original.Id;
                data.Text["copy_request"]=inquiry.Id;
                data.Text["fulfillment"]=Key("arrival-status-copy-fulfilled",c.Ticket.Id,c.Change);
                data.Numbers["fulfilled_day"]=day;
                data.Refs.Add(inquiry.Id);
            }
            else
            {
                if(!state.SignalPools.TryGetValue(c.Id(ArrivalStatusResult,0),out var first))
                {
                    if(!UsesEmployment || !state.SignalPools.TryGetValue(c.Id(ArrivalClosed,0),out first))return null;
                    topic=ArrivalClosed;
                }
                if(first.Values.N("fulfilled_day")<=0)return null;
                // The original retrieval is still the only fulfillment.
                data=WorldSave.Copy(first.Values);
            }
            return NewDailyArrivalEnvelope(day,c,topic,attempt,c.Office,c.Address,data);
        }

        private string DailyStatusCommit(int day) =>
            Key("correspondence-day",ClosedDayReference(),Number(day));

        private DecisionReadPoint DailyStatusPoint(int day,string id) =>
            new DecisionReadPoint(behaviourKey,id,day,day,DecisionReadPhase.DayClosed);

        private Observation ChooseDailyArrivalInquiry(int day,ArrivalCopyCase c)
        {
            // Only an addressed, delivered closure ends pursuit of the
            // receipt. Never infer a rejection from silence or an office row.
            if(UsesEmployment && HasDeliveredClosure(state,c))return null;
            state.SignalPools.TryGetValue(c.Id(ArrivalStatusCopyRequest,0),out var first);
            if(state.SignalPools.ContainsKey(c.Id(ArrivalStatusCopyRequest,1)))return null;
            var cut=DailyStatusPoint(day,DailyStatusCommit(day));
            int originalDay=IsDailyArrivalStatusMail(c.Original)
                ? checked((int)c.Original.Values.N(DailyStatusSent))
                : state.Batches[c.Original.SourceMonth].CutoffExclusive;
            var originalAt=DailyStatusPoint(originalDay,c.Original.BatchId);
            var ancestors=new SortedDictionary<long,DecisionReadPoint>{{originalAt.Version,originalAt}};
            var notices=new List<CommittedDecisionNotice>();
            foreach(var note in ArrivalStatusArchive(state,c.Ticket,c.Office,c.Address,ArrivalStatusResult))
            {
                if(!ArrivalStatusDelivered(state,note) || !VisibleArrivalMail(c.Address,note) ||
                   !SameStatusResult(state,c.Ticket,c.Original,note))continue;
                var at=IsDailyArrivalStatusMail(note)
                    ? DailyStatusPoint(checked((int)note.Values.N(DailyStatusReached)),note.Values.S("received_commit"))
                    : DailyStatusPoint(state.Batches[note.ReceivedMonth].CutoffExclusive,state.Batches[note.ReceivedMonth].Id);
                AddDailyStatusNotice(c,note,at,state.Batches[note.SourceMonth].CutoffExclusive,
                    ArrivalStatusFollowup.ResultTopic,c.Original.Id,ancestors,notices);
            }
            var actor=new PersonDecisionContext{ActorKind=DecisionActorKind.Group,ActorId=c.Address.Substring(6),
                Address=c.Address,Day=day,Resolution="arrival_group"};
            PersonActionIntent intent;
            if(first==null)
            {
                intent=ArrivalStatusFollowup.Select(actor,cut,c.Ticket.Id,c.Change,c.Office,c.Ticket.Destination,
                    c.Original.Id,originalAt,c.FromDay,c.InquiryThroughDay,true,false,ancestors.Values,notices).Intent;
            }
            else
            {
                var sent=DailyStatusPoint(checked((int)first.Values.N(DailyStatusSent)),first.BatchId);
                ancestors[sent.Version]=sent;
                // Only the sender-addressed courier receipt can prove handover
                // to the actor. The office's inbox is never an actor read.
                DecisionReadPoint delivery=null;
                if(state.SignalPools.TryGetValue(c.Id(ArrivalStatusCopyHandover,0),out var handover) &&
                   handover.Status=="received" && handover.Recipient==c.Address && VisibleArrivalMail(c.Address,handover) &&
                   handover.Values.S("inquiry")==first.Id)
                    delivery=DailyStatusPoint(checked((int)handover.Values.N(DailyStatusReached)),
                        handover.Values.S("received_commit"));
                if(delivery!=null)ancestors[delivery.Version]=delivery;
                if(state.SignalPools.TryGetValue(c.Id(ArrivalStatusResult,0),out var result) &&
                   result.Status=="received" && VisibleArrivalMail(c.Address,result) &&
                   result.Values.S("copy_request")==first.Id && result.Values.N("fulfilled_day")>0)
                {
                    var at=DailyStatusPoint(checked((int)result.Values.N(DailyStatusReached)),result.Values.S("received_commit"));
                    AddDailyStatusNotice(c,result,at,checked((int)result.Values.N(DailyStatusSent)),
                        ArrivalStatusFollowup.CopyResultTopic,first.Id,ancestors,notices);
                }
                int expected=checked((int)first.Values.N(DailyStatusDue)+3*LocalHandoverDays);
                if(expected>c.InquiryThroughDay)return null;
                intent=ArrivalStatusFollowup.SelectDeliveryRetry(actor,cut,c.Ticket.Id,c.Change,c.Office,c.Ticket.Destination,
                    c.Original.Id,originalAt,first.Id,sent,delivery,expected,c.InquiryThroughDay,true,false,
                    ancestors.Values,notices).Intent;
            }
            if(intent==null || intent.BusinessKey!=c.Change ||
               intent.Action!=(first==null?ArrivalStatusFollowup.RequestAction:ArrivalStatusFollowup.RetryAction))return null;
            var data=new Record();
            data.Text["observation_key"]=data.Text["ticket"]=c.Ticket.Id;
            data.Text["region"]=c.Ticket.Destination;
            data.Text["change"]=c.Change;
            data.Text["original_request"]=c.Original.Id;
            data.Text["intent"]=intent.Id;
            data.Text["decision_action"]=intent.Action;
            data.Numbers["decision_day"]=day;
            data.Refs.Add(c.Original.Id);
            if(first!=null)data.Refs.Add(first.Id);
            return NewDailyArrivalEnvelope(day,c,ArrivalStatusCopyRequest,first==null?0:1,c.Address,c.Office,data);
        }

        private static void AddDailyStatusNotice(ArrivalCopyCase c,Observation note,DecisionReadPoint at,int sentDay,
            string topic,string receipt,SortedDictionary<long,DecisionReadPoint> ancestors,List<CommittedDecisionNotice> notices)
        {
            ancestors[at.Version]=at;
            notices.Add(new CommittedDecisionNotice(at,new DecisionNotice{Id=note.Id,Source=c.Office,Recipient=c.Address,
                Topic=topic,SubjectId=c.Ticket.Id,ReferenceId=c.Change,PriorReceiptId=receipt,SentDay=sentDay,
                ReceivedDay=at.Day,ThroughDay=c.DeliveryThroughDay,Status="received",Response="performed"}));
        }

        private Observation NewDailyArrivalEnvelope(int day,ArrivalCopyCase c,string topic,int attempt,string source,
            string recipient,Record data)
        {
            // Both canonical endpoints have this same, already verified locality.
            int due=checked(day+Math.Max(LocalHandoverDays,TravelDays(c.Ticket.Destination,c.Ticket.Destination)));
            if(due>c.DeliveryThroughDay)return null;
            data.Numbers.Remove(DailyStatusReached);
            data.Text.Remove("received_commit");
            data.Numbers[DailyStatusSent]=day;
            data.Numbers[DailyStatusDue]=due;
            return new Observation{Id=c.Id(topic,attempt),Source=source,Recipient=recipient,Topic=topic,
                BatchId=DailyStatusCommit(day),SourceMonth=BusinessMonthForDay(day),
                DueMonth=BusinessMonthForDay(due),Status="pending",Values=data};
        }

        private static void CommitDailyArrivalStatusMail(WorldState draft,DailyArrivalUpdates updates)
        {
            if(updates==null)return;
            if(updates.OfficeQueue!=null)
                foreach(var row in updates.OfficeQueue)draft.Domains["public"].Rows.Add(row.Key,row.Value);
            if(updates.ArrivalWork!=null)
                foreach(var row in updates.ArrivalWork)draft.Domains["public"].Rows.Add(row.Key,row.Value);
            if(updates.Mail==null)return;
            foreach(var row in updates.Mail)
            {
                draft.SignalPools[row.Id]=row;
                if(row.Status!="received")continue;
                string knowledge=Key(row.Recipient,row.Topic,row.Source,row.Values.S("observation_key"));
                if(!draft.Known.TryGetValue(knowledge,out var prior) ||
                   prior.Values.N(DailyStatusReached)<row.Values.N(DailyStatusReached))
                    draft.Known[knowledge]=row;
            }
        }
    }
}
