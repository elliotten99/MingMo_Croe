using MingMo.Core;

internal static partial class CanalChecks
{
    static void Journey()
    {
        const string home = "central_plains";
        Action<Record> fromHome = p => p.Text["origin"] = home;
        var test = New(fromHome);
        var opening = Geography.Create(Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline));
        var road = opening.Routes.Values.Single(e => e.Origin == home && e.Destination == Site);
        var post = opening.Routes.Values.Single(e => e.Origin == Site && e.Destination == home);
        int leave = 3 + post.TravelDays;
        int arrive = leave + road.TravelDays;
        int back = arrive + 2 + post.TravelDays;
        long cash = test.Conservation().N("silver");
        long expectedSilver = test.State.Accounts[home].Silver;
        test.AdvanceTo(leave - 1);
        Check(Canal(test.State).N("released_day") == 0, "Offer acted on before it was readable");
        test.AdvanceTo(leave);
        var away = test.State;
        var usage = away.Domains[World.DayFrame].Rows["road/" + road.Id];
        Check(usage.N("load") >= 1 && usage.N("new_load") >= 1 && Local(away, home).N("canal_workers") == 1 &&
            Canal(away).N("worked_day") == 0 && Canal(away).N("held_kits") == 1, "No journey, occupied kit or home labour debit");
        Check(test.Conservation().N("silver") == cash && test.Conservation().N("canal/wages_held") == 1, "Lost payroll en route");
        var resumed = Game.Restore(test.Save());
        // Longer roads cross an accounting close. The local counter
        // restarts there, but the worker must not reappear at home.
        long committed=0;
        for(int d=leave;d<=back;d++)
        {
            test.AdvanceTo(d);
            resumed.AdvanceTo(d);
            var state = resumed.State;
            var job = Canal(state);
            if (d == arrive)
                Check(job.N("arrived_day") == arrive && job.N("worked_day") == 0 &&
                    job.N("work_arrived_at") == arrive * 86400L, "Arrival at the close cannot earn a shift earlier that day");
            if (d == arrive + 1)
                Check(job.N("worked_day") == arrive + 1, "Cross-region work did not follow actual arrival");

            // Grain letters debit the same account while the worker is away.
            // Relief purchases use a separate fund.
            var orders = state.Domains[World.DayFrame].Rows.Where(pair =>
                pair.Key.StartsWith("granary/order/", StringComparison.Ordinal) &&
                pair.Value.S("buyer") == home && pair.Value.S("purpose") != "food_relief" &&
                pair.Value.N("ordered_day") == d);
            expectedSilver -= orders.Sum(pair => pair.Value.N("escrow"));
            long paid = d == back ? 1 : 0;
            var account = state.Accounts[home];
            Check(job.N("paid") == paid && job.N("paid_day") == paid * back &&
                job.N("wage_held") == 1 - paid && account.N("canal_wages") == paid &&
                account.Silver == expectedSilver + paid, $"Unbalanced household wage or grain escrow D{d}");

            var local=test.ReadWorldDay().Rows["local/"+home];
            Check(local.N("canal_today")==1,"lost or repeated canal shift D"+d);
            if(d==back || d%30==0)committed+=local.N("canal_workers");
        }
        Check(committed == back - leave + 1 &&
            test.StateHash() == resumed.StateHash() && test.Conservation().N("silver") == cash, "Lost wage or repeated journey after restore");
        var blocked = New(fromHome, o => o.BlockedRoutes.Add(road.Id));
        blocked.AdvanceTo(back);
        Check(Canal(blocked.State).S("reason") == "route_unavailable" && Canal(blocked.State).N("released_day") == 0 &&
            Local(blocked.State, home).N("canal_workers") == 0, "A blocked route still hired the worker");
    }

    static void Competition()
    {
        const string home = "lingnan", other = "southwest";
        var routes=Geography.Create(Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline)).Routes;
        int hiring=3+Math.Max(routes[Site+">"+home].TravelDays,routes[other+">"+home].TravelDays);
        var world = New(p => { p.Text["origin"] = home; p.Numbers["effective_day"] = hiring; },
            o => o.Parameters["v5/canal/" + other] = new Record
            {
                Text = { ["origin"] = home }, Numbers = { ["effective_day"] = hiring, ["wage"] = 2 }
            });
        world.AdvanceTo(hiring);
        var state = world.State;
        Check(Canal(state, other).N("released_day") == hiring && Canal(state).S("reason") == "other_work" &&
            Canal(state).N("released_day") == 0 && Local(state,home).N("canal_workers") == 1,
            "Same worker accepted two jobs, or higher pay was ignored");
        world.AdvanceTo(hiring+1);
        Check(Canal(world.State).S("reason") == "absent" && Canal(world.State).N("released_day") == 0,
            "Previously hired worker appeared twice");
    }

    static void Season()
    {
        var early = New(p => p.Numbers["effective_day"] = 20);
        var late = New(p => p.Numbers["effective_day"] = 55);
        foreach (var world in new[] { early, late })
        {
            world.AdvanceTo(151);
            var closed = world.State;
            var rent = closed.RentClaims.Values.Single(x => x.Payer == Site && x.DueMonth == 5);
            Check(rent.Assessed > 0 && rent.Paid + rent.InPayment == rent.Assessed,
                "Expected both grants to leave enough silver to cover rent on the first payment day");
            Check(Canal(closed).N("review_day") == 0,
                "Canal review preempted the first rent payment opportunity on day 151");
            world.AdvanceTo(152);
            var state = world.State;
            var order = Canal(state);
            Check(order.N("review_day") == 152 && order.N("rent_paid") == rent.Paid &&
                order.N("in_payment") == rent.InPayment && order.N("rent_uncovered") == 0,
                "Canal review did not use the closed day 151 rent balances");
            var crop = state.Batches[4].Facts["environment"].Single(x => x.Subject == Site && x.Topic == "region_environment_settled");
            Check(order.S("harvest_batch") == state.Batches[4].Id && order.N("harvest") == crop.N("production") &&
                order.N("crop_used") == crop.N("crop_water_used") && order.N("assessed") == rent.Assessed &&
                order.Refs.Contains(rent.Id) && order.N("rent_paid") + order.N("in_payment") + order.N("rent_uncovered") == rent.Assessed,
                "No correspondence with actual yield or rent obligation");
            Console.WriteLine($"canal issue={order.N("released_day")} water={order.N("water_day")} missed={order.N("missed_day")} crop={order.N("crop_used")}/{order.N("crop_need")} yield={order.N("harvest")} rent={order.N("assessed")} pending={order.N("in_payment")} next={order.N("next_willing")}");
        }
        var a = Canal(early.State);
        var b = Canal(late.State);
        Check(a.N("missed_day") == 0 && b.N("missed_day") > 0 && a.N("harvest") > b.N("harvest") &&
            a.N("next_willing") == 1 && b.N("next_willing") == 0, "Changing only the grant date did not reach the field and next pledge");
        early.AdvanceTo(300);
        late.AdvanceTo(300);
        Check(Canal(early.State).N("episode") >= 2 && Canal(late.State).N("episode") >= 2 &&
            Canal(early.State).N("pledged") == 1 && Canal(late.State).N("pledged") == 0 &&
            Canal(late.State).S("reason") == "contribution_withheld", "Willingness did not affect the next real repair");
    }

    static void Ordinary()
    {
        var world = Game.OpenNew(new WorldOptions(), Game.WorldBaseline);
        world.AdvanceTo(210);
        var snapshot = world.State;
        var cases = snapshot.Domains[World.DayFrame].Rows.Values.Where(r => r.N("episode") == 1).ToList();
        Console.WriteLine($"ordinary requests={cases.Count} worked={cases.Count(r => r.N("worked_day") > 0)}");
        Check(cases.Any(r => r.N("worked_day") > 0 && r.N("inspected_day") > r.N("worked_day") &&
            r.N("paid") > 0) && cases.Any(r => r.S("reason") == "ShortStock"), "No ordinary choices or real bottleneck");
    }
}
