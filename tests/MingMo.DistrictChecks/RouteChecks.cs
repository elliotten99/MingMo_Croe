using System;
using System.Linq;
using MingMo.Core;

static class RouteChecks
{
    private const long Day = World.SecondsPerDay;
    private const string Origin = "lingnan", Destination = "southeast";
    private const string Edge = Origin + ">" + Destination;
    private const string Alone = "settlement/" + Origin, Joined = "settlement/" + Destination;
    private const string Claim = "district_transit";
    private const long Departure = 100, Shutdown = 3600;

    private static void Check(bool test, string issue)
    {
        if (!test) throw new InvalidOperationException("District route: " + issue);
    }

    private static World Open(int reopenDay)
    {
        var options = new WorldOptions { StartYear = 1627 };
        var route = Geography.Create(options).Routes[Edge];
        options.Parameters["v5/debt/" + Claim] = new Record {
            Text = { ["claim"] = Claim, ["from"] = Origin, ["to"] = Destination, ["route"] = Edge },
            Numbers = { ["due_day"] = 1, ["start_second"] = Departure, ["silver"] = 1 }
        };
        options.Parameters["v5/closure/review"] = new Record {
            Text = { ["corridor"] = route.Corridor },
            Numbers = { ["from"] = Shutdown, ["until"] = reopenDay * Day }
        };
        var w = Game.OpenWorld(options);
        Check(Group(w) == Joined, "expected an accessible partner before the first closure");
        return w;
    }

    private static string Group(World w) => w.ReadDistricts().Rows["region/" + Origin].S("group");
    private static Record Journey(World w) => w.ReadWorldTime().Rows["journey/due/" + Claim];
    private static Record Debt(World w) => w.ReadWorldDay().Rows["due/" + Claim];

    private static void Review(World w, int month, string before, string candidate, long streak, string after)
    {
        w.AdvanceTo(month * 30);
        var f = w.State.Batches[month].Facts["districts"]
            .Single(r => r.Topic == "district_member" && r.Subject == Origin);
        Check(f.S("group") == before && f.S("candidate") == candidate &&
              f.N("consecutive", -1) == streak && f.S("next_group") == after && Group(w) == after,
              $"M{month} {f.S("reason")}, {f.S("group")} -> {f.S("candidate")} x{f.N("consecutive")} -> {f.S("next_group")}");
    }

    private static void Quote(World w, bool diverted)
    {
        string save = w.Save();
        var rows = w.ReadWorldMap().Rows;
        var quote = w.ReadMapRoute(Origin, Destination);
        Check(quote.S("basis") == "unreserved_service" && quote.N("reachable") == 1,
              "missing unreserved quote");
        Check(diverted ? quote.Refs.Count > 1 && !quote.Refs.Contains("edge/" + Edge)
                       : quote.Refs.SequenceEqual(new[] { "edge/" + Edge }), "incorrect service path");
        string at = Origin;
        foreach (string id in quote.Refs)
        {
            var edge = rows[id];
            Check(edge.S("origin") == at && edge.N("disrupted", -1) == 0, "broken or suspended leg " + id);
            at = edge.S("destination");
        }
        Check(at == Destination && quote.N("service_days") == quote.Refs.Sum(id => rows[id].N("service_days")),
              "route destination or duration");
        var second = w.ReadMapRoute(Origin, Destination);
        var again = w.ReadWorldMap().Rows;
        Check(second.Refs.SequenceEqual(quote.Refs) && save == w.Save() &&
              rows.Where(p => p.Key.StartsWith("corridor/", StringComparison.Ordinal))
                  .All(p => p.Value.N("booked_at_close") == again[p.Key].N("booked_at_close")),
              "quote reserved a carrier or changed the world");
    }

