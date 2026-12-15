using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.Spatial
{
    /// <summary>Explicit observer annotations, keyed by site/&lt;id&gt; or region/&lt;id&gt;.
    /// They are independent of simulation state and are never legal decisions.</summary>
    public sealed class PlaceNames
    {
        private readonly SortedDictionary<string,SortedDictionary<long,(string label,string source)>> entries =
            new SortedDictionary<string,SortedDictionary<long,(string,string)>>(StringComparer.Ordinal);

        public void Add(string place,long from,string label,string source)
        {
            if(!IsPlace(place) || string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(source))
                throw new ArgumentException("A qualified place, label and source are required");
            if(from<=0)throw new ArgumentOutOfRangeException(nameof(from));
            if(!entries.TryGetValue(place,out var names))
                entries.Add(place,names=new SortedDictionary<long,(string,string)>());
            names.Add(from,(label,source));
        }

        private static bool IsPlace(string key) => key!=null &&
            (key.StartsWith("region/",StringComparison.Ordinal) || key.StartsWith("site/",StringComparison.Ordinal));

        internal void Apply(DomainState view,long asOf)
        {
            foreach(var pair in entries)
            {
                var key=pair.Key;
                long from=0;
                foreach(var name in pair.Value)
                {
                    if(name.Key>asOf)break;
                    if(!view.Rows.TryGetValue(key,out var place))
                        throw new ArgumentException("Unknown place "+key);
                    var old=view.Row("former_name/"+key+"/"+from.ToString(CultureInfo.InvariantCulture));
                    old.Text["place"]=key;
                    old.Text["label"]=place.S("label");
                    old.Text["source"]=place.S("label_source","opening");
                    old.Text["label_basis"]=place.S("label_basis","opening");
                    old.Numbers["from"]=from;
                    old.Numbers["until"]=name.Key;
                    from=name.Key;
                    place.Numbers["label_from"]=from;
                    place.Text["label"]=name.Value.label;
                    place.Text["label_source"]=name.Value.source;
                    place.Text["label_basis"]="observer_annotation";
                }
            }
        }

        /// <summary>All exact current or former matches at this cut, including homonyms.</summary>
        public static IReadOnlyList<string> Find(DomainState view,string label)
        {
            var matches=new SortedSet<string>(StringComparer.Ordinal);
            foreach(var pair in view.Rows)
                if(pair.Value.S("label")==label)
                {
                    if(IsPlace(pair.Key))matches.Add(pair.Key);
                    else if(pair.Key.StartsWith("former_name/",StringComparison.Ordinal))
                        matches.Add(pair.Value.S("place"));
                }
            return matches.ToArray();
        }
    }
}
