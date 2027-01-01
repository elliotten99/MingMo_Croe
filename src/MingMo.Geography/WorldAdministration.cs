using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Unit = MingMo.Core.Spatial.AdministrativeSources.Unit;

namespace MingMo.Core.Spatial
{
    /// <summary>Observer extensions over detached World reads. No rules, dispatch or accounts.</summary>
    public static class WorldAdministration
    {
        private const string Prefix = "admin/";
        private static AdministrativeSources Sources => AdministrativeSources.Instance;

        public static DomainState ReadAdministrativeMap(this World world)
        {
            var view=Annotate(world, world.ReadWorldMap(), world.ElapsedSeconds);
            var districts=world.ReadDistricts();
            view.Rows["map"].Text["settlement_version"]=districts.Rows["districts"].S("version");
            foreach (var p in districts.Rows.Where(p=>p.Key.StartsWith("region/",StringComparison.Ordinal)))
                view.Rows[p.Key].Text["settlement_group"]=p.Value.S("group");
            return view;
        }

        public static DomainState ReadSettlementMap(this World world)
        {
            var view=world.ReadDistrictCustody();
            var map=world.ReadAdministrativeMap();
            foreach (var p in map.Rows.Where(p=>p.Key.StartsWith(Prefix,StringComparison.Ordinal)))
            {
                string region=p.Value.S("reference_group");
                if (region=="") continue;
                var row=view.Row(p.Key);
                row.Text["reference_group"]=region;
                row.Text["name"]=p.Value.S("name");
                row.Text["atlas_site"]=p.Value.S("atlas_site");
                row.Text["status"]=p.Value.S("status");
                row.Text["basis"]="textual_mention_only";
                view.Rows[region].Refs.Add(p.Key);
            }
            return view;
        }

        public static DomainState ReadAdministrativeHistory(this World world, long asOf, PlaceNames names = null) =>
            Annotate(world, world.ReadPlaceHistory(asOf, names), asOf);

        private static DomainState Annotate(World world, DomainState view, long asOf)
        {
            // ReadPlaceHistory has already checked the cut. World dates start
            // at midnight. Subtract closed days, not rounded elapsed durations.
            var clock = world.ReadWorldTime().Rows["calendar"];
            var header = view.Row("administration");
            header.Text["access"] = "observer_only";
            header.Text["extent"] = "compilation_not_simultaneous";
            header.Text["links"] = "textual_mentions_not_seats_routes_or_boundaries";
            header.Text["dating"] = "inferred_nominal_parent_whole_gregorian_years";
            header.Text["snapshot"] = "MingAdmin/20261230";
            header.Text["units_sha256"] = Sources.UnitsHash;
            header.Text["points_sha256"] = Sources.PointsHash;
            header.Text["periods_sha256"] = Sources.PeriodsHash;
            header.Numbers["as_of"] = asOf;
            int? year = null;
            if (clock.Numbers.ContainsKey("gregorian_year"))
            {
                var today = new DateTime((int)clock.N("gregorian_year"), (int)clock.N("gregorian_month"),
                                         (int)clock.N("gregorian_day"));
                var cut = today.AddDays(asOf / World.SecondsPerDay - world.ElapsedSeconds / World.SecondsPerDay);
                header.Text["gregorian_date"] = cut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                year = cut.Year;
            }
            foreach (var u in Sources.Units.Values)
            {
                var row = view.Row(Prefix + u.Id);
                row.Text["unit_id"] = u.Id;
                row.Text["path"] = u.Path;
                row.Text["name"] = u.Name;
                row.Text["kind"] = u.Kind;
                row.Text["admin_level"] = u.Class;
                row.Text["record_type"] = u.Type;
                row.Text["source_volume"] = u.Volume;
                row.Text["source_url"] = u.Url;
                row.Numbers["level"] = u.Level;
                row.Numbers["priority_review"] = u.Priority;
                if (u.Parent != "")
                {
                    row.Text["source_parent"] = Prefix + u.Parent;
                    // Refs on an admin row are strictly the source's immediate children.
                    view.Row(Prefix + u.Parent).Refs.Add(Prefix + u.Id);
                }
                DescribeTime(row, u, year);
                DescribePoint(row, u);
                string status = row.S("status");
                header.Numbers[status] = header.N(status) + 1;
            }
            foreach (var pair in view.Rows)
            {
                if (!pair.Key.StartsWith("site/", StringComparison.Ordinal)) continue;
                var site = pair.Value;
                var unit = Mention(pair.Key, site);
                if (unit == null) continue;
                var key = Prefix + unit.Id;
                var row = view.Rows[key];
                row.Text.Add("atlas_site", pair.Key);
                row.Text.Add("gazetteer", site.S("gazetteer"));
                site.Refs.Add(key);
                if (site.S("group") == "") continue;
                string region = "region/" + site.S("group");
                row.Text.Add("reference_group", region);
                view.Rows[region].Refs.Add(key);
            }
            return view;
        }

        private static Unit Mention(string key, Record site)
        {
            string term = site.S("gazetteer");
            // Explicitly resolve the two Tongzhous by the existing Shuntian
            // group. Other ambiguous and non-matching terms remain unlinked.
            if (key == "site/tongzhou" && term == "40/通州" && site.S("group") == "shuntian")
                return Sources.Units["mingshi.dili.40.0009"];
            // In these six entries the atlas locator includes a bearing in
            // the prefecture's text. Do not strip arbitrary direction suffixes.
            term = term switch
            {
                "40/吳江府東南" => "40/吳江",
                "40/崑山府東" => "40/崑山",
                "40/常熟府北" => "40/常熟",
                "40/嘉定府東" => "40/嘉定",
                "40/青浦府西北" => "40/青浦",
                "40/上海府東北" => "40/上海",
                _ => term
            };
            return Sources.Mentions.TryGetValue(term, out var unit) ? unit : null;
        }

