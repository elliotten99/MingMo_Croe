using System;
using MingMo.Core.People.Living;

static class BodyChecks
{
    public static void Run(Action<bool, string> check)
    {
        var initial = new Body(8, 10, 5, 2, 10, 2, 1, 1);
        check(initial.Boundary(true) == 11 && initial.Boundary(false) == 31,
            "Labor and rest have distinct positive costs");
        var atFloor = initial.Elapse(10, true);
        check(atFloor.Reserve == 5 && atFloor.Fraction == 0 && atFloor.CanWork &&
            atFloor.Boundary(true) == 1, "Floor equality remains workable");
        var spent = initial.Elapse(long.MaxValue, true);
        var split = initial.Elapse(4, true).Elapse(7, true);
        check(spent.Reserve == 4 && spent.Fraction == 7 && spent.CanSpeak && !spent.CanWork &&
            split.Reserve == spent.Reserve && split.Fraction == spent.Fraction && initial.Reserve == 8,
            "Whole and split elapsed time stop at the same first boundary");
        bool refused = false;
        try { spent.Elapse(1, true); }
        catch (InvalidOperationException) { refused = true; }
        check(refused && !spent.Boundary(true).HasValue, "No heavy work below its floor");
        var rested = spent.Elapse(2, false);
        check(rested.Reserve == 4 && rested.Fraction == 5 && !rested.Drink(0).CanWork,
            "Waiting and an empty delivery cannot supply a drink");
        var recovered = rested.Drink(1);
        check(recovered.CanWork && recovered.Fraction == 5 && recovered.Drink(long.MaxValue).Reserve == 10,
            "Intake retains the fractional balance and respects capacity");
        var silent = spent.Elapse(100, false);
        check(!silent.CanSpeak && silent.Alive && silent.Boundary(false) == 19,
            "Loss of speech precedes depletion");
        var faint = silent.Elapse(18, false);
        check(faint.Alive && faint.Reserve == 0 && faint.Fraction == 1, "Fractional reserve still counts");
        var dead = faint.Elapse(1, false);
        check(!dead.Alive && !dead.Boundary(false).HasValue && !dead.Drink(10).Alive,
            "Zero is terminal");
        bool overflow = false;
        try { new Body(1, long.MaxValue, 2, 1, 2, 2, 1, 1); }
        catch (OverflowException) { overflow = true; }
        check(overflow, "Unrepresentable scaled quantities are rejected");
    }
}
