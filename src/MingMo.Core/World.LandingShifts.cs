using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static IEnumerable<KeyValuePair<string,Record>> WaitingHere(DomainState frame,Record work,long dawn) =>
            WithPrefix(frame,WaitingLine).Where(p=>p.Value.S("site")==work.S("site") &&
                p.Value.N("observed_at")<=dawn && p.Value.N("waiting")>0 &&
                (work.S("undertaking")!="send_relief" || p.Value.S("origin")==work.S("origin")))
                .OrderBy(p=>p.Value.N("observed_at")).ThenBy(p=>p.Key,StringComparer.Ordinal);

        private void PlanLandingWork(int day,WorldState closed,DomainState plan)
        {
            if(atlas==null)return;
            var prior=closed.Domains[DayFrame];
            var away=new HashSet<string>(StringComparer.Ordinal);
            foreach(var pair in WithPrefix(prior,Outstation))
            {
                var last=pair.Value;
                if(last.S("phase")=="home")continue;
                for(int i=0;i<last.N("hands");i++)
                    if(!away.Add(last.S("member/"+Number(i))))throw new InvalidOperationException("Duplicate traveller");
                ContinueRelief(day,plan,pair.Key,last);
                // Retain the meal at its physical cut. A return or a new
                // departure at close changes tomorrow's membership only.
                var trip = plan.Rows[pair.Key];
                var home = plan.Rows["local/"+last.S("origin")];
                if (home.N("ration_away") != 0)
                    throw new InvalidOperationException("More than one active outstation for a home");
                home.Numbers["ration_away"] = last.N("hands");
                home.Numbers["ration_away_need"] = trip.N("need_parts_today");
                home.Numbers["ration_away_served"] = trip.N("served_parts_today");
            }
            foreach(var pair in WithPrefix(prior,WorkOffer))
            {
                var job=pair.Value;
                string home=job.S("employer");
                var local=plan.Rows["local/"+home];
                var shift=EnvironmentRules.CloneRecord(job);
                plan.Rows.Add(WorkShift+home,shift);
                shift.Numbers["day"]=day;
                shift.Numbers["offered"]=job.N("hands");
                shift.Numbers["hands"]=0;
                shift.Numbers["committed"]=0;
                long limit=HouseholdShifts.Left(local);
                bool travel=job.S("undertaking")=="send_relief";
                long demand=travel?job.N("waiting")+job.N("expected_units"):WaitingHere(plan,job,CloseAt(day-1)).Sum(p=>p.Value.N("waiting"));
                if(demand<=0 || limit<=0 || travel && IsClosed(job.S("service"),CloseAt(day-1)))
                {
                    shift.Text["result"]=demand==0?"counter_cleared":limit<=0?"no_free_worker":"entry_closed";
                    continue;
                }
                for(int i=1;i<=job.N("hands") && shift.N("hands")<Math.Min(limit,demand);i++)
                {
                    var person=Participant(plan,home,"household",job.N("slot/"+Number(i),i),day);
                    if(away.Contains(person.S("seat")))continue;
                    var actor=Outlook(person,local,day,8);
                    long wage=job.N("rate/"+Number(i));
                    long homeValue=1+Math.Min(2,local.N("window_gap"));
                    long cost=travel?job.N("billable_periods"):0;
                    var accept=OptionFor("join",travel?"accompany":"unload",job.S("manager"),
                        travel?job.S("region"):home,wage+1+Math.Min(person.N("helped"),2),0,cost,8);
                    var stay=OptionFor("stay","home_work",home,home,homeValue,0,0,8,1);
                    var choice=LocalChoice.Select(actor,day,home,"household_livelihood",new[]{stay,accept});
                    choice.Numbers["offered_wage"]=wage;
                    plan.Rows.Add(Recruitment+person.S("seat"),choice);
                    if(choice.S("choice")!="join")continue;
                    long n=shift.N("hands");
                    shift.Text["member/"+Number(n)]=person.S("seat");
                    shift.Text["intent/"+Number(n)]=choice.S("intent");
                    shift.Numbers["wage/"+Number(n)]=wage;
                    Add(shift,"hands",1);
                    Add(shift,"committed",wage);
                    away.Add(person.S("seat"));
                }
                if(shift.N("hands")==0)
                {
                    shift.Text["result"]="declined";
                    continue;
                }
                Add(local,"initiative_workers",shift.N("hands"));
                long run=WorkLength-FarmLost(home,day,WorkClose);
                shift.Numbers["seconds_per_worker"]=run;
                shift.Numbers["work_seconds"]=checked(shift.N("hands")*run);
                shift.Text["result"]=run==0?"stopped":travel?"prepared":"worked";
            }
        }

        private long ServeQueue(DomainState frame,int day,Record work,long capacity,string channel)
        {
            if(capacity==0)return 0;
            long left=capacity,before=work.N("handled_today");
            foreach(var p in WaitingHere(frame,work,CloseAt(day-1)))
            {
                var r=p.Value;
                long duration=HandlingCost.Seconds(r.S("kind"));
                long helped=Math.Min(r.N("waiting"),left/duration);
                if(helped==0)continue;
                Add(r,"waiting",-helped);
                Add(r,channel,helped);
                Add(r,"served_today",helped);
                r.Text["assisted_by"]=work.S("manager");
                if(r.N("waiting")==0)
                {
                    r.Numbers["released_at"]=CloseAt(day);
                    ObserveGrainRelease(day,frame,work,r);
                }
                var desk=frame.Rows[StationBook+r.S("region")];
                Add(desk,"unserved",-helped);
                Add(desk,channel,helped);
                left-=checked(helped*duration);
                Add(work,"handled_today",helped);
                if(left==0)break;
            }
            Add(work,"handling_work_today",capacity-left);
            return work.N("handled_today")-before;
        }

        private void CloseLandingWork(int day,DomainState frame)
        {
            if(atlas==null)return;
            foreach(var p in WithPrefix(frame,WorkShift).ToArray())
            {
                var shift=p.Value;
                string home=shift.S("employer");
                var holder=state.Accounts[home];
                long seconds=shift.N("seconds_per_worker");
                bool travel=shift.S("undertaking")=="send_relief";
                RememberInterview(frame,shift,day);
                long wage=seconds>0?shift.N("committed"):0;
                if(wage>shift.N("escrow"))throw new InvalidOperationException("Missing wage reserve");
                long pack=travel && wage>0?PackFor(shift,home,CloseAt(day),shift.N("hands")):0;
                if(pack>shift.N("pack"))throw new InvalidOperationException("Missing travel stock");
                shift.Numbers["released_cash"]=shift.N("escrow")-wage;
                shift.Numbers["released_grain"]=shift.N("pack")-pack;
                holder.Silver=checked(holder.Silver+shift.N("released_cash"));
                holder.Grain=checked(holder.Grain+shift.N("released_grain"));
                for(int i=0;i<shift.N("hands");i++)
                {
                    var person=frame.Rows[shift.S("member/"+Number(i))];
                    long helped=travel?0:ServeQueue(frame,day,shift,HandlingCost.Effective(person,seconds),"hired");
                    Add(shift,"helped",helped);
                    long pay=travel || seconds==0?0:shift.N("wage/"+Number(i));
                    shift.Numbers["served/"+Number(i)]=helped;
                    Worked(person,day,pay,seconds,helped,travel);
                    Add(shift,"paid",pay);
                }
                if(!travel || wage==0)
                {
                    if(!travel && shift.N("hands")>0)ReceiveService(frame,shift,CloseAt(day),false);
                    if(wage!=shift.N("paid"))throw new InvalidOperationException("Unassigned shift wage");
                    continue;
                }
                var crew=EnvironmentRules.CloneRecord(shift);
                crew.Text["phase"]="outbound";
                crew.Numbers["started_at"]=CloseAt(day);
                crew.Numbers["stock"]=pack;
                crew.Numbers["packed"]=pack;
                crew.Numbers["held"]=wage;
                crew.Numbers["places"]=checked(pack+crew.N("hands"));
                frame.Rows[Outstation+crew.S("service")]=crew;
            }
        }
    }
}
