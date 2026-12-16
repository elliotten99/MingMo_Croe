using System.Text.Json;
using MingMo.Core;
using MingMo.Core.Continuity;

if (args.Length > 0 && args[0] == "panel")
{
    var years = args.Length == 1 ? new[] { 1627, 1628 } : args.Skip(1).Select(int.Parse);
    foreach (int through in years) Coupling.Panel(through);
    return;
}

static void Check(bool value, string detail)
{
    if (!value) throw new InvalidOperationException(detail);
}

static WaterSource Source(long stock = 10) =>
    new() { Id = "basin", Water = stock, Held = 2, Capacity = 10, StorageCapacity = 10 };
static WaterField Field(string id = "south", long need = 0) =>
    new() { Id = id, SoilCapacity = 10, Need = need };
static WaterRequest Draw(string id = "canal", string field = "south", long amount = 10) =>
    new() { Id = id, Source = "basin", Field = field, Amount = amount, Authorized = true,
            TravelDays = 1, Capacity = 10, Loss = 1 };

var source = Source();
var field = Field(need: 7);
var draw = Draw();
var day1 = DailyWater.Plan(1, [source], [field], [draw], []);
Check(source.Water == 10 && field.Soil == 0 && draw.Amount == 10, "planning mutated the snapshot");
Check(day1.Sources["basin"].N("water") == 2 && day1.Sources["basin"].N("held") == 2, "reserve");
var dispatch = day1.Requests["canal"];
Check(dispatch.N("released") == 8 && dispatch.N("loss") == 1 && dispatch.N("sent") == 7, "release");
Check(day1.Transit.Single().N("amount") == 7 && day1.Transit.Single().N("due_day") == 2, "custody");
Check(day1.Fields["south"].N("used") == 0 && day1.Fields["south"].N("shortfall") == 7, "premature use");
var day2 = DailyWater.Plan(2, [Source(2)], [Field()], [], day1.Transit);
Check(day2.Fields["south"].N("arrived") == 7 && day2.Fields["south"].N("soil") == 7
      && day2.Transit.Count == 0 && day2.Sources["basin"].N("water") + 1 + 7 == 10, "next day settlement");
var stored = Field(need: 4);
stored.Soil = day2.Fields["south"].N("soil");
var day3 = DailyWater.Plan(3, [Source(2)], [stored], [], day2.Transit);
Check(day3.Fields["south"].N("used") == 4 && day3.Fields["south"].N("soil") == 3
      && day3.Fields["south"].N("arrived") == 0, "soil carry, no repeat arrival");

