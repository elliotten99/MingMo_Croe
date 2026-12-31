using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class ScheduleChecks
{
    const long Day = World.SecondsPerDay;
    static World Open() => Game.OpenWorld(new WorldOptions { StartYear = 1627 });

    public static void Run(Action<bool, string> check)
    {
        Crossing(check);
        Ward(check);
        Workshop(check);
        TwoConcerns(check);
    }

    // Nothing in the crossing notice says who should light which lamp, or
    // which action to use. The outcome tracker is never given to the keeper.
    static void Crossing(Action<bool, string> check)
    {
        foreach (bool wind in new[] { false, true })
        foreach (bool noticed in new[] { false, true })
        {
            var t = new TownOpening();
            var keeper = new Background(7, "keeper");
            keeper.Care("safe crossing");
            keeper.Experienced("safe crossing", "lit", 1);
            keeper.AssociateTime("safe crossing", 11, "first", "last");
            keeper.ExpectTime(0, 30);
            var light = new Operation(21, "light", 3).Require(10, "lit", 0, 0)
                .Change(10, "lit", 1).Lasts(10, "lit", 6).Change(10, "tapers", -1);
            keeper.Learned(light);
            t.Define(light, 1);
            t.Add(keeper, "keeper", 1);
            t.Put(10, 1, "lit", 0);
            t.Put(10, 1, "tapers", 2);
            t.Put(11, 1, "first", 9);
            t.Put(11, 1, "last", 15);
            t.Look(0, 7, 10);
            t.Look(0, 7, 11);
            if (wind) t.Change(10, 10, "lit", 0);
            if (noticed) t.Look(10, 7, 10);
            t.Track(new ConditionWindow(31, 10, "lit", 1, 9, 15));
            t.Track(new ConditionWindow(32, 10, "lit", 1, 14, 14));
            var world = Open();
            var a = world.OpenTown(t);
            world.AdvanceToSecond(6);
            var first = a.Proposals.Single().Intent;
            check(first.Step == null && first.ReconsiderAt == 6 && a.Worked(7) == 0,
                "finishing early would leave the last crossing unlit");
            world.AdvanceToSecond(9);
            check(a.Receipts.Single().From == 6 && a.Quantity(10, "lit") == 1 &&
                a.Proposals.Last().Intent.ExpectedFinish == 9, "estimate led to a real lighting");
            world.AdvanceToSecond(15);
            var period = a.ClosedConditions.Single(r => r.Id == 31);
            var point = a.ClosedConditions.Single(r => r.Id == 32);
            check(period.Lost == wind && period.FirstUnmetAt == (wind ? 10L : (long?)null) &&
                point.Lost == (wind && !noticed), "relighting cannot repair the missing interval");
            bool repaired = wind && noticed;
            check(a.Worked(7) == (repaired ? 6 : 3) && a.Quantity(10, "tapers") == (repaired ? 0 : 1) &&
                a.Proposals.Any(p => p.Intent.Restoring) == repaired, "only a noticed outage triggers more work");
            check(a.Quantity(10, "lit") == (repaired ? 1 : 0),
                "an earlier expiry cannot undo its replacement");
            if (repaired)
                Console.WriteLine($"crossing firstGap={period.FirstUnmetAt} pointMet={!point.Lost} work={a.Worked(7)}");
        }
    }

    // The same attendant sees the changed visiting hours only on walking
    // over to read the board. The insulated vessel needs an actual lid.
    static void Ward(Action<bool, string> check)
    {
        foreach (bool read in new[] { false, true })
        foreach (bool reverse in new[] { false, true })
        {
            var t = new TownOpening();
            var nurse = new Background(1, "attendant");
            nurse.Care("warmth");
            nurse.Experienced("warmth", "warm", 1);
            nurse.AssociateTime("warmth", 10, "arrival", "departure");
            nurse.ExpectTime(0, Day + 60);
            var pan = new Operation(41, "heat", 4).Change(11, "warm", 1).Lasts(11, "warm", 6);
            var pot = new Operation(42, "cover", 5).Require(12, "lid", 1)
                .Change(11, "warm", 1).Lasts(11, "warm", 14);
            foreach (var op in reverse ? new[] { pan, pot } : new[] { pot, pan })
            {
                t.Define(op, 1);
                nurse.Learned(op);
            }
            t.Add(nurse, "attendant", 1);
            t.Put(10, 1, "arrival", Day + 20);
            t.Put(10, 1, "departure", Day + 26);
            t.Put(11, 1, "warm", 0);
            t.Put(12, 1, "lid", 0);
            foreach (long item in new long[] { 10, 11, 12 }) t.Look(0, 1, item);
            t.Change(Day + 1, 10, "departure", Day + 30);
            t.Change(Day + 1, 12, "lid", 1);
            if (read)
            {
                t.Look(Day + 1, 1, 10);
                t.Look(Day + 1, 1, 12);
            }
            t.Track(new ConditionWindow(1, 11, "warm", 1, Day + 20, Day + 30));
            var world = Open();
            var log = world.OpenTown(t);
            world.AdvanceToSecond(Day);
            check(log.Proposals.Single().Intent.ReconsiderAt == Day + 16 &&
                log.Worked(1) == 0, "tomorrow's use does not consume today's material");
            world.AdvanceWithReceipts(Day + 31);
            var done = log.Receipts.Single();
            check(done.From == Day + (read ? 11 : 16) && done.Operation == (read ? 42 : 41) &&
                log.Worked(1) == (read ? 5 : 4), "only new personal evidence changes the method after midnight");
            check(log.ClosedConditions.Single().FirstUnmetAt == (read ? (long?)null : Day + 26),
                "the unseen extension is still real");
        }
    }

    static void Workshop(Action<bool, string> check)
    {
        foreach (bool granted in new[] { true, false })
        {
            var t = new TownOpening();
            var painter = new Background(1, "painter");
            painter.Care("contrast");
            painter.Experienced("contrast", "visible", 1);
            painter.AssociateTime("contrast", 10, "viewing");
            painter.ExpectTime(0, 30);
            var mix = new Operation(1, "grind", 5).Change(11, "ground", 1).Change(11, "pigment", -1);
            var mark = new Operation(2, "mark", 3).Require(11, "ground", 1)
                .Change(11, "visible", 1).Lasts(11, "visible", 3);
            painter.Learned(mark);
            painter.Learned(mix);
            t.Define(mix, 1);
            t.Define(mark, 1, Authority.Issue);
            t.Add(painter, "painter", 1);
            t.Put(10, 1, "viewing", 20);
            t.Put(11, 1, "ground", 0);
            t.Put(11, 1, "visible", 0);
            t.Put(11, 1, "pigment", 1);
            t.Look(0, 1, 10);
            t.Look(0, 1, 11);
            t.Occupy(1, 6, 14, true);
            t.Allow(1, 2, 0, granted ? 19 : 18);
            t.Track(new ConditionWindow(31, 11, "visible", 1, 20, 20));
            var world = Open();
            var a = world.OpenTown(t);
            world.AdvanceToSecond(14);
            check(a.Receipts.Single().Until == 5 && a.Quantity(11, "ground") == 1 &&
                a.Quantity(11, "pigment") == 0, "prepare before the known occupation and keep the result");
            world.AdvanceToSecond(20);
            var markReceipt = a.Receipts.Single(r => r.Operation == 2);
            check(markReceipt.From == 15 && markReceipt.Until == 18 && a.Worked(1) == 8 &&
                markReceipt.Outcome == (granted ? Result.Done : Result.Ineffective) &&
                a.ClosedConditions.Single().Lost != granted, "the actual right is not a personal forecast");
        }
    }

    static void TwoConcerns(Action<bool, string> check)
    {
        foreach (long seconds in new long[] { 8, 9 })
        {
            var t = new TownOpening();
            var w = new Background(1, "watch");
            w.Care("signal");
            w.Care("access");
            w.Experienced("signal", "ringing", 1);
            w.Experienced("access", "open", 1);
            w.AssociateTime("signal", 10, "meeting");
            w.ExpectTime(0, 22);
            var bell = new Operation(1, "strike", 2).Change(11, "ringing", 1).Lasts(11, "ringing", 1);
            var gate = new Operation(2, "raise", seconds).Change(12, "open", 1);
            w.Learned(gate);
            w.Learned(bell);
            t.Define(bell, 1);
            t.Define(gate, 1);
            t.Add(w, "watch", 1);
            t.Put(10, 1, "meeting", 10);
            t.Put(11, 1, "ringing", 0);
            t.Put(12, 1, "open", 0);
            foreach (long id in new long[] { 10, 11, 12 }) t.Look(0, 1, id);
            t.Track(new ConditionWindow(1, 11, "ringing", 1, 10, 10));
            var clock = Open();
            var log = clock.OpenTown(t);
            clock.AdvanceToSecond(22);
            check(log.Receipts.Single(r => r.Operation == 1).From == 8 && !log.ClosedConditions.Single().Lost &&
                log.Receipts.Single(r => r.Operation == 2).From == (seconds == 8 ? 0 : 10) &&
                log.Worked(1) == seconds + 2, "work now only when it leaves the timed signal possible");
        }
    }
}
