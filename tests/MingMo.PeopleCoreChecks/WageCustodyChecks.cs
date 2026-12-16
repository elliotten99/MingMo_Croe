using MingMo.Core;

// Synthetic inputs only. Production World funds both shifts from real cotton
// receipts, publishes the addressed offers and settles the worker purchases.
internal static class WageCustodyChecks
{
    private const string Holder = "wage:a:textile_workers";

    private static void Require(bool passed, string reason)
    {
        if (!passed) throw new InvalidOperationException(reason);
    }

    private static Opening Open()
    {
        var opening = new Opening { Version = "synthetic-wage-custody/1", StartYear = 1644, StartMonth = 12 };
        opening.Polities["p"] = new PolitySpec { Id = "p", Seat = "a" };
        foreach (var id in new[] { "a", "b" })
        {
            var region = new RegionSpec
            {
                Id = id, Polity = "p", Controller = "p", LegalPolity = "p", People = 20,
                Grain = id == "a" ? 135 : 100, Silver = id == "a" ? 0 : 40,
                Fiber = id == "a" ? 10 : 0, NeedPerMonth = id == "a" ? 21 : 0, SaleReserveMonths = 2
            };
            region.Numbers["textile_frames"] = 2;
            opening.Regions[id] = region;
            string other = id == "a" ? "b" : "a";
            var route = new RouteSpec { Id = id + ">" + other, Origin = id, Destination = other,
                Capacity = 100, TravelDays = 1 };
            route.Text["route_transport_class"] = "sea";
            opening.Routes[route.Id] = route;
        }
        return opening;
    }

    private static DomainState Initial(Opening opening)
    {
        var state = Economy.Initial(opening);
        state.Row("a").Numbers["labor_requested"] = 2;
        return state;
    }

    private static DomainPlan Idle(MonthInput input) => new DomainPlan { State = input.State };

    private static DomainPlan Civil(MonthInput input)
    {
        var plan = Idle(input);
        foreach (var id in input.Opening.Regions.Keys)
            plan.Jurisdictions[id] = new Jurisdiction { Region = id, LegalPolity = "p",
                Controller = "p", Collector = "p", Basis = "opening" };
        return plan;
    }

    private static DomainPlan Labor(MonthInput input)
    {
        var plan = Idle(input);
        foreach (var id in input.Opening.Regions.Keys)
        {
            var ration = input.DailyHouseholdRations[id];
            plan.Regions[id] = new RegionSettlement { Need = ration.Need, Consumed = ration.Consumed };
        }
        if (input.Month == 7 || input.Month == 9) plan.Regions["a"].NonfarmWorkers = 1;
        if (input.Month == 9) plan.Regions["a"].Produced = 180;
        WageLivelihoodRules.Plan(input, plan);
        foreach (var item in plan.Regions)
        {
            var row = plan.State.Row("region/" + item.Key);
            row.Numbers["last_month"] = input.Month;
            row.Numbers["hunger_shortfall"] = item.Value.Need - item.Value.Consumed;
            var risk = new Fact { Topic = "region_environment_settled", Subject = item.Key,
                Basis = "region_environment_settled/" + item.Key + "/" + input.Month };
            risk.Numbers["need"] = item.Value.Need;
            risk.Numbers["consumed"] = item.Value.Consumed;
            plan.Facts.Add(risk);
        }
        return plan;
    }

    private static DomainPlan Industry(MonthInput input)
    {
        var plan = Idle(input);
        foreach (var id in input.Opening.Regions.Keys) plan.Industry[id] = new IndustrySettlement();
        plan.State.Row("a").Numbers["labor_requested"] = 2;
        if (input.Month == 1)
        {
            var quote = new Signal { Sender = "region:a", Recipient = "region:b", Topic = "fiber_offer" };
            quote.Values.Numbers["unit_price"] = 10;
            quote.Values.Numbers["units"] = 1;
            plan.Signals.Add(quote);
        }
        if (input.Month == 3)
        {
            var arrived = input.Known.Values.Single(x => x.Topic == "fiber_offer" && x.Recipient == "region:b");
            plan.Flows.Add(new FlowProposal { Kind = "fiber_trade", Origin = "a", Destination = "b",
                Fiber = 1, Silver = 10, Purpose = "textile_input", Authorization = arrived.Id,
                Basis = "synthetic-cotton-sale", Route = new List<string> { "a>b" } });
        }
        return plan;
    }

    private static DomainPlan Market(MonthInput input)
    {
        var plan = Idle(input);
        plan.State.Row("assessment_period").Numbers["month"] = input.Month;
        if (input.Month < 8) return plan;
        var quote = new Fact { Topic = "worker_food_offer", Subject = "a", Basis = "food/" + input.Month };
        quote.Text["seller"] = "a";
        quote.Text["buyer"] = Holder;
        quote.Numbers["as_of"] = input.Month;
        quote.Numbers["valid_until"] = input.Month + 3;
        quote.Numbers["grain"] = 1;
        quote.Numbers["unit_price"] = input.Month == 8 ? 2 : 1;
        plan.Facts.Add(quote);
        return plan;
    }

