using System;
using System.Collections.Generic;
using System.IO;
using MingMo.Core.Spatial;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Only the new-game option copy is normalized. An archived debt or active
        // ticket retains its original holders even when a nominal parent lapses.
        internal static void BindOpeningAddresses(WorldOptions request)
        {
            int year=request.StartYear;
            for(int i=0;i<request.BlockedRoutes.Count;i++)
                request.BlockedRoutes[i]=AdministrativeIndex.Edge(request.BlockedRoutes[i],year);
            foreach(var item in request.Parameters)
            {
                if(!item.Key.StartsWith(OpeningDebt,StringComparison.Ordinal) || item.Value==null)continue;
                var text=item.Value.Text;
                if(text.TryGetValue("from",out var from))text["from"]=AdministrativeIndex.Account(from,year);
                if(text.TryGetValue("to",out var to))text["to"]=AdministrativeIndex.Account(to,year);
                if(text.TryGetValue("route",out var route))text["route"]=AdministrativeIndex.Edge(route,year);
            }
        }

        private int PlaceYear(long instant) => Continuity.HistoricalCalendar.Read(opening,instant).Gregorian?.Year ?? 0;

        private readonly Dictionary<string,RegionalAddress> servicePlaces =
            new Dictionary<string,RegionalAddress>(StringComparer.Ordinal);

        // Bind the graph once. A changing civil parent cannot relocate a warehouse
        // or turn a service through a station into an issuing office there.
        private void OpenServicePlaces()
        {
            foreach(var region in opening.Regions.Keys)
                servicePlaces.Add(region,opening.ServiceAddress(region));
            if(atlas==null)return;
            foreach(var item in opening.Routes)
            {
                var steps=atlas.Routes[item.Key].Steps;
                string last=servicePlaces[item.Value.Origin].AccessSite;
                foreach(var step in steps)
                {
                    if(step.Start!=last)throw new InvalidDataException("Broken atlas chain "+item.Key);
                    last=step.End;
                }
                if(steps.Length==0 || last!=servicePlaces[item.Value.Destination].AccessSite)
                    throw new InvalidDataException("Detached atlas endpoint "+item.Key);
            }
        }

        private void ValidatePlaceCustody(WorldState data)
        {
            foreach(var p in data.Accounts)
            {
                var a=p.Value;
                if(p.Key!=a.Id || !servicePlaces.ContainsKey(a.Location) ||
                   opening.Regions.ContainsKey(p.Key) && p.Key!=a.Location ||
                   opening.PrivateHolders.TryGetValue(p.Key,out var holder) && holder.Region!=a.Location ||
                   p.Key=="treasury:"+a.Polity && opening.Polities[a.Polity].Seat!=a.Location)
                    throw new InvalidDataException("Unbound geographic account "+p.Key);
            }
            foreach(var r in opening.Regions.Keys)
                if(!data.Accounts.ContainsKey(r) || !data.Jurisdictions.TryGetValue(r,out var j) || j.Region!=r)
                    throw new InvalidDataException("Missing regional custody "+r);
            foreach(var a in data.Assets.Values)
                if(!opening.Regions.ContainsKey(a.Region))throw new InvalidDataException("Unknown geographic asset location");
            foreach(var a in data.AssetProjects.Values)
                if(!opening.Regions.ContainsKey(a.Region))throw new InvalidDataException("Unknown geographic work location");
        }

        private void ValidateFreightPath(WorldState data,FlowPool lot)
        {
            if(!data.Accounts.TryGetValue(lot.Origin,out var from) || !data.Accounts.TryGetValue(lot.Destination,out var to))
                throw new InvalidDataException("Unknown geographic freight holder "+lot.Id);
            ValidateLegs(lot.Route,from.Location,to.Location);
            // Goods carry a payment itinerary, not a guarantee of return capacity.
            // Its service IDs and durations need not mirror the outward ones.
            if(IsTrade(lot.Kind) || lot.Kind=="repair_purchase")
                ValidateLegs(lot.ReturnRoute,to.Location,from.Location);

            void ValidateLegs(List<string> path,string origin,string destination)
            {
                if(!servicePlaces.TryGetValue(origin,out var current))
                    throw new InvalidDataException("Unknown geographic freight origin "+lot.Id);
                foreach(string id in path)
                {
                    if(!opening.Routes.TryGetValue(id,out var service) || service.Origin!=current.Region ||
                       !servicePlaces.TryGetValue(service.Destination,out current))
                        throw new InvalidDataException("Discontinuous geographic freight path "+lot.Id);
                }
                // Same-location transfers, including treasury handovers, may have no edges.
                if(current.Region!=destination)throw new InvalidDataException("Wrong geographic freight destination "+lot.Id);
            }
        }

        private void BindMapPlaces(DomainState view,long instant)
        {
            int year=PlaceYear(instant);
            foreach(var p in Atlas.Reference.Sites)
            {
                var place=AdministrativeIndex.Mention(p.Key);
                if(place==null)continue;
                var site=view.Rows["site/"+p.Key];
                site.Text["administrative_mention"]="admin/"+place.Id;
                string parent=place.ParentIn(year);
                if(parent!="")site.Text["nominal_parent"]="admin/"+parent;
            }
            foreach(var key in opening.Regions.Keys)
            {
                var place=AdministrativeIndex.Prefecture(key,year);
                if(place!=null)view.Rows["region/"+key].Text["prefecture"]="admin/"+place.Id;
            }
        }

        private void BindMapFreight(DomainState view)
        {
            foreach(var item in WithPrefix(LatestClose.Domains[DayFrame],FreightLine))
            {
                if(!view.Rows.TryGetValue("route/"+item.Key,out var row))continue;
                var ticket=state.FlowPools[item.Value.Refs[0]];
                // The issuing region can differ from a beneficiary's later residence.
                // Use the dispatch date for the name binding, never the date of inspection.
                int year=PlaceYear(CloseAt(item.Value.N("sent_day")));
                void Endpoint(string role,string id)
                {
                    string region=state.Accounts[id].Location;
                    row.Text[role+"_holder"]=id;
                    row.Text[role+"_region"]="region/"+region;
                    row.Text[role+"_hub"]="site/"+servicePlaces[region].AccessSite;
                    var place=AdministrativeIndex.Prefecture(region,year);
                    if(place!=null)row.Text[role+"_prefecture"]="admin/"+place.Id;
                }
                Endpoint("origin",ticket.Origin);
                Endpoint("destination",ticket.Destination);
            }
        }
    }
}