    // The original corridor can reopen physically while local carriers still
    // have no available labour. A closure ending cannot force a merger.
    private static void NoCarrier()
    {
        const string edge = "liaodong>shuntian";
        var options = new WorldOptions { StartYear = 1627 };
        options.Parameters["v5/debt/" + Claim] = new Record {
            Text = { ["claim"] = Claim, ["from"] = "liaodong", ["to"] = "shuntian", ["route"] = edge },
            Numbers = { ["due_day"] = 1, ["start_second"] = Departure, ["silver"] = 1 }
        };
        options.Parameters["v5/closure/review"] = new Record {
            Text = { ["corridor"] = Geography.Create(options).Routes[edge].Corridor },
            Numbers = { ["from"] = Shutdown, ["until"] = 61*Day }
        };
        var w = Game.OpenWorld(options);
        w.AdvanceTo(90);
        var map = w.ReadWorldMap().Rows;
        var leg = map["edge/"+edge];
        var back = map["edge/shuntian>liaodong"];
        var row = w.ReadDistricts().Rows["region/liaodong"];
        Check(leg.N("disrupted") == 0 && back.N("disrupted") == 0 &&
              leg.N("booking_limit",-1) == 0 && back.N("booking_limit",-1) == 0 &&
              row.S("reason") == "no_qualified_neighbour" && row.S("group") == "settlement/liaodong",
              "physical reopening without available carriage incorrectly restored service");
        Console.WriteLine("PASS D90 liaodong: physical route restored, zero bilateral booking limits, no forced merger");
    }

    public static void Run()
    {
        var longStop = Open(61);
        long silver = longStop.Conservation().N("silver");
        longStop.AdvanceToSecond(Shutdown - 1);
        Quote(longStop, false);
        var started = Journey(longStop);
        Check(started.S("route") == Edge && started.S("state") == "moving" &&
              started.N("started") == Departure, "no funded journey before interruption");
        longStop.AdvanceToSecond(Shutdown);
        Quote(longStop, true);
        var parked = Journey(longStop);
        Check(parked.S("state") == "stopped" && parked.N("remaining") == started.N("remaining") - 1,
              "wrong stop boundary");
        Review(longStop, 1, Joined, Alone, 1, Joined);
        longStop = Game.Restore(longStop.Save());
        Review(longStop, 2, Joined, Alone, 2, Alone);
        Quote(longStop, true);
        var delayed = Journey(longStop);
        var held = Debt(longStop);
        Check(delayed.S("route") == Edge && delayed.S("state") == "stopped" &&
              delayed.N("remaining") == parked.N("remaining") && delayed.N("stopped") == 60 * Day - Shutdown &&
              held.S("route") == Edge && held.N("sent_day") == 1 && held.N("held") == 1 &&
              held.N("paid_day") == 0 && longStop.Conservation().N("silver") == silver,
              "split replaced, reissued or prematurely paid the original ticket");
        longStop.AdvanceTo(61);
        Quote(longStop, false);
        Check(Group(longStop) == Alone && Journey(longStop).S("state") == "moving",
              "reopening must resume travel before membership changes");
        Review(longStop, 3, Alone, Joined, 1, Alone);
        Review(longStop, 4, Alone, Joined, 2, Joined);
        var paid = Debt(longStop);
        Check(paid.S("route") == Edge && paid.N("sent_day") == 1 && paid.N("funded") == 1 &&
              paid.N("held") == 0 && paid.N("paid_day") > 61 && paid.N("paid_day") <= 120 &&
              paid.S("state") == "paid" && longStop.Conservation().N("silver") == silver,
              "reopened journey lost its claim, route or principal");

        var shortStop = Open(31);
        Review(shortStop, 1, Joined, Alone, 1, Joined);
        Review(shortStop, 2, Joined, Joined, 0, Joined);
        Review(shortStop, 3, Joined, Joined, 0, Joined);
        Console.WriteLine($"PASS district closure: {Edge}, split D60, resumed D61, paid D{paid.N("paid_day")}, joined D120, single review did not split");
        NoCarrier();
    }
}
