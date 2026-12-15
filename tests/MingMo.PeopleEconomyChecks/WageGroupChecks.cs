using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Livelihood;

internal static partial class Program
{
    private static Fact WageFact(string topic, string basis, string rid, int month)
    {
        var fact = new Fact { Topic = topic, Basis = basis, Subject = rid };
        fact.Text["worker_group"] = WageLivelihoodRules.Group;
        fact.Text["task"] = WageLivelihoodRules.Task;
        fact.Numbers["as_of"] = month;
        return fact;
    }

    private static void WageGroup()
    {
        const string rid = "songjiang";
        const int month = 5;
        string holder = WageGroupCustody.HolderId(rid);
        var locals = new Account { Id = rid, People = 40, Silver = 70, MigrationOut = 2, Deaths = 3 };
        var wallet = new Account { Id = holder, Location = rid, Silver = 2 };
        var paid = WageFact("private_wage_settled", "fixture/same-holder-pay", rid, 4);
        paid.Text["recipient"] = holder;
        paid.Numbers["paid_silver"] = paid.Numbers["worked_hours"] = paid.Numbers["output_units"] = 2;
        wallet.Text["last_wage_basis"] = paid.Basis;
        wallet.Numbers["last_wage_month"] = 4;
        wallet.Numbers["last_wage_hours"] = 2;
        wallet.Numbers["last_wage_migration_out"] = 2;
        wallet.Numbers["last_wage_deaths"] = 3;

        var bid = WageFact("worker_food_bid", "fixture/food-bid", rid, month);
        bid.Text["buyer"] = holder;
        bid.Numbers["grain"] = 1;
        bid.Numbers["risk_month"] = 3;
        bid.Numbers["max_unit_price"] = 2;
        var quote = new Observation { Id = "fixture/known-food", Topic = "worker_food_offer",
            Source = "region:" + rid, Recipient = "group:" + holder, SourceMonth = 3, ReceivedMonth = 4, Status = "received" };
        quote.Values.Text["seller"] = rid;
        quote.Values.Text["buyer"] = holder;
        quote.Values.Numbers["as_of"] = 3;
        quote.Values.Numbers["grain"] = 3;
        quote.Values.Numbers["unit_price"] = 2;
        quote.Values.Numbers["valid_until"] = 6;
        bid.Refs.Add(paid.Basis);
        bid.Refs.Add(quote.Id);
        var livelihood = new DomainPlan();
        livelihood.Regions[rid] = new RegionSettlement { Need = 9, Consumed = 8 };
        livelihood.Facts.Add(bid);
        var input = new MonthInput { Month = month, Options = new WorldOptions() };
        var delivery = new Record();
        delivery.Numbers["enabled"] = delivery.Numbers["worker_group_delivery_enabled"] = 1;
        input.Options.Parameters["earned_livelihood"] = delivery;
        input.Known.Add(quote.Id, quote);
        WageHolding Holding() => WageGroupCustody.ReadHolding(rid, month, locals, wallet);
        var choice = WageGroupOpportunities.Read(Holding(), input, livelihood, paid).Single();
        Check(choice.Notice.Recipient == "group:" + holder && choice.Notice.Id == quote.Id
            && choice.Notice.Source == quote.Source && quote.Recipient == "group:" + holder
            && choice.Units == 1 && choice.UnitPrice == 2 && wallet.Silver == 2,
            "Only this buyer's addressed quote becomes its own feasible request, no withdrawal.");
#if PM_ECO_LINK_INT
        SharedSelection(Holding(), choice);
#endif
        Check(WageGroupOpportunities.Read(Holding(), input, livelihood, null).Count == 0,
            "No option without actual pay, even if the account and quote exist.");
        quote.Recipient = "region:" + rid;
        Check(WageGroupOpportunities.Read(Holding(), input, livelihood, paid).Count == 0,
            "A stale regional echo cannot serve as evidence in dedicated group delivery mode.");
        quote.Recipient = "group:" + holder;
        quote.ReceivedMonth = 5;
        Check(WageGroupOpportunities.Read(Holding(), input, livelihood, paid).Count == 0,
            "The current month cannot borrow the next month's visibility.");
        quote.ReceivedMonth = 4;
        quote.Values.Text["buyer"] = "wage:other:textile_workers";
        Check(WageGroupOpportunities.Read(Holding(), input, livelihood, paid).Count == 0,
            "A regional envelope is not open authority for another wallet.");
        quote.Values.Text["buyer"] = holder;
        wallet.WorkingCapital = 2;
        Check(WageGroupOpportunities.Read(Holding(), input, livelihood, paid).Count == 0,
            "A restricted loan is not group earnings or unrestricted food money.");
        wallet.WorkingCapital = 0;
        wallet.Silver = 0;
        Check(WageGroupOpportunities.Read(Holding(), input, livelihood, paid).Count == 0,
            "Seller or regional silver never increases this worker group's own budget.");

        wallet.Grain = 1;
        var use = WageFact("worker_food_use", "fixture/use", rid, month);
        use.Text["buyer"] = holder;
        use.Numbers["grain"] = 1;
        livelihood.Facts.Add(use);
        Check(WageGroupOpportunities.Read(Holding(), input, livelihood, paid).Single().Action == "use_wage_group_stock"
            && wallet.Grain == 1 && livelihood.Regions[rid].Consumed == 8, "Own grain is offered as a substitution.");
        var employer = WageFact("private_wage_offer", "fixture/employer", rid, month);
        employer.Text["employer"] = rid;
        employer.Text["group"] = WageLivelihoodRules.Group;
        employer.Numbers["hours"] = 3;
        employer.Numbers["unit_wage"] = 1;
        var work = WageFact("private_wage_labor_available", "fixture/willing", rid, month);
        work.Numbers["renewal_willing_lower_bound"] = 2;
        work.Refs.Add(paid.Basis);
        livelihood.Facts.Add(work);
        var workNotice = new Observation { Id = "fixture/accepted-work", Source = "region:" + rid,
            Recipient = "group:" + holder, Topic = employer.Topic, SourceMonth = 4, ReceivedMonth = 4, Status = "received" };
        workNotice.Values.Text["recipient"] = holder;
        workNotice.Values.Numbers["hours"] = 1;
        workNotice.Values.Numbers["unit_wage"] = 1;
        workNotice.Values.Numbers["valid_until"] = 5;
        workNotice.Values.Refs.Add(employer.Basis);
        Check(WageGroupOpportunities.Read(Holding(), input, livelihood, paid, employer).Count == 1,
            "A funded local employer plan alone provides no received work opportunity.");
        var options = WageGroupOpportunities.Read(Holding(), input, livelihood, paid, employer, workNotice);
        Check(options.Count == 2 && options.Single(o => o.Action == "renew_wage_group_work").Units == 1,
            "The worker can consider both scoped opportunities within the actual paid-presence and offered hours.");
        ++locals.MigrationOut;
        ++locals.Deaths;
        Check(Holding().PresentPaidWorkers == 0 && Holding().PresentPaidWorkersUpperBound == 2
            && Holding().PresenceUncertain && WageGroupOpportunities.Read(Holding(), input, livelihood, paid,
                employer, workNotice).Count == 0,
            "Unattributed exits remove the guarantee but could all have come from residents outside the paid group.");
        Check(Holding().PriorWorkThroughMonth == 5
            && WageGroupCustody.ReadHolding(rid, 6, locals, wallet).PriorWorkThroughMonth == 5,
            "An old settled pay cannot certify an extra period of actual work or renew on an unrelated arrival.");
        locals.People = 0;
        Check(Holding().PresentPaidWorkersUpperBound == 0 && !Holding().PresenceUncertain,
            "A confirmed empty locality sets both bounds to zero.");
    }

