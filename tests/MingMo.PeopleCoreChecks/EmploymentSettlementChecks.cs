using System.Reflection;
using MingMo.Core;
using MingMo.Core.People.Livelihood;

internal static class EmploymentSettlementChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("employment-settle " + reason);
    }

    private static void Reject<T>(Action action, string reason) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("employment-settle accepted " + reason);
    }

    private static Fact Work(string basis, string mode, long hours, long fiber, long output) =>
        new Fact { Topic = "employment_work", Subject = "town", Basis = basis,
            Text = { ["employer"] = "town", ["recipient"] = "house", ["pay_basis"] = mode },
            Numbers = { ["worked_hours"] = hours, ["fiber_used"] = fiber, ["output_units"] = output, ["unit_wage"] = 1 } };

    private static void Balance(Record row, long paid, long locked, long unexpired, long released, long debt)
    {
        Check(row.N("settled_silver") == paid && row.N("locked_silver") == locked &&
            row.N("unexpired_silver") == unexpired && row.N("total_released_silver") == released &&
            row.N("reserved_silver") == paid + locked + unexpired + released,
            $"reserve must equal {paid}+{locked}+{unexpired}+{released}");
        Check(row.N("arrears_silver") == debt && row.N("due_silver") == paid + debt,
            $"expected {paid} settled plus {debt} owed");
    }

    public static void Run()
    {
        foreach (var mode in new[] { "time", "piece" })
        {
            var work = Work("interruption", mode, 4, 3, 2);
            var row = EmploymentSettlement.Calculate(work, 6, 6, true);
            long expected = mode == "time" ? 4 : 2;
            Check(row.N("worked_hours") == 4 && row.N("fiber_used") == 3 && row.N("output_units") == 2 &&
                row.N("waste_units") == 1 && row.N("paid_silver") == expected, mode + " waste or interrupted hours");
            Balance(row, expected, 0, 0, 6 - expected, 0);
        }

        // Invoke the sole writer on an isolated draft, never on a live World.
        var post = typeof(World).GetMethod("PostInstallment", BindingFlags.NonPublic | BindingFlags.Static)
            .CreateDelegate<Func<WorldState, Fact, int, int, long, long, bool, Fact>>();
        var draft = new WorldState();
        var employer = draft.Accounts["town"] = new Account { Id = "town", Location = "town", Silver = 6 };
        var household = draft.Accounts["house"] = new Account { Id = "house", Location = "town" };
        var earned = Work("agreement/1", "time", 3, 3, 3);
        employer.Silver -= 6;
        var first = post(draft, earned, 1, 330, 6, 2, false);
        Balance(first, 2, 1, 3, 0, 1);
        Check(first.N("paid_silver") == 2 && first.N("received_silver") == 2 && household.Silver == 2 &&
            employer.Silver == 0 && employer.N("employment_locked_silver") == 4, "first payment");
        var cancel = post(draft, earned, 2, 331, 6, 0, true);
        Balance(cancel, 2, 1, 0, 3, 1);
        Check(cancel.N("released_silver") == 3 && employer.Silver == 3 &&
            employer.N("employment_locked_silver") == 1, "cancellation released earned cash");
        Check(post(draft, earned, 1, 330, 6, 2, false) == null, "duplicate first payment");
        Reject<InvalidOperationException>(() => post(draft, earned, 1, 330, 6, 3, false), "changed payment");
        Reject<InvalidOperationException>(() => post(draft, earned, 4, 332, 6, 1, true), "skipped installment");
        Reject<InvalidOperationException>(() => post(draft, earned, 3, 330, 6, 1, true), "backdated payment");
        household.Silver = long.MaxValue;
        Reject<OverflowException>(() => post(draft, earned, 3, 332, 6, 1, true), "overflowing credit");
        household.Silver = 2;
        var final = post(draft, earned, 3, 332, 6, 1, true);
        Balance(final, 3, 0, 0, 3, 0);
        Check(final.N("paid_silver") == 1 && household.Silver == 3 && employer.Silver == 3 &&
            employer.N("employment_locked_silver") == 0, "arrears payment or conservation");
        var unsecured = Work("agreement/2", "time", 3, 3, 3);
        var shortfall = post(draft, unsecured, 1, 333, 0, 3, true);
        Balance(shortfall, 0, 0, 0, 0, 3);
        Check(employer.Silver == 3 && household.Silver == 3 && employer.N("employment_locked_silver") == 0,
            "unsecured obligation consumed unrelated cash");
        var repay = typeof(World).GetMethod("PostArrears", BindingFlags.NonPublic | BindingFlags.Static)
            .CreateDelegate<Func<WorldState, Fact, int, int, long, long, string, Fact>>();
        const string source = "commercial_proceeds/second-sale";
        employer.Numbers[source] = 3;
        employer.WorkingCapital = 1;
        var later = repay(draft, unsecured, 2, 334, 0, 3, source);
        Check(later.N("paid_from_reserve") == 0 && later.N("new_funding_used") == 2 &&
            later.N("arrears_silver") == 1 && employer.Silver == 1 && employer.N(source) == 1 &&
            household.Silver == 5, "repayment breached protected cash");
        employer.WorkingCapital = 0;
        Check(repay(draft, unsecured, 2, 334, 0, 3, source) == null, "repayment used changed balance on replay");
        var cleared = repay(draft, unsecured, 3, 335, 0, 3, source);
        Check(cleared.N("paid_from_reserve") == 0 && cleared.N("settled_silver") == 3 &&
            cleared.N("arrears_silver") == 0 && employer.Silver == 0 && employer.N(source) == 0 &&
            household.Silver == 6, "supplementary repayment exceeded remaining debt");
        Reject<InvalidOperationException>(() => EmploymentSettlement.Calculate(Work("bad", "piece", 2, 1, 2), 6, 6, true), "excess output");
        var overflow = Work("bad", "time", 2, 2, 1);
        overflow.Numbers["unit_wage"] = long.MaxValue;
        Reject<OverflowException>(() => EmploymentSettlement.Calculate(overflow, 6, 6, true), "wage overflow");
        Console.WriteLine("PASS employment-settle cases=8 time=4 piece=2 cancel=2+1+0+3 final=3+0+0+3 replay=once unsecured=3 repaid=2+1 invalid=rejected");
    }
}
