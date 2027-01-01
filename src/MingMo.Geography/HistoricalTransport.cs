using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MingMo.Core.Spatial
{
    /// <summary>Optional local research index. Keys belong to occurrences, never to spellings or points.</summary>
    public sealed class HistoricalTransport
    {
        private const string IndexHash = "7fa027c3a51daa08fae6fd97c87e7f435d2fcd2c427a8afb1defa3f63b41b2d3";
        private readonly string archive;
        private readonly Dictionary<string,Record> rows = new Dictionary<string,Record>(StringComparer.Ordinal);
        private readonly Dictionary<string,string> keys = new Dictionary<string,string>(StringComparer.Ordinal);
        private readonly ILookup<string,string> byRoute, byEndpoint, byUnit, byLabel;

        public static HistoricalTransport Load(string path)
        {
            using var input = File.OpenRead(path);
            if (input.Length != IndexLength) throw new InvalidDataException("Wrong transport index size.");
            using var reader = new BinaryReader(input);
            return new HistoricalTransport(reader.ReadBytes(IndexLength));
        }

        private const int IndexLength = 2709506;
        public HistoricalTransport(byte[] index)
        {
            if (index == null || index.Length != IndexLength) throw new InvalidDataException("Wrong transport index size.");
            using var hash = SHA256.Create();
            var data = (byte[])index.Clone();
            if (BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "").ToLowerInvariant() != IndexHash)
                throw new InvalidDataException("Wrong transport index digest.");
            using var reader = new StringReader(new UTF8Encoding(false, true).GetString(data));
            archive = reader.ReadLine().Split('\t')[1];
            string kind = "", line;
            string[] names = Array.Empty<string>();
            while ((line = reader.ReadLine()) != null)
            {
                var fields = line.Split('\t');
                if (line[0] == '@')
                {
                    kind = fields[0].Substring(1);
                    names = fields.Skip(1).ToArray();
                    continue;
                }
                if (fields.Length != names.Length) throw new InvalidDataException("Invalid transport record.");
                string key = kind + "/" + fields[0];
                var row = new Record();
                for (int i = 0; i < fields.Length; i++)
                    if (names[i] == "sequence") row.Numbers.Add("sequence", long.Parse(fields[i], CultureInfo.InvariantCulture));
                    else if (fields[i] != "") row.Text.Add(names[i], fields[i]);
                string unit = row.S("unit_id");
                if (unit != "" && AdministrativeSources.Instance.Units[unit].Path != row.S("unit_path"))
                    throw new InvalidDataException("Administrative reference mismatch at " + key);
                rows.Add(key, row);
                keys.Add(fields[0], key);
            }
            byUnit = rows.Where(p => p.Value.S("unit_id") != "")
                .ToLookup(p => "admin/" + p.Value.S("unit_id"), p => p.Key, StringComparer.Ordinal);
            byLabel = rows.Where(p => p.Value.S("raw_label") != "")
                .ToLookup(p => p.Value.S("raw_label"), p => p.Key, StringComparer.Ordinal);
            byRoute = rows.Where(p => p.Value.S("route_id") != "")
                .ToLookup(p => p.Value.S("route_id"), p => p.Key, StringComparer.Ordinal);
            foreach (var p in rows)
            {
                if (p.Key.StartsWith("route/", StringComparison.Ordinal))
                    p.Value.Refs.AddRange(byRoute[p.Value.S("route_id")].Where(k => k.StartsWith("node/", StringComparison.Ordinal))
                        .OrderBy(k => rows[k].N("sequence")));
                else if (p.Value.S("left_node_id") != "")
                    p.Value.Refs.AddRange(new[] { keys[p.Value.S("left_node_id")], keys[p.Value.S("right_node_id")] });
                else if (p.Value.S("from_node_id") != "")
                    p.Value.Refs.AddRange(new[] { keys[p.Value.S("from_node_id")], keys[p.Value.S("to_node_id")] });
                else if (p.Value.S("source_class") == "yitong_route_station")
                    p.Value.Refs.Add(keys[p.Value.S("source_record_id")]);
            }
            byEndpoint = rows.Where(p => !p.Key.StartsWith("route/", StringComparison.Ordinal))
                .SelectMany(p => p.Value.Refs.Select(id => (id, key: p.Key)))
                .ToLookup(p => p.id, p => p.key, StringComparer.Ordinal);
        }

        internal DomainState Read(World world, string query)
        {
            if (string.IsNullOrWhiteSpace(query) || query == "label:" || query == "admin/")
                throw new ArgumentException("Specify a transport record, exact label or administrative ID.");
            var cut = world.ReadAdministrativeHistory(world.ElapsedSeconds).Rows;
            var view = new DomainState();
            var header = view.Row("transport_evidence");
            header.Text["access"] = "observer_only";
            header.Text["archive_sha256"] = archive;
            header.Text["index_sha256"] = IndexHash;
            header.Text["admin_sha256"] = cut["administration"].S("units_sha256");
            header.Text["query"] = query;
            header.Text["snapshot"] = "MingMo_Transport_Addon_20270101";
            header.Text["distance_basis"] = "stated_span_only";
            header.Text["reference_links"] = "source_metadata_only_no_geometry";
            header.Text["sequence_basis"] = "source_order_only";
            header.Text["point_basis"] = "modern_admin_reference_only";
            header.Text["use"] = "unverified_for_travel";
            header.Numbers["as_of"] = world.ElapsedSeconds;
            header.Numbers["exact_station_points"] = 0;
            if (query.StartsWith("label:", StringComparison.Ordinal))
                header.Refs.AddRange(byLabel[query.Substring(6)]);
            else if (query.StartsWith("admin/", StringComparison.Ordinal))
                header.Refs.AddRange(byUnit[query]);
            else if (keys.TryGetValue(query, out var key)) header.Refs.Add(key);
            else if (rows.ContainsKey(query)) header.Refs.Add(query);
            header.Refs.Sort(StringComparer.Ordinal);
            header.Numbers["matches"] = header.Refs.Count;

            var selected = new SortedSet<string>(header.Refs, StringComparer.Ordinal);
            foreach (string hit in header.Refs)
            {
                if (hit.StartsWith("route/", StringComparison.Ordinal))
                    selected.UnionWith(byRoute[rows[hit].S("route_id")]);
                else if (hit.StartsWith("node/", StringComparison.Ordinal))
                    selected.UnionWith(byEndpoint[hit]);
            }
            // Resolve one neighbourhood, without recursively joining names, unit IDs or shared coordinates.
            foreach (string id in selected.ToArray()) selected.UnionWith(rows[id].Refs);
            foreach (string id in selected)
            {
                var source = rows[id];
                var copy = view.Row(id);
                foreach (var p in source.Text) copy.Text.Add(p.Key, p.Value);
                foreach (var p in source.Numbers) copy.Numbers.Add(p.Key, p.Value);
                copy.Refs.AddRange(source.Refs);
                string route = source.S("route_id");
                if (route != "" && !selected.Contains(keys[route]))
                {
                    var info = rows[keys[route]];
                    foreach (string field in new[] { "volume", "section_label", "date_scope", "transcription_status", "late_ming_status" })
                        copy.Text[field] = info.S(field);
                }
                if (source.S("unit_id") == "") continue;
                string admin = "admin/" + source.S("unit_id");
                copy.Text["admin"] = admin;
                if (view.Rows.ContainsKey(admin)) continue;
                var unit = cut[admin];
                unit.Refs.Clear();
                foreach (string field in new[] { "atlas_site", "reference_group", "gazetteer" }) unit.Text.Remove(field);
                view.Rows.Add(admin, unit);
            }
            return view;
        }
    }

    public static class TransportEvidence
    {
        public static DomainState ReadTransportEvidence(this World world, HistoricalTransport index, string query) =>
            (index ?? throw new ArgumentNullException(nameof(index))).Read(world, query);
    }
}