    private static void NativeWageReceipt()
    {
        var options = new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false };
        foreach (string key in new[] { "private_employment", "earned_livelihood" })
        {
            var option = new Record();
            option.Numbers["enabled"] = 1;
            options.Parameters.Add(key, option);
        }
        var world = Game.Open(options);
        world.AdvanceTo(240);
        var state = world.State;
        var paid = state.Batches.Values
            .Where(b => b.Month < state.Month && b.Facts.ContainsKey("settlement"))
            .SelectMany(b => b.Facts["settlement"])
            .FirstOrDefault(f => f.Topic == "private_wage_settled" && f.N("paid_silver") > 0);
        Check(paid != null, "1644/0 earned livelihood world must have an actual non-grain payroll receipt by M7");
        var following = state.Batches[(int)paid.N("as_of") + 1];
        string district = paid.Subject;
        var custody = WageGroupCustody.ReadHolding(district, following.Month, following.OpeningBalances[district],
            following.OpeningBalances[paid.S("recipient")]);
        var foodChoice = following.Facts.Values.SelectMany(x => x).Single(f => f.Subject == district && f.Topic == "worker_food_choice");
        Check(custody.PayBasis == paid.Basis && custody.Silver > 0 && custody.PaidHours == paid.N("worked_hours")
            && paid.N("output_units") > 0 && custody.PresentPaidWorkers == foodChoice.N("present_paid_workers_lower_bound")
            && custody.PresentPaidWorkersUpperBound == foodChoice.N("present_paid_workers_upper_bound")
            && custody.PriorWorkThroughMonth == foodChoice.N("prior_work_evidence_through_month"),
            "Native actual labor, settled wage and scoped food decision carry one accountable wallet and an exit bound");
        Console.WriteLine($"Native textile pay {paid.Basis} to {custody.Holder}: work {custody.PaidHours}, silver {custody.Silver}, next food {foodChoice.S("choice")}");
    }
}
