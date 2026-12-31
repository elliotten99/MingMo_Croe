using System;
using System.Linq;
using MingMo.People.Agency.Living;

static class ProvisionChecks
{
    public static void Run(Action<bool, string> check)
    {
        var p = new Provision(7, 3, "grain", 8, 2);
        for (int day = 1; day <= 5; day++) p.Need(day, day * 100, 2);
        p.Claim(10, 5);
        var baseline = p.Forecast(0);
        check(baseline.Stock == 8 && baseline.FirstGap.At == 400 &&
            baseline.RequiredNow == 10 && baseline.Prefixes.Last().Low == -2,
            "Unpaid claims cannot feed the household or release seed");
        check(!p.Expect("sale", 99, 0, 8, 3, 200, 6, 6) &&
            !p.Expect("sale", 99, 0, 7, 4, 200, 6, 6), "Another share or place is unavailable");
        p.Expect("sale", 99, 0, 7, 3, 200, 2, 3);
        p.Expect("hire", 99, 0, 7, 3, 200, 1, 1);
        check(!p.Expect("sale", 99, 0, 7, 3, 201, 2, 3) &&
            p.Forecast(0, "sale").FirstGap.At == 500 &&
            p.Forecast(0, "hire").FirstGap.At == 400 && p.Forecast(0).Stock == 8,
            "Selling or hiring out the same tool are separate possibilities");
        p.Expect("repayment", 11, 10, 7, 3, 290, 2, 5);
        var predicted = p.Forecast(0, "repayment");
        check(predicted.FirstGap.At == 500 && predicted.FirstGap.Low == 0 &&
            predicted.FirstGap.High == 3 && predicted.RequiredNow == 10 && p.Due(10) == 5,
            "Estimate interval remains distinct from actual receipt");
        check(!p.Receive(11, 10, 8, 3, 290, 2) && !p.Receive(11, 10, 7, 2, 290, 2),
            "Remote or other person's receipt cannot settle this account");
        check(p.Use(1, 1, 100, 2) && p.Use(2, 2, 200, 2) &&
            p.Receive(11, 10, 7, 3, 290, 2) && !p.Receive(11, 10, 7, 3, 290, 2) &&
            p.Due(10) == 3 && p.Forecast(289).Stock == 4, "Partial receipt once and only when seen");
        var third = p.Forecast(290, "repayment");
        check(third.Stock == 6 && third.FirstGap.At == 500 && third.RequiredNow == 8 &&
            third.FirstGap.Low == third.FirstGap.High, "Two arrived and three remain outstanding");
        p.Expect("late", 12, 10, 7, 3, 501, 3, 3);
        check(p.Forecast(290, "late").FirstGap.At == 500, "Tomorrow cannot cure an earlier shortfall");
        p.Expect("split", 13, 10, 7, 3, 400, 1, 3);
        p.Expect("split", 14, 10, 7, 3, 500, 2, 3);
        var split = p.Forecast(290, "split");
        check(split.FirstGap == null && split.Prefixes.Last().Low == 3 &&
            split.Prefixes.Last().High == 3 && p.Due(10) == 3, "Bounds capped by unpaid remainder");
        var copy = p.Copy();
        check(copy.Receive(13, 10, 7, 3, 400, 3) && copy.Due(10) == 0 && p.Due(10) == 3 &&
            !copy.Use(7, 0, 90, 8), "Private forecasts and no retroactive overspend");
        var expired = p.Forecast(500);
        check(expired.Stock == 6 && expired.FirstGap.At == 500 && expired.RequiredNow == 8,
            "Need time alone does not prove consumption");
    }
}
