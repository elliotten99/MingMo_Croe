using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Spatial;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private Atlas atlas;
        private readonly Dictionary<string,List<(long From,long Until)>> segmentStops=
            new Dictionary<string,List<(long,long)>>(StringComparer.Ordinal);

        private void OpenMapCalendar()
        {
            if(Atlas.Enabled(options))
            {
                atlas=Atlas.Reference;
                atlas.Validate(opening);
                BindSharedSections();
            }
            else if(opening.Metadata.S("atlas")!="")
                throw new ArgumentException("Atlas configuration does not match the opening");
            foreach(var pair in options.Parameters.Where(p=>p.Key.StartsWith(Atlas.Stop,StringComparison.Ordinal)))
            {
                var r=pair.Value;
                if(atlas==null || pair.Key.Length==Atlas.Stop.Length || r==null || r.Text.Count!=1 ||
                   r.Numbers.Count!=2 || r.Refs.Count!=0 || !atlas.Links.ContainsKey(r.S("segment")) ||
                   r.N("from",-1)<0 || r.N("until")<=r.N("from") || r.N("until")>CloseAt(int.MaxValue))
                    throw new ArgumentException("Invalid link interruption "+pair.Key);
                if(!segmentStops.TryGetValue(r.S("segment"),out var holds))
                    segmentStops.Add(r.S("segment"),holds=new List<(long,long)>());
                holds.Add((r.N("from"),r.N("until")));
            }
            foreach(var events in segmentStops.Values)events.Sort();
        }

        private bool SegmentStopped(string id,long at) => segmentStops.TryGetValue(id,out var q) &&
            q.Any(eventAt=>eventAt.From<=at && at<eventAt.Until);

        // Advance a single physical section or the terminal handover to a
        // requested cut. Every suspension is a half-open interval. Full-route
        // and section-specific holds share one wall clock and cannot stack.
        private static long Through(long begin,long now,long work,List<(long From,long Until)> corridor,
            List<(long From,long Until)> section,ref long wall,ref long delayed,out bool stopped)
        {
            long left=work;
            stopped=false;
            while(left>0)
            {
                long release=wall,until=now,at=wall;
                void Consider(List<(long From,long Until)> holds)
                {
                    if(holds==null)return;
                    foreach(var h in holds)
                    {
                        if(h.Until<=at)continue;
                        if(h.From>at){until=Math.Min(until,h.From);break;}
                        release=Math.Max(release,h.Until);
                    }
                }
                Consider(corridor);
                Consider(section);
                stopped=release>wall;
                if(wall==now)break;
                if(stopped)
                {
                    long skip=Math.Min(now,release)-wall;
                    delayed+=skip;
                    wall+=skip;
                }
                else
                {
                    long ran=Math.Min(left,until-wall);
                    if(ran<=0 || wall<begin)throw new InvalidOperationException("Invalid map time");
                    wall+=ran;
                    left-=ran;
                }
            }
            return work-left;
        }

        private Passage TraverseRoute(IReadOnlyList<string> route,long start,long now,Record record,Manifest trip)
        {
            var p=new Passage{Start=start,Edge="",Remaining=route.Sum(k=>CloseAt(opening.Routes[k].TravelDays))};
            long wall=start;
            foreach(var edge in route)
            {
                var path=atlas?.Routes[edge];
                int stages=path?.Steps.Length??0;
                closedAt.TryGetValue(edge,out var corridor);
                p.LegWork=0;
                for(int i=0;i<=stages;i++)
                {
                    bool atDesk=i==stages;
                    long duration=path==null?CloseAt(opening.Routes[edge].TravelDays):
                        atDesk?path.Slack:path.Steps[i].Seconds;
                    if(duration==0)continue;
                    List<(long From,long Until)> holds=null;
                    if(!atDesk)segmentStops.TryGetValue(path.Steps[i].Link,out holds);
                    long ran=Through(start,now,duration,corridor,holds,ref wall,ref p.Lost,out bool stopped);
                    p.Elapsed+=ran;
                    p.LegWork+=ran;
                    p.Remaining-=ran;
                    if(ran<duration)
                    {
                        p.Edge=edge;
                        p.Waiting=stopped;
                        return p;
                    }
                    if(atDesk || record==null)continue;
                    string site=path.Steps[i].End;
                    string group=atlas.Sites[site].S("group");
                    var service=opening.Routes[edge];
                    // One transfer per intermediate district, followed by
                    // physical arrival at the destination before unloading.
                    if(i+1<stages && (group==service.Origin || group==service.Destination ||
                       !opening.Regions.ContainsKey(group) ||
                       !IntermediateStops(edge,service).Contains((p.LegWork,group))))continue;
                    if(StopAtLanding(record,trip,site,p.Leg,i,now,ref wall,ref p))
                    {
                        p.Edge=edge;
                        return p;
                    }
                }
                p.Leg++;
            }
            p.LegWork=0;
            return p;
        }

        private void DescribeSegment(Record row,Passage p)
        {
            // Some receipts persist through multiple cuts. Retire fields from
            // the prior leg before describing a different leg or the endpoint.
            foreach(string key in new[]{"segment","segment_from","segment_to","segment_mode","map_stage"})
                row.Text.Remove(key);
            foreach(string key in new[]{"segment_elapsed","segment_duration","leg_metres","covered_metres"})
                row.Numbers.Remove(key);
            if(p.Edge=="" || p.Remaining==0)return;
            var route=atlas.Routes[p.Edge];
            long elapsed=p.LegWork,metres=0;
            row.Numbers["leg_metres"]=route.Metres;
            foreach(var leg in route.Steps)
            {
                if(elapsed<leg.Seconds)
                {
                    row.Text["map_stage"]="line";
                    row.Text["segment"]=leg.Link;
                    row.Text["segment_mode"]=leg.Mode;
                    row.Text["segment_from"]=leg.Start;
                    row.Text["segment_to"]=leg.End;
                    row.Numbers["segment_elapsed"]=elapsed;
                    row.Numbers["segment_duration"]=leg.Seconds;
                    row.Numbers["covered_metres"]=metres+elapsed*leg.Metres/leg.Seconds;
                    return;
                }
                elapsed-=leg.Seconds;
                metres+=leg.Metres;
            }
            row.Text["map_stage"]="terminal_handover";
            row.Text["segment_to"]=route.Steps[route.Steps.Length-1].End;
            row.Numbers["covered_metres"]=metres;
            row.Numbers["segment_elapsed"]=elapsed;
            row.Numbers["segment_duration"]=route.Slack;
        }
    }
}
