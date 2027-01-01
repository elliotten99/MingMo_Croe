using MingMo.Core;
using MingMo.Core.Spatial;

internal static class RuntimePlaceChecks
{
    const string Suzhou = "admin/mingshi.dili.40.0240", Songjiang = "admin/mingshi.dili.40.0249";
    const long Day = World.SecondsPerDay;
    static int links, hubs, offices;

    static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    static void Reject(Action request)
    {
        try { request(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Unproven administrative address accepted");
    }

    internal static void CheckCut(World w, int year, DomainState cut)
    {
        var map = w.ReadWorldMap().Rows;
        var history = w.ReadPlaceHistory(0).Rows;
        var sites = map.Where(p => p.Key.StartsWith("site/", StringComparison.Ordinal)).ToArray();
        var regions = map.Where(p => p.Key.StartsWith("region/", StringComparison.Ordinal)).ToArray();
        Check(sites.Length == 132 && regions.Length == 19, "changed reference or account inventory");
        Check(sites.Count(p => p.Value.S("administrative_mention") != "") == 94, "lost a reference");
        foreach (var (id, site) in sites)
        {
            string key = site.S("administrative_mention"), parent = site.S("nominal_parent");
            Check(key == history[id].S("administrative_mention") && parent == history[id].S("nominal_parent"), id);
            if (key == "") Check(parent == "", "invented a parent");
            else Check(cut.Rows[key].S("atlas_site") == id && cut.Rows[key].S("effective_parent") == parent, id);
            if (parent != "") links++;
        }
        foreach (var (id, region) in regions)
        {
            var hub = map["site/" + region.S("access_site")];
            if (hub.S("nominal_parent") != "") hubs++;
            string office = region.S("prefecture");
            Check(office == history[id].S("prefecture"), id);
            if (office == "") continue;
            Check(office == hub.S("administrative_mention") && hub.S("nominal_parent") != "" &&
                  cut.Rows[office].S("admin_level") == "府", id);
            offices++;
        }
        Check(map["site/yao"].S("group") == "shaanxi_frontier" && map["site/yao"].S("nominal_parent") ==
              (year <= 1642 ? "admin/mingshi.dili.42.0694" : ""), "service group conflated with nominal parent");
        if (year == 1643) Reject(() => w.ReadMapRoute("admin/mingshi.dili.42.0694", Songjiang));
        if (year == 1644)
        {
            Reject(() => w.ReadMapRoute(Suzhou, Songjiang));
            Check(w.ReadMapRoute("suzhou", "songjiang").N("reachable") == 1, "account expired with evidence");
        }
    }

    static WorldOptions Terms(string from, string to, bool closed = false)
    {
        var options = new WorldOptions { StartYear = 1627 };
        string route = from + ">" + to;
        options.Parameters.Add("v5/debt/test", new Record
        {
            Text = { ["claim"] = "letter", ["from"] = from, ["to"] = to, ["route"] = route },
            Numbers = { ["silver"] = 3, ["due_day"] = 1, ["start_second"] = 100 }
        });
        if (closed) options.BlockedRoutes.Add(route);
        return options;
    }

    internal static void Run()
    {
        Check(links == 637 && hubs == 208 && offices == 67, "dated map coverage");
        var request = Terms(Suzhou, Songjiang);
        var a = Game.OpenWorld(request);
        var b = Game.OpenWorld(Terms("suzhou", "songjiang"));
        Check(request.Parameters["v5/debt/test"].S("from") == Suzhou && a.Save() == b.Save(), "opening mutated");
        var opening = Geography.Create(Game.PrepareNewOptions(request, Game.WorldBaseline));
        Check(opening.ServiceAddress(Suzhou).Region == "suzhou" &&
              opening.ServiceAddress("shuntian").OpeningPrefecture.MentionSite == "beijing" &&
              opening.ServiceAddress("southeast").OpeningPrefecture == null, "wrong service office");
        Reject(() => Game.OpenWorld(Terms("admin/mingshi.dili.40.0009", Songjiang)));
        Reject(() => a.ReadMapRoute("admin/mingshi.dili.44.1314", Songjiang));
        Check(a.ReadMapRoute(Suzhou, Songjiang).Refs.Single() == "edge/suzhou>songjiang", "unbound route");
        long money = a.Conservation().N("silver");
        foreach (long second in new[] { 99L, 100L, 2 * Day + 99, 2 * Day + 100, 3 * Day })
        {
            a.AdvanceToSecond(second);
            b.AdvanceToSecond(second);
            Check(a.Save() == b.Save(), "administrative input changed custody or timing");
            var view = a.ReadWorldTime().Rows;
            const string trip = "journey/due/letter";
            if (second == 99) Check(!view.ContainsKey(trip), "premature issue");
            if (second == 2 * Day + 99)
            {
                Check(view[trip].N("remaining") == 1, "premature handover");
                a = Game.Restore(a.Save());
            }
            if (second == 2 * Day + 100) Check(view[trip].S("state") == "delivered", "wrong arrival");
        }
        Check(a.ReadWorldDay().Rows["due/letter"].N("paid_day") == 3 && a.Conservation().N("silver") == money,
              "payment lost or duplicated");

        var closed = Game.OpenWorld(Terms(Suzhou, Songjiang, true));
        closed.AdvanceTo(3);
        var service = closed.ReadAdministrativeTransport("苏州府").Rows;
        Check(service["edge/suzhou>songjiang"].N("disrupted") == 1 &&
              service["edge/suzhou>songjiang"].N("quote_eligible", -1) == 0 &&
              service["edge/songjiang>suzhou"].N("quote_eligible") == 1 &&
              !closed.ReadMapRoute(Suzhou, Songjiang).Refs.Contains("edge/suzhou>songjiang") &&
              closed.ReadWorldDay().Rows["due/letter"].N("sent_day") == 0, "closure bypassed");

        b.AdvanceTo(30);
        var restored = Game.Restore(b.Save());
        var map = restored.ReadWorldMap().Rows;
        var state = restored.State;
        int local = 0, travelling = 0;
        foreach (var lot in state.FlowPools.Values.Where(p => p.Status == "in_transit"))
        {
            var row = map["route/freight/" + lot.Id];
            foreach (var (role, holder) in new[] { ("origin", lot.Origin), ("destination", lot.Destination) })
            {
                var region = "region/" + state.Accounts[holder].Location;
                Check(row.S(role + "_holder") == holder && row.S(role + "_region") == region &&
                      row.S(role + "_hub") == "site/" + map[region].S("access_site") &&
                      row.S(role + "_prefecture") == map[region].S("prefecture"), "freight holder " + lot.Id);
            }
            if (lot.Route.Count == 0)
            {
                Check(row.S("origin_region") == row.S("destination_region"), "remote handover without itinerary");
                local++;
            }
            else travelling++;
        }
        Check(local > 0 && travelling > 0, "missing handover coverage");
        Console.WriteLine($"PASS Core places, {links} dated links, {hubs} hubs, {offices} offices, " +
                          $"D30 {local} local and {travelling} routed tickets");
    }
}
