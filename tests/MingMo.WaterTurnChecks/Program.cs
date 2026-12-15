using MingMo.Core;
using MingMo.Core.Continuity;

const string Prefix = "irrigation/";
static void Check(bool value, string reason)
{
    if (!value) throw new InvalidOperationException(reason);
}

static void Balance(DomainState environment)
{
    var rows = environment.Rows;
    long stock = rows.Where(x => x.Key.StartsWith("basin/")).Sum(x => x.Value.N("water")) +
        rows.Where(x => x.Key.StartsWith("region/")).Sum(x => x.Value.N("soil_water") + x.Value.N("frozen_water")) +
        rows.Where(x => x.Key.StartsWith("daily_trip/")).Sum(x => x.Value.N("amount"));
    var t = rows["water_totals"];
    Check(stock + t.N("processing_use") + t.N("pressure_loss") + t.N("spill") + t.N("crop_use") +
        t.N("evaporation") == t.N("initial_water") + t.N("recharge"), "water residual");
}

foreach (int year in new[] { 1627, 1644 })
{
    var options = new WorldOptions { StartYear = year };
    var world = Game.OpenWorld(options);
    var straight = Game.OpenWorld(options);
    straight.AdvanceTo(2);
    long cut = 21 * 3600;
    world.AdvanceToSecond(cut - 1);
    Check(!world.ReadWorldDay().Rows.Keys.Any(k => k.StartsWith(Prefix)), "future review");
    var before = Game.Restore(world.Save());
    world.AdvanceToSecond(cut);
    var after = Game.Restore(world.Save());
    world.AdvanceTo(1);
    var frame = world.ReadWorldDay().Rows;
    var turns = frame.Where(x => x.Key.StartsWith(Prefix)).ToArray();
    Check(turns.Length == 19, "missing linked World turns " + year);
    Check(turns.Any(t => t.Value.S("reason") == "idle") &&
        turns.All(t => t.Value.N("permitted_area") > 0 || t.Value.N("released") == 0), "idle land drew water");
    foreach (var w in new[] { before, after, world })
    {
        w.AdvanceTo(2);
        Balance(w.State.Domains["environment"]);
        Check(w.StateHash() == straight.StateHash(), "independent resumption " + year);
    }
    Console.WriteLine($"PASS {year} turns={turns.Length}, releases={turns.Sum(t => t.Value.N("released"))}, both sides of field close");
}

foreach (string control in new[] { "v5/autonomy", "v5/atlas" })
{
    var options = new WorldOptions { StartYear = 1644 };
    options.Parameters.Add(control, new Record { Numbers = { ["enabled"] = 0 } });
    var w = Game.OpenWorld(options);
    w.AdvanceTo(1);
    var rows = w.ReadWorldDay().Rows;
    Check(!rows.Keys.Any(k => k.StartsWith(Prefix)) && rows.Values.Sum(x => x.N("water_sent")) > 0,
        "changed old replenishment " + control);
}
foreach (string baseline in new[] { Game.LegacyBaseline, Game.CurrentBaseline, Game.QualificationBaseline, Game.EmploymentBaseline })
{
    var w = Game.OpenNew(new WorldOptions(), baseline);
    w.AdvanceTo(1);
    Check(!w.State.Domains.ContainsKey(World.DayFrame), "created a daily V5 ledger " + baseline);
}

