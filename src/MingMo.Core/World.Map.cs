using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Spatial;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Research scope. This is not a dispatch authority or an actor's
        // knowledge. No balances are allocated to gazetteer points.
        public DomainState ReadWorldMap()
        {
            RequireWorldClock();
            var reference=Atlas.Reference;
            reference.Match(opening);
            var result=new DomainState();
            var header=result.Row("map");
            header.Text["basis"]=Atlas.Model;
            header.Text["source_sha256"]=Atlas.DataHash;
            header.Text["coordinates"]="WGS84/deg-e5";
            header.Text["extent"]="reference_points_not_boundaries";
            header.Text["service"]=atlas==null?"opening_days":"terrain_schedule";
            header.Text["access"]="observer_only";
            header.Numbers["now"]=ElapsedSeconds;
            header.Numbers["closed_day"]=Day;
            header.Numbers["enabled"]=atlas==null?0:1;
            header.Numbers["grid_width"]=TerrainGrid.Width;
            header.Numbers["grid_height"]=TerrainGrid.Height;
            header.Numbers["grid_step_e5"]=TerrainGrid.StepE5;
            foreach(var p in reference.Sites)
                result.Rows.Add("site/"+p.Key,EnvironmentRules.CloneRecord(p.Value));
            foreach(var p in reference.Links)
            {
                var r=EnvironmentRules.CloneRecord(p.Value);
                r.Numbers["closed"]=SegmentStopped(p.Key,ElapsedSeconds)?1:0;
                result.Rows.Add("segment/"+p.Key,r);
            }

            // Reuse the same cut as the ordinary time interface. Field
            // observations and basin storage can move before day close.
            // Project routes from the same time read so that commercial
            // letters, payments, duty returns, flood alerts and freight have
            // exactly the same position and publication rules on both views.
            var timeline=ReadWorldTime();
            foreach(string prefix in new[]{"region/","water/","basin/","exposure/",Continuity.SettlementClock.Prefix,
                         "journey/","route/","closed/",Continuity.WarningClock.Post,Continuity.CarrierClock.Prefix,Homeward,WaitingLine,StationBook,AtCounter,
                         Waybill,HeardAtHome,Outstation,Member,WorkOffer,Judgment,LandingOrder,Recruitment,WorkShift,Kitchen,"field_choice/"})
                foreach(var row in WithPrefix(timeline,prefix))result.Rows.Add(row.Key,row.Value);
            foreach(var pair in opening.Basins)
            {
                var b=pair.Value;
                var row=result.Rows["basin/"+pair.Key];
                row.Text["downstream"]=b.Downstream;
                if(b.Downstream=="")continue;
                var drain=result.Row("drain/"+pair.Key+">"+b.Downstream);
                drain.Text["from"]=pair.Key;
                drain.Text["to"]=b.Downstream;
                drain.Numbers["travel_days"]=Continuity.RiverReaches.Days(b);
                drain.Numbers["release_limit"]=b.N("downstream_capacity");
            }
            foreach(var p in opening.Regions)
            {
                var id=p.Key;
                var row=result.Rows["region/"+id];
                var legal=state.Jurisdictions[id];
                var a=state.Accounts[id];
                row.Text["label"]=p.Value.Label;
                row.Text["basin"]=p.Value.Basin;
                row.Text["access_site"]=servicePlaces[id].AccessSite;
                row.Text["legal_polity"]=legal.LegalPolity;
                row.Text["controller"]=legal.Controller;
                row.Text["collector"]=legal.Collector;
                row.Numbers["controller_since_month"]=legal.ControllerSince;
                row.Numbers["collector_since_month"]=legal.CollectorSince;
                row.Numbers["cloth"]=a.Cloth;
                row.Numbers["fiber"]=a.Fiber;
                row.Numbers["yarn"]=a.Yarn;
                row.Numbers["land_units"]=p.Value.N("land_units");
                foreach(var site in reference.Sites.Where(s=>s.Value.S("group")==id))
                    row.Refs.Add("site/"+site.Key);
                result.Rows["basin/"+p.Value.Basin].Refs.Add("region/"+id);
            }
            foreach(var p in opening.Polities)
            {
                var r=result.Row("seat/"+p.Key);
                r.Text["opening_seat"]=p.Value.Seat;
                r.Text["label"]=p.Value.Label;
            }

            // Only already committed departures. During P1 and open P2,
            // new reservations are not published as settled spare capacity.
            var closed=LatestClose;
            var used=HeldLines(closed,closed.Domains[DayFrame]);
            foreach(var p in opening.Routes)
            {
                var route=p.Value;
                var plan=reference.Routes[p.Key];
                var shared=result.Row("corridor/"+route.Corridor);
                shared.Refs.Add("edge/"+p.Key);
                shared.Numbers["base_capacity"]=atlas==null?route.Capacity:LineLimit(p.Key,closed);
                shared.Numbers["as_of_day"]=Day;
                shared.Numbers["booked_at_close"]=used.TryGetValue(route.Corridor,out long n)?n:0;
                var edge=result.Row("edge/"+p.Key);
                edge.Text["corridor"]=route.Corridor;
                edge.Text["origin"]=route.Origin;
                edge.Text["destination"]=route.Destination;
                edge.Text["transport"]=route.S("route_transport_class");
                edge.Numbers["metres"]=plan.Metres;
                edge.Numbers["reference_days"]=route.N("reference_days",route.TravelDays);
                edge.Numbers["service_days"]=route.TravelDays;
                edge.Numbers["scheduled_seconds"]=CloseAt(route.TravelDays);
                edge.Numbers["model_movement_seconds"]=plan.Seconds;
                edge.Numbers["model_handover_seconds"]=plan.Slack;
                edge.Numbers["closed_at_entry"]=IsClosed(p.Key,ElapsedSeconds)?1:0;
                bool disrupted=MapDisrupted(p.Key);
                edge.Numbers["disrupted"]=disrupted?1:0;
                edge.Numbers["quote_eligible"]=CanQuoteService(p.Key,disrupted)?1:0;
                edge.Numbers["capacity_bonus"]=state.CapacityBonus.TryGetValue(p.Key,out long gain)?gain:0;
                long start=0;
                foreach(var step in plan.Steps)
                {
                    edge.Refs.Add("segment/"+step.Link);
                    if(atlas!=null)edge.Numbers["start/"+step.Link]=start;
                    start+=step.Seconds;
                    result.Rows["segment/"+step.Link].Refs.Add("edge/"+p.Key);
                }
            }
            ReadSectionBookings(result,closed);
            BindMapPlaces(result,ElapsedSeconds);
            BindMapFreight(result);
            return result;
        }

        private bool MapDisrupted(string id) => IsClosed(id,ElapsedSeconds) ||
            (atlas!=null && atlas.Routes[id].Steps.Any(s=>SegmentStopped(s.Link,ElapsedSeconds)));

        // Use each direction's own issuing office, not the opposite side of
        // the shared corridor. A quote does not reserve staff or grant passage.
        private bool CanQuoteService(string edge,bool disrupted) =>
            !disrupted && LineLimit(edge,LatestClose)>0;

        // The shortest currently open service route. It is a diagnostic
        // quote, with neither foreknowledge of closures nor a claim on seats.
        public Record ReadMapRoute(string from,string to)
        {
            RequireWorldClock();
            var model=Atlas.Reference;
            model.Match(opening);
            int year=PlaceYear(ElapsedSeconds);
            from=AdministrativeIndex.Account(from,year);
            to=AdministrativeIndex.Account(to,year);
            if(!opening.Regions.ContainsKey(from) || !opening.Regions.ContainsKey(to))
                throw new ArgumentException("Unknown regional account");
            var network=new Economy.Roads(opening.Routes.Values
                .Where(r=>CanQuoteService(r.Id,MapDisrupted(r.Id)))
                .Select(r=>(r.Id,r.Origin,r.Destination,r.TravelDays)));
            var path=network.Find(from,to);
            var read=Itinerary("unreserved_service",from,to,path);
            if(path==null)return read;
            read.Numbers["service_days"]=path.Days;
            read.Numbers["seconds"]=CloseAt(path.Days);
            read.Numbers["metres"]=path.Edges.Sum(id=>model.Routes[id].Metres);
            foreach(string id in path.Edges)read.Refs.Add("edge/"+id);
            return read;
        }

        // Additional local connections only establish physical reachability.
        // They have no commercial or legal authority and cannot bypass World.
        public Record ReadSiteRoute(string from,string to)
        {
            RequireWorldClock();
            var model=Atlas.Reference;
            if(!model.Sites.ContainsKey(from) || !model.Sites.ContainsKey(to))
                throw new ArgumentException("Unknown reference point");
            var network=new Economy.Roads(model.Steps.Values
                .Where(s=>!SegmentStopped(s.Link,ElapsedSeconds)).Select(s=>(s.Key,s.Start,s.End,s.Seconds)));
            var path=network.Find(from,to);
            var read=Itinerary("physical_only",from,to,path);
            if(path==null)return read;
            read.Numbers["seconds"]=path.Days; // the supplied additive edge cost is in seconds
            read.Numbers["metres"]=path.Edges.Sum(k=>(long)model.Steps[k].Metres);
            foreach(string k in path.Edges)read.Refs.Add("segment/"+model.Steps[k].Link);
            return read;
        }

        private Record Itinerary(string kind,string from,string to,Economy.Path path) => new Record
        {
            Text={["basis"]=kind,["from"]=from,["to"]=to},
            Numbers={["now"]=ElapsedSeconds,["reachable"]=path==null?0:1}
        };
    }
}
