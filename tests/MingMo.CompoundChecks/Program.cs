using MingMo.Core;
using MingMo.Core.Continuity;

const string Scenario = "panel/compound_v1";
static void Check(bool ok, string why)
{
    if (!ok) throw new InvalidDataException(why);
}

static WorldOptions Options(int mask)
{
    var o = WholeWorld.Prepare(new WorldOptions { StartYear = 1627, Shock = true });
    o.Parameters.Add(Scenario, new Record { Numbers = { ["mask"] = mask } });
    return o;
}

static void Reject(WorldOptions o)
{
    try { Game.Open(o); }
    catch (ArgumentException) { return; }
    throw new InvalidDataException("Unexpectedly accepted " + o.Parameters[Scenario].N("mask"));
}

foreach (int mask in new[] { -1, 7, 11, 13, 14, 17 }) Reject(Options(mask));
var typo = Options(1);
typo.Parameters[Scenario].Text.Add("unused","yes");
Reject(typo);
var conflict = Options(1);
conflict.Parameters.Add("panel/huai_v1",new Record { Numbers = { ["through_year"] = 1627, ["stored"] = 0 } });
Reject(conflict);
var legacy = Options(1);
legacy.Parameters["world_baseline"].Text["version"] = Game.EmploymentBaseline;
Reject(legacy);
var placebo = Options(1);
placebo.Shock = false;
Reject(placebo);

// A blocked application does not make a resident stop looking for a place.
// D120 has no offer to submit against. The gate must not take credit for that.
var blocked=Game.Open(Options(4));
blocked.AdvanceTo(120);
var cut=new Probe(blocked).Current;
var choice=cut.Batches[4].Facts["economy"].SingleOrDefault(x =>
    x.Topic=="resident_group_mobility_choice" && x.Subject=="jianghuai");
var gate=Probe.Read(cut).migration;
Check(gate is {pressure: >0,after:0} && choice!=null && choice.N("demand")>0 &&
      choice.N("search")>0 && choice.N("proposed")==0, "closed gate erased a real search");
Check(choice.N("reachable_host_offers")==0 && cut.Batches[4].Facts["economy"].Any(x =>
    x.Topic=="regional_migration_wait" && x.Subject=="jianghuai" &&
    x.S("reason")=="no_reported_open_host" && x.N("people")==choice.N("search")),
    "no offer incorrectly attributed to a closed departure gate");
Console.WriteLine($"D120 closed gate retained {choice.N("search")} searches with no reported host");

var plain = Options(0);
plain.Parameters.Remove(Scenario);
var baseline = Game.Open(plain);
var hashes = new List<string>();
for (int d = 0; d <= 30; d++)
{
    baseline.AdvanceTo(d);
    hashes.Add(Probe.Fingerprint(baseline.State));
}
var configs = new HashSet<string>();
foreach (int mask in new[] { 0,1,2,4,8,3,5,9,6,10,12,15,16 })
{
    var world = Game.Open(Options(mask));
    var probe = new Probe(world);
    Check(configs.Add(probe.Config), "duplicate save identity");
    Check(Probe.Fingerprint(world.State) == hashes[0], "unmatched opening");

    long rain = 0, credit = 0, migration = 0, mail = 0;
    string held = null;
    for (int d = 1; d <= 60; d++)
    {
        world.AdvanceTo(d);
        var s = probe.Current;
        if (d <= 30) Check(Probe.Fingerprint(s) == hashes[d], $"premature change {mask} d{d}");
        var e = Probe.Read(s);
        if (e.climate is { } water)
        {
            Check(water.basin == "huai_lower" && water.rain * 8500 + water.prior ==
                10000 * water.lost + water.rem, "rain rate or carry");
            var local = s.Domains[World.DayFrame].Rows["local/jianghuai"];
            Check(local.N("basin_recharge") >= water.net, "missing net recharge");
        }
        foreach (var quote in e.credit)
        {
            var sent = s.SignalPools.Values.Single(o => o.SourceMonth == s.Month && o.Topic == "credit_terms" &&
                o.Values.S("lender") == quote.lender && o.Values.S("borrower") == "jianghuai");
            Check(quote.after == 0 && sent.Values.N("limit", -1) == 0, "unconstrained credit quote");
        }
        if (e.migration is { } passage)
        {
            Check(passage.after == 0 && !s.Batches[s.Month].PostedFlows.Select(id => s.FlowPools[id])
                .Any(f => f.Kind == "migration" && f.Origin == "jianghuai"), "departure during closure");
        }
        rain += e.climate?.lost ?? 0;
        credit += e.credit.Sum(c => c.before - c.after);
        migration += e.migration?.before ?? 0;
        mail += e.office.Length;
        if (d == 31 && mask == 8)
        {
            held = e.office.First().id;
            Check(s.SignalPools[held].Status == "pending","premature signature");
        }
        if (held != null && d == 34)
            Check(s.SignalPools[held].Values.N("post_received_day") == 34, "missing signature");
    }
    int expected = mask == 16 ? 1 : mask;
    Check((rain > 0) == ((expected & 1) != 0) && (credit > 0) == ((expected & 2) != 0) &&
        (migration > 0) == ((expected & 4) != 0) && (mail > 0) == ((expected & 8) != 0),
        $"wrong impacts {mask}: {rain}/{credit}/{migration}/{mail}");
    if (mask == 15)
    {
        world.AdvanceToSecond(60L * World.SecondsPerDay + 43201);
        var resumed = Game.Restore(world.Save());
        world.AdvanceTo(64);
        resumed.AdvanceTo(64);
        Check(world.StateHash() == resumed.StateHash(), "restore divergence");
    }
    Console.WriteLine($"mask={mask} d60 water={rain} credit={credit} places={migration} letter_days={mail}");
}
Console.WriteLine("Compound checks passed");
