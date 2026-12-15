using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Historical scenario intervals use real elapsed seconds [from,until).
        // All traffic crossing a physical corridor sees the same interruption.
        private const string ClosureAt="v5/closure/";
        private readonly Dictionary<string,List<(long From,long Until)>> closedAt =
            new Dictionary<string,List<(long,long)>>(StringComparer.Ordinal);

        private void OpenTravelCalendar()
        {
            void Close(string route,long from,long until)
            {
                if(!closedAt.TryGetValue(route,out var intervals))
                    closedAt.Add(route,intervals=new List<(long,long)>());
                intervals.Add((from,until));
            }
            foreach(var edge in options.BlockedRoutes)Close(edge,0,long.MaxValue);
            foreach(var w in corridorWindows)
                foreach(string edge in w.Edges)Close(edge,CloseAt((w.First-1)*30),CloseAt(w.Last*30));
            foreach(var pair in options.Parameters.Where(p=>p.Key.StartsWith(ClosureAt,StringComparison.Ordinal)))
            {
                var r=pair.Value;
                if(pair.Key.Length==ClosureAt.Length || r==null || r.Numbers.Count!=2 || r.Text.Count!=1 || r.Refs.Count!=0 ||
                   r.N("from",-1)<0 || r.N("until")<=r.N("from") || r.N("until")>CloseAt(int.MaxValue) ||
                   string.IsNullOrEmpty(r.S("corridor")))
                    throw new ArgumentException("Invalid timed corridor closure "+pair.Key);
                var edge=opening.Routes.FirstOrDefault(e=>
                    (string.IsNullOrEmpty(e.Value.Corridor)?e.Key:e.Value.Corridor)==r.S("corridor"));
                if(edge.Key==null)throw new ArgumentException("Closure names an unknown corridor");
                foreach(var key in corridorEdges[edge.Key])Close(key,r.N("from"),r.N("until"));
            }
            foreach(var intervals in closedAt.Values)intervals.Sort();
            OpenMapCalendar();
        }

        private bool IsClosed(string edge,long at)
        {
            if(atlas!=null && edge!="" && SegmentStopped(atlas.Routes[edge].Steps[0].Link,at))return true;
            if(!closedAt.TryGetValue(edge,out var intervals))return false;
            foreach(var i in intervals)
            {
                if(i.From>at)return false;
                if(at<i.Until)return true;
            }
            return false;
        }

        // Reserve at the decision cut. Physical movement from the evening
        // departure remains subject to any subsequent interruption.
        private long BookingAt(int day,int second) =>
            atlas==null ? CloseAt(day) : CloseAt(day-1)+second;

        private bool CanDispatch(long at,SortedDictionary<string,long> room,string edge) =>
            room[edge]>0 && !IsClosed(edge,at);

        private struct Passage
        {
            public string Edge,Landing;
            public long Docked,LandingDelay;
            public int Leg;
            public long Start,Elapsed,Lost,Remaining,LegWork;
            public bool Waiting;
            public long Arrival=>Remaining==0?Start+Elapsed+Lost:0;
        }

        private static long DaysRequired(long seconds) => seconds==0?0:1+(seconds-1)/SecondsPerDay;

        // Compute progress from the last established departure. No random
        // sampling or rounding at intervening frame, day or month boundaries.
        private Passage Position(IReadOnlyList<string> route,long start,long now,Record record=null,Manifest trip=null)
        {
            if(start<0 || now<start)throw new InvalidOperationException("The departure is still in the future");
            var result=new Passage {Start=start,Edge=""};
            if(route.Count==0)
            {
                result.Elapsed=Math.Min(now-start,SecondsPerDay);
                result.Remaining=SecondsPerDay-result.Elapsed;
                return result;
            }
            return TraverseRoute(route,start,now,record,trip);
        }

        private Passage Position(string edge,long start,long now,Record record=null) => Position(new[]{edge},start,now,record);

        private void DescribePassage(Record row,Passage p)
        {
            row.Numbers["started"]=p.Start;
            row.Numbers["elapsed"]=p.Elapsed;
            row.Numbers["stopped"]=p.Lost;
            row.Numbers["remaining"]=p.Remaining;
            row.Numbers["leg"]=p.Leg;
            row.Numbers["leg_elapsed"]=p.LegWork;
            if(p.Remaining==0)row.Numbers["delivered_at"]=p.Arrival;
            row.Text["route"]=p.Edge;
            row.Text["state"]=p.Remaining==0?"delivered":p.Waiting?"stopped":"moving";
            if(atlas!=null)DescribeSegment(row,p);
            if(p.LandingDelay>0)row.Numbers["handling_wait"]=p.LandingDelay;
            if(p.Landing!=null)
            {
                row.Text["map_stage"]="await_handlers";
                row.Text["waiting_site"]=p.Landing;
                row.Numbers["at_site_since"]=p.Docked;
                foreach(string name in new[]{"segment","segment_mode","segment_from"})row.Text.Remove(name);
                row.Text["segment_to"]=p.Landing;
                row.Numbers.Remove("segment_duration");
                row.Numbers.Remove("segment_elapsed");
            }
        }

        private static string[] PostPath(Record bag) => Enumerable.Range(0,(int)bag.N("legs"))
            .Select(n=>bag.S("post_edge/"+Number(n))).ToArray();

        private void ReadNetworkTime(DomainState view)
        {
            var prior=LatestClose.Domains[DayFrame];
            foreach(var p in WithPrefix(prior,FreightLine))
            {
                var r=p.Value;
                if(r.N("arrived_day")!=0)continue;
                var flow=state.FlowPools[r.Refs[0]];
                var progress=Position(flow.Route,CloseAt(r.N("sent_day")),ElapsedSeconds,ClockTicket(r));
                var receipt=view.Row("route/"+p.Key);
                DescribePassage(receipt,progress);
                receipt.Text["kind"]=flow.Kind;
                receipt.Text["origin"]=flow.Origin;
                receipt.Text["destination"]=flow.Destination;
                receipt.Numbers["load"]=flow.Load;
                if(flow.Kind=="migration")
                {
                    Continuity.AgeInTransit.Describe(opening,state.Batches[flow.StartMonth],flow,Day,receipt);
                    ReadPassageFood(p.Key,r,receipt);
                }
            }
            foreach(var p in WithPrefix(prior,PostBag))
            {
                var bag=p.Value;
                var path=PostPath(bag);
                var progress=Position(path,CloseAt(bag.N("sent")),ElapsedSeconds);
                var receipt=view.Row("route/"+p.Key);
                DescribePassage(receipt,progress);
                receipt.Numbers["messages"]=bag.Refs.Count;
                if(progress.Elapsed==0 && progress.Waiting)receipt.Numbers["waiting_at_origin"]=1;
                receipt.Numbers["release_after"]=CloseAt(bag.N("earliest"));
                if(progress.Remaining==0)receipt.Text["state"]=ElapsedSeconds<receipt.N("release_after")?"embargo":"await_handover";
            }
            ReadForeignTime(view);
            if(closedAt.Count>0 || segmentStops.Count>0)
                foreach(string edge in opening.Routes.Keys)
                    if(IsClosed(edge,ElapsedSeconds))view.Row("closed/"+edge).Text["state"]="closed";
        }
    }
}
