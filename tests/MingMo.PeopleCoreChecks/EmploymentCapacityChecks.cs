using MingMo.Core;
using MingMo.Core.People.Livelihood;

public static class EmploymentCapacityChecks
{
    private static MonthInput Workshop(long workers = 3)
    {
        var input = new MonthInput { Month = 7, MonthOfYear = 7, Day = 210 };
        input.Options.Parameters["world_baseline"] = new Record { Text = { ["version"] = Game.EmploymentBaseline } };
        input.Options.Parameters["private_employment"] = new Record { Numbers = { ["enabled"] = 1 } };
        input.Opening.Regions.Add("r", new RegionSpec { Id = "r", Numbers = { ["textile_frames"] = 2 } });
        input.State.Row("r").Numbers["labor_requested"] = 4;
        input.Accounts["r"] = new Account { Id = "r", Location = "r", People = 320, Fiber = 3,
            NonfarmWorkers = workers, Silver = 10, Need = 6, WorkingCapital = 4 };
        return input;
    }

    private static Fact Offer(MonthInput input)
    {
        var plan = new DomainPlan();
        PrivateEmployment.Plan(input, plan);
        return plan.Facts.SingleOrDefault();
    }

    public static void Run()
    {
        int count = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            count++;
        }
        var shop = Workshop();
        var a = shop.Accounts["r"];
        var terms = Offer(shop);
        Check(terms.N("own_capital") == 2 && terms.Refs.Single() == "capital/" + terms.Basis, "owned funds");
        var full = ProductionChoices.Project(shop, terms, 1, 1);
        Check(full.N("baseline_output") == 2 && full.N("hire_units") == 0 && full.N("released_silver") == 2,
            "self sufficient");
        a.Silver += 100;
        Check(ProductionChoices.Project(shop, Offer(shop), 1, 1).N("chosen_output") == 2, "money is not a frame");
        a.NonfarmWorkers = 2;
        var extra = ProductionChoices.Project(shop, terms, 1, 1);
        Check(extra.N("additional_units") == 1 && extra.N("hire_units") == 1 &&
            extra.N("chosen_output") == 2 && extra.N("released_silver") == 1, "short crew");
        Check(a.Fiber == 3 && a.NonfarmWorkers == 2 && !a.Numbers.ContainsKey("contracted_spinning_frames"),
            "preview leaked into posting");
        a.Fiber = 1;
        Check(ProductionChoices.Project(shop, terms, 1, 1).N("hire_units") == 0, "single fiber already used");
        a.Numbers["contracted_spinning_frames"] = 2;
        Check(Offer(shop) == null && ProductionChoices.Project(shop, terms, 1, 1).N("chosen_output") == 0,
            "prior reservations");
        shop = Workshop(1);
        var deferred = ProductionChoices.Project(shop, Offer(shop), 0, 1);
        Check(deferred.S("choice") == "defer" && deferred.N("released_units") == 1 &&
            deferred.N("regular_workers") == 0, "unaccepted worker not assigned to unpaid production");
        shop = Workshop(4);
        shop.Accounts["r"].Yarn = 2;
        var woven = ProductionChoices.Project(shop, Offer(shop), 1, 1);
        Check(woven.N("regular_workers") == 3 && woven.N("regular_spinning") == 1 &&
            woven.N("chosen_output") == 2, "weaving and spinning compete for labor, separate equipment limits");
        shop = Workshop();
        a = shop.Accounts["r"];
        a.Silver = 7;
        a.Numbers["due_cash_reserve"] = 1;
        Check(Offer(shop) == null, "restricted loan and debt reserve");
        a.Silver++;
        Check(Offer(shop).N("own_capital") == 1, "partial cash");
        shop.Options.Parameters["world_baseline"].Text["version"] = Game.QualificationBaseline;
        Check(Offer(shop) == null, "v2 still requires remittance");
        shop.Options.Parameters["world_baseline"].Text["version"] = Game.EmploymentBaseline;
        a.Numbers["earned_wage_budget"] = 1;
        a.Numbers["earned_wage_receipt/p"] = 1;
        var receipt = new Observation { Id = "p", Recipient = "region:r", Topic = "fiber_paid",
            SourceMonth = 5, ReceivedMonth = 6, Status = "received", Source = "region:b" };
        receipt.Values.Text["origin"] = "r";
        receipt.Values.Text["destination"] = "b";
        receipt.Values.Numbers["silver"] = receipt.Values.Numbers["fiber"] = 1;
        receipt.Values.Refs.Add("sale");
        shop.Known["p"] = receipt;
        Check(Offer(shop).N("hours") == 1 && Offer(shop).N("own_capital") == 0, "receipt already in silver");
        receipt.ReceivedMonth++;
        Check(Offer(shop).N("hours") == 1 && Offer(shop).N("own_capital") == 1, "later proof never adds cash");

