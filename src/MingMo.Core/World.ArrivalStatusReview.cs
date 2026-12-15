using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string ArrivalStatusRequest = "arrival_status_review_request";
        private const string ArrivalStatusResult = "arrival_status_review_result";
        private const string ArrivalStatusPerformed = "arrival_status_review_performed";
        private bool UsesDailyArrivalReview => UsesDailyHouseholdFood && Game.IsDailyBaseline(Game.ReadBaseline(options));

        private static bool IsArrivalStatusMail(string topic) =>
            topic==ArrivalStatusReview.OfferTopic || topic==ArrivalStatusRequest || topic==ArrivalStatusResult;

        private static IEnumerable<Fact> RecentArrivalVerifications(WorldState closed,int month)
        {
            int first=Math.Max(1,month-ArrivalContactMonths);
            for(int m=first;m<=closed.Month;m++)
                if(closed.Batches[m].Facts.TryGetValue(PerformedArrivalCheck,out var rows))
                    foreach(var row in rows)yield return row;
        }

        private static IEnumerable<Observation> ArrivalStatusArchive(WorldState w,FlowPool ticket,
            string sender,string recipient,string topic)
        {
            int availableMonth=Math.Max(w.Month,BusinessMonthForDay(Math.Max(1,w.Day)));
            for(int month=ticket.SettledMonth+1;month<=availableMonth && month<=ArrivalStatusDeadline(ticket);month++)
            {
                string id=ArrivalMailId(month,sender,recipient,topic,ticket.Id);
                if(w.SignalPools.TryGetValue(id,out var note) && (month<=w.Month || IsDailyArrivalStatusMail(note)))
                    yield return note;
            }
        }

        private static bool ArrivalStatusDelivered(WorldState closed,Observation note) =>
            note!=null && note.Status=="received" && (IsDailyArrivalStatusMail(note)
                ? note.Values.N(DailyStatusReached)>note.Values.N(DailyStatusSent) &&
                    note.Values.N(DailyStatusReached)<=closed.Day && note.Values.S("received_commit")!=""
                : note.ReceivedMonth>note.SourceMonth && note.ReceivedMonth<=closed.Month &&
                    closed.Batches[note.ReceivedMonth].ReachedStatistics.Contains(note.Id));

        private sealed class StatusWork
        {
            internal FlowPool Ticket;
            internal Fact Receipt;
            internal Observation Offer;
            internal Observation Request;
        }

        private sealed class ArrivalStatusCase
        {
            internal Fact Verified;
            internal FlowPool Ticket;
            internal Observation Request;
            internal Observation Offer;
        }

        private List<ArrivalStatusCase> ReadArrivalStatusQueue(WorldState closed,WorldState authority,int month)
        {
            var ready=new List<ArrivalStatusCase>();
            foreach(var verified in RecentArrivalVerifications(closed,month))
            {
                var ticket=closed.FlowPools[verified.S("ticket")];
                if(month>ticket.SettledMonth+ArrivalContactMonths)continue;
                string host="region:"+ticket.Destination, actor=ArrivalAddress(ticket.Id);
                var offer=ArrivalStatusArchive(closed,ticket,host,actor,ArrivalStatusReview.OfferTopic).SingleOrDefault();
                var request=ArrivalStatusArchive(closed,ticket,actor,host,ArrivalStatusRequest).SingleOrDefault();
                var jurisdiction=authority.Jurisdictions[ticket.Destination];
                if(!ArrivalStatusDelivered(closed,offer) || !ArrivalStatusDelivered(closed,request) ||
                   request.Values.S("offer")!=offer.Id || request.Values.S("change")!=offer.Values.S("change") ||
                   request.Values.S("controller")!=jurisdiction.Controller ||
                   jurisdiction.ControllerSince>offer.SourceMonth ||
                   ArrivalStatusArchive(closed,ticket,host,actor,ArrivalStatusResult).Any() ||
                   HasArrivalOfficeDisposition(closed,ticket.Id,offer.Values.S("change")))continue;
                ready.Add(new ArrivalStatusCase{Verified=verified,Ticket=ticket,Request=request,Offer=offer});
            }
            return ready;
        }

        private List<StatusWork> PlanArrivalStatusWork(WorldState draft,int month,DomainPlan office,DomainPlan market,
            out List<Fact> dispositions)
        {
            var ready=ReadArrivalStatusQueue(state,draft,month);
            return AllocateArrivalStatusWork(state,draft,month,office,market,ready,out dispositions);
        }

        private List<StatusWork> AllocateArrivalStatusWork(WorldState closed,WorldState draft,int month,
            DomainPlan office,DomainPlan market,List<ArrivalStatusCase> ready,out List<Fact> dispositions)
        {
            var work=new List<StatusWork>();
            dispositions=new List<Fact>();
            var held=ReadArrivalOfficeBookings(closed).Where(b=>b.DueMonth==month)
                .ToDictionary(b=>b.Request.Request,StringComparer.Ordinal);
            var dayQueue=ReadDailyArrivalOfficeQueue(closed,month).ToDictionary(row=>row.Request.Id,StringComparer.Ordinal);
            var bounds=ResidentArrivalPresence.ReadMany(closed,ready.Where(c=>!IsDailyArrivalStatusMail(c.Offer))
                .Select(c=>c.Ticket.Id),closed.Month);
            var handled=new HashSet<string>(StringComparer.Ordinal);
            var resolvedDayQueue=new HashSet<string>(StringComparer.Ordinal);
            foreach(var c in ready.OrderBy(r=>held.ContainsKey(r.Request.Id)?0:dayQueue.ContainsKey(r.Request.Id)?1:2)
                        .ThenBy(r=>r.Request.Values.N(DailyStatusReached,checked(r.Request.ReceivedMonth*30L)))
                        .ThenBy(r=>r.Request.Id,StringComparer.Ordinal))
            {
                string rid=c.Ticket.Destination;
                held.TryGetValue(c.Request.Id,out var booking);
                dayQueue.TryGetValue(c.Request.Id,out var dailySlot);
                if(dailySlot!=null)
                {
                    if(booking!=null)throw new InvalidOperationException("The same docket request cannot occupy two queue routes.");
                    resolvedDayQueue.Add(dailySlot.Request.Id);
                }
                long deathsSinceEvidence=checked(draft.Accounts[rid].Deaths-closed.Accounts[rid].Deaths);
                bounds.TryGetValue(c.Ticket.Id,out var current);
                if(IsDailyArrivalStatusMail(c.Offer))
                    current=ResidentArrivalPresence.ReadClosedDay(closed,c.Ticket.Id,closed.Day,closed.Batches[closed.Month].Id);
                if(current==null || current.Lower<=deathsSinceEvidence ||
                   current.Lower-deathsSinceEvidence==c.Verified.N("people"))
                    current=null;

                office.OfficeHoursUsed.TryGetValue(rid,out var publicUsed);
                market.OfficeHoursUsed.TryGetValue(rid,out var marketUsed);
                long ceiling=ClosingOfficeCapacity(draft,rid,draft.Accounts[rid].QualifiedServiceWorkers);
                ArrivalOfficeReview confirmed;
                if(booking!=null)
                {
                    handled.Add(c.Request.Id);
                    var resolution=ResidentArrivalOfficeBooking.Resolve(booking,c.Verified,current,month,
                        ceiling,publicUsed,marketUsed,null,deathsSinceEvidence);
                    confirmed=resolution.Review;
                    if(resolution.Status!=OfficeReviewBookingStatus.Performed)
                    {
                        dispositions.Add(ArrivalOfficeDisposition(booking,month,"released",current==null
                            ?"presence_or_change_unproven":"insufficient_actual_hours"));
                        continue;
                    }
                    dispositions.Add(ArrivalOfficeDisposition(booking,month,"performed",""));
                }
                else
                    confirmed=ResidentArrivalOfficeReview.Plan(c.Verified,current,month,ceiling,publicUsed,marketUsed,null,deathsSinceEvidence);
                if(dailySlot!=null)
                    dispositions.Add(DailyOfficeQueueDisposition(dailySlot,month,confirmed!=null && confirmed.OfficeHours==1,
                        current==null?"presence_or_change_unproven":"insufficient_actual_hours"));
                if(confirmed==null || confirmed.OfficeHours!=1)continue;

                office.OfficeHoursUsed[rid]=checked(publicUsed+confirmed.OfficeHours);
                draft.Accounts[rid].JudicialHoursUsed=office.OfficeHoursUsed[rid];
                var fact=new Fact{Topic=ArrivalStatusPerformed,Subject=rid,
                    Basis=Key(ArrivalStatusPerformed,c.Ticket.Id,c.Offer.Values.S("change"))};
                fact.Text["ticket"]=c.Ticket.Id;
                fact.Text["change"]=c.Offer.Values.S("change");
                fact.Text["controller"]=draft.Jurisdictions[rid].Controller;
                fact.Numbers["day"]=checked(month*30);
                fact.Numbers["people"]=confirmed.People;
                fact.Numbers["evidence_day"]=current.VerifiedDay;
                fact.Numbers["regional_deaths_since_evidence"]=deathsSinceEvidence;
                fact.Numbers["guaranteed_present_at_execution"]=confirmed.GuaranteedPresent;
                fact.Numbers["verified_lower"]=c.Verified.N("people");
                fact.Numbers["office_hours"]=confirmed.OfficeHours;
                fact.Numbers["prior_public_hours"]=publicUsed;
                fact.Numbers["market_hours"]=marketUsed;
                fact.Numbers["office_ceiling"]=ceiling;
                fact.Refs.AddRange(new[]{c.Verified.Basis,c.Offer.Id,c.Request.Id,current.Cutoff});
                if(booking!=null)fact.Refs.Add(ArrivalOfficeBookingKey(booking));
                if(dailySlot!=null)fact.Refs.Add(dailySlot.Basis);
                work.Add(new StatusWork{Ticket=c.Ticket,Receipt=fact,Offer=c.Offer,Request=c.Request});
            }
            foreach(var booking in held.Values.Where(b=>!handled.Contains(b.Request.Request))
                        .OrderBy(b=>b.Request.Request,StringComparer.Ordinal))
                dispositions.Add(ArrivalOfficeDisposition(booking,month,"released","original_authority_unavailable"));
            foreach(var slot in dayQueue.Values.Where(row=>!resolvedDayQueue.Contains(row.Request.Id)))
                dispositions.Add(DailyOfficeQueueDisposition(slot,month,false,"original_authority_unavailable"));
            return work;
        }

        private void CommitArrivalStatus(WorldState draft,Batch batch,List<StatusWork> work)
        {
            if(work.Count>0)
            {
                batch.Facts.Add(ArrivalStatusPerformed,work.Select(w=>w.Receipt).ToList());
                foreach(var w in work)
                {
                    var data=StatusCorrespondenceBody(w.Offer);
                    data.Text["request"]=w.Request.Id;
                    data.Text["performed"]=w.Receipt.Basis;
                    data.Numbers["people"]=w.Receipt.N("people");
                    data.Refs.AddRange(new[]{w.Request.Id,w.Receipt.Basis});
                    if(UsesDailyArrivalReview)SendDailyOriginalStatusResult(draft,batch,w.Ticket,data);
                    else SendArrivalMail(draft,batch,w.Ticket,"region:"+w.Ticket.Destination,ArrivalAddress(w.Ticket.Id),
                        ArrivalStatusResult,data);
                }
            }

            // Include daily work from earlier closed days just archived in this
            // batch. Today's outgoing mail cannot serve as evidence of receipt.
            var candidates=RecentArrivalVerifications(UsesLocalArrivalReports?draft:state,batch.Month)
                .Where(f=>f.N("day")<=state.Day)
                .Select(f=>(Verified:f,Ticket:state.FlowPools[f.S("ticket")]))
                .Where(c=>batch.Month<=c.Ticket.SettledMonth+ArrivalContactMonths).ToArray();
            if(candidates.Length==0 || !HasPopulationPostings(batch))return;

            IReadOnlyDictionary<string,ResidentArrivalPresence> present=null;
            foreach(var c in candidates)
            {
                var ticket=c.Ticket;
                string host="region:"+ticket.Destination, actor=ArrivalAddress(ticket.Id);
                int through=ticket.SettledMonth+ArrivalContactMonths;
                var offer=ArrivalStatusArchive(state,ticket,host,actor,ArrivalStatusReview.OfferTopic).SingleOrDefault();
                if(offer!=null)
                {
                    if(!UsesDailyArrivalReview && batch.Month+2<=through && ArrivalStatusDelivered(state,offer))
                    {
                        var choice=SelectArrivalStatus(draft,ticket,c.Verified,offer,host,actor,state.Day,false);
                        if(choice!=null)SendArrivalMail(draft,batch,ticket,actor,host,ArrivalStatusRequest,choice);
                    }
                    continue;
                }
                // Authoring the changed-bound notice uses the host's own issued
                // verification. It has no access to the participant's inbox.
                if(batch.Month+(UsesLocalArrivalReports?1:4)>through ||
                   draft.Jurisdictions[ticket.Destination].ControllerSince>(c.Verified.N("day")-1)/30+1)continue;
                var issued=ArrivalStatusArchive(state,ticket,host,actor,ArrivalVerification.ResultTopic)
                    .FirstOrDefault(r=>r.Values.S("verification")==c.Verified.Basis && r.Values.S("response")=="verified");
                if(issued==null)continue;
                present=present ?? ResidentArrivalPresence.ReadMany(draft,candidates.Select(row=>row.Ticket.Id),batch.Month);
                if(!present.TryGetValue(ticket.Id,out var bound) || bound.Lower<=0 ||
                   bound.Lower==c.Verified.N("people"))continue;
                string proof=Key("stat",Number(ticket.SettledMonth),"region:"+ticket.Origin,host,"migration_arrived","");
                if(MingMo.Core.People.LocalContact.NativeParticipantEvidence.Read(state,ticket.Id,host,proof)==null)
                    continue;
                var data=new Record();
                data.Text["observation_key"]=data.Text["ticket"]=ticket.Id;
                data.Text["region"]=ticket.Destination;
                data.Text["change"]=Key("arrival-status-change",ticket.Id,c.Verified.Basis,batch.Id);
                data.Text["controller"]=draft.Jurisdictions[ticket.Destination].Controller;
                data.Text["verification"]=issued.Id;
                data.Numbers["known_lower"]=bound.Lower;
                data.Numbers["verified_lower"]=c.Verified.N("people");
                data.Numbers["through_month"]=through;
                data.Refs.AddRange(new[]{ticket.Id,c.Verified.Basis,batch.Id,proof});
                if(UsesLocalArrivalReports)
                {
                    data.Numbers[DailyStatusSent]=batch.CutoffExclusive;
                    data.Numbers[DailyStatusDue]=checked(batch.CutoffExclusive+LocalHandoverDays);
                }
                SendArrivalMail(draft,batch,ticket,host,actor,ArrivalStatusReview.OfferTopic,data);
            }
        }

        private static Record StatusCorrespondenceBody(Observation offer)
        {
            var data=WorldSave.Copy(offer.Values);
            // A new request or reply must earn its own delivery witness.
            data.Numbers.Remove(DailyStatusSent);
            data.Numbers.Remove(DailyStatusDue);
            data.Numbers.Remove(DailyStatusReached);
            data.Text.Remove("received_commit");
            return data;
        }

        private Record SelectArrivalStatus(WorldState authority,FlowPool ticket,Fact verified,Observation offer,
            string host,string address,int day,bool daily=true)
        {
            var jurisdiction=authority.Jurisdictions[ticket.Destination];
            if(jurisdiction.Controller!=offer.Values.S("controller") || jurisdiction.ControllerSince>offer.SourceMonth ||
               ArrivalStatusArchive(state,ticket,address,host,ArrivalStatusRequest).Any())return null;
            if(!state.SignalPools.TryGetValue(offer.Values.S("verification"),out var original) ||
               !ArrivalStatusDelivered(state,original) || !VisibleArrivalMail(address,original) ||
               original.Recipient!=address || original.Values.S("verification")!=verified.Basis ||
               original.Values.S("response")!="verified")return null;
            // An office may report a change on its issued record. The recipient
            // must independently have received that exact original verification.
            if(daily && IsDailyArrivalStatusMail(original))
            {
                if(UsesLocalArrivalReports)
                {
                    // Verify the recipient's own letters. Later unreported exits
                    // narrow execution, not the group's knowledge of this change.
                    bool Known(Observation mail) => state.Known.TryGetValue(Key(address,mail.Topic,host,ticket.Id),
                        out var row) && row.Id==mail.Id && WorldSave.Digest(row)==WorldSave.Digest(mail);
                    if(!Known(original) || !Known(offer) || !ResidentArrivalReview.DailyDelivery(state,original) ||
                       original.Values.S("controller")!=jurisdiction.Controller ||
                       !ResidentArrivalReview.DayStamp(offer.Values.S("received_commit"),offer.Values.N(DailyStatusReached)) ||
                       offer.Values.N(DailyStatusReached)>=day)return null;
                }
                else if(People.LocalContact.ArrivalVerificationContact.Read(state,ticket.Id,original.Id)==null)return null;
            }
            var supplement=daily && Game.IsEmploymentBaseline(options)
                ? People.LocalContact.ArrivalQualificationSupplement.Read(state,ticket.Id,original.Id) : null;
            if(supplement!=null && (supplement.Controller!=jurisdiction.Controller || supplement.ReceivedDay>=day))
                supplement=null;
            var knownOffer=WorldSave.Copy(offer.Values);
            knownOffer.Text.Remove("received_commit");
            var knownOriginal=WorldSave.Copy(original.Values);
            knownOriginal.Text.Remove("received_commit");
            // The intent identifies the recipient's own decision projection.
            // Dispatch separately records the actual global daily commit.
            var cut=daily?DailyStatusPoint(day,WorldSave.Digest(behaviourKey,day,ArrivalStatusReview.RequestAction,
                address,host,ticket.Id,jurisdiction.Controller,jurisdiction.ControllerSince,
                original.Id,original.ReceivedMonth,knownOriginal,offer.Id,offer.ReceivedMonth,knownOffer)):
                ArrivalDecisionCut(state.Batches[state.Month]);
            if(supplement!=null)
                cut=DailyStatusPoint(day,WorldSave.Digest(cut.CommitId,supplement.Receipt,supplement.Check,
                    supplement.RegisteredDay,supplement.ReceivedDay,supplement.Lower));
            var ancestors=new SortedDictionary<long,DecisionReadPoint>();
            var notices=new List<CommittedDecisionNotice>();
            string change=offer.Values.S("change");
            int until=checked((int)offer.Values.N("through_month")*30);
            foreach(var note in new[]{original,offer})
            {
                var at=ArrivalNoticePoint(note,daily);
                if(at.Version<cut.Version)ancestors[at.Version]=at;
                notices.Add(new CommittedDecisionNotice(at,new DecisionNotice {Id=note.Id,
                    Source=host,Recipient=address,Topic=note.Topic,SubjectId=ticket.Id,
                    ReferenceId=note.Id==offer.Id?change:ticket.Id,
                    PriorReceiptId=note.Id==offer.Id?original.Id:"",
                    SentDay=IsDailyArrivalStatusMail(note) ? checked((int)note.Values.N(DailyStatusSent)) :
                        state.Batches[note.SourceMonth].CutoffExclusive,ReceivedDay=at.Day,
                    ThroughDay=until,Status=note.Status,Response=note.Values.S("response")}));
            }
            var actor=new PersonDecisionContext{ActorKind=DecisionActorKind.Group,ActorId=address.Substring(6),
                Address=address,Day=cut.Day,Resolution="arrival_group"};
            var decision=daily
                ? ArrivalStatusReview.SelectReceived(actor,cut,ticket.Id,host,ticket.Destination,change,
                    offer.Values.N("known_lower"),original,until,ancestors.Values,notices,
                    continuingController:jurisdiction.Controller,supplement:supplement)
                : ArrivalStatusReview.Select(actor,cut,ticket.Id,host,ticket.Destination,change,
                    offer.Values.N("known_lower"),verified.N("people"),until,ancestors.Values,notices);
            if(decision.Intent==null || decision.Intent.Action!=ArrivalStatusReview.RequestAction ||
               decision.Intent.BusinessKey!=change) return null;
            var data=StatusCorrespondenceBody(offer);
            data.Text["offer"]=offer.Id;
            data.Text["intent"]=decision.Intent.Id;
            if(decision.Intent.Approach==ArrivalStatusReview.ReviewWithQualification)
            {
                data.Text["qualification_review"]=supplement?.Check??original.Values.S("qualification_check");
                if(supplement!=null)
                {
                    data.Text["qualification_receipt"]=supplement.Receipt;
                    data.Numbers["qualification_registered_day"]=supplement.RegisteredDay;
                    data.Numbers["qualification_received_day"]=supplement.ReceivedDay;
                    data.Refs.Add(supplement.Receipt);
                }
                data.Refs.Add(data.Text["qualification_review"]);
            }
            data.Text["decision_cut"]=cut.CommitId;
            data.Numbers["decision_day"]=cut.Day;
            data.Refs.AddRange(new[]{offer.Id,original.Id,cut.CommitId});
            return data;
        }
    }
}
