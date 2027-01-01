using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;
using MingMo.Core.Continuity;

internal static class OpeningDistrictChecks
{
    private static void Check(bool pass, string message)
    {
        if (!pass) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        foreach (bool whole in new[] { false, true })
        {
            var seen = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var sizes = new List<long>();
            bool joined = false, dated = false, independent = false;
            for (int year = 1627; year <= 1644; year++)
            {
                var options = new WorldOptions { StartYear = year };
                var world = whole ? Game.OpenWorld(options) : Game.OpenNew(options, Game.WorldBaseline);
                var opening = Geography.Create(whole ? WholeWorld.Prepare(options) :
                    Game.PrepareNewOptions(options, Game.WorldBaseline));
                var map = world.ReadWorldMap().Rows;
                var rows = world.ReadDistricts().Rows;
                var state = world.State;
                var groups = rows.Where(p => p.Key.StartsWith("settlement/", StringComparison.Ordinal)).ToArray();
                var members = groups.SelectMany(g => g.Value.Refs).OrderBy(id => id, StringComparer.Ordinal);
                Check(members.SequenceEqual(opening.Regions.Keys.Select(id => "region/" + id)), "duplicate or missing member");
                Check(rows["districts"].N("groups") == groups.Length, "wrong group count");
                sizes.Add(groups.Length);
                foreach (var (group, total) in groups)
                {
                    string hub = group["settlement/".Length..];
                    var centre = rows["region/" + hub];
                    Check(total.Refs.Contains("region/" + hub), "absent centre " + group);
                    var accounts = total.Refs.Select(key => state.Accounts[key["region/".Length..]]).ToArray();
                    Check(total.N("people") == accounts.Sum(a => a.People) &&
                          total.N("grain") == accounts.Sum(a => a.Grain) &&
                          total.N("silver") == accounts.Sum(a => a.Silver), "resident totals " + group);
                    foreach (string key in total.Refs)
                    {
                        string id = key["region/".Length..];
                        var row = rows[key];
                        var office = state.Jurisdictions[id];
                        string where = $"{year}/{whole}/{id}";
                        Check(row.S("group") == group && row.S("candidate") == group &&
                              row.S("access_site") == map[key].S("access_site") &&
                              row.S("hub") == row.S("access_site"), "opening identity " + where);
                        Check(row.S("controller") == office.Controller && row.S("collector") == office.Collector &&
                              centre.S("controller") == office.Controller && centre.S("collector") == office.Collector,
                              "cross-authority merger " + where);
                        if (!seen.TryGetValue(id, out var set)) seen[id] = set = new HashSet<string>();
                        set.Add(group);
                        bool role = row.S("role") != "";
                        bool seat = opening.Polities.Values.Any(p => p.Active && p.Seat == id);
                        Check(role == (row.S("centre_unit") != "") && (year != 1644 || !role), "role scope " + where);
                        if (role || seat)
                            Check(id == hub && row.S("reason") == (seat ? "seat" : "dated_centre"), "lost centre " + where);
                        dated |= role;
                        independent |= !role && id == hub;
                        if (id == hub) continue;
                        joined = true;
                        var outward = map["edge/" + id + ">" + hub];
                        var back = map["edge/" + hub + ">" + id];
                        Check(row.S("reason") == "accessible_partner" && row.N("delivered_tickets") == 0 &&
                              opening.Regions[id].MarketContacts.Contains(hub) &&
                              outward.N("disrupted") == 0 && back.N("disrupted") == 0 &&
                              row.N("service_days") == Math.Max(outward.N("service_days"), back.N("service_days")) &&
                              row.S("corridor") == outward.S("corridor"), "unsupported link " + where);
                    }
                }
                if (year == 1627)
                {
                    foreach (var (id, role) in new[] { ("shuntian","capital"), ("nanjing","capital"),
                        ("suzhou","commerce"), ("songjiang","commerce"), ("xian","provincial") })
                        Check(rows["region/" + id].S("role") == role, "missing documented role " + id);
                    if (!whole) Controls(world, opening);
                }
            }
            Check(joined && dated && independent && seen.Values.Any(set => set.Count > 1), "static district allocation");
            Console.WriteLine($"PASS opening districts whole={whole} 1627..1644 {string.Join(",", sizes)}");
        }
    }

    private static void Controls(World world, Opening opening)
    {
        // A non-hub site can have a physical itinerary without an account or a bookable service.
        var rows = world.ReadDistricts().Rows;
        var extra = rows["region/shuntian"].Refs.Single(key => key == "site/tongzhou");
        string site = extra["site/".Length..];
        var trip = world.ReadSiteRoute(site, rows["region/shuntian"].S("hub"));
        Check(trip.S("basis") == "physical_only" && trip.N("reachable") == 1 &&
              !opening.Regions.ContainsKey(site) && !world.State.Accounts.ContainsKey(site), "site acquired account");
        bool denied = false;
        try { world.ReadMapRoute(site, "shuntian"); }
        catch (ArgumentException) { denied = true; }
        Check(denied, "physical link granted regional service");

        // Liaodong has a domestic link and cross-authority markets at the same cut.
        const string from = "liaodong", to = "shuntian", other = "later_jin";
        var member = rows["region/" + from];
        Check(member.S("role") == "" && member.S("group") == "settlement/" + to &&
              opening.Regions[from].MarketContacts.Contains(other) &&
              member.S("controller") != rows["region/" + other].S("controller"), "control preconditions");
        var options = Game.PrepareNewOptions(new WorldOptions { StartYear = opening.StartYear }, Game.WorldBaseline);
        var edge = world.ReadWorldMap().Rows["edge/" + from + ">" + to];
        World Stop(long begin)
        {
            var o = Game.PrepareNewOptions(options, Game.WorldBaseline);
            o.Parameters["v5/linkstop/test"] = new Record {
                Text = { ["segment"] = edge.Refs.Last()["segment/".Length..] },
                Numbers = { ["from"] = begin, ["until"] = World.SecondsPerDay } };
            return Game.Open(o);
        }
        var closed = Stop(0);
        var alone = closed.ReadDistricts().Rows["region/" + from];
        Check(closed.ReadWorldMap().Rows["edge/" + from + ">" + to].N("disrupted") == 1 &&
              alone.S("reason") == "no_qualified_neighbour" && alone.S("group") == "settlement/" + from &&
              closed.ReadMapRoute(from, other).N("reachable") == 1, "closure or foreign market bypass");
        Check(Stop(1).ReadDistricts().Rows["districts"].S("version") == rows["districts"].S("version"),
              "future closure leaked into opening");

        // Remove just one simulated contact in a separate in-memory fixture. Keep the same roads and authorities.
        var fixture = Geography.Create(options);
        Check(fixture.Regions[from].MarketContacts.Remove(to), "missing fixture contact");
        var detached = new World(fixture, options, new[] {
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,PublicWorks.Plan),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Economy.Plan) });
        Check(detached.ReadMapRoute(from, to).N("reachable") == 1 &&
              detached.ReadDistricts().Rows["region/" + from].S("group") == "settlement/" + from,
              "road replaced market evidence");
    }
}
