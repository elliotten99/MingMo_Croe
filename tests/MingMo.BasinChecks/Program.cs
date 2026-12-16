using MingMo.Core;
using MingMo.Core.Continuity;

const string Upper = "upper_yangzi", Middle = "middle_yangzi", Lower = "lower_yangzi";
string[] basins = [Upper, Middle, Lower, "pearl", "taihu", "huai_lower"];
// Pearl has the same growing and harvest months as the middle reach.
// Suzhou and Jianghuai both have transport links to Nanjing.
string[] sites = ["sichuan", "middle_yangtze", "nanjing", "lingnan", "suzhou", "jianghuai"];
long At(int day) => (day - 1L) * World.SecondsPerDay + 21 * 3600;
void Check(bool ok, string why)
{
    if (!ok) throw new InvalidOperationException(why);
}

World Open(bool dry, bool blocked, bool winterCrop = true)
{
    var o = Game.PrepareNewOptions(new WorldOptions { StartYear = 1640, HistoryEnabled = false }, Game.WorldBaseline);
    void Reach(string source, string target) => o.Parameters["v5/reach/" + source] = new Record {
        Text = { ["downstream"] = target }, Numbers = { ["travel_days"] = 3 } };
    if (!blocked) Reach(Upper, Middle);
    Reach(Middle, Lower);
    // Same small pulse to open the gate and same field priority in all arms.
    o.Parameters["v5/weather/pulse"] = new Record {
        Text = { ["region"] = "sichuan", ["kind"] = "rain" },
        Numbers = { ["from"] = At(1) - 3600, ["until"] = At(1), ["rain_per_hour"] = 2 } };
    var opening = Geography.Create(o);
    // Controlled dry first month. Keep other catchments, routes, later
    // recharge and all production decisions in the full World.
    for (int i = 0; i < 3; i++)
    {
        var b = opening.Basins[basins[i]];
        b.RechargeByMonth[opening.StartMonth - 1] = 0;
        b.OpeningWater = 0;
        opening.Regions[sites[i]].OpeningSoilWater = 0;
    }
    // The delivery arms require a registered winter crop at the lower gate.
    // An idle branch has no separate mandate to fill its soil reserve.
    if (winterCrop) opening.Regions[sites[2]].GrowingMonths.Add(opening.StartMonth);
    var upper = opening.Basins[Upper];
    upper.OpeningWater = dry ? 0 : 3;
    upper.ReleaseCapacity = 1;
    opening.Basins[Middle].ReleaseCapacity = 2;
    if (blocked) upper.Numbers["downstream_capacity"] = 0;
    OpeningEvidence.Apply(opening);
    DomainRule[] rules = [
        new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
        new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
        new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
        new("history","history/1",History.Initial,History.Plan),
        new("polities","polities/2",Polities.Initial,Polities.Plan),
        new("economy","economy/1",Economy.Initial,Economy.Plan),
        new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
    ];
    foreach (var rule in rules) rule.ImplementationId = SourceIdentity.Sha256;
    return new World(opening, o, rules);
}

var idle = Open(false, false, winterCrop: false);
idle.AdvanceToSecond(At(7));
var store = idle.ReadWorldTime().Rows["basin/" + Lower];
idle.AdvanceTo(8);
var winter = idle.ReadWorldDay().Rows;
Check(store.N("incoming") == 2 && store.N("stored") == 2 && store.N("irrigation") == 0 &&
    winter["irrigation/" + sites[2]].S("reason") == "idle" &&
    winter["local/" + sites[2]].N("water_arrived") == 0, $"unauthorized winter storage, incoming={store.N("incoming")} stored={store.N("stored")} irrigation={store.N("irrigation")}");

