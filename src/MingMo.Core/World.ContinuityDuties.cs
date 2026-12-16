using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // One prepaid grain/silver pair covers thirty accepted person-shifts.
        // SettleProvision pays the supplier once. These non-transferable days
        // do not credit grain or silver a second time at issue or at expiry.
        private const string DutyLine="duty/";
        private const int DutyOpen=8*3600,DutyClose=16*3600;
        private readonly List<Record> dutyStops=new List<Record>();

        // Optional synthetic counterfactual. A broken shift is not certified,
        // even if supply resumes later that day. Earliest cause wins once.
        private void OpenDutyCalendar()
        {
            const string prefix="v5/duty_stop/";
            foreach(var p in options.Parameters.Where(x=>x.Key.StartsWith(prefix,StringComparison.Ordinal)))
            {
                var r=p.Value;
                if(p.Key.Length==prefix.Length || r==null || r.Text.Count!=3 || r.Numbers.Count!=2 ||
                   r.Refs.Count!=0 || !opening.Regions.ContainsKey(r.S("region")) ||
                   !opening.Regions.ContainsKey(r.S("target")) || r.N("from",-1)<0 ||
                   r.N("until")<=r.N("from") || r.N("until")>CloseAt(int.MaxValue) ||
                   r.S("cause")!="supply" && r.S("cause")!="absence")
                    throw new ArgumentException("Invalid service interruption "+p.Key);
                dutyStops.Add(r);
            }
        }

        private static Record BeginDuty(ServiceAccount term)
        {
            long months=term.ThroughMonth-term.FirstWorkMonth+1L;
            long funded=Math.Min(term.FundedGrain,term.FundedSilver);
            var row=new Record {
                Text={["region"]=term.Region,["target"]=term.Target,["state"]="funded"},
                Numbers={["first_day"]=30L*(term.FirstWorkMonth-1)+1,["last_day"]=30L*term.ThroughMonth,
                    ["roster"]=1+(funded-1)/months,["supply_days"]=checked(funded*30)},
                Refs={term.Id}
            };
            if(term.TransitPool!="")row.Refs.Add(term.TransitPool);
            else
            {
                row.Numbers["arrived_day"]=30L*term.StartMonth;
                row.Numbers["arrived_at"]=CloseAt(row.N("arrived_day"));
            }
            return row;
        }

        private static string[] DutyPath(Record row) => Enumerable.Range(0,(int)row.N("return_legs"))
            .Select(i=>row.S("return_edge/"+Number(i))).ToArray();

        // Returnees share the same corridor balances as existing journeys,
        // freight, construction, trade and remittances. A leg releases its
        // places only after its travel interval has actually completed.
        private void PlanDutyReturns(int day,WorldState closed,DomainState plan,SortedDictionary<string,long> room)
        {
            long start=CloseAt(day-1);
            foreach(var ticket in WithPrefix(closed.Domains[DayFrame],DutyLine))
            {
                var old=ticket.Value;
                long people=old.N("returning");
                if(people==0 || old.N("home_at")>0 || old.N("arrived_day")==0)continue;
                var r=EnvironmentRules.CloneRecord(old);
                plan.Rows.Add(ticket.Key,r);
                if(r.N("return_at")==0)
                {
                    var routes=new Economy.Roads(opening.Routes.Values
                        .Where(e=>CanHireFrom(e,r.S("target"),room,start,people))
                        .Select(e=>(e.Id,e.Origin,e.Destination,e.TravelDays)));
                    var path=routes.Find(r.S("target"),r.S("region"));
                    if(path==null)
                    {
                        DeniedCarrier(plan,room,r.S("target")+">"+r.S("region"),start,people);
                        continue;
                    }
                    if(SectionRoom(room,path.Edges)<people)
                    {
                        if(path.Edges.Length>0)RecordPassage(plan,path.Edges[0],r.S("target"),"denied",people);
                        continue;
                    }
                    r.Numbers["return_at"]=start;
                    r.Numbers["return_legs"]=path.Edges.Length;
                    for(int i=0;i<path.Edges.Length;i++)
                    {
                        string edge=path.Edges[i];
                        r.Text["return_edge/"+Number(i)]=edge;
                        if(atlas!=null && i>0)continue;
                        DebitCorridor(room,edge,people);
                        Add(plan.Row(DailyRoad+edge),"new_load",people);
                    }
                }
                var legs=DutyPath(r);
                var pos=TravelToday(plan,day,legs,r.N("return_at"),r.N("return_stopped"),"people",people,r);
                foreach(string edge in atlas==null?legs.Skip(pos.Leg):legs.Take(pos.Remaining>0?1:0))Add(plan.Row(DailyRoad+edge),"load",people);
                r.Numbers["return_stopped"]=pos.Lost;
                r.Numbers["return_remaining"]=pos.Remaining;
                if(pos.Remaining==0)r.Numbers["home_at"]=pos.Arrival;
            }
        }

        private void PlanDutyDay(int day,WorldState closed,DomainState plan)
        {
            var previous=closed.Domains[DayFrame];
            foreach(string id in opening.Regions.Keys)
            {
                var local=plan.Rows["local/"+id];
                local.Numbers["service_today"]=0;
                local.Numbers["service_days"]=day%30==1?0:previous.Rows["local/"+id].N("service_days");
            }
            foreach(var ticket in WithPrefix(previous,DutyLine).OrderBy(x=>x.Value.N("last_day")))
            {
                var old=ticket.Value;
                bool finished=old.N("home_at")>0 ||
                    old.N("last_day")<day && old.N("returning")==0 && old.N("arrived_day")!=0;
                if(finished && day%30==1)continue;
                if(!plan.Rows.TryGetValue(ticket.Key,out var r))
                    plan.Rows.Add(ticket.Key,r=EnvironmentRules.CloneRecord(old));
                var term=closed.ServiceAccounts[r.Refs[0]];
                var local=plan.Rows["local/"+term.Region];
                long free=local.N("house_work_cap")-local.N("canal_today")-local.N("public_today")-local.N("service_today");
                if(free<0)throw new InvalidOperationException("Public work exceeds the available shifts");
                bool remote=term.TransitPool!="";
                if(day==term.StartMonth*30L+1 || !remote && day<=r.N("last_day"))
                    r.Numbers["enrolled"]=Math.Max(r.N("retained_from_prior"),Math.Min(r.N("roster"),free));
                long due=day>=r.N("first_day") && day<=r.N("last_day")?r.N("roster"):0;
                long present=day>r.N("last_day")?r.N("returning"):r.N("enrolled");
                long held=finished?0:Math.Min(free,present);
                long worked=0,travel=0,shortage=0,absence=0;
                r.Numbers.Remove("stop_at");
                r.Text.Remove("stop_cause");
                if(!finished && old.N("arrived_day")==0)
                {
                    travel=due;
                    r.Text["state"]="outbound";
                }
                else if(due>0)
                {
                    long start=CloseAt(day-1)+DutyOpen;
                    long stop=CloseAt(day-1)+DutyClose;
                    foreach(var s in dutyStops)
                        if(s.S("region")==term.Region && s.S("target")==term.Target &&
                           s.N("from")<stop && s.N("until")>start)
                        {
                            stop=Math.Max(start,s.N("from"));
                            r.Numbers["stop_at"]=stop;
                            r.Text["stop_cause"]=s.S("cause");
                        }
                    long available=Math.Min(held,r.N("supply_days"));
                    if(r.S("stop_cause")=="supply")shortage=held;
                    else if(r.S("stop_cause")=="absence")absence=held;
                    else
                    {
                        worked=available;
                        shortage=held-available;
                    }
                    absence+=due-held;
                    if(!remote && (stop==start || available==0))held=0;
                    r.Text["state"]=worked==due?"served":worked>0?"partial":shortage>0?"short_supply":"absent";
                }
                else if(day>r.N("last_day"))
                    r.Text["state"]=r.N("returning")==0?"released":r.N("home_at")>0?"home":
                        r.N("return_at")>0?"returning":"await_return";
                r.Numbers["day"]=day;
                r.Numbers["held_today"]=held;
                r.Numbers["due_today"]=due;
                r.Numbers["worked_today"]=worked;
                void Tally(string name,long n)
                {
                    Add(r,name+"_days",n);
                    r.Numbers["month_"+name]=checked((day%30==1?0:old.N("month_"+name))+n);
                }
                Tally("held",held);
                Tally("due",due);
                Tally("worked",worked);
                Tally("unfilled",due-worked);
                Tally("travel",travel);
                Tally("supply_gap",shortage);
                Tally("absence",absence);
                Add(r,"supply_days",-worked);
                Add(local,"service_today",held);
                Add(local,"service_days",held);
                Add(local,"service_worked_today",worked);
                Add(local,"service_unfilled_today",due-worked);
            }
        }

        private void ScheduleDutyDay(int day,DomainState plan,Action<int,int,string,Action> at)
        {
            if(!WithPrefix(plan,DutyLine).Any() && !WithPrefix(state.Domains[DayFrame],DutyLine).Any())return;
            at(DutyClose,6,"service/shifts",()=>
            {
                foreach(string id in opening.Regions.Keys)
                {
                    var account=state.Accounts[id];
                    var local=plan.Rows["local/"+id];
                    account.Numbers["service_shift_day"]=day;
                    account.Numbers["service_worked_today"]=local.N("service_worked_today");
                    account.Numbers["service_unfilled_today"]=local.N("service_unfilled_today");
                }
            });
        }

        // Only this handover can open tomorrow's attendance. The day's P1
        // cannot use the freight receipt it is still proposing to deliver.
        private void DeliverDutyDay(int day,DomainState frame)
        {
            if(day%30==0)
                foreach(var provision in state.Batches[day/30].Provisions)
                {
                    var term=state.ServiceAccounts[provision.Id];
                    var newTerm=BeginDuty(term);
                    frame.Rows.Add(DutyLine+term.Id,newTerm);
                    if(term.RenewalOf!="")
                    {
                        var old=frame.Rows[DutyLine+term.RenewalOf];
                        long transfer=Math.Min(old.N("enrolled"),newTerm.N("roster"));
                        old.Numbers["retained"]=transfer;
                        newTerm.Numbers["retained_from_prior"]=transfer;
                        newTerm.Refs.Add(term.RenewalOf);
                        var proof=DutyReceipt(state.ServiceAccounts[term.RenewalOf],term.StartMonth);
                        if(proof==null)throw new InvalidOperationException("Renewal lacks the prior arrival receipt");
                        newTerm.Refs.Add(proof.Id);
                    }
                }
            foreach(var ticket in WithPrefix(frame,DutyLine))
            {
                var r=ticket.Value;
                var term=state.ServiceAccounts[r.Refs[0]];
                if(r.N("arrived_day")==0 && term.ArrivedMonth>0)
                {
                    var receipt=frame.Rows[FreightLine+term.TransitPool];
                    if(receipt.N("arrived_day")!=day || receipt.S("state")!="settled")
                        throw new InvalidOperationException("Missing service handover");
                    r.Numbers["arrived_day"]=day;
                    r.Numbers["arrived_at"]=receipt.N("arrived_at");
                    r.Text["state"]="arrived";
                }
                if(day!=r.N("last_day"))continue;
                r.Numbers["returning"]=term.TransitPool==""?0:r.N("enrolled")-r.N("retained");
                r.Text["state"]=r.N("returning")==0?"released":"await_return";
            }
        }

        private void ReadDutyTime(DomainState view)
        {
            foreach(var ticket in WithPrefix(LatestClose.Domains[DayFrame],DutyLine))
            {
                var old=ticket.Value;
                string id=old.Refs[0];
                var row=view.Row("service/"+id);
                row.Text["region"]=old.S("region");
                row.Text["target"]=old.S("target");
                row.Text["state"]=old.S("state");
                row.Refs.AddRange(old.Refs);
                Record current=old;
                if(secondInDay>0 && reservedDay.Rows.TryGetValue(ticket.Key,out var proposed))current=proposed;
                var posted=secondInDay>=DutyClose?current:old;
                foreach(string key in new[]{"roster","arrived_day","arrived_at","supply_days","worked_days","unfilled_days",
                    "held_days","travel_days","supply_gap_days","absence_days","due_days"})
                    row.Numbers[key]=posted.N(key);
                if(old.N("home_at")==0 && current.N("return_at")>0)
                {
                    var leg=Position(DutyPath(current),current.N("return_at"),ElapsedSeconds,ClockTicket(current));
                    DescribePassage(view.Row("route/duty_return/"+id),leg);
                    row.Text["state"]=leg.Remaining>0?"returning":"home";
                    if(leg.Remaining==0)row.Numbers["home_at"]=leg.Arrival;
                }
                else if(old.N("home_at")>0)row.Numbers["home_at"]=old.N("home_at");
                else if(old.N("arrived_day")==0)
                {
                    var pool=state.FlowPools[state.ServiceAccounts[id].TransitPool];
                    var pos=Position(pool.Route,CloseAt(pool.StartMonth*30L),ElapsedSeconds,ClockTicket(LatestClose.Domains[DayFrame].Rows[FreightLine+pool.Id]));
                    row.Text["state"]=pos.Remaining==0?"await_handover":"outbound";
                }
                else if(current!=old && secondInDay>=DutyOpen && current.N("due_today")>0)
                {
                    long start=CloseAt(Day)+DutyOpen;
                    long end=Math.Min(ElapsedSeconds,CloseAt(Day)+DutyClose);
                    bool empty=old.N("supply_days")==0 || current.N("held_today")==0;
                    long stop=empty?start:current.N("stop_at",long.MaxValue);
                    bool stopped=stop<=end;
                    row.Numbers["started"]=start;
                    row.Numbers["held_today"]=current.N("held_today");
                    row.Numbers["elapsed"]=Math.Min(end,stop)-start;
                    row.Numbers["stopped"]=Math.Max(0,end-stop);
                    row.Numbers["remaining"]=DutyClose-DutyOpen-row.N("elapsed");
                    if(stopped)row.Text["cause"]=current.S("stop_cause",old.N("supply_days")==0?"supply":"absence");
                    row.Text["state"]=secondInDay>=DutyClose?current.S("state"):
                        stopped?"stopped":"active";
                }
            }
        }

        private void ValidateDutyDay(DomainState frame)
        {
            var holds=new Dictionary<string,long>(StringComparer.Ordinal);
            foreach(var ticket in WithPrefix(frame,DutyLine))
            {
                var r=ticket.Value;
                if(r.Refs.Count==0 || ticket.Key!=DutyLine+r.Refs[0] ||
                   !state.ServiceAccounts.TryGetValue(r.Refs[0],out var term) ||
                   term.Region!=r.S("region") || term.Target!=r.S("target") ||
                   r.N("first_day")!=30L*term.StartMonth+1 || r.N("last_day")!=30L*term.ThroughMonth ||
                   r.N("arrived_day")>state.Day || DaysRequired(r.N("arrived_at"))!=r.N("arrived_day") ||
                   r.N("roster")<=0 || r.N("enrolled")<0 || r.N("enrolled")>r.N("roster") ||
                   r.N("retained")<0 || r.N("retained")>r.N("enrolled") ||
                   r.N("due_days")!=checked((Math.Min(state.Day,r.N("last_day"))-term.StartMonth*30L)*r.N("roster")) ||
                   (r.N("arrived_day")==0)!=(term.ArrivedMonth==0) ||
                   r.N("supply_days")<0 || r.N("worked_days")<0 || r.N("unfilled_days")<0 ||
                   r.N("worked_days")+r.N("supply_days")!=checked(30*Math.Min(term.FundedSilver,term.FundedGrain)) ||
                   r.N("worked_days")+r.N("unfilled_days")!=r.N("due_days") ||
                   r.N("travel_days")+r.N("supply_gap_days")+r.N("absence_days")!=r.N("unfilled_days") ||
                   r.N("held_today")<0 || r.N("held_today")>r.N("roster") ||
                   r.N("worked_today")>r.N("held_today") || r.N("worked_days")>r.N("held_days") ||
                   r.N("worked_days")>0 && (r.N("arrived_day")==0 || r.N("arrived_day")>=state.Day) ||
                   r.N("home_at")>CloseAt(state.Day))
                    throw new InvalidDataException("Inconsistent service ticket");
                if(r.N("return_at")>0)
                {
                    if(r.N("return_at")<CloseAt(Math.Max(r.N("arrived_day"),r.N("last_day"))) ||
                       r.N("return_at")>CloseAt(state.Day) || r.N("returning")<=0 ||
                       r.N("return_legs")<1 || r.N("return_legs")>=opening.Regions.Count)
                        throw new InvalidDataException("Invalid return departure");
                    var legs=DutyPath(r);
                    string at=term.Target;
                    foreach(string id in legs)
                    {
                        if(!opening.Routes.TryGetValue(id,out var edge) || edge.Origin!=at)
                            throw new InvalidDataException("Broken service return leg");
                        at=edge.Destination;
                    }
                    var pos=Position(legs,r.N("return_at"),CloseAt(state.Day),r);
                    if(at!=term.Region || pos.Arrival!=r.N("home_at") || pos.Lost!=r.N("return_stopped") ||
                       pos.Remaining!=r.N("return_remaining"))
                        throw new InvalidDataException("Inconsistent service return travel");
                }
                holds.TryGetValue(term.Region,out long used);
                holds[term.Region]=checked(used+r.N("held_today"));
            }
            foreach(var term in state.ServiceAccounts.Values)
                if(term.ThroughMonth*30L>=state.Day && !frame.Rows.ContainsKey(DutyLine+term.Id))
                    throw new InvalidDataException("Missing service ticket");
            foreach(string id in opening.Regions.Keys)
            {
                var local=frame.Rows["local/"+id];
                holds.TryGetValue(id,out long held);
                if(local.N("service_today")!=held ||
                   local.N("canal_today")+local.N("public_today")+held>local.N("house_work_cap"))
                    throw new InvalidDataException("Duplicate service shift");
            }
        }
    }
}
