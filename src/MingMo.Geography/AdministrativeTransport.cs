using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.Spatial
{
    /// <summary>Trace textual mentions into the current model atlas. No inferred historical connections.</summary>
    public static class AdministrativeTransport
    {
        public static DomainState ReadAdministrativeTransport(this World world, string query, PlaceNames names = null)
        {
            // The live map cannot answer historical closure queries. Use one current cut for both reads.
            var history = world.ReadAdministrativeHistory(world.ElapsedSeconds, names);
            var view = WorldAdministration.SelectAdministration(history, query);
            var map = world.ReadWorldMap().Rows;
            var header = view.Row("transport");
            header.Text["access"] = "observer_only";
            header.Text["join"] = "gazetteer_mention_only";
            header.Text["evidence"] = "synthetic_atlas";
            header.Text["atlas"] = map["map"].S("basis");
            header.Text["atlas_sha256"] = map["map"].S("source_sha256");
            header.Text["service"] = map["map"].S("service");
            header.Numbers["as_of"] = map["map"].N("now");

            var sites = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var unit in view.Rows.Where(p => p.Key.StartsWith("admin/", StringComparison.Ordinal)))
            {
                string id = unit.Value.S("atlas_site");
                if (id != "") sites.Add(id);
            }
            foreach (string id in sites)
            {
                var site = view.Row(id);
                site.Text["label"] = history.Rows[id].S("label");
                foreach (string key in new[] { "gazetteer", "basis", "role" })
                    site.Text[key] = map[id].S(key);
            }

            var edges = new SortedSet<string>(StringComparer.Ordinal);
            var segments = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var pair in map)
            {
                if (!pair.Key.StartsWith("segment/", StringComparison.Ordinal)) continue;
                string a = "site/" + pair.Value.S("a"), b = "site/" + pair.Value.S("b");
                if (!sites.Contains(a) && !sites.Contains(b)) continue;
                if (sites.Contains(a)) view.Rows[a].Refs.Add(pair.Key);
                if (sites.Contains(b)) view.Rows[b].Refs.Add(pair.Key);
                segments.Add(pair.Key);
                edges.UnionWith(pair.Value.Refs.Where(id => id.StartsWith("edge/", StringComparison.Ordinal)));
            }
            header.Numbers["sites"] = sites.Count;
            header.Numbers["adjacent_segments"] = segments.Count;
            header.Numbers["directed_itineraries"] = edges.Count;
            header.Numbers["visits"] = 0;
            foreach (string id in edges)
            {
                var line = map[id];
                var edge = view.Row(id);
                string start = map["region/" + line.S("origin")].S("access_site");
                string end = map["region/" + line.S("destination")].S("access_site");
                edge.Text["origin_site"] = "site/" + start;
                edge.Text["destination_site"] = "site/" + end;
                edge.Numbers["disrupted"] = line.N("disrupted");
                edge.Numbers["quote_eligible"] = line.N("quote_eligible");
                edge.Refs.AddRange(line.Refs);
                segments.UnionWith(line.Refs);
                // A segment is shared by both directions. Follow the actual ordered links
                // from the edge's hub, preserving parallel modes and repeated visits.
                string current = start;
                for (int i = 0; i <= line.Refs.Count; i++)
                {
                    string site = "site/" + current;
                    if (sites.Contains(site))
                    {
                        var visit = view.Row("visit/" + id + "/" + i.ToString(CultureInfo.InvariantCulture));
                        visit.Text["site"] = site;
                        visit.Text["edge"] = id;
                        visit.Text["role"] = i == 0 ? "entry" : i == line.Refs.Count ? "exit" : "transit";
                        visit.Numbers["position"] = i;
                        if (i > 0) visit.Text["incoming"] = line.Refs[i - 1];
                        if (i < line.Refs.Count) visit.Text["outgoing"] = line.Refs[i];
                        header.Numbers["visits"]++;
                    }
                    if (i == line.Refs.Count) break;
                    var link = map[line.Refs[i]];
                    string a = link.S("a"), b = link.S("b");
                    current = current == a ? b : current == b ? a :
                        throw new InvalidOperationException("Disconnected atlas itinerary " + id);
                }
                if (current != end) throw new InvalidOperationException("Detached atlas endpoint " + id);
            }
            // Only expose geometry and live closure status. Booking and custody remain in World.
            foreach (string id in segments)
            {
                var link = map[id];
                var row = view.Row(id);
                foreach (string key in new[] { "a", "b", "ab_mode", "ba_mode" })
                    row.Text[key] = link.S(key);
                row.Numbers["metres"] = link.N("metres");
                row.Numbers["closed"] = link.N("closed");
                row.Refs.AddRange(link.Refs.Where(edges.Contains));
            }
            return view;
        }
    }
}
