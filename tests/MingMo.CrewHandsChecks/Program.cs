using System.Reflection;
using MingMo.Core;
using MingMo.Core.Continuity;

const string Id = "suzhou", Local = "local/" + Id;
const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
var opening = Geography.Create(options);

void Check(bool ok, string problem)
{
    if (!ok) throw new InvalidOperationException(problem);
}

// Controlled prior close with a queued patient and restricted fitness.
void Journey()
{
    var world = Game.Open(options);
    world.AdvanceTo(15);
    var closed = world.State;
    var old = closed.Domains[World.DayFrame].Rows;
    var family = closed.Domains["environment"].Rows["social/" + Id];
    long adults = family.N("observed_people") - family.N("dependents");
    old[Local].Numbers["house_health_load"] = 5000;
    Record Plan(long away)
    {
        old[Local].Numbers["crew_away"] = away;
        var plan = new DomainState();
        foreach (string id in opening.Regions.Keys) plan.Row("local/" + id).Numbers["day"] = 16;
        HouseholdClock.Plan(16, opening, options, closed, plan);
        return plan.Rows[Local];
    }
    var home = Plan(0);
    var travel = Plan(3);
    Check(!home.Numbers.ContainsKey("journey_workers") && travel.N("journey_workers") == 3 &&
        home.N("house_light_fit") < adults - home.N("house_occupied") && home.N("house_care_hold") > 0,
        "missing crew or nonbinding fitness fixture");
    foreach (string key in new[] { "house_light_fit", "house_full_fit", "house_care_hold" })
        Check(travel.N(key) == home.N(key), "journey changed " + key);
    foreach (string key in new[] { "house_light_limit", "house_full_limit", "house_care_pool", "house_work_cap" })
        Check(travel.N(key) == home.N(key) - 3, "absent shift in " + key);
    Check(travel.N("house_occupied") == home.N("house_occupied") + 3, "occupation");
    Record Release(Record row) =>
        TreatmentClock.Plan(16, new RegionSpec(), old["treatment/" + Id], row, adults, 0, 0, 0);
    Check(Release(travel).N("work_cap") == Release(home).N("work_cap") - 3,
        "unused care restored travelling hands");
    var empty = Plan(adults);
    Check(empty.N("house_care_hold") == 0 && empty.N("house_work_cap") == 0 &&
        Release(empty).N("work_cap") == 0, "no home labour remaining");
    old[Local].Numbers["journey_workers"] = 3;
    Check(Plan(0).Numbers.SequenceEqual(home.Numbers), "prior shift persisted after return");
}

// Exercise detached monthly proposals at the same cut as the World caller.
void Month()
{
    var world = Game.Open(options);
    var count = typeof(World).GetMethod("PlanHouseholdMonth", Private)
        .CreateDelegate<Action<int, WorldState, DomainState>>(world);
    var project = typeof(World).GetMethod("ProjectHouseholdMonth", Private)
        .CreateDelegate<Action<string, MonthInput, DomainState>>(world);
    var closed = world.State;
    for (int day = 1; day <= 31; day++)
    {
        var plan = new DomainState();
        foreach (string id in opening.Regions.Keys)
        {
            var row = plan.Row("local/" + id);
            row.Numbers["day"] = day;
            row.Numbers["house_work_cap"] = 10;
            if (id == Id && day <= 30)
            {
                row.Numbers["journey_workers"] = 2;
                if (day == 1 || day == 30) row.Numbers["initiative_workers"] = 1;
            }
        }
        count(day, closed, plan);
        closed.Domains[World.DayFrame] = plan;
        if (day == 30)
        {
            var input = new MonthInput { Day = day };
            project("environment", input, plan);
            var summary = input.Environment.Rows["household/" + Id];
            Check(summary.N("house_work_days") == 300 && summary.N("house_initiative_days") == 2 &&
                summary.N("house_work_limit") == 9, "wrong count or journey deducted twice");
        }
        if (day == 31) Check(!plan.Rows[Local].Numbers.ContainsKey("house_initiative_days"),
            "monthly day count leaked");
    }
}

// Substitute one booking only in a disposable P1 view. Do not commit the fixture.
void OutdoorShift()
{
    const int hour = 3600;
    var storm = new WorldOptions();
    storm.Parameters["v5/weather/interrupt"] = new Record { Text = { ["region"] = "southeast", ["kind"] = "rain" },
        Numbers = { ["from"] = 9 * hour, ["until"] = 10 * hour, ["rain_per_hour"] = 1 } };
    var world = Game.OpenNew(storm, Game.WorldBaseline);
    world.AdvanceToSecond(11 * hour);
    Record View() => world.ReadWorldTime().Rows["labour/southeast"];
    var prior = View();
    var plan = (DomainState)typeof(World).GetField("reservedDay", Private).GetValue(world);
    var row = plan.Rows["local/southeast"];
    row.Numbers["house_work_cap"] += 2;
    row.Numbers["initiative_workers"] = 2;
    row.Numbers["journey_workers"] = 1;
    var now = View();
    Check(now.N("initiative_workers") == 2 && now.N("initiative_seconds") == 4 * hour &&
        now.N("initiative_stopped") == 2 * hour && now.N("unused") == prior.N("unused") &&
        now.N("weather_idle_seconds") == prior.N("weather_idle_seconds") + 2 * hour,
        "outdoor time or remaining workers");
    row.Numbers["initiative_workers"] += now.N("unused") + 1;
    try { View(); }
    catch (InvalidOperationException) { return; }
    throw new InvalidOperationException("overbooked labour");
}

Journey();
Month();
OutdoorShift();
Console.WriteLine("PASS journey, care release, new shifts, outdoor interruption and monthly reset");
