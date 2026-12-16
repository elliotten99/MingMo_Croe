using MingMo.Core;
using MingMo.Core.Continuity;

const string Upper = "upper_yangzi", Middle = "middle_yangzi", Target = "middle_yangtze";
const string Option = "v5/reach/" + Upper, River = "water/river/" + Upper;
const long Day = World.SecondsPerDay, Field = 21 * 3600;
long At(int day) => (day - 1) * Day + Field;
void Check(bool ok, string why)
{
    if (!ok) throw new InvalidOperationException(why);
}
void Reject(Action action)
{
    try { action(); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("Accepted invalid reach");
}

Record Reach(int days, string to = Middle) => new() {
    Text = { ["downstream"] = to }, Numbers = { ["travel_days"] = days } };
WorldOptions Options(int? days, bool flood = false, bool warning = true)
{
    var o = Game.PrepareNewOptions(new WorldOptions { StartYear = 1640, HistoryEnabled = false }, Game.WorldBaseline);
    if (days.HasValue) o.Parameters[Option] = Reach(days.Value);
    o.Parameters["building_assets"] = new Record { Numbers = { ["enabled"] = 1 } };
    if (!warning) o.Parameters["v5/warning"] = new Record { Numbers = { ["enabled"] = 0 } };
    void Rain(string site, int day, int amount) =>
        o.Parameters["v5/weather/day" + day] = new Record {
            Text = { ["region"] = site, ["kind"] = "rain" },
            Numbers = { ["from"] = At(day) - 3600, ["until"] = At(day), ["rain_per_hour"] = amount } };
    if (flood) { Rain("sichuan", 1, 3600); Rain(Target, 4, 180); }
    else { Rain("sichuan", 29, 1); Rain("sichuan", 30, 3); }
    return o;
}

// No background recharge. The existing monthly upper gate admits four
// units. In flood runs one downstream unit must stay behind its gate
// until a real arrival or local rain opens it.
Opening Fixture(WorldOptions o)
{
    // This controlled fixture supplies its own travel times.
    o.Parameters["v5/atlas"].Numbers["enabled"]=0;
    var opening = Geography.Create(o);
    foreach (var id in new[] { Upper, Middle })
    {
        var b = opening.Basins[id];
        b.OpeningWater = b.EvaporationBp = b.ReleaseCapacity = 0;
        b.RechargeByMonth = Enumerable.Repeat(0L, 12).ToList();
    }
    long reserve = o.Parameters.ContainsKey("v5/weather/day1") ? 1 : 0;
    opening.Basins[Middle].OpeningWater = reserve;
    opening.Basins[Middle].Numbers["downstream_capacity"] = reserve;
    opening.Routes["sichuan>" + Target].TravelDays = 1;
    var site = opening.Regions[Target];
    site.Numbers["asset/housing/opening"] = (site.People + 160) / 4;
    OpeningEvidence.Apply(opening);
    return opening;
}
World Open(WorldOptions o, string save = null)
{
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
    var opening = Fixture(o);
    return save == null ? new World(opening, o, rules) : World.Load(save, opening, o, rules);
}

// Day 53 is the first day of the intercalary first month in 1640.
var options = Options(24);
Check(Geography.Create(options).Basins[Upper].N("downstream_travel_days") == 24 &&
    !Geography.Create(Options(null)).Basins[Upper].Numbers.ContainsKey("downstream_travel_days"),
    "Missing immutable opening or changed default");
var w = Open(options);
var first = River + "/29";
var second = River + "/30";
var middle = "basin/" + Middle;
var upper = "basin/" + Upper;
SortedDictionary<string, Record> Read(long at)
{
    w.AdvanceToSecond(at);
    return w.ReadWorldTime().Rows;
}
Check(!Read(At(29) - 1).ContainsKey(first), "Unsent river water");
var time = Read(At(29));
Check(time.TryGetValue(first, out var f) && f.N("remaining") == 24 * Day && f.N("in_transit") == 1 &&
    f.N("departed_day") == 29 && f.N("due_day") == 53 && time[upper].N("stored") == 0 &&
    time[upper].N("outflow") == 1, "D29 missing 24-day dispatch");
time = Read(At(30));
Check(time[first].N("remaining") == 23 * Day && time[second].N("in_transit") == 3 &&
    time[upper].N("outflow") == 4 && time[upper].N("stored") == 0 && time[middle].N("stored") == 0,
    "Consecutive dispatches overwritten or posted early");
w = Open(options, w.Save());
w.AdvanceTo(30);
var atCut = w;
w = Open(options, w.Save());
time = Read(At(53) - 1);
Check(time[first].N("remaining") == 1 && time[second].N("remaining") == Day + 1 &&
    time[middle].N("stored") == 0, "Premature delivery across cutoff");
w = Open(options, w.Save());
time = Read(At(53));
Check(time["calendar"].N("leap_month") == 1 && time["calendar"].N("lunar_day") == 1 &&
    !time.ContainsKey(first) && time[second].N("remaining") == Day &&
    time[middle].N("incoming") == 1 && time[middle].N("stored") == 1, "Wrong first receipt");
w = Open(options, w.Save());
time = Read(At(54));
Check(!time.ContainsKey(second) && time[middle].N("incoming") == 4 &&
    time[middle].N("stored") == 4, "Wrong second receipt");
var direct = Open(options);
direct.AdvanceTo(55);
w.AdvanceTo(55);
Check(direct.StateHash() == w.StateHash() && w.ReadWorldTime().Rows[middle].N("stored") == 4,
    "Checkpoint changed receipts");
Console.WriteLine("PASS D29/D30 sent 1+3, D53/D54 leap month received 1+3, three mid-day restores and accounting close");

foreach (var days in new int?[] { null, 1 })
{
    var old = Open(Options(days, true));
    old.AdvanceToSecond(Field);
    Check(old.ReadWorldTime().Rows[River].N("remaining") == Day &&
        !old.ReadWorldTime().Rows[middle].Numbers.ContainsKey("incoming"), "One-day projection changed");
    old.AdvanceToSecond(At(2));
    Check(old.ReadWorldTime().Rows[middle].N("stored") == 4, "One-day arrival changed");
}
foreach (var days in new[] { -1, 0, 31 }) Reject(() => Game.Open(Options(days)));
var wrong = Options(3);
wrong.Parameters[Option] = Reach(3, "lower_yangzi");
Reject(() => Game.Open(wrong));
wrong.Parameters[Option] = Reach(3);
wrong.Parameters[Option].Numbers["amount"] = 1;
Reject(() => Game.Open(wrong));
const string trip = "daily_trip/river/" + Upper + "/29";
void Invalid(Action<DomainState> change)
{
    var closed = atCut.State;
    change(closed.Domains["environment"]);
    Reject(() => WaterClock.Plan(31, Fixture(options), options, closed, new DomainState()));
}
Invalid(e => e.Rows[trip].Text["downstream"] = "lower_yangzi");
Invalid(e => e.Rows[trip].Numbers["departed_day"] = 30);
Invalid(e => e.Rows[trip].Numbers["due_day"] = 31);
Invalid(e => e.Rows[trip].Numbers["due_day"] = 30);
Invalid(e => e.Rows[trip].Numbers["amount"] = 5);
Invalid(e => e.Rows[trip + "/copy"] = e.Rows[trip]);
Console.WriteLine("PASS default day, invalid duration, route, amount option, duplicate and wrong dates");

// Identical downstream rain fills storage exactly. Only a coincident
// arrival can push four units over capacity during this observation.
var warned = Open(Options(3, true));
var silent = Open(Options(3, true, false));
var later = Open(Options(4, true));
warned.AdvanceTo(2);
Check(warned.ReadWorldDay().Rows["warning/post/1/sichuan/" + Target].N("delivered_at") == 2 * Day &&
    warned.ReadWorldTime().Rows[middle].N("stored") == 1 &&
    warned.ReadWorldTime().Rows[middle].N("outflow") == 0, "Post or forecast opened lower gate");
warned.AdvanceTo(3);
Record Health(World world) => world.ReadWorldDay().Rows["health/" + Target];
Check(Health(warned).N("new_flood") == 0 && Health(warned).N("exposed") == 0 &&
    warned.ReadWorldDay().Rows["settlement/" + Target].N("warning_held") > 0, "Imagined flood or missing response");
foreach (var branch in new[] { warned, silent, later }) branch.AdvanceTo(4);
Check(Health(later).N("new_flood") == 0 && Health(warned).N("new_flood") == 4 &&
    Health(silent).N("new_flood") == 4 && Health(warned).N("exposed") < Health(silent).N("exposed") &&
    warned.State.Domains["environment"].Rows["water_totals"].Numbers.SequenceEqual(
        silent.State.Domains["environment"].Rows["water_totals"].Numbers), "Wrong warning or water effect");
Console.WriteLine($"PASS D2 warning, D4 flood 4 vs delayed 0, exposed {Health(warned).N("exposed")}/{Health(silent).N("exposed")}");
