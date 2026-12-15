using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A section is common geography. Its endpoints share the receiving queue.
        private sealed class SharedSection
        {
            internal string Segment,Key;
            internal string[] Edges,Corridors,Regions;
        }

        private SharedSection[] sharedSections=Array.Empty<SharedSection>();

        private readonly Dictionary<string,SharedSection> relayByRegion=new Dictionary<string,SharedSection>(StringComparer.Ordinal);
        private readonly Dictionary<string,string[]> routesByLine=new Dictionary<string,string[]>(StringComparer.Ordinal);
        private readonly Dictionary<string,string[]> relaysOnEdge=new Dictionary<string,string[]>(StringComparer.Ordinal);

        private void BindSharedSections()
        {
            foreach(var p in opening.Routes)
            {
                var r=p.Value;
                routesByLine[r.Corridor]=corridorEdges[p.Key];
                relaysOnEdge[p.Key]=atlas.Routes[p.Key].Steps
                    .SelectMany(step=>new[]{atlas.Sites[step.Start].S("group"),atlas.Sites[step.End].S("group")})
                    .Where(opening.Regions.ContainsKey).Append(r.Origin).Append(r.Destination)
                    .Distinct(StringComparer.Ordinal).ToArray();
            }
            foreach(var id in opening.Regions.Keys)
            {
                string[] edges=opening.Routes.Keys.Where(e=>relaysOnEdge[e].Contains(id)).ToArray();
                relayByRegion.Add(id,new SharedSection{Key="relay/"+id,Regions=new[]{id},Edges=edges,
                    Corridors=edges.Select(e=>opening.Routes[e].Corridor).Distinct(StringComparer.Ordinal).ToArray()});
            }
            var uses=atlas.Routes.SelectMany(p=>p.Value.Steps.Select(step=>(step.Link,Edge:p.Key)));
            var shared=new List<SharedSection>();
            foreach(var group in uses.GroupBy(x=>x.Link,StringComparer.Ordinal))
            {
                string[] edges=group.Select(x=>x.Edge).ToArray();
                string[] lines=edges.Select(e=>opening.Routes[e].Corridor).Distinct(StringComparer.Ordinal).ToArray();
                if(lines.Length<2)continue;
                if(edges.Distinct(StringComparer.Ordinal).Count()!=edges.Length)
                    throw new ArgumentException("A service repeats a physical section");
                var contact=atlas.Routes[edges[0]].Steps.Single(s=>s.Link==group.Key);
                var regions=new[]{contact.Start,contact.End}.Select(site=>atlas.Sites[site].S("group"))
                    .Where(opening.Regions.ContainsKey).Distinct(StringComparer.Ordinal).ToArray();
                shared.Add(new SharedSection{Segment=group.Key,Key="section/"+group.Key,Edges=edges,
                    Corridors=lines,Regions=regions});
            }
            sharedSections=shared.ToArray();
        }

        // A local service can use self-carriage, accumulated firms and the
        // work actually completed on that corridor. No service is assigned
        // the numeric opening tariff as its usable physical capacity.
        private long RelayLimit(string id,WorldState at,string line=null)
        {
            var r=at.Domains[DayFrame].Rows[Continuity.CarrierClock.Prefix+id];
            long publicWorks=0;
            foreach(var bonus in at.CapacityBonus)
            {
                var edge=opening.Routes[bonus.Key];
                if(edge.Origin==id && (line==null || line==edge.Corridor))
                    publicWorks=checked(publicWorks+bonus.Value);
            }
            return Math.Max(0,Math.Min(r.N("hands"),checked(r.N("places")+publicWorks))-r.N("committed_away"));
        }

        // A shipper can hire at home. No contract here reserves workers at a
        // distant counter or reads its current attendance or waiting line.
        private long LineLimit(string edge,WorldState at)
        {
            var route=opening.Routes[edge];
            if(atlas==null)
                return checked(route.Capacity+(at.CapacityBonus.TryGetValue(edge,out long gain)?gain:0));
            return RelayLimit(route.Origin,at,route.Corridor);
        }

        private void OpenBookings(SortedDictionary<string,long> room)
        {
            foreach(var p in relayByRegion)room.Add(p.Value.Key,RelayLimit(p.Key,state));
        }

        private SortedDictionary<string,long> ServiceRoom(SortedDictionary<string,long> room)
        {
            if(atlas==null)return Table(room);
            var visible=new SortedDictionary<string,long>(StringComparer.Ordinal);
            foreach(string edge in opening.Routes.Keys)visible.Add(edge,room[edge]);
            return visible;
        }

        private void DebitOrigin(SortedDictionary<string,long> room,string edge,long amount)
        {
            var service=opening.Routes[edge];
            var depot=relayByRegion[service.Origin];
            long left=room[depot.Key]=Math.Max(0,room[depot.Key]-amount);
            room[edge]=Math.Max(0,room[edge]-amount);
            foreach(string key in depot.Edges)
                if(opening.Routes[key].Origin==service.Origin && room[key]>left)room[key]=left;
        }

        private long SectionRoom(SortedDictionary<string,long> room,IEnumerable<string> outward,
            IEnumerable<string> returns=null)
        {
            string edge=outward.FirstOrDefault();
            return atlas==null || edge==null?long.MaxValue:room[edge];
        }

        private IEnumerable<string> HireLegs(IEnumerable<string> route)=>atlas==null?route:route.Take(1);
        private string HireKey(string edge)=>atlas==null?corridorEdges[edge][0]:edge;

        private bool CanHireFrom(RouteSpec e,string home,SortedDictionary<string,long> room,long now,long places) =>
            atlas!=null && e.Origin!=home ? e.Listed && !options.BlockedRoutes.Contains(e.Id):
                room[e.Id]>=places && !IsClosed(e.Id,now);

        private void ReadSectionBookings(DomainState map,WorldState closed)
        {
            var header=map.Rows["map"];
            header.Numbers["shared_sections"]=sharedSections.Length;
            if(atlas==null)return;
            header.Text["booking_basis"]="local_households_work_equipment_and_wear";
            header.Text["booking_scope"]="origin_charter_until_physical_return";
            header.Text["receiving_scope"]="on_site_at_contact";
            header.Text["post"]="separate_public_bags";
            header.Numbers["relay_pools"]=relayByRegion.Count;
            var active=OriginBookings(closed,closed.Domains[DayFrame]);
            long Held(string edge)=>active.TryGetValue(edge,out long n)?n:0;
            void Slots(Record row,long limit,long booked)
            {
                row.Numbers["booking_limit"]=limit;
                row.Numbers["reserved_at_close"]=booked;
                row.Numbers["free_at_close"]=Math.Max(0,limit-booked);
                row.Numbers["overhang"]=Math.Max(0,booked-limit);
                row.Numbers["as_of_day"]=closed.Day;
            }
            foreach(var p in relayByRegion)
            {
                var row=map.Row(p.Value.Key);
                long booked=p.Value.Edges.Where(k=>opening.Routes[k].Origin==p.Key).Sum(Held);
                Slots(row,RelayLimit(p.Key,closed),booked);
                row.Numbers["services"]=p.Value.Corridors.Length;
                foreach(string line in p.Value.Corridors)row.Refs.Add("corridor/"+line);
            }
            foreach(var p in opening.Routes)
            {
                var edge=map.Rows["edge/"+p.Key];
                var relay=map.Rows["relay/"+p.Value.Origin];
                Slots(edge,LineLimit(p.Key,closed),Held(p.Key));
                edge.Numbers["free_at_close"]=Math.Min(edge.N("free_at_close"),relay.N("free_at_close"));
                edge.Numbers["relay_count"]=relaysOnEdge[p.Key].Length;
                for(int i=0;i<relaysOnEdge[p.Key].Length;i++)edge.Text["relay/"+Number(i)]=relaysOnEdge[p.Key][i];
            }
            // Diagnostics aggregate charter counts only. Physical handoffs
            // are allocated by site and time, never by these aggregate sums.
            foreach(var line in routesByLine)
            {
                var row=map.Rows["corridor/"+line.Key];
                long limit=line.Value.Sum(e=>LineLimit(e,closed));
                Slots(row,limit,line.Value.Sum(Held));
                row.Numbers["base_capacity"]=limit;
                row.Numbers["free_at_close"]=line.Value.Sum(e=>map.Rows["edge/"+e].N("free_at_close"));
            }
            foreach(var section in sharedSections)
            {
                var row=map.Rows["segment/"+section.Segment];
                row.Numbers["services"]=section.Corridors.Length;
                row.Numbers["chartered_on_services"]=section.Edges.Sum(Held);
                row.Numbers["receiving_places"]=section.Regions.Length==0?0:
                    section.Regions.Min(id=>RelayLimit(id,closed));
            }
        }
    }
}