        var order = new Record { Numbers = { ["period"] = 7, ["units"] = 2, ["frames"] = 2,
            ["fiber"] = 2, ["regular"] = 2, ["eligible"] = 1, ["free_silver"] = 4 } };
        Record Plan(string id, long cost, long hired = 0) => new Record
        {
            Text = { ["id"] = id, ["method"] = hired > 0 ? "hire" : "self", ["unit"] = "spinning_period",
                ["released_to"] = hired > 0 ? "harvest" : "" },
            Numbers = { ["period"] = 7, ["output"] = 2, ["hired"] = hired,
                ["opportunity_cost"] = cost, ["quote"] = 3 * hired }
        };
        var self = Plan("self", 1);
        var hire = Plan("bid-b", 0, 1);
        var other = Plan("bid-a", 0, 1);
        var market = new Record { Numbers = { ["unit_value"] = 4 } };
        var worker = new Record { Numbers = { ["other_income"] = 2, ["travel"] = 1 } };
        Check(ProductionChoices.WorkerFloor(worker) == 3, "worker price");
        worker.Numbers["care_blocked"] = 1;
        Check(ProductionChoices.WorkerFloor(worker) == null, "care not replaceable by silver");
        var choices = ProductionChoices.Compare(order, market, new[] { hire, self });
        Check(choices.First().S("id") == "self" && choices.Single(c => c.S("id") == "bid-b").N("wage_ceiling") == 1,
            "unprofitable replacement");
        self.Numbers["opportunity_cost"] = 4;
        var bids = new[] { hire, other, self };
        var selected = ProductionChoices.Compare(order, market, bids).First();
        Check(selected.N("wage_ceiling") == 4 && selected.N("net") == 5 && selected.N("replaced_units") == 1 &&
            selected.S("released_to") == "harvest" && selected.S("id") == "bid-a" &&
            ProductionChoices.Compare(order, market, bids.Reverse()).First().S("id") == "bid-a", "stable replacement");
        hire.Text["unit"] = "hour";
        other.Numbers["period"] = 8;
        Check(ProductionChoices.Compare(order, market, bids).First().S("id") == "self", "wrong units and period");
        Check(ProductionChoices.Compare(order, new Record(), bids).First().S("method") == "defer", "unknown value");
        var commission = Plan("workshop", 0);
        commission.Text["method"] = "commission";
        commission.Numbers["quote"] = 2;
        commission.Numbers["contracted_capacity"] = 2;
        commission.Refs.Add("mandate");
        var contract = new[] { self, commission };
        Check(ProductionChoices.Compare(order, market, contract).First().S("id") == "self", "no mandate");
        commission.Numbers["authorized"] = 1;
        Check(ProductionChoices.Compare(order, market, contract).First().S("id") == "workshop", "legal commission");
        order.Numbers["free_silver"] = 1;
        Check(ProductionChoices.Compare(order, market, contract).First().S("id") == "self", "commission not funded");
        Console.WriteLine($"PASS employment-capacity checks={count} frames=2 self=2 added=1 replacement=1 price=3 ceiling=4");
    }
}
