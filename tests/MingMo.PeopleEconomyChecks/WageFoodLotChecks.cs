using System;
using System.Collections.Generic;
using MingMo.Core;
using MingMo.Core.People.Livelihood;

internal static class WageFoodLotChecks
{
    private const string Region = "jianghuai";
    private const string Holder = "wage:jianghuai:textile_workers";
    private const string PayBasis = "private-work/jianghuai/7/cotton_spinning";
    private const string PurchaseBasis = "group-purchase/jianghuai/10";

    private static (WorldState State, Account Region, Account Workers, Fact Pay, Fact Purchase) Fixture()
    {
        var region = new Account { Id = Region };
        var opening = new Account { Id = Holder, Location = Region };
        opening.Text["last_wage_basis"] = PayBasis;
        opening.Numbers["last_wage_month"] = 7;
        opening.Numbers["last_wage_hours"] = 1;
        opening.Numbers["last_wage_deaths"] = 3;
        opening.Numbers["last_wage_migration_out"] = 2;
        var workers = new Account { Id = Holder, Location = Region, Grain = 1 };
        workers.Text["last_wage_basis"] = "private-work/jianghuai/11/cotton_spinning";
        workers.Numbers["last_wage_month"] = 11;
        workers.Text["worker_owned_food_basis"] = PurchaseBasis;
        workers.Text["worker_owned_food_pay_basis"] = PayBasis;
        workers.Numbers["worker_owned_food_day"] = 300;
        workers.Numbers["worker_owned_food_pay_present"] = 1;
        workers.Numbers["worker_owned_food_pay_exits"] = 2;
        workers.Numbers["worker_owned_food_pay_deaths"] = 3;

        var pay = new Fact { Topic = "private_wage_settled", Subject = Region, Basis = PayBasis };
        pay.Text["recipient"] = Holder;
        pay.Text["worker_group"] = WageLivelihoodRules.Group;
        pay.Text["task"] = WageLivelihoodRules.Task;
        pay.Numbers["as_of"] = 7;
        foreach (string quantity in new[] { "worked_hours", "paid_silver", "fiber_used", "output_units" })
            pay.Numbers[quantity] = 1;
        pay.Numbers["resident_migration_out_at_pay"] = 2;
        pay.Numbers["resident_deaths_at_pay"] = 3;
        var purchase = new Fact { Topic = "worker_food_purchased", Subject = Region, Basis = PurchaseBasis };
        purchase.Text["buyer"] = Holder;
        purchase.Text["seller"] = Region;
        purchase.Refs.Add(PayBasis);
        purchase.Numbers["as_of"] = 10;
        purchase.Numbers["grain"] = 1;
        purchase.Numbers["silver"] = 1;
        purchase.Numbers["unit_price"] = 1;

        var state = new WorldState { Day = 338, Month = 11 };
        state.Accounts.Add(region.Id, region);
        state.Accounts.Add(workers.Id, workers);
        state.Batches[7] = new Batch { Month = 7, CutoffExclusive = 210 };
        state.Batches[7].Facts["settlement"] = new List<Fact> { pay };
        state.Batches[10] = new Batch { Month = 10, CutoffExclusive = 300 };
        state.Batches[10].Facts["settlement"] = new List<Fact> { purchase };
        state.Batches[10].OpeningBalances[Holder] = opening;
        return (state, region, workers, pay, purchase);
    }

    public static void Run()
    {
        var source = Fixture();
        void Check(bool expected, string reason)
        {
            if (WageFoodLot.IsBackedByClosedPay(source.State, source.Region, source.Workers, source.State.Day + 1) != expected)
                throw new InvalidOperationException(reason);
            Console.WriteLine("PASS " + reason);
        }

        Check(true, "Retained grain follows original pay after a newer wage.");
        Check(true, "A repeat read leaves the same physical lot and balances.");
        source.Workers.Grain = 0;
        Check(false, "A genuine wage does not create a food holding.");
        source = Fixture();
        source.State.Day = 299;
        Check(false, "Current-day unclosed buying provides no earlier custody.");
        source.State.Day = 300;
        Check(true, "First day after actual purchase closure can read the lot.");
        source = Fixture();
        source.Purchase.Text["buyer"] = "group:arrival/other";
        Check(false, "An unrelated arrival group cannot claim the bought grain.");
        source = Fixture();
        source.Pay.Text["recipient"] = "wage:other:textile_workers";
        Check(false, "A purchase cannot rely on payment to a different holder.");
        source = Fixture();
        source.Purchase.Refs.Clear();
        Check(false, "Ownership metadata cannot replace the original purchase-to-pay reference.");
        source = Fixture();
        source.Pay.Topic = "private_wage_reserved";
        Check(false, "Reserved but unpaid work cannot support the lot.");
        source = Fixture();
        source.State.Batches.Remove(7);
        Check(false, "A purchase does not replace a missing original wage settlement.");
        source = Fixture();
        source.Workers.Numbers["worker_owned_food_pay_exits"] = 1;
        Check(false, "The custody reader rejects an altered frozen exit counter.");
        source = Fixture();
        source.Workers.Grain = 2;
        Check(false, "The old purchase cannot support extra food in the current wallet.");
        source = Fixture();
        source.State.Batches[10].Facts["settlement"].Add(source.Purchase);
        Check(false, "Duplicate purchase journal entries cannot certify custody.");
        Console.WriteLine("13 wage-food custody checks passed (domain fixtures, no World advancement).");
    }
}
