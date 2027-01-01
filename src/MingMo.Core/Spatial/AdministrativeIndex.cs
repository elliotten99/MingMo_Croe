using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MingMo.Core.Spatial
{
    /// <summary>Immutable compilation identity. A dated civil parent does not imply operational control.</summary>
    public sealed class AdministrativePlace
    {
        public string Id { get; }
        public string Name { get; }
        public string Level { get; }
        public string SourceParent { get; }
        public string MentionSite { get; }
        private readonly (int first, int last, string parent)[] windows;

        internal AdministrativePlace(string[] fields)
        {
            Id=fields[0]; SourceParent=fields[1]; Name=fields[2]; Level=fields[3]; MentionSite=fields[4];
            windows=new (int,int,string)[fields.Length-5];
            for(int i=5;i<fields.Length;i++)
            {
                var w=fields[i].Split(',');
                windows[i-5]=(int.Parse(w[0],CultureInfo.InvariantCulture),int.Parse(w[1],CultureInfo.InvariantCulture),w[2]);
            }
        }

        public string ParentIn(int year)
        {
            foreach(var w in windows)if(w.first<=year && year<=w.last)return w.parent;
            return "";
        }
    }

    /// <summary>Physical access and civil identity for one existing account at the opening cut.</summary>
    public sealed class RegionalAddress
    {
        public string Region { get; }
        public string AccessSite { get; }
        public AdministrativePlace OpeningPrefecture { get; }
        public AdministrativePlace HubMention => AdministrativeIndex.Mention(AccessSite);

        internal RegionalAddress(string region,int year)
        {
            Region=region;
            AccessSite=Atlas.Reference.Hubs[region];
            OpeningPrefecture=AdministrativeIndex.Prefecture(region,year);
            if(OpeningPrefecture!=null && OpeningPrefecture.MentionSite!=AccessSite)
                throw new ArgumentException("Mismatched prefecture hub "+region);
        }
    }

    /// <summary>Source IDs and atlas references are available to a standalone Core host.</summary>
    public static class AdministrativeIndex
    {
        public const string Digest=AdministrativeData.Digest;
        private static readonly Dictionary<string,AdministrativePlace> units=new Dictionary<string,AdministrativePlace>(StringComparer.Ordinal);
        private static readonly Dictionary<string,AdministrativePlace> mentions=new Dictionary<string,AdministrativePlace>(StringComparer.Ordinal);

        // Explicit identities of the four existing prefecture accounts. An aggregate's hub,
        // a child of one of these units or a homonymous site cannot spend that account.
        private static readonly Dictionary<string,string> prefectures=new Dictionary<string,string>(StringComparer.Ordinal)
        {
            ["suzhou"]="mingshi.dili.40.0240", ["songjiang"]="mingshi.dili.40.0249",
            ["shuntian"]="mingshi.dili.40.0001", ["xian"]="mingshi.dili.42.0694"
        };

        static AdministrativeIndex()
        {
            using var reader=new StringReader(AdministrativeData.Rows);
            string line;
            while((line=reader.ReadLine())!=null)
            {
                var place=new AdministrativePlace(line.Split('|'));
                units.Add(place.Id,place);
                if(place.MentionSite!="")mentions.Add(place.MentionSite,place);
            }
            foreach(var item in mentions)
                if(!Atlas.Reference.Sites.TryGetValue(item.Key,out var site) || site.S("gazetteer")=="")
                    throw new InvalidDataException("Missing atlas reference "+item.Key);
            foreach(var item in prefectures)
                if(Atlas.Reference.Hubs[item.Key]!=units[item.Value].MentionSite || units[item.Value].Level!="府")
                    throw new InvalidDataException("Detached prefecture account "+item.Key);
        }

        public static int Count => units.Count;
        public static AdministrativePlace Find(string id) =>
            id!=null && units.TryGetValue(id,out var place) ? place : null;
        public static AdministrativePlace Mention(string site) =>
            site!=null && mentions.TryGetValue(site,out var place) ? place : null;

        public static AdministrativePlace Prefecture(string region,int year)
        {
            if(!prefectures.TryGetValue(region,out var id))return null;
            var unit=units[id];
            return unit.ParentIn(year)=="" ? null : unit;
        }

        internal static string Account(string address,int year)
        {
            if(address==null || !address.StartsWith("admin/",StringComparison.Ordinal))return address;
            var id=address.Substring(6);
            foreach(var p in prefectures)
                if(p.Value==id && Prefecture(p.Key,year)!=null)return p.Key;
            throw new ArgumentException("No dated prefecture account for "+address);
        }

        internal static string Edge(string id,int year)
        {
            if(id==null || id.IndexOf("admin/",StringComparison.Ordinal)<0)return id;
            string[] ends=id.Split('>');
            if(ends.Length!=2)throw new ArgumentException("Expected two directed endpoints");
            return Account(ends[0],year)+">"+Account(ends[1],year);
        }

        public static RegionalAddress ServiceAddress(this Opening opening,string address)
        {
            var key=Account(address,opening.StartYear);
            if(!opening.Regions.TryGetValue(key,out var region) || region.Id!=key)
                throw new ArgumentException("Unbound region "+address);
            return new RegionalAddress(key,opening.StartYear);
        }

        internal static void ValidateOpening(Opening opening)
        {
            var atlas=Atlas.Reference;
            atlas.Match(opening);
            foreach(var item in opening.Regions)
            {
                var address=opening.ServiceAddress(item.Key);
                if(atlas.Sites[address.AccessSite].S("group")!=item.Key)
                    throw new ArgumentException("Unbound region "+item.Key);
            }
            foreach(var item in opening.PrivateHolders)
                if(!opening.Regions.ContainsKey(item.Value.Region))
                    throw new ArgumentException("Unbound private holder "+item.Key);
            foreach(var item in opening.Polities)
                if(!opening.Regions.ContainsKey(item.Value.Seat))
                    throw new ArgumentException("Unbound treasury "+item.Key);
        }
    }
}
