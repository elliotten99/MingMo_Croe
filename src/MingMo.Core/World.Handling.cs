using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string WaitingLine="waiting/", StationBook="handling/";
        private sealed class Calls
        {
            internal readonly Dictionary<string,long> Room=new Dictionary<string,long>(StringComparer.Ordinal);
            internal readonly Dictionary<string,long> FamilyLoads=new Dictionary<string,long>(StringComparer.Ordinal);
            internal readonly Dictionary<string,long> Holds=new Dictionary<string,long>(StringComparer.Ordinal);
            internal readonly List<(string Id,Record Row)> Arrivals=new List<(string,Record)>();
            internal readonly DomainState Receipts=new DomainState();
            internal bool Fixed;
        }

        private Calls calls;

        // The pair (start, moving offset) names one call on the manifest.
        // A later trip can reuse the ticket, but never an old handling delay.
        private static string PauseKey(long start,long moving)=>"hold/"+Number(start)+"/"+Number(moving);

        private static string WaitingId(string ticket,long start,long moving)=>
            WaitingLine+Key(ticket,Number(start),Number(moving));

        private static string TicketId(DomainState frame,Record row)
        {
            foreach(var p in frame.Rows)if(ReferenceEquals(row,p.Value))return p.Key;
            throw new InvalidOperationException("Detached carrier manifest");
        }

        // A normal landing is limited by staffed local service places.
        // It cannot recruit from another office by reading that office's roster.
        private void BeginCalls(int day,WorldState closed)
        {
            calls=new Calls();
            var prior=closed.Domains[DayFrame];
            // Several individual titles can share one travelling party
            // and one food pot. They must not be processed as separate arrivals.
            foreach(var item in WithPrefix(prior,FreightLine))
            {
                var ticket=item.Value;
                if(ticket.S("kind")!="migration" || ticket.N("arrived_day")!=0)continue;
                string party=FreightLine+ticket.S("passage_lead");
                calls.FamilyLoads.TryGetValue(party,out long load);
                calls.FamilyLoads[party]=checked(load+ticket.N("load"));
            }
            foreach(string region in opening.Regions.Keys)
                calls.Room.Add(region,RelayLimit(region,closed));
            foreach(var p in WithPrefix(prior,WaitingLine)
                .OrderBy(p=>p.Value.N("observed_at")).ThenBy(p=>p.Key,StringComparer.Ordinal))
            {
                var r=EnvironmentRules.CloneRecord(p.Value);
                long remaining=r.N("waiting");
                // A local shift completed at yesterday's close is evidence
                // for this ticket only. Unused hiring is not a bank of seats.
                if(remaining==0)
                {
                    if(r.N("released_at")!=CloseAt(day-1))
                        throw new InvalidOperationException("Unauthenticated handover");
                    calls.Holds.Add(p.Key,r.N("released_at"));
                    continue;
                }
                r.Numbers["waiting_days"]=checked(r.N("waiting_days")+1);
                r.Numbers["served_today"]=0;
                ServeCounter(p.Key,r,CloseAt(day-1)+Morning,false);
            }
        }

        private void ServeCounter(string key,Record visit,long at,bool first)
        {
            string region=visit.S("region");
            var desk=calls.Receipts.Row(StationBook+region);
            if(!desk.Numbers.ContainsKey("opening"))desk.Numbers["opening"]=calls.Room[region];
            long served=Math.Min(calls.Room[region],visit.N("waiting"));
            calls.Room[region]-=served;
            if(first)Add(desk,"arrived",visit.N("units"));
            else Add(desk,"carried",visit.N("waiting"));
            Add(desk,"ordinary",served);
            Add(visit,"ordinary",served);
            Add(visit,"waiting",-served);
            visit.Numbers["served_today"]=served;
            if(visit.N("waiting")>0)
            {
                Add(desk,"unserved",visit.N("waiting"));
                calls.Receipts.Rows.Add(key,visit);
                calls.Holds.Add(key,-1);
            }
            else if(!first)calls.Holds.Add(key,at);
        }

        // P1 gathers actual calls from all domain planners before assigning
        // a single shared counter. Rebind only if an arrival must stop.
        // No later, unreachable contact on the same trip may reserve a seat.
        private bool FixCalls(DomainState plan)
        {
            if(!calls.Fixed)
            {
                var stopped=new HashSet<string>(StringComparer.Ordinal);
                foreach(var v in calls.Arrivals.OrderBy(x=>x.Row.N("observed_at")).ThenBy(x=>x.Id,StringComparer.Ordinal))
                {
                    string token=v.Row.S("ticket");
                    if(stopped.Contains(token))continue;
                    ServeCounter(v.Id,v.Row,v.Row.N("observed_at"),true);
                    if(v.Row.N("waiting")>0)stopped.Add(token);
                }
                calls.Fixed=true;
                if(stopped.Count>0)return false;
            }
            foreach(var p in calls.Receipts.Rows)plan.Rows.Add(p.Key,p.Value);
            return true;
        }

        private sealed class Manifest
        {
            internal DomainState Frame;
            internal Record Row;
            internal string Id,Kind;
            internal long Units,After;
            internal IReadOnlyList<string> Route;
            internal string Ticket=>Id??=TicketId(Frame,Row);
        }

        private bool StopAtLanding(Record record,Manifest trip,string site,int leg,int step,long now,ref long wall,ref Passage p)
        {
            if(record==null)return false;
            string mark=PauseKey(p.Start,p.Elapsed);
            long until=record.N(mark);
            if(trip!=null && (wall>trip.After || until<0))
            {
                bool family=trip.Kind=="migration";
                string lead=family?FreightLine+record.S("passage_lead"):trip.Ticket;
                string id=WaitingId(lead,p.Start,p.Elapsed);
                if(calls.Holds.TryGetValue(id,out long bound))
                    until=record.Numbers[mark]=bound;
                else if(until<0)throw new InvalidOperationException("Missing local handling entry");
                else if(!calls.Fixed && wall>trip.After && lead==trip.Ticket)
                {
                    var service=trip.Route[leg];
                    long volume=family?calls.FamilyLoads[lead]:trip.Units;
                    var r=new Record {Text={
                        ["site"]=site,["region"]=atlas.Sites[site].S("group"),
                        ["ticket"]=trip.Ticket,["kind"]=trip.Kind,["service"]=service,
                        ["origin"]=opening.Routes[trip.Route[0]].Origin},
                        Numbers={["observed_at"]=wall,["started_at"]=p.Start,["offset"]=p.Elapsed,
                            ["units"]=volume,["waiting"]=volume,["leg"]=leg,["step"]=step}};
                    r.Refs.AddRange(trip.Route.Take(leg+1));
                    calls.Arrivals.Add((id,r));
                }
            }
            if(until==0)return false;
            if(until!=-1 && until<wall)throw new InvalidDataException("Handover predates contact");
            long leave=until==-1?now:Math.Min(until,now);
            p.LandingDelay=checked(p.LandingDelay+leave-wall);
            p.Lost=checked(p.Lost+leave-wall);
            long docked=wall;
            wall=leave;
            if(until!=-1 && until<=now)return false;
            p.Waiting=true;
            p.Landing=site;
            p.Docked=docked;
            return true;
        }

        // Current time projections use today's binding, but TraverseRoute
        // reveals it only after contact. It never announces a future release.
        private Record ClockTicket(Record closed)
        {
            if(secondInDay==0 || reservedDay==null || atlas==null || closed==null)return closed;
            var prior=LatestClose.Domains[DayFrame];
            foreach(var p in prior.Rows)
                if(ReferenceEquals(closed,p.Value) && reservedDay.Rows.TryGetValue(p.Key,out var today))
                    return today;
            return closed;
        }
    }
}
