using System;
using System.Linq;
using MingMo.People.Agency.Living;

static class SearchChecks
{
    static Methods Start(long target, long actual = 0)
    {
        var mind = new Methods();
        mind.Value("store");
        mind.Experience("store", "water", target);
        mind.See(10, "water", actual);
        return mind;
    }

    static bool Has(Methods mind, long seconds, params long[] steps) =>
        mind.Plans(mind.Concerns().Single(), seconds).Any(r => r.Seconds == seconds &&
            r.Steps.Select(o => o.Id).SequenceEqual(steps));

    static bool None(Methods mind, long seconds) =>
        mind.Plans(mind.Concerns().Single(), seconds).Count == 0;

    public static void Run(Action<bool, string> check)
    {
        {
            var mind = Start(3);
            mind.Learn(new Operation(11, "draw", 2).Change(10, "water", 1));
            check(None(mind, 5), "a third draw needs another second");
            check(Has(mind, 6, 11, 11, 11), "three draws reuse a single learned operation");
            check(Has(mind, 6, 11, 11, 11), "planning alone does not fill the tank");
            mind.See(10, "water", 1);
            check(Has(mind, 4, 11, 11), "freshly observed water reduces the remaining work");
            mind.Forget(11);
            check(None(mind, 6), "forgetting one operation removes every use of it");
        }
        {
            var mind = Start(3);
            mind.Learn(new Operation(21, "pour pair", 1).Change(10, "water", 2));
            check(None(mind, 4), "four units cannot stand in for exactly three");
            mind.See(10, "water", 1);
            check(Has(mind, 1, 21), "a pair is useful when the tank already holds one");
        }
        {
            var mind = Start(1, 3);
            mind.Learn(new Operation(23, "drain", 2).Change(10, "water", -1));
            check(Has(mind, 4, 23, 23), "the same drain can lower the level twice");
        }
        {
            var mind = Start(2);
            mind.Learn(new Operation(31, "empty flask", 2).Require(20, "unused", 1, 1)
                .Change(20, "unused", -1).Change(10, "water", 1));
            mind.See(20, "unused", 1);
            check(None(mind, 4), "the same sealed flask cannot be opened twice");
            mind.See(10, "water", 1);
            check(Has(mind, 2, 31), "one unused flask can finish the job");
            mind.See(20, "unused", 0);
            check(None(mind, 2), "an opened flask is no longer available");
        }
        foreach (bool reverse in new[] { false, true })
        {
            var mind = Start(2);
            var fill = new Operation(41, "fill cup", 2).Require(20, "full", 0, 0)
                .Change(20, "full", 1).Change(21, "stock", -1);
            var pour = new Operation(42, "pour cup", 1).Require(20, "full", 1, 1)
                .Change(20, "full", -1).Change(10, "water", 1);
            mind.Learn(reverse ? pour : fill);
            mind.Learn(reverse ? fill : pour);
            mind.See(20, "full", 0);
            mind.See(21, "stock", 1);
            check(None(mind, 6), "the second cup cannot spend the first cup's stock");
            mind.See(21, "stock", 2);
            check(None(mind, 5), "both fills and both pours take six seconds");
            check(Has(mind, 6, 41, 42, 41, 42), "refill after pouring even when the cup looks empty again");
            mind.Hide(21, "stock");
            check(None(mind, 6), "a hidden supply cannot support a new route");
        }
        {
            var mind = Start(1);
            mind.See(20, "open", 0);
            mind.See(21, "prepared", 0);
            mind.Learn(new Operation(51, "unlock", 2).Require(20, "open", 0, 0).Change(20, "open", 1));
            mind.Learn(new Operation(52, "prime", 1).Require(20, "open", 1).Change(21, "prepared", 1));
            mind.Learn(new Operation(53, "draw", 3).Require(21, "prepared", 2).Change(10, "water", 1));
            check(None(mind, 6), "two preparations before drawing still cost time");
            check(Has(mind, 7, 51, 52, 52, 53), "repeat a preparation without changing the goal quantity yet");
        }
        {
            var mind = Start(1);
            mind.See(20, "open", 0);
            mind.Learn(new Operation(61, "open", 1).Require(20, "open", 0, 0).Change(20, "open", 1));
            mind.Learn(new Operation(62, "shut", 1).Require(20, "open", 1, 1).Change(20, "open", -1));
            mind.Learn(new Operation(63, "draw", 1).Require(20, "open", 2).Change(10, "water", 1));
            check(None(mind, 1_000_000_000), "cycling through the same two states never enables drawing");
        }
    }
}
