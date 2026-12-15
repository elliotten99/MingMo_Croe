using MingMo.Core;

if (args.SequenceEqual(new[] { "--credit" })) { Credit.Run(); return; }
YearTail.Run();
if (args.SequenceEqual(new[] { "--campaign" }))
{
    YearTail.Campaign();
    return;
}

// A late 1644 start crosses both the last supported opening year and the
// calendar table boundary in 31 days. Pass 1640 to cross inside the table.
int start = args.Length == 0 ? 1644 : int.Parse(args[0]);
var options = new WorldOptions { StartYear = start };
var opening = Geography.Create(options);
var epoch = new DateTime(start, opening.StartMonth, 1);
int boundary = (new DateTime(start + 1, 1, 1) - epoch).Days;
int end = ((boundary + 29) / 30) * 30;
foreach (bool linked in new[] { false, true })
{
    string entry = linked ? "OpenWorld" : "OpenNew";
    var world = linked ? Game.OpenWorld(options) : Game.OpenNew(options, Game.WorldBaseline);
    var initial = world.Conservation();
    var previous = world.ReadWorldTime().Rows;
    var prior = initial;
    for (int day = 1; day <= end; day++)
    {
        world.AdvanceTo(day);
        var now = world.Conservation();
        void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidDataException($"{entry} {start} D{day} {reason}");
        }
        Check(world.ElapsedSeconds == day * World.SecondsPerDay, "clock");
        Check(now.N("people") + now.N("deaths") - now.N("births") == initial.N("people"), "people");
        Check(now.N("grain") + now.N("consumed") - now.N("produced") == initial.N("grain"), "grain");
        Check(now.N("silver") == initial.N("silver"), "silver");
        foreach (var key in new[] { "births", "deaths", "produced", "consumed" })
            Check(now.N(key) >= prior.N(key), key + " counter rewound");
        prior = now;

        if (day != boundary - 1 && day != boundary && day != boundary + 1 && day != end) continue;
        var time = world.ReadWorldTime().Rows;
        var date = time["calendar"].S("gregorian_date");
        Check(date == epoch.AddDays(day).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), "date");
        Check(now.N("consumed") > 0, "missing consumption history");
        var accounts = world.State.Accounts;
        foreach (var (id, region) in opening.Regions)
        {
            var a = accounts[id];
            Check(a.People == region.People + a.Births - a.Deaths + a.MigrationIn - a.MigrationOut, id);
            var before = previous["resource/" + id];
            var resource = time["resource/" + id];
            Check(resource.N("elapsed") == world.ElapsedSeconds &&
                resource.N("feed_used") >= before.N("feed_used"), id + " resource clock");
            foreach (var kind in new[] { "fish", "livestock", "timber", "ore", "medicine", "salt" })
            {
                long Change(string key) => resource.N(key) - before.N(key);
                long grown = Change("renewed/" + kind), taken = Change("taken/" + kind);
                long lost = kind == "livestock" ? Change("livestock_lost") : 0;
                Check(grown >= 0 && taken >= 0 && lost >= 0 &&
                    Change("standing/" + kind) == grown - taken - lost, id + " " + kind);
            }
        }
        previous = time;
        Console.WriteLine($"{entry} D{day} {date} people={now.N("people")} grain={now.N("grain")} consumed={now.N("consumed")} silver={now.N("silver")}");
    }
}
