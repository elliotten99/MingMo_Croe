using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class WorkshopChecks
{
    const long Day = World.SecondsPerDay;

    // The printer knows how to ink a cut block and take an impression.
    // The carver knows neither of those steps nor why a print is wanted.
    static (World, TownAudit) Print(bool watch, bool willing = true, bool relief = false)
    {
        var t = new TownOpening();
        var printer = new Background(1, "printer");
        printer.Care("read");
        printer.Experienced("read", "print", 1);
        printer.Experienced("cut", "grooves", 1);
        printer.ExpectTime(0, 4 * Day);
        printer.Language.Recognize("block", 10);
        printer.Language.Remember(2, "cut", true);
        var carve = new Operation(31, "incise", 4).Require(11, "edge", 1).Change(10, "grooves", 1);
        var ink = new Operation(32, "brush", 2).Require(10, "grooves", 1)
            .Change(12, "ink", -1).Change(10, "wet", 1);
        var rub = new Operation(33, "rub", 3).Change(10, "wet", -1).Change(13, "print", 1);
        printer.Learned(ink);
        printer.Learned(rub);
        t.Define(carve, 1);
        t.Define(ink, 1);
        t.Define(rub, 1);
        t.DescribeMotion(31, "incise");
        t.Put(10, 1, "grooves", 0);
        t.Put(10, 1, "wet", 0);
        t.Put(11, 1, "edge", 1);
        t.Put(12, 1, "ink", 4);
        t.Put(13, 1, "print", 0);
        if (relief) printer.Language.Remember(3, "cut", true);
        t.Add(printer, "printer", 1);
        foreach (var obj in new[] { 10, 12, 13 }) t.Look(0, 1, obj);
        t.Look(watch ? 0 : 12, 1, 11);
        void Carver(long id, bool agrees)
        {
            var other = new Background(id, "carver");
            other.ExpectTime(0, 4 * Day);
            other.Language.Recognize("block", 10);
            other.Language.Learn("cut", agrees, true, 4);
            other.Experienced("cut", "grooves", 1);
            other.Learned(carve);
            t.Add(other, "carver" + id, 1);
            t.Look(0, id, 10);
            t.Look(0, id, 11);
        }
        Carver(2, willing);
        if (relief)
        {
            Carver(3, true);
            t.Travel(3, 1, 12, 1);
            t.Look(12, 3, 10);
            t.Look(12, 3, 11);
            if (willing) t.Travel(2, 9, Day + 100, 1);
        }
        else t.Travel(2, 30, 4 * Day, 1);
        for (int d = 1; d <= 3; d++)
        {
            t.Change(d * Day, 10, "grooves", 0);
            t.Change(d * Day, 13, "print", 0);
            t.Look(d * Day, 1, 10);
            t.Look(d * Day, 1, 13);
        }
        var w = Game.OpenWorld(new WorldOptions());
        return (w, w.OpenTown(t));
    }

    // The gate can be raised only against a braced post. The keeper may
    // remember a brace being in place without seeing who installed it.
    static (World, TownAudit) Gate(bool watch, bool needBrace)
    {
        var t = new TownOpening();
        var keeper = new Background(4, "keeper");
        keeper.ExpectTime(8, 3 * Day);
        keeper.Care("open");
        keeper.Experienced("open", "lift", 1);
        keeper.Remember(21, "brace", 1);
        var raise = new Operation(40, "raise", 3).Require(21, "brace", 1).Change(20, "lift", 1);
        keeper.Learned(raise);
        var builder = new Background(5, "builder");
        builder.ExpectTime(0, 7);
        builder.Care("support");
        builder.Experienced("support", "brace", needBrace ? 1 : 2);
        var brace = new Operation(41, "wedge", 3).Change(21, "brace", 1).Change(22, "peg", -1);
        builder.Learned(brace);
        t.Define(raise, 1);
        t.DescribeMotion(40, "raise");
        t.Define(brace, 1);
        t.Add(keeper, "keeper", 1);
        t.Add(builder, "builder", 1);
        t.Put(20, 1, "lift", 0);
        t.Put(20, 1, "load", 1);
        t.Put(21, 1, "brace", needBrace ? 0 : 1);
        t.Put(22, 1, "peg", 1);
        t.Look(0, 4, 20);
        if (watch) t.Look(0, 4, 21);
        t.Look(0, 5, 21);
        t.Look(0, 5, 22);
        t.Change(Day, 20, "lift", 0);
        t.Change(Day, 21, "brace", 0);
        t.Look(Day, 4, 20);
        if (watch) t.Look(Day, 4, 21);
        t.Change(2 * Day, 20, "load", 2);
        t.Look(2 * Day, 4, 20);
        t.Change(2 * Day, 21, "brace", 1);
        t.Look(2 * Day, 4, 21);
        var w = Game.OpenWorld(new WorldOptions());
        return (w, w.OpenTown(t));
    }

    // The same measured fit can depend on a large adjustment and a later
    // correction by a different person. Neither is a copy of the other.
    static void Fit(Action<bool, string> check)
    {
        var t = new TownOpening();
        var lift = new Operation(51, "lift", 2).Change(31, "height", 2);
        var trim = new Operation(52, "trim", 3).Change(31, "height", -1);
        var lockPin = new Operation(53, "lock", 2).Require(31, "height", 2, 2).Change(32, "locked", 1);
        foreach (var op in new[] { lift, trim, lockPin }) t.Define(op, 1);
        var fitter = new Background(1, "fitter");
        fitter.Learned(lift);
        fitter.Learned(lockPin);
        fitter.Experienced("secure", "locked", 1);
        var helper = new Background(2, "joiner");
        helper.ExpectTime(4, 10);
        helper.Care("fit");
        helper.Experienced("fit", "height", 2);
        helper.Learned(trim);
        t.Add(fitter, "fitter", 1, player: true);
        t.Add(helper, "joiner", 1);
        t.Put(31, 1, "height", 1);
        t.Put(32, 1, "locked", 0);
        t.Look(0, 1, 31);
        t.Look(0, 1, 32);
        t.Look(0, 2, 31);
        var w = Game.OpenWorld(new WorldOptions());
        var a = w.OpenTown(t);
        check(w.TryTownWork(1, 1, 51), "start a physical adjustment");
        w.AdvanceToSecond(8);
        check(a.Quantity(31, "height") == 2 && w.TryTownWork(2, 1, 53), "the helper trimmed the overshoot");
        w.AdvanceToSecond(9);
        check(w.Withdraw(2, 1) && w.TryTownWork(3, 1, 53), "a paused operation can be resumed");
        w = World.RestoreTown(w.Save(), out a);
        w.AdvanceToSecond(12);
        check(a.Worked(1) == 4 && a.Worked(2) == 3 && a.Quantity(32, "locked") == 1 &&
            a.PreparedBy(a.Receipts.Last().Attempt).SequenceEqual(a.Receipts.Take(2).Select(r => r.Attempt)) &&
            a.Judgment(1, "lock", "locked") == PracticeJudgment.Assisted,
            "the two bounds retain both contributors through interruption and restoration");
    }

    static void Window(Action<bool, string> check, long close)
    {
        var t = new TownOpening();
        var clear = new Operation(61, "clear", 15).Change(41, "channel", 1);
        var flood = new Operation(62, "flood", 4).Require(41, "channel", 1).Change(42, "water", 1);
        var sow = new Operation(63, "sow", 6).Require(42, "water", 1).Change(43, "sown", 1);
        foreach (var op in new[] { clear, flood, sow }) t.Define(op, 1);
        var farmer = new Background(1, "farmer");
        farmer.ExpectTime(0, 20);
        farmer.ExpectTime(30, 90);
        farmer.ExpectClose(43, "sown", close);
        farmer.Care("plant");
        farmer.Experienced("plant", "sown", 1);
        farmer.Experienced("flow", "channel", 1);
        farmer.Language.Remember(2, "flow", true);
        farmer.Language.Recognize("ditch", 41);
        farmer.Learned(flood);
        farmer.Learned(sow);
        var digger = new Background(2, "digger");
        digger.ExpectTime(0, 90);
        digger.Experienced("flow", "channel", 1);
        digger.Language.Recognize("ditch", 41);
        digger.Language.Learn("flow", true, true, 15);
        digger.Learned(clear);
        t.Add(farmer, "farmer", 1);
        t.Add(digger, "digger", 1);
        t.Put(41, 1, "channel", 0);
        t.Put(42, 1, "water", 0);
        t.Put(43, 1, "sown", 0);
        foreach (var obj in new[] { 41, 42, 43 }) t.Look(0, 1, obj);
        t.Look(0, 2, 41);
        var w = Game.OpenWorld(new WorldOptions());
        var a = w.OpenTown(t);
        w.AdvanceToSecond(10);
        w = World.RestoreTown(w.Save(), out a);
        w.AdvanceToSecond(50);
        check(a.Spoken[0].Due == 20 && a.Spoken[1].Kind == Saying.Counter && a.Spoken[1].Due == 31,
            "a proposed handover accounts for speaking and actual work");
        check(close == 41
            ? a.Spoken.Count == 4 && a.Kept.Count == 1 && a.Receipts.Last().Until == close && a.Quantity(43, "sown") == 1
            : a.Spoken.Last().Kind == Saying.Refuse && a.Receipts.Count == 0,
            "the requester must still be able to finish both later operations in time");
    }

    static void Imitation(Action<bool, string> check)
    {
        var t = new TownOpening();
        var spin = new Operation(71, "spin", 3).Change(51, "fibre", -1).Change(51, "thread", 1);
        var darn = new Operation(72, "darn", 4).Change(51, "thread", -1).Change(51, "hole", -1);
        t.Define(spin, 1);
        t.Define(darn, 1);
        t.DescribeMotion(71, "spin");
        t.DescribeMotion(72, "darn");
        t.Put(51, 1, "fibre", 1);
        t.Put(51, 1, "thread", 0);
        t.Put(51, 1, "hole", 1);
        var tailor = new Background(1, "tailor");
        tailor.Learned(spin);
        tailor.Learned(darn);
        var witness = new Background(2, "sailor");
        witness.Experienced("prepare", "thread", 1);
        witness.Experienced("mend", "hole", 0);
        witness.Care("mend");
        witness.ExpectTime(Day, Day + 50);
        t.Add(tailor, "tailor", 1, player: true);
        t.Add(witness, "sailor", 1);
        t.Look(0, 1, 51);
        t.Look(0, 2, 51);
        t.Travel(1, 9, 2 * Day, 1);
        t.Change(Day, 51, "fibre", 1);
        t.Change(Day, 51, "hole", 1);
        t.Look(Day, 2, 51);
        var w = Game.OpenWorld(new WorldOptions());
        var a = w.OpenTown(t);
        check(w.TryTownWork(1, 1, 71), "spin the only fibre");
        w.AdvanceToSecond(3);
        check(w.TryTownWork(2, 1, 72), "use all the thread in the demonstration");
        w.AdvanceToSecond(Day + 1);
        w = World.RestoreTown(w.Save(), out a);
        w.AdvanceToSecond(Day + 10);
        check(a.Worked(2) == 7 && a.PreparedBy(a.Receipts[2].Attempt).Count == 0 &&
            a.PreparedBy(a.Receipts[3].Attempt).Single() == a.Receipts[2].Attempt &&
            a.Judgment(2, "spin", "thread") == PracticeJudgment.Alone &&
            a.Judgment(2, "darn", "hole") == PracticeJudgment.Alone,
            "observing an empty spool does not make yesterday's user a contributor to tomorrow's repair");
    }

    public static void Run(Action<bool, string> check)
    {
        Fit(check);
        Imitation(check);
        Window(check, 41);
        Window(check, 40);
        foreach (bool watch in new[] { true, false })
        {
            var (w, a) = Print(watch);
            w.AdvanceToSecond(13);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(29);
            check(a.Spoken.Select(s => s.Kind).SequenceEqual(new[] { Saying.Ask, Saying.Accept }) &&
                a.Spoken.First().Action == "cut" && a.Kept.Single() == a.Spoken.Last().Id &&
                a.Receipts.Select(r => r.Actor).SequenceEqual(new long[] { 2, 1, 1 }),
                "a missing input two operations back can be requested and handed over");
            check(a.PreparedBy(a.Receipts[2].Attempt).Single() == a.Receipts[1].Attempt &&
                a.PreparedBy(a.Receipts[1].Attempt).Single() == a.Receipts[0].Attempt &&
                a.Judgment(1, "rub", "print") == PracticeJudgment.Assisted &&
                a.Judgment(2, "rub", "print") == PracticeJudgment.Unknown &&
                a.Judgment(1, "incise", "grooves") ==
                    (watch ? PracticeJudgment.Observed : PracticeJudgment.Unknown),
                "the same assisted result gives the two participants different evidence");
            w.AdvanceToSecond(Day + 2);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(3 * Day + 30);
            check(a.Quantity(12, "ink") == (watch ? 0 : 3) && a.Worked(2) == 4 &&
                a.Worked(1) == (watch ? 32 : 5) && a.Quantity(13, "print") == (watch ? 1 : 0),
                "after the carver leaves, missing the demonstration changes tomorrow's work");
            if (watch)
            {
                var cuts = a.Proposals.Where(p => p.Actor == 1 && p.Intent.Step?.Name == "incise");
                check(cuts.Select(p => p.Intent.Automatic).SequenceEqual(new[] { false, false, true }) &&
                    a.Judgment(1, "incise", "grooves") == PracticeJudgment.Alone &&
                    a.Judgment(1, "rub", "print") == PracticeJudgment.Alone,
                    "an intermediate skill needs hands-on evidence and the assisted day cannot start a routine");
            }
        }
        foreach (bool willing in new[] { true, false })
        {
            var (w, a) = Print(false, willing, true);
            w.AdvanceToSecond(11);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(40);
            check(a.Spoken.Count == 4 && a.Spoken[1].Kind == (willing ? Saying.Accept : Saying.Refuse) &&
                a.Spoken[2].To == 3 && a.Kept.Single() == a.Spoken[3].Id &&
                a.Worked(2) == (willing ? 2 : 0) && a.Worked(3) == 4 &&
                a.Quantity(12, "ink") == 3 && a.Quantity(13, "print") == 1,
                "declining or leaving changes who works without moving credit or paying twice");
        }
        foreach (bool watch in new[] { true, false })
        foreach (bool required in new[] { true, false })
        {
            var (w, a) = Gate(watch, required);
            w.AdvanceToSecond(15);
            var lift = a.Receipts.Single(r => r.Actor == 4);
            check(a.PreparedBy(lift.Attempt).Count == (required ? 1 : 0) &&
                a.Judgment(4, "raise", "lift") == (watch && required ?
                    PracticeJudgment.Assisted : PracticeJudgment.Alone),
                "a real dependency, a visible contribution and excess stock are different facts");
            w.AdvanceToSecond(Day + 5);
            check(a.Worked(4) == (watch ? 3 : 6) && a.Quantity(20, "lift") == 0 &&
                (watch || a.Judgment(4, "raise", "lift") == PracticeJudgment.Failed),
                "removing unseen support costs an attempt, visible loss prevents it");
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(2 * Day + 5);
            check(a.Quantity(20, "lift") == 1 && a.Worked(4) == (watch ? 6 : 9) &&
                a.PreparedBy(a.Receipts.Last().Attempt).Count == 0 && a.Quantity(22, "peg") == 0 &&
                a.Judgment(4, "raise", "lift") == (watch && !required ?
                    PracticeJudgment.Transferred : PracticeJudgment.Alone),
                "a new brace enables a fresh personal trial without reusing the old preparer's credit");
        }
    }
}
