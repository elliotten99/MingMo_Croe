using MingMo.Core;
using MingMo.Core.Continuity;

const string Origin = "jianghuai", Port = "songjiang", Edge = Origin + ">" + Port;
const string Relay = "nanjing";
static void Check(bool ok, string why)
{
    if (!ok) throw new InvalidOperationException(why);
}

static World Open(bool closed = false, bool moves = true, bool stop = true, int count = 42,
    bool spare = false, bool deferMeals = true)
{
    var options = new WorldOptions { HistoryEnabled = false };
    if (!deferMeals) options.Parameters[World.RationPacing] = new Record { Numbers = { ["max_defer_bp"] = 0 } };
    if (closed) options.BlockedRoutes.Add(Edge);
    if (!moves) options.Parameters["v5/settlements"] = new Record { Numbers = { ["moves"] = 0 } };
    for (int i = 0; i < count; i++)
    {
        string claim = "load" + i.ToString("D2");
        options.Parameters["v5/debt/" + claim] = new Record {
            Text = { ["route"] = Edge, ["from"] = Origin, ["to"] = Port, ["claim"] = claim },
            Numbers = { ["due_day"] = 1, ["silver"] = 1, ["start_second"] = 123 }
        };
    }
    if (spare)
    {
        var prepared = WholeWorld.Prepare(options);
        var geography = Geography.Create(prepared);
        var site = geography.Regions[Relay];
        site.Numbers["asset/housing/opening"] = (site.People + 30) / 4;
        OpeningEvidence.Apply(geography);
        return new World(geography, prepared, new DomainRule[] {
            new("land", "tenure/1", LandTenure.Initial, LandTenure.Plan),
            new("nonfarm", "textiles/2", Nonfarm.Initial, Nonfarm.Plan),
            new("environment", "environment/1", EnvironmentRules.Initial, EnvironmentRules.Plan),
            new("history", "history/1", History.Initial, History.Plan),
            new("polities", "polities/2", Polities.Initial, Polities.Plan),
            new("economy", "economy/1", Economy.Initial, Economy.Plan),
            new("public", "public/1", PublicWorks.Initial, PublicWorks.Plan)
        });
    }
    if (!stop) return Game.OpenWorld(options);
    var opening = Geography.Create(WholeWorld.Prepare(options));
    foreach (var route in opening.Routes.Values)
        options.Parameters["corridor_closure/" + (string.IsNullOrEmpty(route.Corridor) ? route.Id : route.Corridor)] =
            new Record { Numbers = { ["first_month"] = 2, ["last_month"] = 3 } };
    return Game.OpenWorld(options);
}

static Record Seat(World w) => w.ReadWorldDay().Rows["settlement/" + Relay];
static Record Carrier(World w) => w.ReadWorldDay().Rows["carrier/" + Relay];
static void Balance(World w, Record initial)
{
    var totals = w.Conservation();
    Check(totals.N("people") + totals.N("deaths") - totals.N("births") == initial.N("people") &&
        totals.N("silver") == initial.N("silver") &&
        totals.N("grain") + totals.N("consumed") - totals.N("produced") == initial.N("grain"), "Lost people or stock");
    var day = w.ReadWorldDay();
    var state = w.State;
    string[] zones = { "rural", "market", "town" };
    foreach (var (key, row) in day.Rows.Where(p => p.Key.StartsWith("settlement/", StringComparison.Ordinal)))
    {
        string id = key.Substring("settlement/".Length);
        long places = zones.Sum(z => row.N("places/" + z));
        long residents = zones.Sum(z => row.N("occupied/" + z));
        Check(residents + row.N("unplaced") == state.Accounts[id].People &&
            places == state.Assets[id + "/housing"].UsableCapacity &&
            places == residents + row.N("reserved") + row.N("held") + row.N("warning_held") + row.N("available"),
            "Unbalanced local move in " + id);
        var c = day.Rows["carrier/" + id];
        Check(row.N("through_wear") + row.N("through_serviced") == c.N("through_total") &&
            row.N("through_serviced") <= c.N("maintained") && row.N("through_wear") <= c.N("wear"),
            "Unpaid or duplicate relay work in " + id);
    }
}

var roomy = Open(spare: true);
roomy.AdvanceTo(26);
Check(Seat(roomy).N("vacant") == 30 && Seat(roomy).N("relay_days") == 1 &&
    Seat(roomy).N("entered/market") == 1, "One service event filled unrelated vacancies");
Console.WriteLine("PASS one relay place with 30 vacancies");

