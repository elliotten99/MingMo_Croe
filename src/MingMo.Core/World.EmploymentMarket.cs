using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool UsesEmployment => Game.IsEmploymentBaseline(options);
        private static long UntaggedCapital(Account holder)
        {
            long claims=holder.Numbers.Where(p=>p.Key.StartsWith(CottonIncome,StringComparison.Ordinal) ||
                p.Key.StartsWith(GeneralIncome,StringComparison.Ordinal)).Sum(p=>p.Value);
            return Math.Max(0,holder.Silver-holder.WorkingCapital-claims);
        }

        private void ShowOperatingCash(WorldState source,MonthInput input)
        {
            foreach(string site in opening.Regions.Keys)
            {
                var view=input.Accounts[site];
                view.Numbers["own_wage_capital"]=UntaggedCapital(source.Accounts[site]);
                view.Numbers["due_cash_reserve"]=DueCash(source,site,input.Month);
            }
        }

        private const string TrialOffer="regional_trial_invitation";
        private const string TrialReply="regional_trial_application";

        private static bool IsTrialMail(Observation o) => o.Topic==TrialOffer || o.Topic==TrialReply;

        // A local producer can repeat its own posted terms when an arrival has
        // made contact. No wage right, tools, cash or place is transferred here.
        private void StageTrialContact(int day,DailyArrivalUpdates changes)
        {
            int month=BusinessMonthForDay(day);
            int workDay=checked(month*30);
            if(TrialPolicyLimit<=0 || state.Month==0)return;
            int phase=day-30*state.Month;
            if(phase<2 || phase>29)return;
            void Send(Observation mail)=>(changes.Mail??=new List<Observation>()).Add(mail);
            // Use the existing, bounded arrival window, not the entire population.
            for(int m=Math.Max(1,month-ArrivalContactMonths);m<=state.Month;m++)
            {
                if(!state.Batches[m].Facts.TryGetValue(ArrivalGroup,out var arrivals))continue;
                foreach(var a in arrivals)
                {
                    string ticket=a.S("ticket"), site=a.Subject;
                    if(!state.SignalPools.TryGetValue(ShiftMailId(WageWorkDecision.OfferTopic,site,month),out var posting))continue;
                    if(PrivateEmployment.VariableWages(options) && PostedShift(site,month,day)==null)continue;
                    string actor=ArrivalAddress(ticket), producer="region:"+site;
                    string id=Key(TrialOffer,posting.Id,ticket);
                    string response=Key(TrialReply,posting.Id,ticket);
                    if(!state.SignalPools.TryGetValue(id,out var offer))
                    {
                        if(day+3>=workDay || posting.Source!=producer || posting.Values.N("hours")<=0 ||
                           posting.Values.N("unit_wage")<=0 || posting.Values.N("valid_until")!=workDay)continue;
                        string key=Key(actor,ArrivalVerification.ResultTopic,producer,ticket);
                        if(!state.Known.TryGetValue(key,out var receipt))continue;
                        var contact=ArrivalVerificationContact.Read(state,ticket,receipt.Id);
                        if(contact==null || contact.People<=0 || contact.ThroughMonth<month)continue;
                        var values=new Record { Text={["ticket"]=ticket,["region"]=site,["verification"]=receipt.Id,
                            ["task"]=WageTask,["business_key"]=posting.Values.S("business_key"),
                            ["observation_key"]=posting.Values.S("business_key"),["unit"]="spinning_period",
                            ["posting"]=posting.Id}, Numbers={["trial_places"]=Math.Min(TrialPolicyLimit,posting.Values.N("hours")),
                            ["unit_wage"]=posting.Values.N("unit_wage"),["work_day"]=workDay,
                            [DailyStatusSent]=day,[DailyStatusDue]=day+LocalHandoverDays},
                            Refs={posting.Id,receipt.Id,ticket} };
                        Send(new Observation{Id=id,Source=producer,Recipient=actor,Topic=TrialOffer,Values=values,
                            Status="pending",BatchId=DailyStatusCommit(day),SourceMonth=month,DueMonth=month});
                        continue;
                    }
                    state.SignalPools.TryGetValue(response,out var reply);
                    var pending=reply??offer;
                    if(pending.Status=="pending" && pending.Values.N(DailyStatusDue)<=day)
                    {
                        var next=WorldSave.Copy(pending);
                        if(day<workDay)ReachDailyEnvelope(next,day);
                        else next.Status="expired";
                        Send(next);
                        continue;
                    }
                    if(reply!=null || offer.Status!="received" || offer.Values.N(DailyStatusReached)!=state.Day ||
                       day+1>=workDay || !VisibleArrivalMail(actor,offer))continue;
                    var verified=ArrivalVerificationContact.Read(state,ticket,offer.Values.S("verification"));
                    if(verified==null || verified.People<=0)continue;
                    var row=ProposeTrialShare(verified,offer,workDay,day);
                    var rows=changes.ArrivalWork??=new SortedDictionary<string,Record>(StringComparer.Ordinal);
                    rows.Add("employment_trial/"+id,row);
                    if(row.S("choice")!="trial")continue;
                    var answer=new Record{Text={["notice"]=id,["ticket"]=ticket,["region"]=site,
                        ["business_key"]=offer.Values.S("business_key"),["observation_key"]=id},
                        Numbers={["work_day"]=workDay,["people"]=row.N("people"),[DailyStatusSent]=day,
                            [DailyStatusDue]=day+LocalHandoverDays},Refs={id,row.S("shift_basis")}};
                    if(PrivateEmployment.VariableWages(options))answer.Numbers["unit_wage"]=offer.Values.N("unit_wage");
                    Send(new Observation { Id=response,Topic=TrialReply,Source=actor,Recipient=producer,
                        Status="pending",SourceMonth=month,DueMonth=month,BatchId=DailyStatusCommit(day),Values=answer });
                }
            }
        }

        // One entry-level period, paid by the piece. The volunteer is drawn
        // from this ticket, then matched at execution to the single task pool.
        // No experience or entitlement to a later job is implied.
        private Record ProposeTrialShare(ArrivalVerificationContact contact,Observation offer,int workDay,int day)
        {
            string ticket=contact.Ticket;
            long volunteers=Math.Min(contact.ReportedPeople,offer.Values.N("trial_places"));
            var row=new Record {Text={["ticket"]=ticket,["region"]=contact.Region,["notice"]=offer.Id,
                ["task"]=WageTask,["shift_basis"]=Key("trial-window",ticket,Number(workDay)),
                ["unit"]="spinning_period",["choice"]="trial"},
                Numbers={["day"]=workDay,["read_day"]=state.Day,["choice_day"]=day,["people"]=volunteers,
                    ["task_capable"]=volunteers,["free"]=volunteers,
                    ["care"]=0,["public_duty"]=0,["committed"]=0,["travel"]=0},
                Refs={offer.Id,contact.Receipt,contact.Verification}};
            if(PrivateEmployment.VariableWages(options))row.Numbers["unit_wage"]=offer.Values.N("unit_wage");
            // Only an explicitly local, unencumbered application is supported.
            // A conflicting, identified booking blocks a speculative trial.
            foreach(var r in state.Domains["public"].Rows.Values.Where(r=>r.S("ticket")==ticket &&
                r.N("shift_day")==workDay))
            {
                if(r.N("care_hours")>0)row.Numbers["care"]=volunteers;
                if(r.N("public_duty_hours")>0)row.Numbers["public_duty"]=volunteers;
                if(r.N("committed_hours")>0 || r.N("shift_held_hours")>0)row.Numbers["committed"]=volunteers;
            }
            var costs=new Record {Numbers={["care_blocked"]=row.N("care")}};
            long? floor=ProductionChoices.WorkerFloor(costs);
            long prior=PrivateEmployment.VariableWages(options)?TicketWageReference(row):0;
            if(!floor.HasValue || Math.Max(prior,floor.Value)>offer.Values.N("unit_wage") ||
               row.N("public_duty")>0 || row.N("committed")>0)row.Text["choice"]="refused";
            EmploymentEntry.ReviewTrial(state,offer,row,contact.ReportedPeople);
            return row;
        }

        private void ChooseEmployment(WageReservation job,MonthInput input,Account view,WorldState previousClose)
        {
            string site=job.Region;
            var applicants=new List<(string rank, Record share, long limit)>();
            // Competing volunteers are alternatives for a place in the same
            // period pool, never extra workers on top of a regional count.
            if(job.WorkedUnits>0)
                applicants.Add((WorldSave.Digest(input.Seed,job.Offer.Basis,WageHolder(site)),null,job.WorkedUnits));
            long trial=job.Labor?.N("trial_workers")??0;
            if(trial>0 && job.NonfarmWorkers>0 && TrialPolicyLimit>0)
            {
                // A V5 cutoff has already posted today's household ration.
                // Ticket presence must be proved against the last CLOSED day.
                // Deduct today's additional exits once at execution.
                var closed=previousClose??state;
                foreach(var row in closed.Domains["public"].Rows.Where(p=>p.Key.StartsWith("employment_trial/",StringComparison.Ordinal)))
                {
                    string ticket=row.Value.S("ticket"),notice=row.Value.S("notice");
                    if(row.Value.S("region")!=site || row.Value.N("day")!=input.Day ||
                       !closed.SignalPools.TryGetValue(notice,out var terms) ||
                       terms.Values.S("business_key")!=job.Offer.Basis ||
                       terms.Values.N("unit_wage")!=job.Offer.N("unit_wage") ||
                       !closed.SignalPools.TryGetValue(Key(TrialReply,terms.Values.S("posting"),ticket),out var reply) ||
                       reply.Status!="received" || reply.Source!=ArrivalAddress(ticket) || reply.Recipient!="region:"+site ||
                       reply.Values.S("notice")!=notice || reply.Values.N(DailyStatusReached)>=input.Day)continue;
                    if(PrivateEmployment.VariableWages(options) &&
                       (terms.Values.S("posting")!=ShiftMailId(WageWorkDecision.OfferTopic,site,job.Month) ||
                        !TrialReplyDelivered(closed,terms.Values,row.Value)))continue;
                    var share=EmploymentEntry.Project(closed,ticket,notice,input.Day);
                    var prior=closed.Accounts[site];
                    long deaths=checked(view.Deaths-prior.Deaths);
                    long departures=checked(view.MigrationOut-prior.MigrationOut);
                    if(deaths<0 || departures<0)throw new InvalidOperationException("Reversed natural exit count");
                    long losses=checked(deaths+departures);
                    if(share.N("people")<=losses)continue;
                    share.Numbers["people"]-=losses;
                    // Ticket ids include receipt hashes. Neither persistence options
                    // nor a new build may reroll an otherwise identical bid.
                    var journey=closed.FlowPools[ticket];
                    applicants.Add((WorldSave.Digest(input.Seed,job.Offer.Basis,
                        journey.Origin,journey.Destination,journey.StartMonth,journey.SettledMonth,
                        journey.Purpose,journey.Route),share,share.N("people")));
                }
            }
            long conditional=Math.Min(job.NonfarmWorkers,Math.Max(trial,job.WorkedUnits));
            long eligible=applicants.Count==0?0:Math.Min(conditional,
                applicants.Max(a=>a.limit));
            job.Choice=ProductionChoices.Project(input,job.Offer,eligible,conditional);
            if(PrivateEmployment.VariableWages(options))RecordSpinningOrder(job);
            job.Choice.Numbers["candidate_groups"]=applicants.Count;
            job.Choice.Numbers["arrival_candidates"]=applicants.Count(a=>a.share!=null);
            job.WorkedUnits=job.Choice.N("hire_units");
            if(job.WorkedUnits>0)
            {
                // Equal terms use a seeded tie-break independent of iteration order.
                var winner=applicants.Where(a=>a.limit>=job.WorkedUnits)
                    .OrderBy(a=>a.rank,StringComparer.Ordinal).First();
                job.Share=winner.share;
                job.Choice.Text["selection"]=winner.rank;
                job.Choice.Text["winner"]=job.Share==null?"worker_group":"arrival";
            }
            job.FundedUnworkedHours=Math.Min(job.OfferedUnits,Math.Min(job.AvailableFiber,job.UsableFrames))-job.WorkedUnits;
            view.NonfarmWorkers-=conditional;
        }

        private void PayTrial(WorldState draft,WageReservation job,Fact paid,List<Fact> journal)
        {
            int day=checked(job.Month*30);
            var share=job.Share;
            var agreement=new Fact { Topic="employment_agreement",Subject=job.Region,
                Basis=Key("trial-agreement",job.Offer.Basis,share.S("share_key")),
                Text={["payer"]=job.Region,["task"]=WageTask,["pay_basis"]="piece",["ticket"]=share.S("ticket"),
                    ["share_key"]=share.S("share_key"),["notice"]=share.S("notice"),["unit"]="spinning_period"},
                Numbers={["people"]=job.WorkedUnits,["day"]=day,["unit_wage"]=job.UnitWage},Refs={job.Offer.Basis} };
            agreement.Refs.AddRange(share.Refs);
            string id=BindBeneficiary(draft,agreement,share);
            agreement.Text["recipient"]=id;
            var wallet=draft.Accounts[id];
            wallet.Numbers["paid_migration_out"]=draft.Accounts[job.Region].MigrationOut;
            wallet.Numbers["paid_deaths"]=draft.Accounts[job.Region].Deaths;
            paid.Topic="employment_earned";
            paid.Text["worker_group"]="arrival_trial";
            paid.Refs.Add(share.S("notice"));
            paid.Basis=agreement.Basis;
            paid.Text["recipient"]=id;
            paid.Text["pay_basis"]="piece";
            var payment=PostInstallment(draft,paid,1,day,job.PaidSilver,job.PaidSilver);
            payment.Text["knowledge"]="received_in_person";
            payment.Text["ticket"]=share.S("ticket");
            payment.Refs.Add(share.S("notice"));
            wallet.Text["received_in_person"]=payment.Basis;
            job.Agreement=agreement;
            journal.Add(paid);
            journal.Add(payment);
        }
    }
}
