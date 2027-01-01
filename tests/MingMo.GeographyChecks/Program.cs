using MingMo.Core;
using MingMo.Core.Spatial;

static void Check(bool pass, string reason)
{
    if (!pass) throw new InvalidOperationException(reason);
}

static void Reject(Action action)
{
    try { action(); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("Expected an ambiguous or out-of-time request to fail.");
}

static IEnumerable<Record> Units(DomainState view) =>
    view.Rows.Where(r => r.Key.StartsWith("admin/", StringComparison.Ordinal)).Select(r => r.Value);

static string[] Find(World w, string term, long cut = 0, PlaceNames names = null) =>
    Units(w.ReadAdministration(cut, term, names)).Select(r => r.S("path")).ToArray();

const string key = "admin/mingshi.dili.";
var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
string before = world.Save();
var map = world.ReadAdministrativeMap();
var rows = map.Rows;
var all = Units(map).ToList();
Check(all.Count == 2008 && all.Select(r => r.S("path")).Distinct().Count() == 2008, "lost identities");
foreach (var (kind, n) in new[] { ("省级", 15), ("府", 162), ("直隶州", 28), ("属州", 232),
                                 ("县", 1173), ("特殊建制", 398) })
    Check(Find(world, "level:" + kind).Length == n, kind);
foreach (var r in all)
{
    var id = "admin/" + r.S("unit_id");
    if (r.N("level") > 1)
    {
        var parent = rows[r.S("source_parent")];
        Check(parent.Refs.Contains(id) && parent.S("path") + "/" + r.S("name") == r.S("path")
              && parent.N("level") + 1 == r.N("level"), id);
    }
    foreach (var child in r.Refs) Check(rows[child].S("source_parent") == id, "wrong child");
    Check(!r.Numbers.Keys.Intersect(new[] { "people", "silver", "grain", "lat_e5", "lon_e5" }).Any()
          && r.S("controller") == "" && r.S("collector") == "", "unit acquired state");
    if (r.S("atlas_site") != "")
        Check(rows[r.S("atlas_site")].Refs.Contains(id) && rows[r.S("reference_group")].Refs.Contains(id)
              && rows[r.S("atlas_site")].S("gazetteer") == r.S("gazetteer"), "atlas join");
    Check((r.S("coordinate_status") == "retained") == r.Text.ContainsKey("modern_latitude"), id);
}
Check(all.Count(r => r.S("atlas_site") != "") == 94, "textual links");
Check(all.Count(r => r.N("level") == 5) == 9 && rows[key + "46.1871"].S("admin_level") == "属州"
      && rows[rows[key + "46.1871"].S("source_parent")].S("kind") == "衛", "nonstandard hierarchy");
var points = all.Where(r => r.S("coordinate_status") == "retained").ToArray();
Check(points.Length == 805 && points.Select(r => (r.S("coordinate_source"), r.S("source_record_id")))
      .Distinct().Count() == 745, "shared point identity");
Check(points.Count(r => r.N("priority_review") == 1) == 24 &&
      points.Count(r => r.N("historical_seat_review") == 1 && r.S("match_confidence") == "high") == 16,
      "seat and modern evidence conflated");
Check(all.Count(r => r.S("coordinate_status") == "osm_withheld") == 27, "withheld");
Check(Find(world, "通州").Length == 2 && Find(world, "新城").Length == 4, "homonyms merged");
Check(Find(world, "西安").ToHashSet().SetEquals(new[] { "浙江/衢州府/西安", "陝西/西安府" }), "shadowed name");
Check(Find(world, "site/tongzhou").Single() == "京師/順天府/通州", "wrong Tongzhou");
Check(Find(world, "children:南京/蘇州府").Length == 7 &&
      Find(world, "parent:南京/蘇州府/太倉州/崇明").Single() == "南京/蘇州府/太倉州", "levels collapsed");
foreach (var (label, path, region) in new[] { ("苏州府", "南京/蘇州府", "suzhou"),
          ("松江府", "南京/松江府", "songjiang"), ("西安府", "陝西/西安府", "xian"),
          ("顺天府", "京師/順天府", "shuntian") })
    Check(Find(world, label).Single() == path && Find(world, "region/" + region).Contains(path), label);
Check(Find(world, "四川").Single() == "四川" && Find(world, "两广").Length == 0 &&
      Find(world, "region/lingnan").Contains("廣東/廣州府"), "group label mistaken for its hub");
Reject(() => Find(world, "parent:通州"));
Check(Find(world, "region/southwest").Length == 1, "expected a single textual match");
Reject(() => Find(world, "effective-parent:region/southwest"));
Reject(() => Find(world, "children:西安"));
Reject(() => Find(world, "通州", 1));
Reject(() => Find(world, "通州", -1));
Check(Find(world, "parent:河源").Single() == "廣東/惠州府/連平州" &&
      Find(world, "effective-parent:河源").Single() == "廣東/惠州府", "old parent lost");
Check(!Find(world, "effective-children:廣東/惠州府").Contains("廣東/惠州府/連平州")
      && Find(world, "effective-children:廣東/惠州府").Contains("廣東/惠州府/連平州/河源"), "effective children");
Check(rows[key + "43.1006"].S("status") == "historical_only" &&
      rows[key + "43.1008"].S("status") == "pending" && rows[key + "46.1784"].S("status") == "pending",
      "uncertain parent propagated");
rows[key + "40.0240"].Text.Clear();
rows["site/suzhou"].Refs.Clear();
Check(world.Save() == before && Find(world, "苏州府").Single() == "南京/蘇州府", "shared state changed");
world.AdvanceToSecond(7201);
var aliases = new PlaceNames();
aliases.Add("site/songjiang", 7201, "test-alias", "check");
string saved = world.Save();
Check(world.ReadAdministrativeTransport("test-alias", aliases).Rows["site/songjiang"].S("label") == "test-alias",
      "live transport label differs from query cut");
Check(Find(world, "test-alias", 7200, aliases).Length == 0 &&
      Find(world, "test-alias", 7201, aliases).Single() == "南京/松江府", "name cut");
Check(saved == world.Save() && Find(Game.Restore(saved), "松江府", 7201).Single() == "南京/松江府",
      "intra-day reload");

int unitYears = 0;
for (int year = 1627; year <= 1644; year++)
{
    var w = Game.OpenNew(new WorldOptions { StartYear = year }, Game.WorldBaseline);
    var cut = w.ReadAdministrativeHistory(0);
    RuntimePlaceChecks.CheckCut(w, year, cut);
    var table = cut.Rows;
    Check(table["administration"].S("gregorian_date") == (year == 1644 ? "1644-12-01" : $"{year}-01-01"), "epoch");
    var active = Units(cut).Where(r => r.S("status") == "inferred").ToList();
    unitYears += active.Count;
    foreach (var r in Units(cut))
    {
        if (r.S("status") == "inferred")
            Check(table[r.S("effective_parent")].S("status") is "inferred" or "derived_root" &&
                  r.N("first_year") <= year && year <= r.N("last_year") && r.S("basis") != "", "unproven parent");
        else Check(!r.Text.ContainsKey("effective_parent") && !r.Numbers.ContainsKey("first_year"), "filled gap");
    }
    Check(table[key + "45.1517"].S("effective_parent") ==
          (year <= 1632 ? key + "45.1507" : year >= 1635 && year <= 1643 ? key + "45.1516" : ""), "transfer");
    Check((table[key + "40.0134"].S("status") == "inferred") ==
          (year <= 1628 || year >= 1632 && year <= 1635), "discontinuous coverage");
    Check((table[key + "44.1239"].S("status") == "inferred") == (year == 1641 || year == 1642), "new county");
    if (year == 1644) Check(active.Count == 0, "unverified December 1644");
}
Check(unitYears == 1711, "coverage changed");
Console.WriteLine($"PASS MingAdmin 2008 units, 805 references, 18 openings, {unitYears} inferred unit-years");

TransportChecks.Run();

RuntimePlaceChecks.Run();