// Same orders, staffing and map. Deny only the ordered leg in the control.
// Both arms close all corridors after month one to isolate loss of activity.
// Pin the meal policy for the uninterrupted two-shift comparisons. Run
// the original household policy separately against the same first repair.
var active = Open(deferMeals: false);
var blocked = Open(closed: true, deferMeals: false);
var initial = active.Conservation();
long market = Seat(active).N("occupied/market"), rural = Seat(active).N("occupied/rural");
foreach (var w in new[] { active, blocked }) w.AdvanceTo(3);
Check(active.ReadWorldDay().Rows["due/load00"].N("sent_day") == 1 &&
    blocked.ReadWorldDay().Rows["due/load00"].N("sent_day") == 0 &&
    Carrier(active).N("through_total") == 0 && Seat(active).Numbers.SequenceEqual(Seat(blocked).Numbers),
    "Reservations disclosed future traffic");
active.AdvanceTo(4);
Check(Carrier(active).N("through") > 0 && Seat(active).N("market_active") == 0,
    "One passing convoy created a market");

// Follow the wear actually incurred by passing loads. The first month
// bounds this search because the test closes every corridor in month two.
int crossing = 0;
while (active.Day < 30)
{
    var day = active.ReadWorldDay();
    var c = day.Rows["carrier/" + Relay];
    var s = day.Rows["settlement/" + Relay];
    Check(c.N("maintained") == 0 && s.N("market_active") == 0 && s.N("moves") == 0,
        $"Team alone opened a market on D{active.Day}");
    if (c.N("teams") > 0 && c.N("through") > 0 && s.N("through_wear") >= c.N("wear_unit"))
    {
        crossing = active.Day;
        break;
    }
    active.AdvanceTo(active.Day + 1);
}
Check(crossing > 4, "No repeated staffed crossing with enough wear for maintenance");
active.AdvanceToSecond((long)crossing * World.SecondsPerDay + 12 * 3600);
Check(active.ReadWorldTime().Rows["settlement/" + Relay].N("market_active") == 0, "Anticipated a full shift");
var replay = Game.Restore(active.Save());
int service = crossing + 1;
active.AdvanceTo(service);
var repaired = Carrier(active);
var observed = Seat(active);
Check(repaired.S("completed") == "maintenance" && repaired.N("worked_today") == 28800 &&
    observed.N("through_serviced") == repaired.N("wear_unit") && observed.N("relay_day") == service &&
    observed.N("market_active") == 1 && observed.N("held") == 0 && observed.N("town_active") == 0,
    "First completed relay service should support tomorrow's market move");
active.AdvanceTo(service + 1);
Check(Seat(active).N("progress") == 28800 && Seat(active).N("held") == 1 &&
    Seat(active).N("occupied/market") == market, "Moved before paying both shifts");
foreach (var w in new[] { active, blocked, replay }) w.AdvanceTo(service + 2);
Check(active.StateHash() == replay.StateHash(), "Mid-shift reload changed the move");
Check(Seat(active).N("occupied/market") == market + 1 && Seat(active).N("occupied/rural") == rural - 1 &&
    Seat(active).N("person_seconds") == 57600 && Seat(blocked).N("moves") == 0 &&
    Seat(blocked).N("market_active") == 0 && Carrier(blocked).N("through_total") == 0,
    "Missing physical transfer or movement on the closed corridor");
Check(Seat(active).N("trade_days") == 0 && Seat(active).N("arrived") == 0 &&
    Seat(active).N("people") == Seat(blocked).N("people") &&
    active.State.Accounts[Relay].Silver == blocked.State.Accounts[Relay].Silver,
    "Passing loads were counted as purchases or residents");
Balance(active, initial);
Balance(blocked, initial);
Console.WriteLine($"PASS D4/D{crossing} crossings, D{service} maintenance, D{service + 2} paid move, blocked control and partial replay");

// The household sometimes defers a portion despite having grain. The
// preceding meal can postpone starting or interrupt an already held move.
var paced = Open();
paced.AdvanceTo(service);
Check(Seat(paced).N("relay_day") == service && Seat(paced).N("market_active") == 1 &&
    Carrier(paced).N("through_total") == repaired.N("through_total") &&
    Carrier(paced).S("completed") == "maintenance" && observed.N("short_meal") == 0,
    "Meal control lacks a matching first repair");
