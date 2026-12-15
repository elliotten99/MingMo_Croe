using MingMo.Core;
using MingMo.Core.Continuity;

const string Origin = "southeast", Host = "lingnan";
const string Corridor = "lingnan:southeast";
const int Month = 4, Departure = 30 * Month;

static void Check(bool ok, string why)
{
    if (!ok) throw new InvalidOperationException(why);
}

static bool Same(Record x, Record y) => x.Numbers.SequenceEqual(y.Numbers) &&
    x.Text.SequenceEqual(y.Text) && x.Refs.SequenceEqual(y.Refs);

static bool ToHost(FlowPool p) =>
    p.Kind == "migration" && p.Destination == Host && p.Status == "in_transit";

static Fact Admission(WorldState state) => state.Batches[Month].Facts["economy"].Single(f =>
    f.Subject == Host && f.Topic == "regional_migration_admission" && f.S("origin") == Origin);

static Record Book(World w) => w.ReadWorldDay().Rows["granary/" + Host];

static void Balanced(World w, Record start)
{
    var end = w.Conservation();
    Check(end.N("grain") + end.N("consumed") - end.N("produced") == start.N("grain") &&
        end.N("people") + end.N("deaths") - end.N("births") == start.N("people") &&
        end.N("silver") == start.N("silver"), "Conservation at day " + w.Day);
}

// Controlled opening. A single buyer has room for a guest and less than
// two months of food. The origin can pack a ration. Keep just one contact
// pair and one unit of ordinary pressure so the real market must decide
// whether to admit that guest and how much grain it still needs.
var options = WholeWorld.Prepare(new WorldOptions { StartYear = 1640, Seed = 0 });
options.Parameters["resident_mobility_choices"].Numbers["enabled"] = 0;
var scenario = Geography.Create(options);
foreach (var site in scenario.Regions.Values) site.MarketContacts.Clear();
scenario.Regions[Host].MarketContacts.Add(Origin);
scenario.Regions[Origin].MarketContacts.Add(Host);
scenario.Regions[Origin].Grain = 620;
scenario.Regions[Host].Grain = 200;

static DomainPlan Pressure(MonthInput input)
{
    var plan = EnvironmentRules.Plan(input);
    plan.Regions[Origin].MigrationPressure = input.Month == Month ? 1 : 0;
    return plan;
}

scenario.Regions[Host].SaleReserveMonths = 1;
scenario.Regions[Host].YieldPerMonth = 90;
scenario.Regions[Host].HarvestMonths.Add(5);
scenario.Regions[Host].YieldByMonthBp[4] = 10000;
var rules = new DomainRule[] {
    new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
    new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
    new("environment","environment/1",EnvironmentRules.Initial,Pressure) { PublishesPopulationReceipts = true },
    new("history","history/1",History.Initial,History.Plan),
    new("polities","polities/2",Polities.Initial,Polities.Plan),
    new("economy","economy/1",Economy.Initial,Economy.Plan),
    new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
};
foreach (var rule in rules)
    rule.ImplementationId = SourceIdentity.Sha256 + (rule.Id == "environment" ? "/host-notice-pressure" : "");
World Restore(string save) => World.Load(save, scenario, options, rules);
var open = new World(scenario, options, rules);
var start = open.Conservation();
open.AdvanceTo(Departure - 1);
// The only intervention is an execution refusal, after the host decides.
var denied = Restore(open.Save());
denied.SuspendMigrationPassageForExperiment(Corridor, Month, "passage");
foreach (var w in new[] { open, denied }) w.CommitDayPhase(Departure, "P1", w.DayPhaseToken());
Check(Same(open.ReadOpenDayRation(Host), denied.ReadOpenDayRation(Host)) && Same(Book(open), Book(denied)),
    "The clearing intervention reached the preceding host plan");
foreach (var w in new[] { open, denied }) w.AdvanceTo(Departure);
var sent = open.State;
var refused = denied.State;
var party = sent.FlowPools.Values.Single(ToHost);
var admission = Admission(sent);
Check(party.Origin == Origin && party.People == 1 && party.Grain == 1 && admission.N("offered") == party.People &&
    admission.Refs.Contains(party.Basis) && Same(admission, Admission(refused)) &&
    !refused.FlowPools.Values.Any(ToHost), "The host offer or the execution-only refusal is missing");
var registered = open.ReadWorldDay().Rows["settlement/" + Host];
var released = denied.ReadWorldDay().Rows["settlement/" + Host];
Check(registered.N("reserved") == party.People && released.N("reserved") == 0 &&
    sent.Accounts[Host].People == refused.Accounts[Host].People &&
    sent.Accounts[Host].Grain == refused.Accounts[Host].Grain, "Physical hold or host custody mismatch");
Console.WriteLine($"D{Departure} accepted={admission.N("offered")} held={registered.N("reserved")}/{released.N("reserved")} packed={party.Grain}");

int next = Departure + 1;
var p1 = open.CommitDayPhase(next, "P1", open.DayPhaseToken());
var replay = Restore(open.Save());
denied.CommitDayPhase(next, "P1", denied.DayPhaseToken());
Check(Same(open.ReadOpenDayRation(Host), denied.ReadOpenDayRation(Host)),
    "Passenger assigned a host meal before actual arrival");
foreach (var w in new[] { open, denied, replay }) w.AdvanceTo(next);
replay.CommitDayPhase(next, "P2", p1.ResultToken);
Check(open.StateHash() == replay.StateHash(), "Reload or repeated P2 changed a pending booking");
var normal = Book(open);
var control = Book(denied);
Console.WriteLine($"D{next} reserve={normal.N("reserve")}/{control.N("reserve")} pending={normal.N("pending")}/{control.N("pending")} seek={normal.N("seek")}/{control.N("seek")}");
Check(open.State.FlowPools[party.Id].Status == "in_transit" &&
    !open.View("region:" + Host).Any(o => o.Values.Refs.Contains(party.Id)) &&
    normal.N("reserve") == control.N("reserve") + party.People,
    "Booked beds must retain their food reserve without an early arrival");
Check(normal.N("pending", -1) == 0 && control.N("pending", -1) == 0 && normal.N("seek") == control.N("seek") &&
    control.N("seek") > 0, "A traveller's packed ration reduced the host's grain request");
foreach (var w in new[] { open, denied }) Balanced(w, start);

// Arrival is a separate transfer. The transit stock is still on the
// manifest until World settles it or the traveller eats it.
while (open.Day < Departure + 60 &&
    open.ReadWorldDay().Rows["settlement/" + Host].N("arrived") == 0)
    open.AdvanceTo(open.Day + 1);
var arrival = open.State;
var landed = arrival.FlowPools[party.Id];
Console.WriteLine($"D{open.Day} journey={landed.Status} remaining grain={landed.Grain}");
Check(landed.Status == "settled" && arrival.Accounts[Host].MigrationIn ==
    sent.Accounts[Host].MigrationIn + party.People &&
    open.ReadWorldDay().Rows["settlement/" + Host].N("reserved") == 0,
    "Arrival missed or the host kept a second seat");
Balanced(open, start);
Console.WriteLine("PASS host commitment, passage refusal, procurement, P1 reload and P2 retry");
