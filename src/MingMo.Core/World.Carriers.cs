using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Financial reservations can cover an entire itinerary. Local
        // enterprises learn from their own physical handling and refused
        // applications only. They never inspect the reservation network.
        private void OpenCarriers(DomainState frame)
        {
            if(atlas==null)return;
            var first=new DomainState();
            foreach(var id in opening.Regions.Keys)first.Row("local/"+id);
            HouseholdClock.Plan(1,opening,options,state,first);
            foreach(var id in opening.Regions.Keys)
            {
                var r=frame.Row(CarrierClock.Prefix+id);
                r.Text["region"]=id;
                r.Numbers["investment_memory"]=0;
                SetRoster(id,r,first.Rows["local/"+id]);
            }
        }

        private static long RelayHands(Record local) =>
            local.N("house_work_cap")-HouseholdShifts.Public(local)-local.N("initiative_workers");

        private void SetRoster(string id,Record r,Record local)
        {
            long homes=state.Domains["environment"].Rows["social/"+id].N("household_units");
            CarrierClock.Roster(r,state.Accounts[id].People,homes,RelayHands(local));
        }

        private void PlanCarriers(int day,WorldState closed,DomainState plan)
        {
            if(atlas==null)return;
            var prior=closed.Domains[DayFrame];
            bool legacy=options.Parameters.TryGetValue("v5/autonomy",out var o) && o.N("enabled",1)==0;
            foreach(string id in opening.Regions.Keys)
            {
                var local=plan.Rows["local/"+id];
                string key=CarrierClock.Prefix+id;
                long timber=Units(closed.Accounts[id].SectorStock,"timber");
                // A previously issued canal pledge has priority over new
                // construction. A workshop may use only the unreserved stock.
                bool pledge=plan.Rows.TryGetValue("canal/"+id,out var canal) &&
                    canal.N("released_day")==day && canal.S("supply")=="pledge";
                if(pledge)timber--;
                if(timber<0)throw new InvalidOperationException("Unfunded local canal kit");
                long free=HouseholdShifts.Left(local);
                var row=CarrierClock.Prepare(prior.Rows[key]);
                string task=legacy || free==0?CarrierClock.LegacyAssignment(row,timber):
                    ChooseRelayWork(plan,closed,id,day,row,free,timber);
                long held=CarrierClock.Reserve(row,task,free,timber);
                local.Numbers["carrier_workers"]=row.N("workers");
                local.Numbers["timber_held"]=(pledge?1:0)+held;
                CarrierClock.Work(row,FarmLost(id,day,WorkClose));
                if(row.N("timber_today")>held)throw new InvalidOperationException("Unreserved relay material");
                plan.Rows.Add(key,row);
            }
        }

        private void IssueCarrierMaterial(DomainState plan)
        {
            foreach(var pair in WithPrefix(plan,CarrierClock.Prefix))
            {
                var r=pair.Value;
                if(r.N("timber_today")==0)continue;
                if(r.N("timber_today")!=1 || r.S("completed")!="equipment" || r.N("workers")!=1)
                    throw new InvalidOperationException("Missing carrier work receipt");
                TakeSector(state.Accounts[r.S("region")],"timber",1);
            }
        }

        private void CloseCarriers(int day,DomainState frame)
        {
            if(atlas==null)return;
            if(day%30==0 && state.Batches[state.Month].Facts.TryGetValue("carrier_requests",out var refused))
                foreach(var fact in refused)
                    RecordPassage(frame,fact.S("edge"),fact.Subject,"denied",fact.N("attempted"));
            var refusedOrders=Orders(frame).Where(o=>o.N("refusal_day")==day)
                .ToLookup(o=>o.S("seller"),StringComparer.Ordinal);
            foreach(string id in opening.Regions.Keys)
            {
                var r=frame.Rows[CarrierClock.Prefix+id];
                frame.Rows.TryGetValue(CarrierClock.Traffic+id,out var traffic);
                CloseRelayJudgment(frame,id,r);
                CarrierClock.Observe(r,traffic,day,refusedOrders[id]);
                SetRoster(id,r,frame.Rows["local/"+id]);
                if(r.N("equipment")+r.N("retired")!=r.N("timber_used") ||
                   r.N("wear")+r.N("maintained")!=r.N("outbound_total")+r.N("through_total")+r.N("inbound_total"))
                    throw new InvalidOperationException("Unbalanced local service stock for "+id);
                // One locally known observation per service in both directions.
                foreach(string line in relayByRegion[id].Corridors)
                {
                    long activity=0;
                    foreach(string e in routesByLine[line])
                        if(frame.Rows.TryGetValue(CarrierClock.OnEdge+e,out var count))
                            activity=checked(activity+count.N(id)+count.N("denied/"+id));
                    string key="service/"+line;
                    long signal=CarrierClock.Remember(r.N(key),activity);
                    if(signal==0)r.Numbers.Remove(key);
                    else r.Numbers[key]=signal;
                }
            }
        }

        private void ProjectCarrierMonth(string domain,MonthInput input)
        {
            if(atlas==null || domain!="public")return;
            // The last *closed* record excludes today's unreleased arrivals.
            var previous=state.Domains[DayFrame];
            foreach(var r in opening.Routes.Values)
            {
                var row=previous.Rows[CarrierClock.Prefix+r.Origin];
                input.Environment.Row("relay/"+r.Origin).Numbers[r.Id]=row.N("service/"+r.Corridor);
            }
        }

        private void ReadCarrierTime(DomainState view)
        {
            if(atlas==null)return;
            var closed=LatestClose.Domains[DayFrame];
            foreach(string id in opening.Regions.Keys)
            {
                string key=CarrierClock.Prefix+id;
                var row=EnvironmentRules.CloneRecord(closed.Rows[key]);
                view.Rows[key]=row;
                if(secondInDay<Morning)continue;
                var plan=reservedDay.Rows[key];
                string task=plan.S("assignment");
                var work=view.Rows["labour/"+id];
                row.Text["task"]=task;
                if(reservedDay.Rows.TryGetValue(RelayJudgment(id),out var choice))
                {
                    row.Text["manager"]=choice.S("actor");
                    row.Text["decision"]=choice.S("intent");
                    row.Text["choice"]=choice.S("choice");
                }
                row.Numbers["reserved_timber"]=CarrierClock.TimberHold(row,task,plan.N("workers"));
                row.Numbers["as_of_day"]=Day+1;
                row.Numbers["crew"]=plan.N("workers");
                row.Numbers["shift_seconds"]=work.N("carrier_seconds");
                row.Numbers["idle_seconds"]=work.N("carrier_stopped");
                if(task=="")continue;
                long required=CarrierClock.Seconds(task);
                row.Numbers["task_seconds"]=required;
                row.Numbers["task_progress"]=Math.Min(required,row.N("progress/"+task)+work.N("carrier_seconds"));
                if(secondInDay>=WorkClose)
                {
                    row.Numbers["issued_timber"]=plan.N("timber_today");
                    row.Text["finished_shift"]=plan.S("completed");
                }
            }
        }
    }
}
