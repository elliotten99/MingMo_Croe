using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.Spatial
{
    // Static reference data have no households or operating balances. Only
    // existing region-to-region carriers can book money, inventory or seats.
    internal sealed partial class Atlas
    {
        internal const string Option="v5/atlas", Stop="v5/linkstop/";
        internal const string Model="wgs84-reference-itineraries/1";
        internal static readonly Atlas Reference=new Atlas();
        internal readonly SortedDictionary<string,Record> Sites=new SortedDictionary<string,Record>(StringComparer.Ordinal);
        internal readonly SortedDictionary<string,Record> Links=new SortedDictionary<string,Record>(StringComparer.Ordinal);
        internal readonly SortedDictionary<string,Path> Routes=new SortedDictionary<string,Path>(StringComparer.Ordinal);
        internal readonly Dictionary<string,string> Hubs=new Dictionary<string,string>(StringComparer.Ordinal);
        internal readonly Dictionary<string,Step> Steps=new Dictionary<string,Step>(StringComparer.Ordinal);

        internal sealed class Step
        {
            internal string Key,Start,End,Mode,Link;
            internal int Metres,Seconds;
        }

        internal sealed class Path
        {
            internal Step[] Steps;
            internal int Days;
            internal long Seconds,Metres;
            internal long Slack => (long)Days*World.SecondsPerDay-Seconds;
        }

        private Atlas() => Populate();

        private void Place(string key,string label,int geonames,int x,int y,string group,string role,string reference)
        {
            var site=TerrainGrid.Read(x,y);
            site.Text["label"]=label;
            site.Text["role"]=role;
            site.Text["group"]=group;
            site.Text["basis"]=geonames>0?"geonames_vicinity":"synthetic_sea_point";
            if(reference!="")site.Text["gazetteer"]=reference;
            if(geonames>0)site.Numbers["geonames"]=geonames;
            site.Numbers["lon_e5"]=x;
            site.Numbers["lat_e5"]=y;
            Sites.Add(key,site);
            if(role=="hub")Hubs.Add(group,key);
        }

        private static string Key(string a,string mode,string b) => a+">"+b+"/"+mode;
        private static string Reverse(string mode) => mode=="up"?"down":mode=="down"?"up":mode;

        // Synthetic civil logistics rates. A day includes ordinary stops.
        // Relief is a proxy along a reference line, never a measured ascent.
        private static int Duration(string mode,int metres,int rough)
        {
            int perDay=mode switch
            {
                "road"=>30000,"canal"=>45000,"up"=>36000,"down"=>75000,
                "sea"=>110000,"estuary"=>47000,"ferry"=>36000,
                _=>throw new ArgumentException("Unknown transport mode")
            };
            long travel=(World.SecondsPerDay*(long)metres+perDay-1)/perDay;
            long relief=mode=="road"?(long)rough*World.SecondsPerDay/3200:0;
            int transfer=mode=="ferry"?7200:mode=="estuary"?14400:0;
            return checked((int)(travel+relief+transfer));
        }

        private void Segment(string a,string mode,string b,int metres,int samples,int land,int relief,int rough)
        {
            string id=(mode=="up"||mode=="down"?"river":mode)+":"+a+":"+b;
            int Direction(string start,string end,string kind)
            {
                string key=Key(start,kind,end);
                int seconds=Duration(kind,metres,rough);
                Steps.Add(key,new Step{Key=key,Start=start,End=end,Mode=kind,Link=id,Metres=metres,Seconds=seconds});
                return seconds;
            }
            var row=new Record
            {
                Text={["a"]=a,["b"]=b,["ab_mode"]=mode,["ba_mode"]=Reverse(mode)},
                Numbers={["metres"]=metres,["samples"]=samples,["nonocean"]=land,["profile_relief_m"]=relief,
                         ["rough_m"]=rough,["ab_seconds"]=Direction(a,b,mode),["ba_seconds"]=Direction(b,a,Reverse(mode))}
            };
            Links.Add(id,row);
        }

        private void Line(string a,string b,string itinerary)
        {
            string[] route=itinerary.Split(' ');
            var outward=new List<Step>();
            string last=route[0];
            foreach(string item in route.Skip(1))
            {
                string[] parts=item.Split('/');
                outward.Add(Steps[Key(last,parts[0],parts[1])]);
                last=parts[1];
            }
            if(route[0]!=Hubs[a] || last!=Hubs[b])throw new InvalidOperationException("Detached corridor endpoints");
            void Add(string id,Step[] steps)
            {
                long seconds=steps.Sum(s=>(long)s.Seconds);
                int days=checked((int)((seconds+World.SecondsPerDay-1)/World.SecondsPerDay));
                Routes.Add(id,new Path{Steps=steps,Seconds=seconds,Metres=steps.Sum(s=>(long)s.Metres),Days=days});
            }
            Add(a+">"+b,outward.ToArray());
            Add(b+">"+a,outward.AsEnumerable().Reverse().Select(s=>Steps[Key(s.End,Reverse(s.Mode),s.Start)]).ToArray());
        }

        internal static bool Enabled(WorldOptions options)
        {
            if(!options.Parameters.TryGetValue(Option,out var row))return false;
            if(row==null || row.Numbers.Count!=1 || row.Text.Count!=0 || row.Refs.Count!=0 ||
               row.N("enabled",-1)<0 || row.N("enabled")>1)
                throw new ArgumentException("Expected v5/atlas with enabled = 0 or 1");
            return row.N("enabled")==1;
        }

        internal static void Configure(Opening opening,WorldOptions options)
        {
            if(!Enabled(options))return;
            var model=Reference;
            model.Match(opening);
            opening.Metadata.Text["atlas"]=Model;
            opening.Metadata.Text["atlas_source"]=DataHash;
            foreach(var r in opening.Routes.Values)
            {
                var path=model.Routes[r.Id];
                r.Numbers.Add("reference_days",r.TravelDays);
                r.Numbers.Add("route_metres",path.Metres);
                r.Numbers.Add("transit_seconds",path.Seconds);
                r.Numbers.Add("handover_seconds",path.Slack);
                r.TravelDays=path.Days;
            }
        }

        internal void Match(Opening opening)
        {
            if(!Hubs.Keys.OrderBy(k=>k,StringComparer.Ordinal).SequenceEqual(opening.Regions.Keys) ||
               !Routes.Keys.SequenceEqual(opening.Routes.Keys))
                throw new ArgumentException("The atlas cannot reassign an unknown regional opening");
            foreach(var p in opening.Routes)
                if(p.Key!=p.Value.Id || p.Key!=p.Value.Origin+">"+p.Value.Destination)
                    throw new ArgumentException("Misbound geographical endpoints "+p.Key);
        }

        internal void Validate(Opening opening)
        {
            Match(opening);
            if(opening.Metadata.S("atlas")!=Model || opening.Metadata.S("atlas_source")!=DataHash)
                throw new ArgumentException("Missing geographic profile");
            foreach(var pair in Routes)
            {
                var r=opening.Routes[pair.Key];
                var p=pair.Value;
                if(r.TravelDays!=p.Days || r.N("reference_days")<=0 || r.N("route_metres")!=p.Metres ||
                   r.N("transit_seconds")!=p.Seconds || r.N("handover_seconds",-1)!=p.Slack)
                    throw new ArgumentException("Inconsistent transport clock for "+pair.Key);
            }
        }
    }
}
