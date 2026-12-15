using System;
using MingMo.Core;

internal static partial class Program
{
    private static void HousingReturnContinuity()
    {
        const string here = "songjiang", home = "nanjing", other = "suzhou";
        const string row = "shelter/" + here;
        var options = new WorldOptions { StartYear = 1640, Seed = 0, HistoryEnabled = false };
        var assets = new Record();
        assets.Numbers["enabled"] = 1;
        options.Parameters["building_assets"] = assets;
        var opening = Geography.Create(options);
        var native = Game.Open(options).State;
        var account = native.Accounts[here];
        var prior = Economy.Initial(opening);

        Observation Arrival(string origin, int sourceMonth, int receivedMonth, long people,
            string purpose = "housing_displacement", string destination = here)
        {
            var notice = new Observation
            {
                Id = $"fixture/{origin}/{destination}/{sourceMonth}/{purpose}", Topic = "migration_arrived",
                Source = "region:" + origin, Recipient = "region:" + here, SourceMonth = sourceMonth,
                ReceivedMonth = receivedMonth, Status = "received"
            };
            notice.Values.Text["origin"] = origin;
            notice.Values.Text["destination"] = destination;
            notice.Values.Text["purpose"] = purpose;
            notice.Values.Numbers["as_of"] = sourceMonth;
            notice.Values.Numbers["people"] = people;
            notice.Values.Numbers["people_by_purpose/" + purpose] = people;
            notice.Values.Refs.Add($"fixture/actually-settled/{origin}/{destination}/{sourceMonth}/{purpose}");
            return notice;
        }

        DomainState Plan(int month, DomainState previous, Observation[] receipts = null, FlowPool returnFlow = null)
        {
            var input = new MonthInput
            {
                Month = month, Year = 1640, MonthOfYear = month, Opening = opening, Options = options,
                State = previous, Accounts = native.Accounts, Jurisdictions = native.Jurisdictions, Assets = native.Assets
            };
            foreach (var notice in receipts ?? Array.Empty<Observation>())
                input.Known.Add(notice.Id, notice);
            if (returnFlow != null) input.Pools.Add(returnFlow);
            return Economy.Plan(input).State;
        }

        var landed = Plan(1, prior);
        ++account.Deaths;
        --account.People;
        var afterDeath = Plan(2, landed);
        var received = Arrival(home, 1, 2, 1);
        var gone = Plan(3, afterDeath, new[] { received });
        Check(gone.Rows[row].N("from/" + home) == 0,
            "An anonymous death after physical arrival but before its usable report removes the new cohort lower bound.");
        --account.Deaths;
        ++account.People;
        var noDeath = Plan(2, landed);
        var known = Plan(3, noDeath, new[] { received, Arrival(other, 1, 2, 1) });
        Check(known.Rows[row].N("from/" + home) == 1 && known.Rows[row].N("from/" + other) == 1,
            "Absent intervening exits, each received source keeps only its own physical arrivals.");

        ++account.Deaths;
        --account.People;
        var anonymous = Plan(4, known);
        Check(anonymous.Rows[row].N("from/" + home) == 0 && anonymous.Rows[row].N("from/" + other) == 0,
            "A single anonymous exit is compatible with either home, not evidence for any source lower bound.");
        --account.Deaths;
        ++account.People;
        ++account.MigrationOut;
        --account.People;
        var assigned = Plan(4, known, new[] { received }, new FlowPool
        {
            Id = "fixture/posted-home-return", Kind = "migration", Purpose = "housing_return",
            Origin = here, Destination = home, Status = "in_transit", StartMonth = 3, People = 1
        });
        Check(assigned.Rows[row].N("from/" + home) == 0 && assigned.Rows[row].N("from/" + other) == 1,
            "An actual posted homeward move debits its own source once, never the other or a replayed report.");
        var repeated = Plan(5, assigned, new[]
        {
            received, Arrival(other, 3, 4, 2, "hosted_migration"), Arrival(home, 4, 4, 1, destination: other)
        });
        Check(repeated.Rows[row].N("from/" + home) == 0 && repeated.Rows[row].N("from/" + other) == 1,
            "Repeated, ordinary and wrong-destination notices cannot replenish the qualified cohort.");
        var withheld = Arrival(home, 1, 2, 1);
        withheld.Status = "withheld";
        Check(Plan(3, noDeath, new[] { withheld }).Rows[row].N("from/" + home) == 0,
            "Unreceived evidence cannot open a return cohort.");
        account.MigrationOut = 0;
        ++account.People;
        var five = Plan(3, noDeath, new[] { Arrival(home, 1, 2, 5) });
        ++account.Deaths;
        var followed = Plan(4, five);
        var eightLessOne = Plan(5, followed, new[] { Arrival(home, 3, 4, 3) });
        Check(eightLessOne.Rows[row].N("from/" + home) == 7,
            "One anonymous loss must be charged only once across former and subsequently reported same-home arrivals.");

        account.Deaths = 1;
        var delayed = Arrival(home, 1, 4, 1);
        Check(Plan(5, Plan(4, Plan(3, afterDeath)), new[] { delayed }).Rows[row].N("from/" + home) == 0,
            "An independently delayed valid receipt cannot undo an anonymous loss after the actual arrival.");
        var unknown = Plan(6, Plan(5, Plan(4, Plan(3, noDeath))), new[] { Arrival(home, 1, 5, 4) });
        Check(unknown.Rows[row].N("from/" + home) == 0 && unknown.Rows[row].N("unanchored_displaced_arrival_people") == 4,
            "A much later unseen report without full intervening anchors stays explicitly unknown.");

        account.Deaths = 0;
        var all = Plan(4, Plan(3, noDeath), new[]
        {
            Arrival(home, 1, 2, 1), Arrival(home, 2, 3, 2), Arrival(home, 3, 4, 4)
        });
        Check(all.Rows[row].N("from/" + home) == 3,
            "A not-yet-readable newest report cannot mask two earlier usable reports from the same origin.");
        account.Deaths = 1;

        var beforeLanding = Plan(1, prior);
        Check(Plan(3, Plan(2, beforeLanding), new[] { received }).Rows[row].N("from/" + home) == 1,
            "A natural exit before this month's physical landing cannot be charged to the new arrival.");
    }
}
