using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string ArrivalHostRead = "arrival_qualification_contact";
        private const string ArrivalWorkRead = "arrival_work_assessment";

        private DecisionReadPoint ArrivalNoticePoint(Observation note,bool daily)
        {
            if(!daily)return ArrivalDecisionCut(state.Batches[note.ReceivedMonth]);
            if(IsDailyArrivalStatusMail(note))
                return DailyStatusPoint(checked((int)note.Values.N(DailyStatusReached)),note.Values.S("received_commit"));
            var receipt=state.Batches[note.ReceivedMonth];
            return DailyStatusPoint(receipt.CutoffExclusive,receipt.Id);
        }

        // This local return uses the same contact established by the original
        // arrival. A retry can report earlier work without performing it again.
        private void StageArrivalResults(int day,DailyArrivalUpdates updates)
        {
            if(!state.Batches.TryGetValue(state.Month,out var source))return;
            int due=checked(source.CutoffExclusive+LocalHandoverDays);
            if(day!=due && state.Day!=due)return;
            if(UsesLocalArrivalReports)
            {
                if(UsesEmployment && day==due)StageArrivalContinuity(day,source,updates);
                StageLocalArrivalReports(day,updates,source);
                return; // Daily verification correspondence has its own due dates.
            }

            // Probe only the original tickets in the bounded contact window.
            // Use the prior cut for BOTH delivery and reading. A delivery in
            // updates cannot enter today's decisions, even on a resumed P2.
            ILookup<string,Observation> offers=null;
            for(int m=Math.Max(1,state.Month-ArrivalContactMonths);m<state.Month;m++)
            {
                if(!state.Batches[m].Facts.TryGetValue(ArrivalGroup,out var groups))continue;
                foreach(var group in groups)
                {
                    var ticket=state.FlowPools[group.S("ticket")];
                    string actor=ArrivalAddress(ticket.Id),office="region:"+ticket.Destination;
                    string id=ArrivalMailId(source.Month,office,actor,ArrivalVerification.ResultTopic,ticket.Id);
                    if(!state.SignalPools.TryGetValue(id,out var result) || !IsDailyArrivalStatusMail(result) ||
                        result.BatchId!=source.Id || result.Values.N(DailyStatusSent)!=source.CutoffExclusive ||
                        result.Values.N(DailyStatusDue)!=due)continue;
                    if(day==due)
                    {
                        if(result.Status!="pending")continue;
                        var next=WorldSave.Copy(result);
                        if(next.Id==id && next.Topic==ArrivalVerification.ResultTopic &&
                            next.Source==office && next.Recipient==actor && next.Values.S("group")==group.Basis &&
                            next.Values.S("ticket")==ticket.Id && next.Values.S("region")==ticket.Destination &&
                            day<=ArrivalStatusDeadline(ticket)*30L && VisibleArrivalMail(actor,next))
                            ReachDailyEnvelope(next,day);
                        else next.Status="expired";
                        (updates.Mail??=new List<Observation>()).Add(next);
                        continue;
                    }
                    StageVerifiedArrivalWork(day,updates,ticket,result,ref offers);
                }
            }
        }

        private void StageVerifiedArrivalWork(int day,DailyArrivalUpdates updates,FlowPool ticket,
            Observation result,ref ILookup<string,Observation> offers)
        {
            if(result?.Status!="received" || result.Values.S("response")!="verified")return;
            bool first=result.Values.N(DailyStatusReached)==state.Day;
            // A dated offer can mature after the first verification read. A
            // ticket without a payee gets one diagnostic, not a daily poll.
            if(!first && (!UsesLocalArrivalReports ||
                !state.Accounts.ContainsKey(result.Recipient.Substring("group:".Length))))return;
            offers??=DueArrivalOffers(state,day);
            var due=offers[result.Recipient];
            if(!first && !due.Any())return;
            var receipt=ArrivalVerificationContact.Read(state,ticket.Id,result.Id);
            if(receipt==null)return;
            foreach(var offer in due.OrderBy(n=>n.Id,StringComparer.Ordinal).DefaultIfEmpty())
                AssessArrivalWork(day,updates,receipt,state.Batches[state.Month].Id,offer);
        }

        // Routing selects candidates only. ReadArrivalWork authenticates the
        // actual employer, delivered terms, standing and same-day capacity.
        private static ILookup<string,Observation> DueArrivalOffers(WorldState closed,int day) =>
            closed.Known.Values.Where(n=>n.Topic==AddressedWorkOffer.Topic && n.Status=="received" &&
                day==closed.Day+1 && n.Values.N("work_day")==day &&
                n.Recipient.StartsWith(ArrivalAddressPrefix,StringComparison.Ordinal) &&
                VisibleArrivalMail(n.Recipient,n)).ToLookup(n=>n.Recipient,StringComparer.Ordinal);

        private bool UsesLocalArrivalReports =>
            UsesDailyArrivalReview && (Game.ReadBaseline(options)==Game.QualificationBaseline || UsesEmployment);

        private static bool IsDailyMigrationReport(Observation mail) =>
            mail.Topic=="migration_arrived" && mail.Values.N(DailyStatusSent)>0;

        // Lookup by the real settled route. Two arrivals can share one report.
        private IEnumerable<Observation> LocalArrivalReports(Batch source)
        {
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var id in source.SettledFlows)
            {
                var flow=state.FlowPools[id];
                if(flow.Kind!="migration")continue;
                var key=Key("stat",Number(source.Month),"region:"+flow.Origin,
                    "region:"+flow.Destination,"migration_arrived","");
                if(!seen.Add(key))continue;
                if(!state.SignalPools.TryGetValue(key,out var report) || report.Id!=key ||
                    !IsDailyMigrationReport(report) || report.BatchId!=source.Id ||
                    report.Source!="region:"+flow.Origin || report.Recipient!="region:"+flow.Destination ||
                    report.Values.N(DailyStatusSent)!=source.CutoffExclusive ||
                    report.Values.N(DailyStatusDue)!=source.CutoffExclusive+LocalHandoverDays)
                    throw new InvalidOperationException("Arrival report does not match the settled corridor.");
                yield return report;
            }
        }

        // Read only the destination's delivered reports at the first committed
        // cut after delivery. Neither a pooled receipt nor regional awareness
        // qualifies an individual. Keep this read out of the applicant inbox.
        private void StageLocalArrivalReports(int day,DailyArrivalUpdates updates,Batch source)
        {
            foreach(var mail in LocalArrivalReports(source))
            {
                if(mail.Status=="pending" && mail.Values.N(DailyStatusDue)==day)
                {
                    var next=WorldSave.Copy(mail);
                    ReachDailyEnvelope(next,day);
                    (updates.Mail??=new List<Observation>()).Add(next);
                    continue;
                }
                if(mail.Status!="received" || mail.Values.N(DailyStatusReached)!=state.Day)continue;
                string id=mail.Id;
                foreach(var ticket in mail.Values.Refs)
                {
                    if(!state.FlowPools.TryGetValue(ticket,out var flow) || flow.Kind!="migration" ||
                        mail.Recipient!="region:"+flow.Destination)continue;
                    var host=ArrivalQualificationContact.Read(state,ticket,mail.Recipient,"qualified");
                    if(host.Receipt!=id)continue;
                    var row=new Record();
                    row.Text["ticket"]=ticket;
                    row.Text["region"]=flow.Destination;
                    row.Text["recipient"]=mail.Recipient;
                    row.Text["receipt"]=id;
                    row.Text["reason"]=host.Reason;
                    row.Numbers["read_day"]=state.Day;
                    row.Numbers["day"]=day;
                    if(host.ReportedLower.HasValue)row.Numbers["reported_lower"]=host.ReportedLower.Value;
                    if(host.ReportedUpper.HasValue)row.Numbers["reported_upper"]=host.ReportedUpper.Value;
                    row.Refs.AddRange(new[]{ticket,id});
                    var rows=updates.ArrivalWork??=new SortedDictionary<string,Record>(StringComparer.Ordinal);
                    rows.Add(Key(ArrivalHostRead,ticket),row);
                }
            }
        }

        // This is the committed outcome of considering work, not an assignment,
        // payroll, or public permission. A missing employer or unlinked shift
        // never falls back to the destination's workforce or another inbox.
        private void AssessArrivalWork(int day,DailyArrivalUpdates updates,ArrivalVerificationContact receipt,
            string batchId,Observation offer)
        {
            string business=offer?.Values.S("business_key")??"";
            var cut=DailyStatusPoint(state.Day,ClosedDayReference());
            var outcome=ReadArrivalWork(state,receipt.Ticket,batchId,offer,cut);
            var evidence=outcome.Evidence;
            string key=Key(ArrivalWorkRead,receipt.Ticket,receipt.Verification,business,offer?.Values.S("offer")??"");
            var row=new Record();
            row.Text["ticket"]=receipt.Ticket;
            row.Text["region"]=receipt.Region;
            row.Text["group"]=receipt.Group;
            row.Text["verification"]=receipt.Verification;
            row.Text["receipt"]=receipt.Receipt;
            row.Text["business_key"]=business;
            row.Text["source_mode"]=evidence.SourceMode;
            row.Text["source_reason"]=evidence.SourceReason;
            row.Text["presence_reason"]=evidence.Reason;
            row.Numbers["carried_lower"]=evidence.CarriedLower;
            row.Numbers["carried_upper"]=evidence.CarriedUpper;
            row.Text["work_reason"]=outcome.Reason;
            row.Text["action"]=outcome.Intent?.Action??"wait";
            row.Numbers["read_day"]=state.Day;
            row.Numbers["day"]=day;
            row.Numbers["received_day"]=receipt.ReceivedDay;
            row.Numbers["reported_people"]=receipt.ReportedPeople;
            row.Numbers["present_lower"]=receipt.People;
            row.Numbers["unknown_at_arrival"]=evidence.UnknownAtArrival;
            row.Numbers["addressed_offer"]=offer==null?0:1;
            row.Numbers["application_limit"]=outcome.ApplicationLimit;
            row.Refs.AddRange(new[]{receipt.Ticket,receipt.Verification,receipt.Receipt});
            if(offer!=null)row.Refs.Add(offer.Id);
            if(outcome.Intent!=null)
            {
                if(offer==null || outcome.ApplicationLimit<=0 || outcome.Intent.BusinessKey!=business ||
                    outcome.Intent.ActorAddress!=ArrivalAddress(receipt.Ticket) ||
                    !outcome.Intent.BasisIds.Contains(offer.Id))
                    throw new InvalidOperationException("Unattributed arrival work application.");
                row.Text["intent"]=outcome.Intent.Id;
                row.Numbers["application_hours"]=outcome.Intent.WorkHours;
                row.Refs.AddRange(outcome.Intent.BasisIds.Except(row.Refs,StringComparer.Ordinal));
            }
            var reads=updates.ArrivalWork??=new SortedDictionary<string,Record>(StringComparer.Ordinal);
            if(!reads.ContainsKey(key))reads.Add(key,row);
        }

        // Retain current decisions with the existing scoped queue. Strip them
        // from department inputs. Closing moves them once into the audit only.
        private static bool ArrivalWorkKey(string key) =>
            key.StartsWith(AddressedWorkOffer.Topic+"/",StringComparison.Ordinal) ||
            key.StartsWith("employment_trial/",StringComparison.Ordinal) ||
            key.StartsWith(ArrivalWorkRead+"/",StringComparison.Ordinal) ||
            key.StartsWith(ArrivalHostRead+"/",StringComparison.Ordinal) ||
            key.StartsWith(ArrivalShiftSlice+"/",StringComparison.Ordinal) ||
            key.StartsWith(PerformedArrivalCheck+"/",StringComparison.Ordinal) ||
            key.StartsWith(QualificationChecked+"/",StringComparison.Ordinal);

        private static void RemoveArrivalWorkReads(DomainState office)
        {
            foreach(var key in office.Rows.Keys.Where(ArrivalWorkKey).ToArray())office.Rows.Remove(key);
        }

        private static void ArchiveArrivalWorkReads(DomainState closed,Batch batch)
        {
            foreach(var pair in closed.Rows.Where(e=>ArrivalWorkKey(e.Key)))
            {
                string topic=pair.Key.Substring(0,pair.Key.IndexOf('/'));
                if(!batch.Facts.TryGetValue(topic,out var facts))
                    batch.Facts.Add(topic,facts=new List<Fact>());
                var row=WorldSave.Copy(pair.Value);
                facts.Add(new Fact { Topic=topic,Subject=row.S("region"),Basis=pair.Key,
                    Numbers=row.Numbers,Text=row.Text,Refs=row.Refs });
            }
        }
    }
}
