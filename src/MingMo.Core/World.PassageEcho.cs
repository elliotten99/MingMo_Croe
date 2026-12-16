using System;
using System.Collections.Generic;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Only geometry is reusable. The crossing times below are offsets on
        // the moving clock, not calendar predictions or reservations.
        private readonly Dictionary<string,List<(long At,string Region)>> intermediateStops =
            new Dictionary<string,List<(long,string)>>(StringComparer.Ordinal);

        private List<(long At,string Region)> IntermediateStops(string edge,RouteSpec service)
        {
            if(intermediateStops.TryGetValue(edge,out var stops))return stops;
            stops=new List<(long,string)>();
            var seen=new HashSet<string>(StringComparer.Ordinal) { "",service.Origin,service.Destination };
            long at=0;
            foreach(var step in atlas.Routes[edge].Steps)
            {
                at+=step.Seconds;
                string region=atlas.Sites[step.End].S("group");
                if(opening.Regions.ContainsKey(region) && seen.Add(region))stops.Add((at,region));
            }
            intermediateStops.Add(edge,stops);
            return stops;
        }

        private void RecordPassage(DomainState plan,string edge,string region,string kind,long units)
        {
            Add(plan.Row("traffic/"+region),kind,units);
            if(kind=="denied" && atlas!=null)
                Add(plan.Row("visit/"+atlas.Hubs[region]),"denied",units);
            Add(plan.Row("traffic_edge/"+edge),kind=="denied"?"denied/"+region:region,units);
        }

        // Called only by the daily planners, on an active trip. Subtract
        // yesterday's cumulative stops to recover its last closed work cut.
        // A day-end dispatch (or an origin still shut) has yet to move.
        private Passage TravelToday(DomainState plan,int day,IReadOnlyList<string> route,long start,
            long previousStops,string kind,long units=1,Record ticket=null,FlowPool pool=null)
        {
            Manifest trip=atlas!=null && ticket!=null && route.Count!=0 && units>0?
                new Manifest {Frame=plan,Row=ticket,After=CloseAt(day-1),Units=units,
                    Route=route,Kind=kind??pool.Kind}:null;
            // A messenger can hand over a letter without porters. He
            // must still travel both ways and occupy his home charter.
            var progress=kind=="post"?Position(route,start,CloseAt(day)):
                Position(route,start,CloseAt(day),trip?.Row,trip);
            if(trip!=null && progress.Remaining==0 && (pool==null ||
                !(IsTrade(pool.Kind) || pool.Kind=="repair_purchase" || ReturningPayment(pool))))
                ReturnCharter(plan,trip.Ticket,route,ticket.N("charter_units",units),progress.Arrival);
            if(atlas==null || route.Count==0 || units==0)return progress;
            long before=Math.Max(0,CloseAt(day-1)-start-previousStops);
            if(before==progress.Elapsed)return progress;
            // Freight manifests are final only after today's meals and duty enrolment.
            if(kind!=null)RecordVisits(plan,route,before,progress.Elapsed,kind,units);
            long begin=0;
            for(int i=0;i<route.Count && begin<progress.Elapsed;i++)
            {
                string edge=route[i];
                var service=opening.Routes[edge];
                long end=begin+CloseAt(service.TravelDays);
                if(before<end)
                {
                    if(before<=begin)RecordPassage(plan,edge,service.Origin,"outbound",units);
                    foreach(var stop in IntermediateStops(edge,service))
                        if(before<begin+stop.At && begin+stop.At<=progress.Elapsed)
                            RecordPassage(plan,edge,stop.Region,"through",units);
                    // Terminal handling belongs to this leg. A connection at
                    // the exact close does not start the next leg today.
                    if(end<=progress.Elapsed)RecordPassage(plan,edge,service.Destination,"inbound",units);
                }
                begin=end;
            }
            return progress;
        }

        private void DeniedCarrier(DomainState plan,SortedDictionary<string,long> room,
            string edge,long at,long units=1)
        {
            if(atlas==null || !room.TryGetValue(edge,out long free) || free>=units || IsClosed(edge,at))return;
            RecordPassage(plan,edge,opening.Routes[edge].Origin,"denied",units);
        }
    }
}
