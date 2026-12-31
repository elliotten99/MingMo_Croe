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
        // A full cup can provide the first pour. An empty tray can receive
        // the first batch. Both need a reset before the second use.
        foreach (bool reverse in new[] { false, true })
        foreach (bool full in new[] { false, true })
        foreach (long direction in new long[] { -1, 1 })
        {
            var mind = Start(full ? 0 : 2, full ? 2 : 0);
            long ready = direction < 0 ? 1 : 0;
            mind.See(20, "contents", ready);
            mind.See(21, "available", 1);
            var use = new Operation(43, "transfer", 2).Require(20, "contents", ready, ready)
                .Change(20, "contents", direction).Change(10, "water", full ? -1 : 1);
            var reset = new Operation(44, "reset", 1).Require(20, "contents", 1 - ready, 1 - ready)
                .Change(20, "contents", -direction).UseOnce(21, "available");
            mind.Learn(reverse ? reset : use);
            mind.Learn(reverse ? use : reset);
            check(None(mind, 4), "the intervening reset needs a real second");
            check(Has(mind, 5, 43, 44, 43), "restore a currently satisfied condition between uses");
            mind.See(21, "available", 0);
            check(None(mind, long.MaxValue), "the reset must be physically available");
            mind.Hide(21, "available");
            check(None(mind, 5), "an unseen reset is not available by default");
        }
        {
            var mind = Start(3);
            mind.See(20, "contents", 2);
            mind.Learn(new Operation(45, "pour", 2).Require(20, "contents", 1, 2)
                .Change(20, "contents", -1).Change(10, "water", 1));
            mind.Learn(new Operation(46, "fill", 1).Require(20, "contents", 0, 0)
                .Change(20, "contents", 2));
            check(None(mind, 6), "enough for the next pour is not enough for three");
            check(Has(mind, 7, 45, 45, 46, 45), "empty the two measures before refilling");
        }
        {
            var mind = Start(4);
            mind.See(20, "contents", 4);
            mind.Learn(new Operation(47, "filter", 2).Require(20, "contents", 2, 4)
                .Change(20, "contents", -2).Change(10, "water", 1));
            mind.Learn(new Operation(48, "refill", 1).Require(20, "contents", 0, 1)
                .Change(20, "contents", 3));
            check(None(mind, 9), "the three-measure refill has to happen twice");
            check(Has(mind, 10, 47, 47, 48, 47, 48, 47),
                "a later refill may follow a different remainder from the first");
        }
        {
            var mind = Start(2);
            mind.See(20, "contents", 0);
            mind.Learn(new Operation(71, "pour", 1).Require(20, "contents", 1, 2)
                .Change(20, "contents", -1).Change(10, "water", 1));
            mind.Learn(new Operation(72, "draw and fill", 1).Require(20, "contents", 0, 0)
                .Change(20, "contents", 2).Change(10, "water", 1));
            mind.Learn(new Operation(73, "fill", 1).Require(20, "contents", 0, 1)
                .Change(20, "contents", 1));
            mind.Learn(new Operation(74, "empty", 1).Require(20, "contents", 1, 2)
                .Change(20, "contents", -1));
            check(!Has(mind, 5, 73, 73, 74, 71, 72), "an extra fill and drain add nothing to the route");
            check(Has(mind, 3, 73, 71, 72) && Has(mind, 2, 72, 71),
                "different useful routes survive even when one takes longer");
        }
        foreach (bool reverse in new[] { false, true })
        {
            var mind = Start(1);
            mind.See(20, "stock", 2);
            mind.See(20, "reserve", 1);
            mind.See(21, "rinsed", 0);
            mind.See(22, "rinsed", 0);
            var rinseCup = new Operation(81, "rinse cup", 1).Change(20, "stock", -1).Change(21, "rinsed", 1);
            var rinseStrainer = new Operation(82, "rinse strainer", 1).Change(20, "stock", -1).Change(22, "rinsed", 1);
            var refill = new Operation(83, "refill", 1).Require(20, "stock", 0, 0)
                .Change(20, "stock", 1).UseOnce(20, "reserve");
            var strain = new Operation(84, "strain", 1).Require(21, "rinsed", 1).Require(22, "rinsed", 1)
                .Change(20, "stock", -1).Change(10, "water", 1);
            var skills = new[] { rinseCup, rinseStrainer, refill, strain };
            foreach (var op in reverse ? skills.Reverse() : skills) mind.Learn(op);
            check(Has(mind, 4, 81, 82, 83, 84) && Has(mind, 4, 82, 81, 83, 84),
                "both rinses draw on the water needed for straining");
            check(None(mind, 3), "the two rinses and straining leave no time to refill");
            mind.See(20, "reserve", 0);
            check(None(mind, 5), "time cannot compensate for the missing reserve");
            mind.See(20, "stock", 3);
            check(Has(mind, 3, 82, 81, 84), "three measures need no refill");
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
