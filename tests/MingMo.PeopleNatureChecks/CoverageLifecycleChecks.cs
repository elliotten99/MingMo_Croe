using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class CoverageLifecycleChecks
{
    private static void Check(bool value, string why)
    {
        if (!value) throw new InvalidOperationException(why);
    }

    internal static void Run(FlowPool actualAggregateDeparture, FlowPool actualAggregateArrival)
    {
        Check(CensusClosure.CloseDeaths(3, 1, 0) == 0 &&
            CensusClosure.CloseDeaths(10, 1, 2) == 2 &&
            CensusClosure.CloseDeaths(1, 1, 3) == 2,
            "The regional mortality closes only real physical capacity.");
        // Real aggregate lots prove custody and their exclusive subsets. A
        // fixture identity deliberately shares the coordinates, not the lot.
        var local = new ResidentPlacement("fixture/person", "fixture/household",
            actualAggregateDeparture.Origin, "", true, 1);
        int start = actualAggregateDeparture.StartMonth * 30;
        var nominal = new Fact { Subject = local.Person, Topic = "migration_arrived",
            Basis = actualAggregateArrival.Id };
        nominal.Numbers["day"] = actualAggregateArrival.SettledMonth * 30;
        Check(ReferenceEquals(local, ResidentLifecycle.ReadOutcome(local, start, null,
                  actualAggregateDeparture)) &&
            ReferenceEquals(local, ResidentLifecycle.ReadOutcome(local, (int)nominal.N("day"),
                  nominal, actualAggregateArrival)),
            "A genuine anonymous departure or arrival must not consume a named identity");

        // This explicit synthetic receipt exercises the shape required from a
        // future named lifecycle writer without implying one exists in Game.
        var scriptedLot = new FlowPool { Id = "fixture/journey", Origin = local.LastRegion,
            Kind = "migration", People = 1, Destination = actualAggregateDeparture.Destination,
            StartMonth = 1, Status = "in_transit" };
        Fact Receipt(string kind, int day, string person)
        {
            var f = new Fact { Topic = kind, Subject = person, Basis = "fixture/committed/" + day };
            f.Numbers["day"] = day; f.Numbers["people"] = 1;
            f.Text["region"] = local.LastRegion; f.Text["household"] = local.Household;
            f.Text["destination"] = scriptedLot.Destination; f.Text["ticket"] = scriptedLot.Id;
            f.Refs.Add(scriptedLot.Id);
            return f;
        }

        var departure = Receipt("resident_departure_committed", 30, local.Person);
        var moved = ResidentLifecycle.ReadOutcome(local, 30, departure, scriptedLot);
        Check(moved.Person == local.Person && moved.Household == local.Household &&
            moved.TransitTicket == scriptedLot.Id && moved.LastRegion == local.LastRegion,
            "Synthetic attributed departure retains identity and one open transit location");
        var alleged = Receipt("resident_arrival_committed", 31, local.Person);
        Check(ReferenceEquals(moved, ResidentLifecycle.ReadOutcome(moved, 31, alleged, scriptedLot)),
            "Actual arrival cannot be inferred from a declared outcome and an unsettled ticket");
        Check(ReferenceEquals(moved, ResidentLifecycle.ReadOutcome(moved, 30, departure, scriptedLot)),
            "An already applied departure is inert");

        scriptedLot.SettledMonth = 2;
        scriptedLot.Status = "settled";
        var falseArrival = Receipt("resident_arrival_committed", 60, "fixture/other");
        Check(ReferenceEquals(moved, ResidentLifecycle.ReadOutcome(moved, 60, falseArrival, scriptedLot)),
            "Another person's receipt cannot discharge the named traveller");
        var same = ResidentLifecycle.ReadOutcome(moved, 60,
            Receipt("resident_arrival_committed", 60, local.Person), scriptedLot);
        Check(same.Person == local.Person && same.Household == local.Household &&
            same.LastRegion == scriptedLot.Destination && same.TransitTicket == "",
            "A matching settled ticket moves custody and clears the transit coordinate");

        var conf = new Fact { Topic = "resident_death_committed", Subject = same.Person,
            Basis = "fixture/confirmed-death" };
        conf.Numbers["day"] = 61; conf.Numbers["people"] = 1;
        conf.Text["region"] = same.LastRegion; conf.Text["household"] = same.Household;
        conf.Refs.Add("fixture/verified-confirmation");
        var died = ResidentLifecycle.ReadOutcome(same, 61, conf);
        Check(!died.Alive && died.Person == same.Person && died.Household == same.Household,
            "A dated attributable death closes life without erasing household lineage");
        Console.WriteLine("PM-NAT physical mortality and actual anonymous-tickets negative; synthetic named exit, arrival, death and failed-state identity passed");
    }
}
