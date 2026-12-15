using System;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.LocalContact
{
    // A delivered verification is evidence for this arrival matter only. It is
    // not an employment permit, personal title, or allocation of public labour.
    public sealed class ArrivalVerificationContact
    {
        public string Ticket { get; }
        public string Group { get; }
        public string Region { get; }
        public string Receipt { get; }
        public string Verification { get; }
        public int VerifiedDay { get; }
        public int ThroughMonth { get; }
        public int SentDay { get; }
        public int ReceivedDay { get; }
        public string ReceivedCommit { get; }
        public long ReportedPeople { get; }
        // Fulfilment only. Do not expose later unreported exits to the actor.
        public long People { get; }

        private ArrivalVerificationContact(ResidentArrivalPresence now,Observation reply,int sent,
            int reached,string commit,long laterLoss)
        {
            Ticket=now.Ticket; Group=now.Group; Region=now.Region; Receipt=reply.Id;
            Verification=reply.Values.S("verification"); VerifiedDay=now.VerifiedDay;
            ThroughMonth=checked((int)reply.Values.N("through_month"));
            SentDay=sent; ReceivedDay=reached; ReceivedCommit=commit;
            ReportedPeople=reply.Values.N("people");
            People=Math.Max(0,ReportedPeople-laterLoss);
        }

        private static bool MonthlyDelivery(WorldState s,Observation n,out Batch cut)
        {
            cut=null;
            return n.Status=="received" && n.SourceMonth>0 && n.DueMonth>n.SourceMonth &&
                n.ReceivedMonth>=n.DueMonth && n.ReceivedMonth<=s.Month &&
                s.Batches.TryGetValue(n.SourceMonth,out var sent) && sent.Id==n.BatchId &&
                s.Batches.TryGetValue(n.ReceivedMonth,out cut) && cut.CutoffExclusive<=s.Day &&
                cut.ReachedStatistics.Count(id=>id==n.Id)==1;
        }

        public static ArrivalVerificationContact Read(WorldState closed,string ticketId,string receiptId)
        {
            if(closed==null || string.IsNullOrWhiteSpace(ticketId) || string.IsNullOrWhiteSpace(receiptId) ||
               !closed.SignalPools.TryGetValue(receiptId,out var reply) || reply.Id!=receiptId ||
               reply.Topic!=ArrivalVerification.ResultTopic || reply.Status!="received" || string.IsNullOrEmpty(reply.BatchId) ||
               !closed.Batches.TryGetValue(closed.Month,out var last) || !closed.FlowPools.TryGetValue(ticketId,out var ticket) ||
               ticket.Kind!="migration" || ticket.Status!="settled" || ticket.SettledMonth>=reply.SourceMonth)return null;
            bool daily=reply.BatchId.StartsWith("correspondence-day/",StringComparison.Ordinal);
            if(!closed.Batches.TryGetValue(daily?reply.SourceMonth-1:reply.SourceMonth,out var sent) ||
               (daily ? !ResidentArrivalReview.DailyDelivery(closed,reply) : sent.Id!=reply.BatchId))return null;
            int sentDay=daily?checked((int)reply.Values.N("sent_day")):sent.CutoffExclusive;
            var v=reply.Values;
            string office="region:"+ticket.Destination, address="group:arrival/"+Uri.EscapeDataString(ticketId);
            string key=string.Join("/",new[]{address,reply.Topic,office,ticketId}.Select(Uri.EscapeDataString));
            long through=v.N("through_month");
            if(reply.Source!=office || reply.Recipient!=address || v.S("response")!="verified" ||
               through<reply.ReceivedMonth || through>int.MaxValue || closed.Day>through*30L ||
               !closed.Known.TryGetValue(key,out var known) || known.Id!=receiptId ||
               WorldSave.Digest(known)!=WorldSave.Digest(reply))return null;

            int received;
            string commit;
            if(v.Numbers.ContainsKey("sent_day") || v.Numbers.ContainsKey("received_day") ||
               v.Numbers.ContainsKey("due_day") || v.Text.ContainsKey("received_commit"))
            {
                long due=v.N("due_day"), day=v.N("received_day");
                commit=v.S("received_commit");
                if(v.N("sent_day")!=sentDay || due<=sentDay ||
                   day<due || day>closed.Day || string.IsNullOrWhiteSpace(commit) ||
                   reply.ReceivedMonth!=(day-1)/30+1 || reply.DueMonth!=(due-1)/30+1)return null;
                received=(int)day;
            }
            else
            {
                if(!MonthlyDelivery(closed,reply,out var reached))return null;
                received=reached.CutoffExclusive; commit=reached.Id;
            }

            var now=last.CutoffExclusive==closed.Day ? ResidentArrivalPresence.Read(closed,ticketId,closed.Month) :
                ResidentArrivalPresence.ReadClosedDay(closed,ticketId,closed.Day,last.Id);
            if(now==null || now.VerifiedDay!=closed.Day)return null;
            bool SameGroup(Observation n)=>n.Values.S("ticket")==ticketId && n.Values.S("group")==now.Group &&
                n.Values.S("region")==now.Region && n.Values.S("business_key")==ticketId &&
                n.Values.S("observation_key")==ticketId && n.Values.N("through_month")==through &&
                n.Values.Refs.Contains(ticketId);
            bool Intake(Observation mail,long before) => daily
                ? ResidentArrivalReview.DailyDelivery(closed,mail) && mail.Values.N("received_day")<before
                : MonthlyDelivery(closed,mail,out var batch) && batch.CutoffExclusive<before;
            if(!SameGroup(reply) || string.IsNullOrWhiteSpace(v.S("original_request")) ||
               !closed.SignalPools.TryGetValue(v.S("request"),out var request) ||
               request.Id!=v.S("request") || request.Source!=address || request.Recipient!=office ||
               request.Topic!=ResidentArrivalReview.RequestTopic || !SameGroup(request) ||
               !v.Refs.Contains(request.Id) || !Intake(request,sentDay) || request.Values.S("original_request")!=v.S("original_request") ||
               !closed.SignalPools.TryGetValue(request.Values.S("encounter"),out var encounter) ||
               encounter.Id!=request.Values.S("encounter") || encounter.Source!=office || encounter.Recipient!=address ||
               encounter.Topic!=ArrivalVerification.OwnArrivalTopic || !SameGroup(encounter) ||
               encounter.SourceMonth!=ticket.SettledMonth || !MonthlyDelivery(closed,encounter,out var informed) ||
               informed.Month>=request.SourceMonth)return null;

            // A retry can refer to the original execution. Never count the
            // reissued notice as a second execution or a new arrival.
            const string topic="arrival_verification_performed";
            string basis=v.S("verification");
            if(string.IsNullOrWhiteSpace(basis) || !v.Refs.Contains(basis))return null;
            Record work=null;
            if(daily)
            {
                string canonical=topic+"/"+Uri.EscapeDataString(ticketId);
                if(basis!=canonical || v.S("controller")!=request.Values.S("controller") ||
                   !closed.Domains.TryGetValue("public",out var desk))return null;
                if(desk.Rows.TryGetValue(basis,out work) && (work.N("day")<=last.CutoffExclusive ||
                    work.S("ticket")!=ticketId))return null;
            }
            for(int month=ticket.SettledMonth+1;month<=Math.Min(reply.SourceMonth,closed.Month);month++)
            {
                if(!closed.Batches.TryGetValue(month,out var cut))return null;
                if(!cut.Facts.TryGetValue(topic,out var rows))continue;
                foreach(var row in rows.Where(r=>r.S("ticket")==ticketId))
                {
                    if(work!=null || row.Basis!=basis || row.Subject!=now.Region || row.Topic!=topic ||
                       (daily ? (row.N("day")-1)/30+1!=month : row.N("day")!=cut.CutoffExclusive))return null;
                    work=row;
                }
            }
            if(work==null || !work.Refs.Contains(encounter.Id) ||
               work.S("original_request")!=v.S("original_request") || work.N("day")>sentDay ||
               daily && (work.S("region")!=now.Region || work.S("controller")!=v.S("controller") ||
                   !ResidentArrivalReview.DayStamp(work.S("commit"),work.N("day")) ||
                   work.N("day")==sentDay && work.S("commit")!=reply.BatchId) ||
               v.N("people")<=0 || v.N("people")>work.N("people") ||
               work.N("people")>now.HistoricalArrivals)return null;
            var reports=work.Refs.Where(id=>closed.SignalPools.TryGetValue(id,out var n) &&
                n.Topic=="migration_arrived" && n.Values.Refs.Contains(ticketId)).Take(2).ToArray();
            if(reports.Length!=1 || !MonthlyDelivery(closed,closed.SignalPools[reports[0]],out var reported) ||
               reported.CutoffExclusive>=work.N("day"))return null;
            var filings=work.Refs.Where(id=>closed.SignalPools.TryGetValue(id,out var n) &&
                n.Topic==ResidentArrivalReview.RequestTopic).Take(2).ToArray();
            if(filings.Length!=1)return null;
            var filed=closed.SignalPools[filings[0]];
            if(!SameGroup(filed) || filed.Values.S("original_request")!=v.S("original_request") ||
               filed.Values.S("encounter")!=encounter.Id || filed.SourceMonth>request.SourceMonth ||
               !Intake(filed,work.N("day")) || daily && (filed.Id==request.Id)!=(sentDay==work.N("day")) ||
               work.N("people")>filed.Values.N("people") ||
               ResidentArrivalReview.Verify(closed,now,filed,reports[0])==null ||
               (filed.Id!=request.Id && ResidentArrivalReview.Verify(closed,now,request,reports[0])==null))return null;
            var atSend=ResidentArrivalPresence.Read(closed,ticketId,sent.Month);
            // The previous month's bound can predate exits already deducted by
            // the issuing office. Only subsequent losses reduce the stated count.
            if(atSend==null)return null;
            long lower=daily?v.N("present_at_send",-1):atSend.Lower;
            if(lower>atSend.Lower || lower<now.Lower || v.N("people")>lower ||
               v.N("people")>request.Values.N("people"))return null;
            return new ArrivalVerificationContact(now,reply,sentDay,received,commit,lower-now.Lower);
        }
    }
}
