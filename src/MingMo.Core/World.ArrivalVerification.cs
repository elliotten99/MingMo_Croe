using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string ArrivalAddressPrefix = "group:arrival/";
        private const string ArrivalRequest = "arrival_verification_request";
        private const string PerformedArrivalCheck = "arrival_verification_performed";
        private const int ArrivalContactMonths = 9;
        private const int ArrivalReplyWindow = 3;

        private static bool IsArrivalMail(string topic) => IsQualificationInquiry(topic) || topic==ArrivalRequest ||
            topic==PersonalArrival || topic==LocalArrivalContact || topic==ArrivalClosed ||
            topic==ArrivalVerification.OwnArrivalTopic || topic==ArrivalVerification.ResultTopic ||
            IsArrivalStatusMail(topic) || topic==ArrivalStatusCopyRequest || topic==ArrivalStatusCopyHandover;

        private static string ArrivalAddress(string ticket) => ArrivalAddressPrefix+Uri.EscapeDataString(ticket);

        private static bool TryArrivalContactLocation(WorldState world,string address,out string place)
        {
            place=null;
            if(!address.StartsWith(ArrivalAddressPrefix,StringComparison.Ordinal))return false;
            string id=Uri.UnescapeDataString(address.Substring(ArrivalAddressPrefix.Length));
            if(ArrivalAddress(id)!=address || !world.FlowPools.TryGetValue(id,out var ticket) ||
               ticket.Kind!="migration" || ticket.Status!="settled" ||
               !world.Batches.TryGetValue(ticket.SettledMonth,out var settled) ||
               !settled.Facts.TryGetValue(ArrivalGroup,out var groups) ||
               !groups.Any(g=>g.S("ticket")==id))return false;
            place=ticket.Destination;
            return true;
        }

        private static bool VisibleArrivalMail(string address,Observation note) =>
            !address.StartsWith(ArrivalAddressPrefix,StringComparison.Ordinal) ||
            (note.Topic==PersonalArrival && note.Source==address && note.Recipient==address &&
                address==ArrivalAddress(note.Values.S("ticket")) && note.Status=="received") ||
            (note.Topic==People.Livelihood.AddressedWorkOffer.Topic && note.Recipient==address &&
                note.Status=="received" && address=="group:"+note.Values.S("recipient") &&
                note.Values.S("region")!="" && note.Source==note.Values.S("payer") &&
                note.Source.StartsWith("private:"+note.Values.S("region")+":",StringComparison.Ordinal) &&
                note.Values.S("business_key")!="" && note.Values.S("offer")!="" &&
                note.Values.Refs.Contains(note.Values.S("offer"))) ||
            (note.Topic==TrialOffer && note.Recipient==address && note.Status=="received" &&
                address==ArrivalAddress(note.Values.S("ticket")) && note.Source=="region:"+note.Values.S("region")) ||
            (note.Topic==ArrivalClosed || note.Topic==LocalArrivalContact || note.Topic==ArrivalVerification.OwnArrivalTopic || note.Topic==ArrivalVerification.ResultTopic ||
             note.Topic==ArrivalStatusReview.OfferTopic || note.Topic==ArrivalStatusResult ||
             note.Topic==ArrivalStatusCopyHandover || note.Topic==ArrivalVerification.InquiryTopic ||
             note.Topic==QualificationDisposition || note.Topic==QualificationResult) &&
            ArrivalAddress(note.Values.S("ticket"))==address &&
            note.Source=="region:"+note.Values.S("region");

        private static string ArrivalMailId(int month,string sender,string recipient,string topic,string ticket) =>
            Key("stat",Number(month),sender,recipient,topic,ticket);

        private static Record ArrivalMailValues(FlowPool ticket,Fact group)
        {
            var data=new Record();
            data.Text["region"]=ticket.Destination;
            data.Text["ticket"]=data.Text["business_key"]=data.Text["observation_key"]=ticket.Id;
            data.Text["group"]=group.Basis;
            data.Numbers["through_month"]=checked(ticket.SettledMonth+ArrivalContactMonths);
            data.Refs.Add(ticket.Id);
            return data;
        }

        private void SendArrivalMail(WorldState draft,Batch batch,FlowPool ticket,string sender,
            string recipient,string topic,Record values) =>
            AddSignal(draft,batch,new Signal{Sender=sender,Recipient=recipient,Topic=topic,Values=values},
                true,ticket.Destination,ticket.Destination);

        private Observation ClosedArrivalMail(int sourceMonth,string sender,string recipient,string topic,string ticket)
        {
            string id=ArrivalMailId(sourceMonth,sender,recipient,topic,ticket);
            return state.SignalPools.TryGetValue(id,out var note) && ArrivalStatusDelivered(state,note)
                ? note : null;
        }

        private void CommitArrivalContacts(WorldState draft,Batch batch)
        {
            if(!HasPopulationPostings(batch))return;
            if(batch.Facts.TryGetValue(ArrivalGroup,out var arrived))
            {
                foreach(var group in arrived)
                {
                    var ticket=draft.FlowPools[group.S("ticket")];
                    if(UsesEmployment)RecordArrivalExperience(draft,batch,ticket,group);
                    var values=ArrivalMailValues(ticket,group);
                    values.Numbers["people"]=ticket.People;
                    values.Refs.Add(group.Basis);
                    SendArrivalMail(draft,batch,ticket,"region:"+ticket.Destination,ArrivalAddress(ticket.Id),
                        ArrivalVerification.OwnArrivalTopic,values);
                }
            }

            if(UsesLocalArrivalReports || state.Month==0)return;
            int first=Math.Max(1,batch.Month-ArrivalContactMonths);
            var groups=new List<Fact>();
            for(int month=state.Month;month>=first;month--)
            {
                var prior=state.Batches[month];
                if(!HasPopulationPostings(prior))break;
                if(prior.Facts.TryGetValue(ArrivalGroup,out var rows))groups.AddRange(rows);
            }
            if(groups.Count==0)return;
            var priorPresence=ResidentArrivalPresence.ReadMany(state,groups.Select(g=>g.S("ticket")),state.Month);
            IReadOnlyDictionary<string,ResidentArrivalPresence> currentPresence=null;
            long CurrentLower(string id)
            {
                currentPresence=currentPresence ??
                    ResidentArrivalPresence.ReadMany(draft,groups.Select(g=>g.S("ticket")),batch.Month);
                return currentPresence.TryGetValue(id,out var current)?current.Lower:0;
            }
            var cut=ArrivalDecisionCut(state.Batches[state.Month]);
            foreach(var group in groups)
            {
                string id=group.S("ticket");
                var ticket=state.FlowPools[id];
                string office="region:"+ticket.Destination, address=ArrivalAddress(id);
                int through=ticket.SettledMonth+ArrivalContactMonths;
                if(!priorPresence.TryGetValue(id,out var present))continue;

                var encounter=ClosedArrivalMail(ticket.SettledMonth,office,address,ArrivalVerification.OwnArrivalTopic,id);
                if(encounter==null)continue;
                var requests=Enumerable.Range(ticket.SettledMonth+1,state.Month-ticket.SettledMonth)
                    .Select(month=>ArrivalMailId(month,address,office,ArrivalRequest,id))
                    .Where(key=>state.SignalPools.ContainsKey(key)).Select(key=>state.SignalPools[key]).ToArray();
                var firstRequest=requests.FirstOrDefault();
                var lastRequest=requests.LastOrDefault();
                var replies=Enumerable.Range(ticket.SettledMonth+1,state.Month-ticket.SettledMonth)
                    .Select(month=>ArrivalMailId(month,office,address,ArrivalVerification.ResultTopic,id))
                    .Where(key=>state.SignalPools.ContainsKey(key)).Select(key=>state.SignalPools[key]).ToArray();

                if(batch.Month+1<=through)
                {
                    var filing=ChooseArrivalRequest(group,ticket,present,cut,office,address,encounter,
                        firstRequest,lastRequest,replies,through,CurrentLower,batch.Month);
                    if(filing!=null)SendArrivalMail(draft,batch,ticket,address,office,ArrivalRequest,filing);
                }

                if(lastRequest==null || ClosedArrivalMail(lastRequest.SourceMonth,address,office,ArrivalRequest,id)==null ||
                   replies.Any(r=>r.Values.S("request")==lastRequest.Id) || batch.Month+1>through)continue;

                var originalReview=Enumerable.Range(ticket.SettledMonth+1,state.Month-ticket.SettledMonth)
                    .SelectMany(month=>state.Batches[month].Facts.TryGetValue(PerformedArrivalCheck,out var facts)
                        ? facts : Enumerable.Empty<Fact>()).SingleOrDefault(f=>f.S("ticket")==id);
                string hostReceipt=Key("stat",Number(ticket.SettledMonth),"region:"+ticket.Origin,office,"migration_arrived","");
                var confirmation=ResidentArrivalReview.Verify(state,present,lastRequest,hostReceipt);
                var response=ArrivalMailValues(ticket,group);
                response.Text["request"]=lastRequest.Id;
                response.Text["original_request"]=firstRequest.Id;
                response.Refs.Add(lastRequest.Id);
                response.Text["response"]="insufficient_evidence";
                if(confirmation!=null)
                {
                    long people=Math.Min(CurrentLower(id),confirmation.People);
                    if(people>0)
                    {
                        if(originalReview==null)
                        {
                            originalReview=new Fact { Topic=PerformedArrivalCheck,Subject=ticket.Destination,
                                Basis=Key(PerformedArrivalCheck,id) };
                            originalReview.Text["ticket"]=id;
                            originalReview.Text["original_request"]=firstRequest.Id;
                            originalReview.Numbers["day"]=batch.CutoffExclusive;
                            originalReview.Numbers["people"]=people;
                            originalReview.Refs.AddRange(new[]{lastRequest.Id,hostReceipt,encounter.Id});
                            if(!batch.Facts.TryGetValue(PerformedArrivalCheck,out var performed))
                                batch.Facts.Add(PerformedArrivalCheck,performed=new List<Fact>());
                            performed.Add(originalReview);
                        }
                        response.Text["response"]="verified";
                        response.Text["verification"]=originalReview.Basis;
                        response.Numbers["people"]=Math.Min(people,originalReview.N("people"));
                        response.Refs.Add(originalReview.Basis);
                    }
                }
                if(UsesDailyArrivalReview)
                {
                    response.Numbers[DailyStatusSent]=batch.CutoffExclusive;
                    response.Numbers[DailyStatusDue]=checked(batch.CutoffExclusive+LocalHandoverDays);
                }
                SendArrivalMail(draft,batch,ticket,office,address,ArrivalVerification.ResultTopic,response);
            }
        }

        private DecisionReadPoint ArrivalDecisionCut(Batch batch) =>
            new DecisionReadPoint(behaviourKey,batch.Id,batch.Month,batch.CutoffExclusive,DecisionReadPhase.DayClosed);

        private static bool CurrentArrivalOffice(WorldState cut,FlowPool ticket,string controller) =>
            !string.IsNullOrWhiteSpace(controller) &&
            cut.Jurisdictions.TryGetValue(ticket.Destination,out var j) && j.Region==ticket.Destination &&
            j.Controller==controller && j.ControllerSince<=ticket.SettledMonth &&
            cut.Domains["public"].Rows.TryGetValue(ticket.Destination,out var desk) && desk.S("controller")==controller;

        private Observation VerificationLetter(int day,FlowPool ticket,string topic,Record data)
        {
            string actor=ArrivalAddress(ticket.Id),office="region:"+ticket.Destination;
            string from=topic==ArrivalRequest?actor:office, to=topic==ArrivalRequest?office:actor;
            int month=BusinessMonthForDay(day),due=checked(day+LocalHandoverDays);
            data.Numbers[DailyStatusSent]=day;
            data.Numbers[DailyStatusDue]=due;
            data.Text["controller"]=state.Jurisdictions[ticket.Destination].Controller;
            return new Observation{Id=ArrivalMailId(month,from,to,topic,ticket.Id),Topic=topic,
                Source=from,Recipient=to,BatchId=DailyStatusCommit(day),SourceMonth=month,
                DueMonth=BusinessMonthForDay(due),Values=data,Status="pending"};
        }

        // A daily filing, its handover, the office decision and its return
        // each consume a separate closed cut. No staged letter is read here.
        private void StageDailyVerification(int day,WorldState authority,DailyArrivalUpdates updates)
        {
            int month=BusinessMonthForDay(day);
            ILookup<string,Observation> offers=null;
            for(int m=state.Month-1;m>=Math.Max(1,month-ArrivalContactMonths);m--)
            {
                if(!state.Batches[m].Facts.TryGetValue(ArrivalGroup,out var rows))continue;
                foreach(var group in rows)
                {
                    var ticket=state.FlowPools[group.S("ticket")];
                    string actor=ArrivalAddress(ticket.Id),office="region:"+ticket.Destination;
                    var encounter=ClosedArrivalMail(m,office,actor,ArrivalVerification.OwnArrivalTopic,ticket.Id);
                    if(encounter==null)continue;
                    var requests=ArrivalStatusArchive(state,ticket,actor,office,ArrivalRequest).ToArray();
                    var last=requests.LastOrDefault();
                    var results=ArrivalStatusArchive(state,ticket,office,actor,ArrivalVerification.ResultTopic).ToArray();
                    var reply=results.LastOrDefault();
                    int through=ArrivalStatusDeadline(ticket);
                    void Stage(Observation note)=>(updates.Mail??=new List<Observation>()).Add(note);
                    foreach(var pending in new[]{last,reply})
                    {
                        if(pending?.Status!="pending" || pending.Values.N(DailyStatusDue)!=day)continue;
                        var reached=WorldSave.Copy(pending);
                        if(CurrentArrivalOffice(authority,ticket,pending.Values.S("controller")) &&
                           pending.Values.S("ticket")==ticket.Id && pending.Values.S("group")==group.Basis &&
                           pending.Values.S("region")==ticket.Destination && VisibleArrivalMail(reached.Recipient,reached))
                            ReachDailyEnvelope(reached,day);
                        else reached.Status="expired";
                        Stage(reached);
                    }
                    StageVerifiedArrivalWork(day,updates,ticket,reply,ref offers);
                    string controller=state.Jurisdictions[ticket.Destination].Controller;
                    if(!CurrentArrivalOffice(state,ticket,controller) || !CurrentArrivalOffice(authority,ticket,controller))
                        continue;
                    if(last!=null && last.Status=="received" && last.Values.N(DailyStatusReached)==state.Day &&
                       last.Values.S("controller")==controller && !results.Any(r=>r.Values.S("request")==last.Id) &&
                       day+LocalHandoverDays<=through*30L)
                    {
                        var answer=DailyVerificationResponse(day,authority,updates,ticket,group,last,encounter);
                        Stage(VerificationLetter(day,ticket,ArrivalVerification.ResultTopic,answer));
                        continue;
                    }
                    if(day+1+2*LocalHandoverDays>through*30L ||
                       last!=null && (day<=last.Values.N(DailyStatusSent)+ArrivalReplyWindow*30L ||
                           results.Any(r=>ArrivalStatusDelivered(state,r))))continue;
                    var present=ResidentArrivalPresence.ReadClosedDay(state,ticket.Id,state.Day,state.Batches[state.Month].Id);
                    if(present==null || present.Lower==0)continue;
                    var point=ArrivalNoticePoint(encounter,true);
                    var cut=state.Day==point.Day?point:DailyStatusPoint(state.Day,ClosedDayReference());
                    var filing=ChooseArrivalRequest(group,ticket,present,cut,office,actor,encounter,requests.FirstOrDefault(),
                        last,results,through,id=>ExecutionLower(authority,present),month,day);
                    if(filing!=null)Stage(VerificationLetter(day,ticket,ArrivalRequest,filing));
                }
            }
        }

        // A month close can narrow the executable count. It cannot supply
        // new information to the applicant or to the prior-cut decision.
        private long ExecutionLower(WorldState authority,ResidentArrivalPresence prior)
        {
            if(authority==state)return prior.Lower;
            return Math.Min(prior.Lower,ResidentArrivalPresence.Read(authority,prior.Ticket,authority.Month)?.Lower??0);
        }

        private Record DailyVerificationResponse(int day,WorldState authority,DailyArrivalUpdates updates,
            FlowPool ticket,Fact group,Observation request,Observation encounter)
        {
            var answer=ArrivalMailValues(ticket,group);
            answer.Text["request"]=request.Id;
            answer.Text["original_request"]=request.Values.S("original_request");
            answer.Text["response"]="insufficient_evidence";
            answer.Refs.Add(request.Id);
            string report=Key("stat",Number(ticket.SettledMonth),"region:"+ticket.Origin,request.Recipient,"migration_arrived","");
            var present=ResidentArrivalPresence.ReadClosedDay(state,ticket.Id,state.Day,state.Batches[state.Month].Id);
            string inbox=Key(request.Recipient,request.Topic,request.Source,ticket.Id);
            if(!state.Known.TryGetValue(inbox,out var received) || received.Id!=request.Id ||
               WorldSave.Digest(received)!=WorldSave.Digest(request))return answer;
            var verified=ResidentArrivalReview.Verify(state,present,request,report);
            if(verified==null || verified.Encounter!=encounter.Id)return answer;
            long atSend=ExecutionLower(authority,present);
            long people=Math.Min(atSend,verified.People);
            if(people<=0)return answer;
            string key=Key(PerformedArrivalCheck,ticket.Id);
            var previous=RecentArrivalVerifications(state,BusinessMonthForDay(day))
                .SingleOrDefault(f=>f.Basis==key);
            if(previous==null)
            {
                var row=new Record();
                row.Text["region"]=ticket.Destination;
                row.Text["ticket"]=ticket.Id;
                row.Text["original_request"]=answer.S("original_request");
                row.Text["controller"]=request.Values.S("controller");
                row.Text["commit"]=DailyStatusCommit(day);
                row.Numbers["day"]=day;
                row.Numbers["people"]=people;
                row.Refs.AddRange(new[]{request.Id,report,encounter.Id});
                (updates.ArrivalWork??=new SortedDictionary<string,Record>(StringComparer.Ordinal)).Add(key,row);
            }
            else people=Math.Min(people,previous.N("people"));
            answer.Text["response"]="verified";
            answer.Text["verification"]=key;
            answer.Numbers["people"]=people;
            answer.Numbers["present_at_send"]=atSend;
            answer.Refs.Add(key);
            return answer;
        }

        private Record ChooseArrivalRequest(Fact group,FlowPool ticket,
            ResidentArrivalPresence present,DecisionReadPoint cut,string office,string address,Observation encounter,
            Observation firstRequest,Observation lastRequest,Observation[] replies,int through,Func<string,long> currentLower,int month,int day=0)
        {
            var notices=new List<CommittedDecisionNotice>();
            var ancestors=new SortedDictionary<long,DecisionReadPoint>();
            var delivered=replies.Where(r=>ClosedArrivalMail(r.SourceMonth,office,address,
                ArrivalVerification.ResultTopic,ticket.Id)!=null).ToArray();
            bool daily=day!=0 || delivered.Any(IsDailyArrivalStatusMail);
            if(daily && day==0)cut=DailyStatusPoint(state.Day,ClosedDayReference());
            foreach(var note in new[]{encounter}.Concat(delivered))
            {
                var point=ArrivalNoticePoint(note,daily);
                if(point.Version<cut.Version)ancestors[point.Version]=point;
                notices.Add(new CommittedDecisionNotice(point,new DecisionNotice {Id=note.Id,
                    Source=note.Source,Recipient=note.Recipient,Topic=note.Topic,SubjectId=ticket.Id,ReferenceId=ticket.Id,
                    SentDay=IsDailyArrivalStatusMail(note)?checked((int)note.Values.N(DailyStatusSent)):
                        state.Batches[note.SourceMonth].CutoffExclusive,ReceivedDay=point.Day,
                    ThroughDay=checked(through*30),Status=note.Status,Response=note.Values.S("response")}));
            }
            var actor=new PersonDecisionContext{ActorKind=DecisionActorKind.Group,ActorId=address.Substring(6),
                Address=address,Day=day==0?cut.Day:day,Resolution="arrival_group"};
            bool pending=day==0 && lastRequest!=null && month-lastRequest.SourceMonth<=ArrivalReplyWindow;
            var choice=ArrivalVerification.Select(actor,cut,ticket.Id,office,ticket.Destination,present.Lower,
                checked(through*30),ancestors.Values,notices,pending);
            if(choice.Intent==null || choice.Intent.Action!=ArrivalVerification.RequestAction)return null;
            long people=Math.Min(present.Lower,currentLower(ticket.Id));
            if(people<=0)return null;
            var values=ArrivalMailValues(ticket,group);
            values.Text["encounter"]=encounter.Id;
            values.Text["intent"]=choice.Intent.Id;
            values.Text["original_request"]=firstRequest?.Id ??
                ArrivalMailId(month,address,office,ArrivalRequest,ticket.Id);
            values.Numbers["people"]=people;
            values.Refs.Add(encounter.Id);
            if(firstRequest!=null)values.Refs.Add(firstRequest.Id);
            return values;
        }
    }
}