        private static void DescribeTime(Record row, Unit u, int? year)
        {
            // A window is evidence for one parent only. Absence of a window
            // neither activates the compilation parent nor proves extinction.
            row.Text["status"] = u.Level == 1 ? "derived_root" : "pending";
            foreach (var p in u.Periods)
            {
                if (p.Status != "inferred")
                    row.Text["status"] = p.Status;
                else
                {
                    if (!year.HasValue || !p.Covers(year.Value)) continue;
                    row.Text["status"] = "inferred";
                    row.Text["effective_parent"] = Prefix + p.Parent;
                    row.Numbers["first_year"] = p.First.Value;
                    row.Numbers["last_year"] = p.Last.Value;
                }
                row.Text["evidence_url"] = p.Url;
                row.Text["locator"] = p.Locator;
                row.Text["basis"] = p.Basis;
            }
        }

        private static void DescribePoint(Record row, Unit u)
        {
            row.Text["coordinate_status"] = u.CoordinateStatus;
            if (u.Point == null) return;
            var point = u.Point;
            row.Text["modern_latitude"] = point[1];
            row.Text["modern_longitude"] = point[2];
            row.Text["coordinate_source"] = point[3];
            row.Text["source_record_id"] = point[4];
            row.Text["license"] = point[5];
            row.Text["license_url"] = point[6];
            row.Text["point_url"] = point[7];
            row.Text["match_confidence"] = point[8];
            row.Numbers["historical_seat_review"] = int.Parse(point[9], CultureInfo.InvariantCulture);
        }

        /// <summary>Find exact compilation identities, or follow a World place
        /// (including historical names) to its cross-referenced units.</summary>
        public static DomainState ReadAdministration(this World world, long asOf, string query, PlaceNames names = null)
        {
            if (string.IsNullOrWhiteSpace(query)) throw new ArgumentException("Missing administrative query.");
            var history = world.ReadAdministrativeHistory(asOf, names);
            var rows = history.Rows;
            var result = new DomainState();
            var header = rows["administration"];
            result.Rows.Add("administration", header);
            var hits = new SortedSet<string>(StringComparer.Ordinal);
            string filter = "", term = query;
            int split = query.IndexOf(':');
            if (split >= 0)
            {
                filter = query.Substring(0, split);
                term = query.Substring(split + 1);
                if (filter != "children" && filter != "effective-children" && filter != "parent" &&
                    filter != "effective-parent" && filter != "level" && filter != "status")
                    throw new ArgumentException("Unknown administrative filter.");
                if (term.Length == 0) throw new ArgumentException("Missing administrative key.");
            }
            if (filter == "level" || filter == "status")
            {
                foreach (var u in Sources.Units.Values)
                    if (rows[Prefix + u.Id].S(filter == "level" ? "admin_level" : "status") == term)
                        hits.Add(Prefix + u.Id);
            }
            else
            {
                foreach (var u in Sources.Units.Values)
                    if (term == u.Id || term == Prefix + u.Id || term == u.Path || term == u.Name)
                        hits.Add(Prefix + u.Id);
                // Preserve homonyms across the source and atlas. Only the
                // four explicitly paired prefecture labels have a unit alias.
                // Broad region labels (e.g. 两广) must never mean their hub.
                if (!term.Contains("/") && !term.StartsWith("mingshi.dili.", StringComparison.Ordinal))
                {
                    foreach (string place in PlaceNames.Find(history, term))
                    {
                        if (place.StartsWith("site/", StringComparison.Ordinal))
                            hits.UnionWith(rows[place].Refs.Where(r => r.StartsWith(Prefix, StringComparison.Ordinal)));
                        else if ((place == "region/suzhou" && term == "苏州府") ||
                                 (place == "region/songjiang" && term == "松江府") ||
                                 (place == "region/xian" && term == "西安府") ||
                                 (place == "region/shuntian" && term == "顺天府"))
                            hits.UnionWith(rows["site/" + rows[place].S("access_site")].Refs
                                .Where(r => r.StartsWith(Prefix, StringComparison.Ordinal)));
                    }
                }
                if ((term.StartsWith("site/", StringComparison.Ordinal) ||
                     term.StartsWith("region/", StringComparison.Ordinal)) && rows.TryGetValue(term, out var anchor))
                    hits.UnionWith(anchor.Refs.Where(r => r.StartsWith(Prefix, StringComparison.Ordinal)));
                if (filter != "")
                {
                    if (hits.Count != 1) throw new ArgumentException("Use one qualified administrative ID or source path.");
                    string id = hits.Single();
                    hits.Clear();
                    if (filter == "children") hits.UnionWith(rows[id].Refs);
                    else if (filter == "effective-children")
                    {
                        foreach (var pair in rows)
                            if (pair.Key.StartsWith(Prefix, StringComparison.Ordinal) && pair.Value.S("effective_parent") == id)
                                hits.Add(pair.Key);
                    }
                    else
                    {
                        string parent = rows[id].S(filter == "parent" ? "source_parent" : "effective_parent");
                        if (parent != "") hits.Add(parent);
                    }
                }
            }
            header.Text["query"] = query;
            header.Numbers["matches"] = hits.Count;
            foreach (var id in hits) result.Rows.Add(id, rows[id]);
            return result;
        }
    }
}