static string Snapshot(object value) => JsonSerializer.Serialize(value, new JsonSerializerOptions { IncludeFields = true });
static void Rejected(Action operation)
{
    try { operation(); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("accepted inconsistent water inputs");
}

var refused = Draw("a", "north");
refused.Authorized = false;
refused.Priority = 12;
var first = Draw("z", "north", 3);
first.Priority = 4;
var second = Draw("b", "north", 5);
var last = Draw("c", "south", 2);
var capped = Source();
capped.Capacity = 7;
var draws = new[] { refused, first, second, last };
var competition = DailyWater.Plan(2, [capped], [Field(), Field("north")], draws, []);
Check(competition.Requests["a"].S("reason") == "authority" && competition.Requests["a"].N("released") == 0,
      "unauthorized request drew water");
Check(competition.Requests["z"].N("released") == 3 && competition.Requests["b"].N("released") == 4
      && competition.Requests["b"].S("reason") == "capacity" && competition.Requests["c"].N("released") == 0,
      "shared gate, priority, tie break");
Check(competition.Sources["basin"].N("water") == 3 && competition.Transit.Sum(x => x.N("amount")) == 6,
      "shared channel loss charged more than once");
Check(Snapshot(competition) == Snapshot(DailyWater.Plan(2, [capped], [Field("north"), Field()], draws.Reverse(), [])),
      "input enumeration changed allocation");
Check(day1.Requests["canal"].S("reason") == "stock", "hold did not constrain release");

var worn = Draw();
worn.Capacity = 4;
worn.Loss = 3;
worn.RepairDay = 31;
worn.RepairedCapacity = 6;
worn.RepairedLoss = 1;
worn.TravelDays = 2;
var old = DailyWater.Plan(30, [Source()], [Field()], [worn], []);
var pending = Snapshot(old.Transit);
var repaired = DailyWater.Plan(31, [Source(6)], [Field()], [worn], old.Transit);
Check(old.Requests["canal"].N("sent") == 1 && repaired.Requests["canal"].N("sent") == 3,
      "acceptance timing did not change dispatch");
Check(repaired.Fields["south"].N("arrived") == 0 && repaired.Transit.Count == 2 && Snapshot(old.Transit) == pending,
      "repair changed past flow or consumed input");
var restored = JsonSerializer.Deserialize<List<Record>>(Snapshot(repaired.Transit), new JsonSerializerOptions { IncludeFields = true })!;
var delivery = DailyWater.Plan(32, [Source(2)], [Field()], [], restored);
Check(delivery.Fields["south"].N("arrived") == 1 && delivery.Transit.Single().N("amount") == 3,
      "past transfer changed after repair or reload");
Check(Snapshot(delivery) == Snapshot(DailyWater.Plan(32, [Source(2)], [Field()], [], repaired.Transit.AsEnumerable().Reverse())),
      "restored result diverged");

var branch = Draw("river");
branch.Field = "";
branch.Downstream = "delta";
var delta = new WaterSource { Id = "delta", StorageCapacity = 5, Capacity = 5 };
var watering = Draw("local");
watering.Source = "delta";
var upstream = DailyWater.Plan(1, [Source(), delta], [Field()], [watering, branch], []);
Check(upstream.Requests["local"].N("released") == 0, "a tributary used future arrivals");
delta.Recharge = 3;
delta.Evaporation = 2;
var confluence = DailyWater.Plan(2, [Source(2), delta], [Field()], [watering], upstream.Transit);
Check(confluence.Sources["delta"].N("arrived") == 7 && confluence.Sources["delta"].N("water") == 3
      && confluence.Requests["local"].N("sent") == 4, "reach handoff or actual evaporation");
Check(confluence.Budget.OpeningWater == 9 && confluence.Budget.Recharge == 3 && confluence.Budget.Evaporation == 2
      && confluence.Budget.PressureLoss == 1 && confluence.Budget.ClosingWater == 9, "external water totals");
var wet = Field(need: 1);
wet.SoilCapacity = 2;
wet.Evaporation = 3;
delta.Water = 3;
delta.Recharge = 9;
var overflow = DailyWater.Plan(3, [Source(2), delta], [wet], [], confluence.Transit);
Check(overflow.Fields["south"].N("soil") == 2 && overflow.Fields["south"].N("runoff") == 1
      && overflow.Sources["delta"].N("spill") == 5 && overflow.Budget.Spill == 6
      && overflow.Budget.CropUse == 1, "soil use and excess at physical boundaries");

Rejected(() => DailyWater.Plan(1, [Source()], [Field()], [draw, draw], []));
Rejected(() => DailyWater.Plan(2, [Source()], [Field()], [], day1.Transit.Concat(day1.Transit)));
Rejected(() => DailyWater.Plan(3, [Source()], [Field()], [], day1.Transit));
Rejected(() => DailyWater.Plan(1, [Source()], [Field()], [], day1.Transit));
Rejected(() => DailyWater.Plan(1, [Source()], [Field()], [Draw(field: "absent")], []));
Rejected(() => DailyWater.Plan(1, [Source()], [Field()], [Draw(amount: -1)], []));
Rejected(() => DailyWater.Plan(1, [Source()], [Field()], [Draw("conflict"), worn], []));

var leak = Draw(amount: 1);
leak.Loss = 4;
var empty = DailyWater.Plan(1, [Source()], [Field()], [leak], []);
Check(empty.Transit.Count == 0 && empty.Budget.PressureLoss == 1 && empty.Budget.ClosingWater == 9,
      "loss exceeded actual release");

static (long used, long spill) Season(long[] rain)
{
    // Dry channel with no storage. At most 20 units can enter the canal in a day.
    var reach = new WaterSource { Id = "basin", Capacity = 20 };
    var garden = Field();
    var draw = Draw(amount: 20);
    draw.Loss = 0;
    draw.Capacity = 20;
    long used = 0, spill = 0;
    var transit = new List<Record>();
    for (int day = 1; day <= rain.Length + 1; ++day)
    {
        reach.Recharge = day <= rain.Length ? rain[day - 1] : 0;
        garden.Need = day > 1 ? 20 : 0;
        var plan = DailyWater.Plan(day, [reach], [garden], [draw], transit);
        reach.Water = plan.Sources["basin"].N("water");
        garden.Soil = plan.Fields["south"].N("soil");
        transit = plan.Transit;
        used += plan.Budget.CropUse;
        spill += plan.Budget.Spill;
    }
    Check(transit.Count == 0 && used + spill == rain.Sum(), "unsettled season");
    return (used, spill);
}
Check(Season([20, 20, 20]) == (60, 0) && Season([5, 5, 50]) == (30, 30),
      "season total concealed missed demand");

// Reconcile with the existing water identity. Liquid daily holdings exclude
// frozen water, and transit has no remaining quantity after final delivery.
var geography = new EnvironmentDefinition
{
    Basins = { ["basin"] = new BasinDefinition { OpeningWater = 10, StorageCapacity = 10, ReleaseCapacity = 10 } },
    Regions = { ["south"] = new RegionEnvironmentDefinition { Basin = "basin", ReferencePeople = 1,
        OpeningSoilWater = 2, SoilCapacity = 12 } }
};
var environment = EnvironmentRules.InitialState(geography);
var region = environment.Regions["south"];
region.FrozenWater = region.SoilWater;
region.SoilWater = 0;
long previousTransit = 0;
foreach (var plan in new[] { day1, day2, day3 })
{
    Check(EnvironmentRules.WaterInCustody(environment) - region.FrozenWater + previousTransit == plan.Budget.OpeningWater,
          "opening had duplicate or missing water");
    environment.Basins["basin"].Water = plan.Sources["basin"].N("water");
    region.SoilWater = plan.Fields["south"].N("soil");
    environment.Totals.CropUse += plan.Budget.CropUse;
    environment.Totals.PressureLoss += plan.Budget.PressureLoss;
    previousTransit = plan.Transit.Sum(t => t.N("amount"));
    Check(EnvironmentRules.WaterInCustody(environment) + previousTransit + environment.Totals.CropUse
          + environment.Totals.PressureLoss == environment.Totals.InitialWater, "daily custody mismatch");
}
EnvironmentRules.ValidateState(geography, environment);
region.SoilWater += 1;
Rejected(() => EnvironmentRules.ValidateState(geography, environment));
var dry = Source(2);
dry.Evaporation = 5;
var shortage = DailyWater.Plan(10, [dry], [Field()], [Draw()], []);
Check(shortage.Budget.Evaporation == 2 && shortage.Sources["basin"].N("hold_shortfall") == 2
      && shortage.Sources["basin"].N("held") == 0 && shortage.Transit.Count == 0,
      "unfunded hold turned into supply");
Check(day3.Fields["south"].N("available") == 7, "missing pre-consumption liquid balance");
Console.WriteLine("PASS water dispatch, timing, budget, replay, rejection, seasonal demand and environment custody");
Coupling.Run();
