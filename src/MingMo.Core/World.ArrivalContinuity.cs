using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string PersonalArrival="arrival_personal_experience";
        private const string LocalArrivalContact="arrival_local_handover";
        private const string ArrivalClosed="arrival_status_review_closed";

        // A witness of the journey belongs only to the arriving group. Local
        // orientation is deliverable the next day. Neither confers legal standing.
        private static void RecordArrivalExperience(WorldState draft,Batch batch,FlowPool ticket,Fact group)
        {
            string actor=ArrivalAddress(ticket.Id),office="region:"+ticket.Destination;
            int day=batch.CutoffExclusive,due=checked(day+LocalHandoverDays);
            var happened=new Record { Text={["ticket"]=ticket.Id,["observation_key"]=ticket.Id,
                ["region"]=ticket.Destination,["origin"]=ticket.Origin},Numbers={["day"]=day},
                Refs={ticket.Id,group.Basis} };
            var own=new Observation {Id=ArrivalMailId(batch.Month,actor,actor,PersonalArrival,ticket.Id),
                Source=actor,Recipient=actor,Topic=PersonalArrival,Status="received",BatchId=batch.Id,
                SourceMonth=batch.Month,DueMonth=batch.Month,ReceivedMonth=batch.Month,Values=happened};
            draft.SignalPools.Add(own.Id,own);
            draft.Known.Add(Key(actor,PersonalArrival,actor,ticket.Id),own);
            var contact=new Observation{Id=ArrivalMailId(batch.Month,office,actor,LocalArrivalContact,ticket.Id),
                Source=office,Recipient=actor,Topic=LocalArrivalContact,Status="pending",BatchId=batch.Id,
                SourceMonth=batch.Month,DueMonth=BusinessMonthForDay(due),Values=new Record{
                    Text={["ticket"]=ticket.Id,["observation_key"]=ticket.Id,["region"]=ticket.Destination},
                    Numbers={[DailyStatusSent]=day,[DailyStatusDue]=due},Refs={ticket.Id,group.Basis}}};
            draft.SignalPools.Add(contact.Id,contact);
        }

        // This runs after intake on the closing day. A request received at that
        // cutoff has no opportunity to change the already computed office work.
        private static void CloseArrivalDockets(WorldState draft,Batch batch)
        {
            batch.Facts.TryGetValue(ArrivalOfficeDispositionTopic,out var final);
            if(draft.Batches.TryGetValue(batch.Month-ArrivalContactMonths,out var settlement) &&
               settlement.Facts.TryGetValue(ArrivalGroup,out var arrivals))
            {
                foreach(var group in arrivals)
                {
                    var ticket=draft.FlowPools[group.S("ticket")];
                    string actor=ArrivalAddress(ticket.Id),office="region:"+ticket.Destination;
                    var request=ArrivalStatusArchive(draft,ticket,actor,office,ArrivalStatusRequest).SingleOrDefault();
                    if(!ArrivalStatusDelivered(draft,request) || !TryOriginalStatusRequest(draft,ticket,request.Id,out _) ||
                       ArrivalStatusArchive(draft,ticket,office,actor,ArrivalStatusResult).Any() ||
                       HasArrivalOfficeDisposition(draft,ticket.Id,request.Values.S("change")))continue;
                    string change=request.Values.S("change");
                    var expired=new Fact{Topic=ArrivalOfficeDispositionTopic,Subject=ticket.Destination,
                        Basis=Key(ArrivalOfficeDispositionTopic,ticket.Id,change),Text={["ticket"]=ticket.Id,
                            ["change"]=change,["status"]="expired",["queue_kind"]="unbooked",
                            ["reason"]=ArrivalStatusCopyAuthority(draft,ticket,request)
                                ?"contact_window_elapsed":"original_authority_unavailable"},
                        Numbers={["day"]=batch.CutoffExclusive,["office_hours"]=0}};
                    if(final==null)batch.Facts.Add(ArrivalOfficeDispositionTopic,final=new List<Fact>());
                    final.Add(expired);
                }
            }
            if(final==null)return;
            foreach(var row in final.Where(f=>f.S("status")=="released" || f.S("status")=="expired"))
            {
                var ticket=draft.FlowPools[row.S("ticket")];
                string actor=ArrivalAddress(ticket.Id),office="region:"+ticket.Destination;
                var request=ArrivalStatusArchive(draft,ticket,actor,office,ArrivalStatusRequest).Single();
                if(!ArrivalStatusDelivered(draft,request) || request.Values.S("change")!=row.S("change") ||
                   row.N("office_hours")!=0 || row.Subject!=ticket.Destination || row.S("reason")=="")
                    throw new InvalidOperationException("Unbound arrival docket closure");
                row.Text["request"]=request.Id;
                if(!row.Refs.Contains(request.Id))row.Refs.Add(request.Id);
                int due=checked(batch.CutoffExclusive+LocalHandoverDays);
                var notice=new Observation{Id=ArrivalMailId(batch.Month,office,actor,ArrivalClosed,ticket.Id),
                    Source=office,Recipient=actor,Topic=ArrivalClosed,Status="pending",BatchId=batch.Id,
                    SourceMonth=batch.Month,DueMonth=BusinessMonthForDay(due),Values=new Record{
                        Text={["ticket"]=ticket.Id,["region"]=ticket.Destination,["observation_key"]=ticket.Id,
                            ["change"]=row.S("change"),["request"]=request.Id,["disposition"]=row.Basis,
                            ["response"]=row.S("status"),["reason"]=row.S("reason"),
                            ["controller"]=draft.Jurisdictions[ticket.Destination].Controller},
                        Numbers={[DailyStatusSent]=batch.CutoffExclusive,[DailyStatusDue]=due},
                        Refs={request.Id,row.Basis}}};
                draft.SignalPools.Add(notice.Id,notice);
            }
        }

        private static bool MatchesClosure(WorldState closed,FlowPool ticket,Observation request,Observation mail)
        {
            if(mail.Topic!=ArrivalClosed || mail.Source!=request.Recipient || mail.Recipient!=request.Source ||
               mail.Values.S("request")!=request.Id || mail.Values.S("ticket")!=ticket.Id ||
               mail.Values.S("change")!=request.Values.S("change") || mail.Values.S("region")!=ticket.Destination ||
               mail.SourceMonth>ArrivalStatusDeadline(ticket) || !closed.Batches.TryGetValue(mail.SourceMonth,out var batch) ||
               batch.Id!=mail.BatchId || mail.Values.N(DailyStatusSent)!=batch.CutoffExclusive ||
               mail.Values.N(DailyStatusDue)!=batch.CutoffExclusive+LocalHandoverDays ||
               !batch.Facts.TryGetValue(ArrivalOfficeDispositionTopic,out var outcomes))return false;
            return outcomes.Any(f=>f.Basis==mail.Values.S("disposition") && f.Subject==ticket.Destination &&
                f.N("day")==batch.CutoffExclusive && f.N("office_hours")==0 && f.S("ticket")==ticket.Id &&
                f.S("change")==mail.Values.S("change") && f.S("request")==request.Id && f.Refs.Contains(request.Id) &&
                (f.S("status")=="released" || f.S("status")=="expired") &&
                f.S("status")==mail.Values.S("response") && f.S("reason")==mail.Values.S("reason"));
        }

        private static bool HasDeliveredClosure(WorldState cut,ArrivalCopyCase c)
        {
            if(!cut.Known.TryGetValue(Key(c.Address,ArrivalClosed,c.Office,c.Ticket.Id),out var receipt) ||
               !ArrivalStatusDelivered(cut,receipt) || receipt.Recipient!=c.Address || receipt.Source!=c.Office ||
               !cut.SignalPools.TryGetValue(receipt.Id,out var sent) || WorldSave.Digest(receipt)!=WorldSave.Digest(sent))
                return false;
            if(receipt.Values.S("original_closure")=="")return MatchesClosure(cut,c.Ticket,c.Original,receipt);
            return cut.SignalPools.TryGetValue(receipt.Values.S("original_closure"),out var original) &&
                MatchesClosure(cut,c.Ticket,c.Original,original) &&
                receipt.Values.S("copy_request")==c.Id(ArrivalStatusCopyRequest,0) &&
                receipt.Values.S("disposition")==original.Values.S("disposition") &&
                receipt.Values.S("response")==original.Values.S("response") &&
                receipt.Values.S("reason")==original.Values.S("reason");
        }

        private void StageArrivalContinuity(int day,Batch batch,DailyArrivalUpdates updates)
        {
            void Deliver(Fact row,string topic)
            {
                var ticket=state.FlowPools[row.S("ticket")];
                string actor=ArrivalAddress(ticket.Id),office="region:"+ticket.Destination;
                string id=ArrivalMailId(batch.Month,office,actor,topic,ticket.Id);
                if(!state.SignalPools.TryGetValue(id,out var mail) || mail.Status!="pending")return;
                var next=WorldSave.Copy(mail);
                bool valid=mail.Id==id && mail.Source==office && mail.Recipient==actor && mail.Topic==topic &&
                    mail.Values.N(DailyStatusDue)==day && mail.Values.S("ticket")==ticket.Id &&
                    mail.BatchId==batch.Id && mail.Values.Refs.Contains(row.Basis);
                if(topic==ArrivalClosed)
                    valid=valid && TryOriginalStatusRequest(state,ticket,row.S("request"),out var request) &&
                        ArrivalStatusCopyAuthority(state,ticket,mail) && MatchesClosure(state,ticket,request,mail);
                if(valid)ReachDailyEnvelope(next,day);
                else next.Status="expired";
                (updates.Mail??=new List<Observation>()).Add(next);
            }
            if(batch.Facts.TryGetValue(ArrivalGroup,out var arrived))
                foreach(var row in arrived)Deliver(row,LocalArrivalContact);
            if(batch.Facts.TryGetValue(ArrivalOfficeDispositionTopic,out var dispositions))
                foreach(var row in dispositions.Where(r=>r.S("status")!="performed"))Deliver(row,ArrivalClosed);
        }
    }
}