for (int shift = 0; shift < 2; shift++)
{
    var meal = paced.ReadWorldDay().Rows["local/" + Relay];
    Check(meal.N("need") - meal.N("eaten") == 1 && meal.N("paced_grain") == 1 &&
        Seat(paced).N("short_meal") == 1, "Missing deferred meal before interrupted move");
    paced.AdvanceTo(paced.Day + 1);
    var delayed = Seat(paced);
    Check(delayed.S("decision") == "ration_first" && delayed.N("worked_today") == 0 &&
        delayed.N("held") == shift && delayed.N("progress") == shift * 28800 &&
        delayed.N("person_seconds") == shift * 28800 && delayed.N("occupied/market") == market &&
        delayed.N("short_meal") == 0, "Interrupted move spent a shift or lost its reservation");
    paced.AdvanceTo(paced.Day + 1);
    var moved = Seat(paced);
    Check(moved.N("worked_today") == 28800 && moved.N("person_seconds") == (shift + 1) * 28800 &&
        moved.N("occupied/market") == market + shift && moved.N("occupied/rural") == rural - shift &&
        moved.N("held") == 1 - shift && moved.N("progress") == (1 - shift) * 28800,
        "Interrupted move did not consume two distinct shifts");
}
Balance(paced, initial);
Console.WriteLine($"PASS deferred start and interrupted second shift, D{paced.Day} paid market move");

var refused = Open(moves: false, deferMeals: false);
refused.AdvanceTo(service + 2);
Check(Seat(refused).N("market_active") == 1 && Seat(refused).S("decision") == "declined" &&
    Seat(refused).N("person_seconds") == 0 && Seat(refused).N("occupied/market") == market, "Forced move");
var light = Open(count: 20);
light.AdvanceTo(20);
Check(Carrier(light).N("through_total") == 20 && Carrier(light).N("maintained") == 0 &&
    Seat(light).N("market_active") == 0 && Seat(light).N("moves") == 0, "Unserviced visits attracted residents");

var continued = Open(stop: false, deferMeals: false);
continued.AdvanceTo(30);
var before = Seat(continued);
Check(before.N("relay_days") == 1 && before.N("relay_day") == service &&
    before.N("town_active") == 0 && Carrier(continued).N("through_total") == 42,
    "Expected the same first month before the corridor closures");
while (continued.Day < service + 30)
{
    continued.AdvanceTo(continued.Day + 1);
    var next = Seat(continued);
    if (next.N("relay_days") == 2) break;
    Check(next.N("town_active") == 0, "Town opened before recurrent service");
    before = next;
}
int repeat = continued.Day;
var second = Seat(continued);
var crew = Carrier(continued);
Check(second.N("relay_repeat") == repeat && second.N("town_active") == 1 &&
    second.N("entered/town") == 0 && second.N("shop_run") < 7 && second.N("office_repeat") == 0 &&
    crew.N("teams") > 0 && crew.N("through_total") - crew.N("through") > 42 &&
    crew.S("completed") == "maintenance" && crew.N("worked_today") == 28800 &&
    second.N("through_serviced") - before.N("through_serviced") > crew.N("wear_unit") / 2,
    "Missing repeated passage and paid maintenance before town demand");
continued.AdvanceTo(repeat + 1);
Check(Seat(continued).N("progress") == 28800 && Seat(continued).N("entered/town") == 0,
    "Town move skipped its first shift");
continued.AdvanceTo(repeat + 2);
active.AdvanceTo(repeat + 2);
Check(Seat(continued).N("entered/town") == 1 && Seat(continued).N("shop_run") < 7 &&
    Seat(continued).N("office_repeat") == 0 && Seat(continued).N("person_seconds") == 115200 &&
    Seat(active).N("town_active") == 0 && Seat(active).N("relay_days") == 1,
    "Recurrent organized service did not sustain town demand");

// Market demand survives thirty days after the last paid service.
// Independent workshop activity can move a resident into town meanwhile.
int lapse = service + 31;
active.AdvanceTo(lapse - 1);
Check(Seat(active).N("market_active") == 1, "Market demand expired early");
active.AdvanceTo(lapse);
var expired = Seat(active);
Check(expired.N("market_active") == 0 && expired.N("occupied/market") == market + 1 &&
    expired.N("market_last") == service && expired.N("entered/rural") == 0 &&
    expired.N("rural_active") == 1 && Carrier(active).N("through_total") == 42, "Shutdown failed to end demand");
active.AdvanceTo(lapse + 1);
var packing = Seat(active);
Check(packing.N("progress") == 28800 && packing.N("held") == 1 && packing.S("from") == "market" &&
    packing.S("to") == "rural" && packing.N("occupied/market") == market + 1,
    "Rural return skipped its first shift");
active.AdvanceTo(lapse + 2);
var returned = Seat(active);
Check(returned.N("occupied/market") == market && returned.N("entered/rural") == 1 &&
    returned.N("occupied/rural") == expired.N("occupied/rural") + 1 &&
    returned.N("person_seconds") == expired.N("person_seconds") + 57600,
    "Missing paid rural return after service stopped");
foreach (var w in new[] { active, continued, refused, light }) Balance(w, initial);
Console.WriteLine($"PASS insufficient service, declined move, D{repeat} recurrent service, D{repeat + 2} town growth, D{lapse} lapse and D{lapse + 2} rural return");