// Amounts are in arm order: connected, reduced, blocked, blocked+reduced.
long[] upperDispatch = [4, 1, 0, 0], middleDispatch = [2, 0, 0, 0];
var season = args.SequenceEqual(new[] { "--season" });
if (!season && args.Length > 0) throw new ArgumentException("Expected --season or no arguments");
var arms = new[] { Open(false, false), Open(true, false), Open(false, true), Open(true, true) };
Console.WriteLine("arms: connected, reduced, blocked, blocked+reduced; incoming is month-to-date before close");
var differences = new HashSet<string>();
var usage = new long[4,sites.Length];
var after = new long[4,sites.Length];
for (int day = 1; day <= (season ? 180 : 8); day++)
{
    var readings = new Reading[4,sites.Length];
    for (int a = 0; a < arms.Length; a++)
    {
        var world = arms[a];
        if (day is 4 or 7)
        {
            world.AdvanceToSecond(At(day) - 1);
            var before = world.ReadWorldTime().Rows;
            string key = day == 4 ? "water/river/" + Upper + "/1" : "water/river/" + Middle + "/4";
            long expected = day == 4 ? upperDispatch[a] : middleDispatch[a];
            bool pending = before.TryGetValue(key, out var transit);
            Check(expected == 0 ? !pending : pending && transit.N("remaining") == 1 &&
                transit.N("in_transit") == expected, key);
            Check(before["basin/" + (day == 4 ? Middle : Lower)].N("incoming") == 0, "early arrival");
            world.AdvanceToSecond(At(day));
            var now = world.ReadWorldTime().Rows;
            Check(!now.ContainsKey(key) && now["basin/" + (day == 4 ? Middle : Lower)].N("incoming") == expected,
                $"D{day} arm {a} missed receipt");
        }
        world.AdvanceTo(day);
        var state = world.State;
        var env = state.Domains["environment"].Rows;
        var trips = env.Where(p => p.Key.StartsWith("daily_trip/", StringComparison.Ordinal)).Select(p => p.Value).ToArray();
        var total = env["water_totals"];
        long stock = env.Where(p => p.Key.StartsWith("basin/", StringComparison.Ordinal)).Sum(p => p.Value.N("water"))
            + env.Where(p => p.Key.StartsWith("region/", StringComparison.Ordinal)).Sum(p => p.Value.N("soil_water") + p.Value.N("frozen_water"))
            + trips.Sum(t => t.N("amount"));
        Check(total.N("initial_water") + total.N("recharge") == stock + total.N("crop_use") + total.N("processing_use")
            + total.N("pressure_loss") + total.N("spill") + total.N("evaporation"), $"D{day} arm {a} balance");
        for (int i = 0; i < sites.Length; i++)
        {
            string id = sites[i];
            var local = state.Domains["day_frame"].Rows["local/" + id];
            var b = env.GetValueOrDefault("daily_basin/" + basins[i]);
            usage[a,i] += local.N("water_used");
            if (local.N("prod_crop_start") > 120) after[a,i] += local.N("water_used");
            long river = trips.Where(t => t.S("source") == basins[i] && t.S("field") == "").Sum(t => t.N("amount"));
            readings[a,i] = new Reading(env["basin/" + basins[i]].N("water"), river, b?.N("incoming") ?? -1,
                local.N("water_sent"), local.N("water_arrived"), local.N("soil_water"), local.N("water_used"),
                local.N("prod_crop_start"), local.N("prod_area"), local.N("prod_farm"), state.Accounts[id].Grain,
                day % 30 == 0 ? state.Batches[day / 30].Regions[id].Produced : 0);
            long canal = trips.Where(t => t.S("field") == id).Sum(t => t.N("amount"));
            Check(canal == local.N("water_sent"), $"D{day} {id} canal transit");
        }
        if (day == 180)
        {
            var trade = state.FlowPools.Values.Where(f => f.Kind == "trade" && f.Grain > 0)
                .GroupBy(f => $"{f.Origin}>{f.Destination}/{string.Join(">", f.Route)}/{f.Status}");
            Console.WriteLine($"arm {a} grain routes: " + string.Join(", ", trade.Select(g => $"{g.Key}={g.Sum(f => f.Grain)}")));
        }
    }
    for (int i = 0; i < sites.Length; i++)
    {
        var normal = readings[0,i];
        var dry = readings[1,i];
        // A non-river link can act later. Report its first difference
        // independently instead of attributing it to the gate.
        if (i > 0 && day < (i == 1 ? 4 : 7))
            Check(normal == dry && normal == readings[2,i] && normal == readings[3,i], $"early D{day} {sites[i]}");
        for (int pair = 0; pair <= 2; pair += 2)
        {
            var left = readings[pair,i];
            var right = readings[pair+1,i];
            void First(bool differs, string metric)
            {
                string k = $"{(pair == 0 ? "connected" : "blocked")} {sites[i]} {metric}";
                if (differs && differences.Add(k)) Console.WriteLine($"first D{day} {k}: {left} | {right}");
            }
            First(left != right, "any");
            First(left.Used != right.Used, "uptake");
            First(left.Grain != right.Grain || left.Produced != right.Produced, "grain");
            First(left.Area != right.Area || left.Farm != right.Farm || left.Start != right.Start, "farming");
            // The first affected harvest closes on D120. Unconnected sites
            // can then respond via trade. The blocked pair has identical
            // field deliveries upstream and no downstream water difference.
            if ((pair == 2 && i > 0) || (i >= 3 && day < 120))
                Check(left == right, $"isolation D{day} {sites[i]}");
        }
        if (day is 120 or 121 or 150 or 151 or 180)
            Console.WriteLine($"D{day} {sites[i]} " + string.Join(" | ", Enumerable.Range(0,4).Select(a =>
                $"{readings[a,i]} uptake={usage[a,i]} newCropUse={after[a,i]}")));
    }
    for (int a = 0; a < 4; a++)
    {
        long first = upperDispatch[a], second = middleDispatch[a];
        long field = first - second;
        var up = readings[a,0];
        var mid = readings[a,1];
        var low = readings[a,2];
        if (day <= 8)
        {
            Check(up.River == (day < 4 ? first : 0) && mid.River == (day is >= 4 and < 7 ? second : 0),
                $"D{day} arm {a} river custody");
            Check(mid.Sent == (day == 4 ? field : 0) && mid.Arrived == (day == 5 ? field : 0) &&
                (day != 7 || low.Sent == second) && (day != 8 || low.Arrived == second),
                $"D{day} arm {a} field delivery");
        }
        // Main cereal exposes a cycle start, not an independent seed debit.
        if (day == 121) Check(mid.Start == day && mid.Area > 0, "middle cycle");
        if (day == 151) Check(low.Start == day && low.Area > 0, "lower cycle");
        if (day == 180) Check(after[a,1] > 0 && after[a,2] > 0, "no next-cycle uptake");
    }
    if (day == 6) Check(readings[0,1].Used == 1 && readings[1,1].Used == 0, "middle uptake");
    if (day == 120) Check(readings[0,1].Produced > readings[1,1].Produced &&
        readings[2,1].Produced == readings[3,1].Produced, "middle harvest");
}
Console.WriteLine($"PASS four arms through D{(season ? 180 : 8)}, daily water residual 0");
record struct Reading(long Stored, long River, long Incoming, long Sent, long Arrived, long Soil, long Used,
    long Start, long Area, long Farm, long Grain, long Produced);