// Detached physical experiment. Two dry branches on an existing shared
// source. Only the first branch's initial usable capacity differs between
// arms. Water arrives at the gate in small, separately accounted pulses.
static void Competition(bool broken)
{
    var options = Game.PrepareNewOptions(new WorldOptions { StartYear = 1627 }, Game.WorldBaseline);
    var opening = Geography.Create(options);
    var pair = opening.Regions.Values.GroupBy(x => x.Basin)
        .First(g => g.Count() == 2 && string.IsNullOrEmpty(opening.Basins[g.Key].Downstream))
        .OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
    string first = pair[0].Id, second = pair[1].Id;
    var basin = opening.Basins[pair[0].Basin];
    basin.OpeningWater = 3;
    basin.EvaporationBp = 0;
    basin.RechargeByMonth = Enumerable.Repeat(0L, 12).ToList();
    foreach (var site in pair)
    {
        site.GrowingMonths.Add(opening.StartMonth);
        site.WaterNeed = 90;
        site.OpeningSoilWater = 0;
        site.Numbers["canal_loss"] = 1;
        site.Numbers["tenure_holding_units"] = site.N("land_units");
    }
    var state = new WorldState();
    state.Domains.Add(World.DayFrame, new DomainState());
    state.Domains.Add("land", LandTenure.Initial(opening));
    state.Domains.Add("environment", EnvironmentRules.Initial(opening));
    if (broken) state.Domains[World.DayFrame].Row("local/" + first).Numbers["canal_damage"] = pair[0].N("irrigation_asset_units");
    Record Turn(string id) => state.Domains[World.DayFrame].Rows[Prefix + id];
    Record Site(string id) => state.Domains[World.DayFrame].Rows["local/" + id];
    void Step(long rain)
    {
        var frame = new DomainState();
        frame.Row("weather/basin/" + basin.Id).Numbers["rain"] = rain;
        var next = WaterClock.Plan(state.Day + 1, opening, options, state, frame);
        Balance(next);
        state.Domains["environment"] = next;
        state.Domains[World.DayFrame] = frame;
        state.Day++;
        foreach (var site in pair)
        {
            var turn = Turn(site.Id);
            Check(turn.N("sent") + turn.N("loss") == turn.N("released") &&
                turn.N("released") == Site(site.Id).N("water_released") &&
                turn.N("released") <= turn.N("requested"), "branch custody");
        }
    }
    string a = broken ? second : first, b = broken ? first : second;
    Step(0);
    Check(Turn(a).N("released") == 3 && Turn(b).N("sent") == 0 &&
        Turn(b).N("waiting_next") == (broken ? 0 : 1), "first draw or blocked branch queued");
    Step(0);
    Check(Site(a).N("water_arrived") == 2 && Site(a).N("water_shortfall") == 0 &&
        Site(b).N("water_shortfall") == 2, "unrealized shortfall");
    Step(3);
    Check(Turn(b).N("prior_shortfall") == 2 && Turn(b).N("sent") == 2 && Turn(a).N("sent") == 0,
        "prior deficit did not change next grant");
    Step(3);
    Check(Turn(a).N("sent") == 2 && Turn(b).N("sent") == 0 && Site(b).N("water_arrived") == 2,
        "rotation lost actual wait");
    Console.WriteLine($"PASS {basin.Id} broken={broken} D1/D3/D4 {a}/{b}/{a}, each gross 3 loss 1, water residual 0");

    // Change only an already posted term on a detached snapshot. The
    // in-transit delivery predates the revocation. A title-only transfer
    // leaves the operating term intact. An interim right permits resumption.
    var parcel = state.Domains["land"].Rows["parcel/" + a + "/holding"];
    parcel.Numbers["operating_expires"] = 0;
    Step(3);
    Check(Site(a).N("water_arrived") == 2 && Turn(a).N("released") == 0 &&
        Turn(a).S("reason") == "expired" && Turn(b).N("released") == 3, "retroactive cancellation");
    parcel.Numbers["interim_through"] = 1;
    Step(3);
    Check(Turn(a).N("permitted_area") > 0 && Turn(a).N("waiting") == 0 &&
        Turn(a).N("prior_shortfall") == 0, "stale priority after reinstatement");
    parcel.Numbers["right_version"]++;
    Step(3);
    Check(Turn(a).N("released") == 3 || Site(a).N("water_arrived") == 2, "restored right never drew");
    foreach (var site in pair) site.GrowingMonths.Remove(opening.StartMonth);
    long incoming = Turn(a).N("sent") + Turn(b).N("sent");
    Step(3);
    Check(Turn(a).S("reason") == "idle" && Turn(b).S("reason") == "idle" &&
        Site(a).N("water_arrived") + Site(b).N("water_arrived") == incoming &&
        state.Domains["environment"].Rows["basin/" + basin.Id].N("water") == 3, "stopped crops drew water");
}
Competition(false);
Competition(true);

// Full World, same geography and weather, change just the registered term.
// Empty soil and source prevent dormant reserves masking the two pulses.
// The first pulse departs on the last day of the short term. The second
// cannot be diverted while its holder awaits a committed renewal.
static void Renewal(int term)
{
    const string id = "southeast";
    var options = Game.PrepareNewOptions(new WorldOptions { StartYear = 1627, HistoryEnabled = false }, Game.WorldBaseline);
    foreach (int day in new[] { 60, 61 })
    {
        long at = (day - 1L) * World.SecondsPerDay + 21 * 3600;
        options.Parameters["v5/weather/pulse" + day] = new Record
        {
            Text = { ["region"] = id, ["kind"] = "rain" },
            Numbers = { ["from"] = at - 3600, ["until"] = at, ["rain_per_hour"] = 3 }
        };
    }
    var opening = Geography.Create(options);
    var field = opening.Regions[id];
    field.Numbers["operating_term_months"] = term;
    field.Numbers["tenure_holding_units"] = field.N("land_units");
    field.OpeningSoilWater = 0;
    var source = opening.Basins[field.Basin];
    source.OpeningWater = source.EvaporationBp = 0;
    source.RechargeByMonth = Enumerable.Repeat(0L, 12).ToList();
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
    var w = new World(opening, options, rules);
    w.AdvanceTo(60);
    Balance(w.State.Domains["environment"]);
    Check(w.ReadWorldDay().Rows[Prefix + id].N("sent") == 3, "missed last valid day");
    w.AdvanceToSecond(60L * World.SecondsPerDay + 21 * 3600 - 1);
    var copy = World.Load(w.Save(), opening, options, rules);
    w.AdvanceTo(61);
    copy.AdvanceTo(61);
    Check(w.StateHash() == copy.StateHash(), "pending delivery changed on restore");
    var rows = w.ReadWorldDay().Rows;
    var draw = rows[Prefix + id];
    long gate = term == 2 ? 0 : 3;
    Check(rows["local/" + id].N("water_arrived") == 3 && draw.N("released") == gate &&
        rows["local/" + id].N("basin_water") == 3 - gate && draw.N("expires") == term,
        "expiry affected old transit or reserved the new pulse");
    Balance(w.State.Domains["environment"]);
    if (term == 2)
    {
        w.AdvanceTo(90);
        Check(w.ReadWorldDay().Rows[Prefix + id].S("reason") == "expired" &&
            w.State.Domains["land"].Rows["parcel/" + id + "/holding"].N("operating_expires") == 4,
            "renewal anticipated or missing");
        w.AdvanceTo(91);
        var restored = w.ReadWorldDay().Rows[Prefix + id];
        Check(restored.N("sent") == 3 && restored.N("waiting") == 0 && restored.N("expires") == 4,
            "renewal failed to govern next turn");
        Balance(w.State.Domains["environment"]);
    }
    Console.WriteLine($"PASS term={term}, D60 sent=3 D61 arrived=3 released={gate} stored={3-gate}, verified to D{w.Day}");
}
Renewal(2);
Renewal(3);
