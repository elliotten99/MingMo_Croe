using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class SeriesChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (bool reverse in new[] { false, true })
        foreach (long cycle in new long[] { 4, 6 })
        {
            // The first two uses always fit. The shorter second cycle
            // collides on the next use at second six.
            var t = new TownOpening();
            var watch = new Background(1, "watch");
            watch.ExpectTime(0, 22);
            void Add(long id, string effect, long start, long life)
            {
                var op = Learn(watch, id, effect, 2, life, start, start + 3 * life);
                t.Define(op, 1);
                t.Put(id, 1, effect, 0);
                t.Track(new ConditionWindow(id, id, effect, 1, start, start + 3 * life));
            }
            if (reverse) Add(2, "dry", 4, cycle);
            Add(3, "warm", 2, 6);
            if (!reverse) Add(2, "dry", 4, cycle);
            t.Add(watch, "watch", 1);
            var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var audit = world.OpenTown(t);
            world.AdvanceToSecond(1);
            var first = audit.Proposals.First().Intent;
            if (cycle == 4)
            {
                check(first.Step == null && first.Reason == "no_joint_window",
                    "a later clash prevents either opening without a concession");
                continue;
            }
            world.AdvanceToSecond(22);
            check(first.Step?.Id == 3 && audit.Receipts.OrderBy(r => r.From).Select(r => r.From)
                .SequenceEqual(new long[] { 0, 2, 6, 8, 12, 14 }) &&
                audit.Worked(1) == 12 && audit.ClosedConditions.Count == 2 &&
                audit.ClosedConditions.All(c => !c.Lost),
                "both watches are renewed on the same clock, including adjacent uses");
        }

        // Of the second watch's starts 2..6 only 5 avoids every later
        // collision. Either outer start fits on its own.
        foreach (var (from, until) in new[] { (3, 18), (7, 22), (7, 18) })
        {
            var watch = new Background(1, "watch");
            watch.ExpectTime(0, 25);
            Learn(watch, 3, "warm", 1, 4, 1, 25);
            Learn(watch, 2, "dry", 1, 5, from, until);
            var first = new Resident(watch).Consider(0, 1);
            check(until - from < 15 ? first.Step?.Id == 3 && first.Opportunities.Any(w =>
                w.First == 2 && w.Earliest == 2 && w.Latest == 6) :
                first.Step == null && first.Reason == "no_joint_window",
                "a feasible interior phase protects both watches");
        }

        const long end = long.MaxValue;
        foreach (long cycle in new long[] { 3, 4 })
        {
            var watch = new Background(1, "watch");
            watch.ExpectTime(0, end);
            Learn(watch, 3, "warm", 1, 4, 1, end - 2);
            Learn(watch, 2, "dry", 1, cycle, 2, 2 + ((end - 2) / cycle) * cycle);
            var first = new Resident(watch).Consider(0, 1);
            check(cycle == 4 ? first.Step?.Id == 3 : first.Step == null && first.Reason == "no_joint_window",
                "alternating and colliding series stay distinguishable near the clock limit");
        }

        // Only the very last permitted first start places the second use
        // after the uninterrupted run of short actions.
        {
            const long period = end / 2;
            var watch = new Background(1, "watch");
            watch.ExpectTime(0, end);
            Learn(watch, 3, "warm", 1, period, period, end);
            Learn(watch, 2, "dry", 1, 1, period + 1, end - 1);
            var resident = new Resident(watch);
            var first = resident.Consider(0, 1);
            check(first.Step == null && first.ReconsiderAt == period - 1 &&
                resident.Consider(period - 1, 1).Step?.Id == 3,
                "a future joint opening inside a broad range can require waiting");
        }
    }

    static Operation Learn(Background person, long id, string effect, long seconds, long life,
        long from, long until)
    {
        person.Care(effect);
        person.Experienced(effect, effect, 1);
        person.AssociateTime(effect, id, "begin", "end");
        person.Remember(id, "begin", from);
        person.Remember(id, "end", until);
        person.Remember(id, effect, 0);
        var op = new Operation(id, effect, seconds).Change(id, effect, 1).Lasts(id, effect, life);
        person.Learned(op);
        return op;
    }
}
