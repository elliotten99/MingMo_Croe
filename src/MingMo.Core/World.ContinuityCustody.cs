using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string OpeningDebt="v5/debt/";
        private const string DebtLine="due/";
        private const string DailyRoad="road/";
        private SortedDictionary<string,long> reservedRoadRoom;

        // An authenticated, pre-existing regional debt. A second envelope
        // can attest to the same award. It cannot create a second principal.
        private void OpenObligations(DomainState frame)
        {
            foreach(var pair in options.Parameters.Where(p=>p.Key.StartsWith(OpeningDebt,StringComparison.Ordinal)))
            {
                var p=pair.Value;
                if(pair.Key.Length==OpeningDebt.Length || p==null || p.Numbers.Count!=(p.Numbers.ContainsKey("start_second")?3:2) ||
                   p.N("start_second",1)<1 || p.N("start_second")>=SecondsPerDay || p.Text.Count!=4 ||
                   p.Refs.Count!=0 || p.N("due_day")<1 || p.N("due_day")>int.MaxValue || p.N("silver")<=0 ||
                   string.IsNullOrWhiteSpace(p.S("claim")) || p.S("claim").Length>128 ||
                   !opening.Routes.TryGetValue(p.S("route"),out var road) ||
                   p.S("from")!=road.Origin || p.S("to")!=road.Destination)
                    throw new ArgumentException("Invalid opening obligation "+pair.Key);
                string line=DebtLine+Uri.EscapeDataString(p.S("claim"));
                if(!frame.Rows.TryGetValue(line,out var row))
                {
                    row=WorldSave.Copy(p);
                    row.Text["state"]="scheduled";
                    frame.Rows.Add(line,row);
                }
                else if(p.N("silver")!=row.N("silver") || p.N("due_day")!=row.N("due_day") ||
                        DispatchTime(p)!=DispatchTime(row) || p.S("route")!=row.S("route"))
                    throw new ArgumentException("Different terms for one obligation "+line);
                row.Refs.Add(pair.Key);
            }
        }

        private static IEnumerable<KeyValuePair<string,Record>> WithPrefix(DomainState frame,string prefix) =>
            frame.Rows.Where(p=>p.Key.StartsWith(prefix,StringComparison.Ordinal));

        private void PlanDailyCustody(int day,WorldState closed,DomainState plan)
        {
            foreach(var rid in opening.Regions.Keys)
            {
                long held=DueCash(closed,rid,closed.Month+1);
                var row=plan.Rows["local/"+rid];
                row.Numbers["due_cash"]=held;
                row.Numbers["available_cash"]=Math.Max(0,UntaggedCapital(closed.Accounts[rid])-held);
            }
            // The corridor schedule is indexed by the coming operating
            // month. A P1 exception must not change committed reachability.
            SelectCorridorAccess(closed.Month+1);
            try
            {
                var room=RouteRoom(closed.FlowPools.Values.Where(p=>p.Status=="in_transit").ToList());
                if(atlas==null)foreach(var p in WithPrefix(closed.Domains[DayFrame],DailyRoad))
                    DebitCorridor(room,p.Key.Substring(DailyRoad.Length),p.Value.N("load"));
                var before=Table(room);
                var cancelled=new List<(string Edge,long At)>();
                PrepareObligations(day,closed.Domains[DayFrame],plan,room,cancelled);
                cancelled.Sort((a,b)=>a.At.CompareTo(b.At));
                int next=0;
                void Release(int through)
                {
                    long at=CloseAt(day-1)+through;
                    if(next==cancelled.Count || cancelled[next].At>at)return;
                    while(next<cancelled.Count && cancelled[next].At<=at)next++;
                    // Shared relays clamp the room on several services. Adding
                    // one slot back to an edge cannot undo that operation.
                    room=Table(before);
                    foreach(var p in WithPrefix(plan,DailyRoad))
                        DebitCorridor(room,p.Key.Substring(DailyRoad.Length),p.Value.N("new_load"));
                    for(int i=next;i<cancelled.Count;i++)DebitCorridor(room,cancelled[i].Edge,1);
                }

                if(atlas!=null)PlanDutyReturns(day,closed,plan,room);
                Release(CanalIssue);
                PlanCanals(day,closed,plan,room);
                Release(MarketIssue);
                PlanTradeDay(day,closed,plan,room);
                PlanForeign(day,closed,plan,room);
                if(atlas==null)PlanDutyReturns(day,closed,plan,room);
                PrepareGranaryDay(day,closed,plan);
                if(atlas==null)RouteGranaryDay(day,closed,plan,room);
                SignGranaryDay(day,closed,plan,room);
                if(atlas==null)SeekGranaryDay(day,closed,plan,room);
                Release(ContractClearing);
                PlanContractDay(day,closed,plan,room);
                Release(SecondsPerDay);
                if(atlas!=null)
                {
                    RouteGranaryDay(day,closed,plan,room);
                    SeekGranaryDay(day,closed,plan,room);
                }
                // Reconcile all users against a second pass on their new
                // reservations. A courier arriving today still used its slot.
                foreach(var p in WithPrefix(plan,DailyRoad))
                {
                    var key=p.Key.Substring(DailyRoad.Length);
                    long fresh=p.Value.N("new_load");
                    long previous=closed.Domains[DayFrame].Rows.TryGetValue(p.Key,out var r)?r.N("load"):0;
                    if(fresh<0 || !before.TryGetValue(key,out long left) || fresh>left ||
                       p.Value.N("load")<0 || p.Value.N("load")>checked(previous+fresh))
                        throw new InvalidOperationException("Daily corridor overbooked: "+key);
                    DebitCorridor(before,key,fresh);
                }
                if(!room.SequenceEqual(before))throw new InvalidOperationException("Missing daily corridor entry");
                foreach(var rid in opening.Regions.Keys)
                    if(plan.Rows["local/"+rid].N("available_cash")<0)
                        throw new InvalidOperationException("Daily spending exceeds free cash");
                reservedRoadRoom=room;
            }
            finally { SelectCorridorAccess(closed.Month); }
        }

        private void PrepareObligations(int day,DomainState prior,DomainState plan,SortedDictionary<string,long> room,
            List<(string Edge,long At)> cancelled)
        {
            // Equal dates retain stable claim-id order, independent of the
            // number of copies and the ordering of their envelopes.
            foreach(var pair in WithPrefix(prior,DebtLine).OrderBy(p=>p.Value.N("due_day")))
            {
                var row=WorldSave.Copy(pair.Value);
                plan.Rows.Add(pair.Key,row);
                var n=row.Numbers;
                n["fund_today"]=0;
                n["deliver_today"]=0;
                if(row.N("paid_day")!=0 || row.N("due_day")>day) continue;
                string edge=row.S("route");
                if(row.N("sent_day")==0)
                {
                    var local=plan.Rows["local/"+row.S("from")];
                    long take=Math.Min(row.N("silver")-row.N("funded"),local.N("available_cash"));
                    n["fund_today"]=take;
                    Add(local,"available_cash",-take);
                    Add(row,"held",take);
                    Add(row,"funded",take);
                    if(row.N("held")<row.N("silver"))
                    {
                        row.Text["state"]="short_funds";
                        continue;
                    }
                    long dispatch=CloseAt(day-1)+DispatchTime(row);
                    bool shut=IsClosed(edge,dispatch);
                    if(room[edge]<1 || shut)
                    {
                        // A funded priority claim holds its place until the
                        // dispatch cut reveals the closure. No trip is posted.
                        if(atlas!=null && shut && room[edge]>0)
                        {
                            DebitCorridor(room,edge,1);
                            cancelled.Add((edge,dispatch));
                        }
                        DeniedCarrier(plan,room,edge,dispatch);
                        row.Text["state"]=shut?"await_reopening":"await_carrier";
                        continue;
                    }
                    DebitCorridor(room,edge,1);
                    Add(plan.Row(DailyRoad+edge),"new_load",1);
                    n["sent_day"]=day;
                }
                long start=CloseAt(row.N("sent_day")-1)+DispatchTime(row);
                var pos=TravelToday(plan,day,new[]{edge},start,row.N("stopped_seconds"),"money",1,row);
                n["stopped_seconds"]=pos.Lost;
                n["days_stopped"]=DaysRequired(pos.Lost);
                n["remaining_days"]=DaysRequired(pos.Remaining);
                if(pos.Remaining==0)
                {
                    n["arrived_at"]=pos.Arrival;
                    n["deliver_today"]=row.N("held");
                    row.Text["state"]="arriving";
                    continue;
                }
                Add(plan.Row(DailyRoad+edge),"load",1);
                row.Text["state"]=pos.Waiting?"stopped":"in_transit";
            }
        }

        private void ApplyObligation(Record row)
        {
            long amount=row.N("fund_today");
            var source=state.Accounts[row.S("from")];
            if(amount<=0 || amount>UntaggedCapital(source))
                throw new InvalidOperationException("Opening debt has no unencumbered principal");
            source.Silver-=amount;
        }

        private const string ReceivedAtDesk="v5/clearing_silver";
        private void AcknowledgeDelivery(Record row)
        {
            var local=state.Accounts[row.S("to")];
            Add(local,ReceivedAtDesk,row.N("deliver_today"));
        }

        // Credit only after the other payments of this day and the monthly
        // batch have finished. Receipt is not sale income or a second loan.
        private void DeliverObligations(DomainState frame,int day)
        {
            foreach(var p in WithPrefix(frame,DebtLine))
            {
                var row=p.Value;
                long amount=row.N("deliver_today");
                if(amount==0)continue;
                if(row.N("held")!=amount || amount!=row.N("silver") || row.N("paid_day")!=0)
                    throw new InvalidOperationException("Unmatched delivery "+p.Key);
                var to=state.Accounts[row.S("to")];
                if(to.N(ReceivedAtDesk)<amount)throw new InvalidOperationException("No physical handover at the desk");
                Add(to,ReceivedAtDesk,-amount);
                if(to.N(ReceivedAtDesk)==0)to.Numbers.Remove(ReceivedAtDesk);
                to.Silver=checked(to.Silver+amount);
                row.Numbers["paid_day"]=day;
                row.Numbers["held"]=0;
                row.Text["state"]="paid";
            }
        }

        private void DailyCustody(Record result)
        {
            long held=WithPrefix(state.Domains[DayFrame],DebtLine).Sum(p=>p.Value.N("held"));
            Add(result,"silver",held);
            Add(result,"old_debt_custody",held);
            CanalCustody(result);
            TradeCustody(result);
            ForeignCustody(result);
            GranaryCustody(result);
            TenderCustody(result);
            LandingCustody(result);
            OperatingHolds(result);
        }

        private void ValidateObligations(DomainState frame)
        {
            var basis=new DomainState();
            OpenObligations(basis);
            if(WithPrefix(frame,DebtLine).Count()!=basis.Rows.Count)
                throw new InvalidDataException("Unexpected opening debt count");
            foreach(var p in basis.Rows)
            {
                if(!frame.Rows.TryGetValue(p.Key,out var r) || !r.Refs.SequenceEqual(p.Value.Refs) ||
                   p.Value.Numbers.Any(q=>r.N(q.Key)!=q.Value) ||
                   p.Value.Text.Any(q=>q.Key!="state" && r.S(q.Key)!=q.Value))
                    throw new InvalidDataException("Changed opening debt");
                long sent=r.N("sent_day"),paid=r.N("paid_day"),funded=r.N("funded"),held=r.N("held");
                if(funded<0 || funded>r.N("silver") || held!=(paid==0?funded:0) ||
                   sent<0 || paid<0 || paid>state.Day || sent>state.Day ||
                   (funded!=0 && state.Day<r.N("due_day")) ||
                   (sent>0 && (sent<r.N("due_day") || funded!=r.N("silver"))) ||
                   (paid!=0 && (sent==0 || paid<=sent)) || r.N("remaining_days")<0 ||
                   (paid==0 && r.N("arrived_at")!=0))
                    throw new InvalidDataException("Invalid opening debt custody");
                if(sent==0)continue;
                var pos=Position(r.S("route"),CloseAt(sent-1)+DispatchTime(r),CloseAt(paid==0?state.Day:paid),r);
                if(pos.Lost!=r.N("stopped_seconds") || DaysRequired(pos.Remaining)!=r.N("remaining_days") ||
                   pos.Arrival!=r.N("arrived_at") || (pos.Arrival>0 && DaysRequired(pos.Arrival)!=paid))
                    throw new InvalidDataException("Invalid physical delivery time");
            }
        }
    }
}