    internal static void Run()
    {
        var input = new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false };
        input.Parameters["earned_livelihood"] = new Record { Numbers = { ["enabled"] = 1 } };
        input.Parameters["private_employment"] = new Record { Numbers = { ["enabled"] = 1 } };
        var options = Game.PrepareNewOptions(input);
        options.Parameters[World.DailyPhaseCheckpointOption] = new Record { Numbers = { ["enabled"] = 1 } };
        var opening = Open();
        var rules = new[] {
            new DomainRule("environment", "synthetic/1", Initial, Labor),
            new DomainRule("polities", "synthetic/1", Initial, Civil),
            new DomainRule("history", "synthetic/1", Initial, Idle),
            new DomainRule("public", "synthetic/1", Initial, Idle),
            new DomainRule("economy", "synthetic/1", Initial, Market),
            new DomainRule("nonfarm", "synthetic/1", Initial, Industry)
        };
        var live = new World(opening, options, rules);
        long silver = live.Conservation().N("silver");
        live.AdvanceTo(270);
        var state = live.State;
        var wallet = state.Accounts[Holder];
        var pays = state.Batches.Values.SelectMany(b => b.Facts.GetValueOrDefault("settlement") ?? Enumerable.Empty<Fact>())
            .Where(f => f.Topic == "private_wage_settled" && f.S("recipient") == Holder)
            .OrderBy(f => f.N("as_of")).ToArray();
        Console.WriteLine($"synthetic hours M7 and M9, paid months [{string.Join(",", pays.Select(f => f.N("as_of")))}], holder {wallet.Silver}");
        Require(pays.Select(f => f.N("as_of")).SequenceEqual(new long[] { 7, 9 }) &&
            pays.All(f => f.N("paid_silver") == 1 && f.S("allocation_identity") == "unidentified") &&
            pays[0].S("work_cohort") != pays[1].S("work_cohort"), "Need two separately posted shifts.");
        Require(wallet.Silver == 2 && wallet.N("last_wage_unspent") == 1 &&
            WageGroupCustody.ReadHolding("a", 10, state.Accounts["a"], wallet).SpendableSilver == 1,
            "An earlier wage became current spending authority.");
        // Projection negative only. The actual branches below start on the same
        // unmodified World save. Old modes retain the pooled wallet contract.
        var missing = live.State.Accounts[Holder];
        missing.Numbers.Remove("last_wage_unspent");
        Require(WageGroupCustody.ReadHolding("a", 10, state.Accounts["a"], missing, true).SpendableSilver == 0 &&
            WageGroupCustody.ReadHolding("a", 10, state.Accounts["a"], missing).SpendableSilver == 2,
            "Daily custody without provenance must fail closed independently of legacy wallets.");
        var letters = state.SignalPools.Values.Where(x => x.Topic == "wage_group_pay_received" &&
            x.Recipient == "group:" + Holder).OrderBy(x => x.SourceMonth).ToArray();
        Require(letters.Length == 2 && letters[0].Status == "received" && letters[1].Status == "pending" &&
            letters[1].Values.Refs.Contains(pays[1].Basis), "Wrong custody notice.");
        var held = World.Load(live.Save(), opening, options, rules);
        held.WithholdStatistic(letters[1].Id, "only-latest-pay-notice");
        foreach (var branch in new[] { live, held })
        {
            branch.AdvanceTo(330);
            bool informed = branch == live;
            var then = branch.State;
            var high = then.Batches[10].Facts["environment"].Single(f =>
                f.Topic == "worker_food_choice" && f.Subject == "a");
            var earlier = then.SignalPools.Values.Single(o => o.Topic == "worker_food_offer" &&
                o.SourceMonth == 8 && o.Recipient == "group:" + Holder);
            Require(high.Refs.Contains(earlier.Id) && earlier.Values.N("unit_price") == 2 &&
                high.N("own_opening_silver") == 2 && high.N("requested_grain") == 0 &&
                high.S("choice") == "own_cash_below_quoted_price",
                "Two unlinked shifts cannot pool wages to pay a two-silver quote.");
            var decision = then.Batches[11].Facts["environment"].Single(f =>
                f.Topic == "wage_group_food_decision" && f.Subject == "a");
            Require(decision.N("pay_available") == 1 && decision.N("units_requested") == (informed ? 1 : 0) &&
                (informed || decision.S("reason") == "wage_payment_receipt_unavailable"),
                "Only an acknowledged latest wage may authorize this bid.");
            var resumed = World.Load(branch.Save(), opening, options, rules);
            resumed.AdvanceTo(360);
            var end = resumed.State;
            var bought = end.Batches.Values.SelectMany(b => b.Facts.GetValueOrDefault("settlement") ?? Enumerable.Empty<Fact>())
                .Where(f => f.Topic == "worker_food_purchased").ToArray();
            var last = end.Accounts[Holder];
            Require(bought.Length == (informed ? 1 : 0) && bought.All(f =>
                f.N("as_of") == 11 && f.Refs.Contains(pays[1].Basis) && f.N("silver") == 1) &&
                last.Silver == (informed ? 1 : 2) && last.N("last_wage_unspent") == (informed ? 0 : 1) &&
                resumed.Conservation().N("silver") == silver, "A wage was reassigned or charged twice.");
            var food = end.Batches[12].Facts["environment"].Single(f =>
                f.Topic == "worker_food_choice" && f.Subject == "a");
            Require(food.N("received_quote") == 1 && food.N("risk_month") == 9 && last.Grain == 0 &&
                (!informed || food.S("choice") == "own_cash_below_quoted_price"),
                "Recheck must fail on the spent source with a quote and need still present.");
            Console.WriteLine($"synthetic two shifts, notice={informed}, purchases={bought.Length}, " +
                $"wallet={last.Silver}, current_unspent={last.N("last_wage_unspent")}, silver={silver}");
        }
    }
}
