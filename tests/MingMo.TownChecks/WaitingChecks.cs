using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class WaitingChecks
{
    static World Clock() => Game.OpenWorld(new WorldOptions { StartYear = 1627 });

    public static void Run(Action<bool, string> check)
    {
        Occupation(check);
        Perception(check);
        Freshness(check);
        Ranges(check);
        Layers(check);
        Consumption(check);
        Sustaining(check);
        Recall(check);
    }

    static void Occupation(Action<bool, string> check)
    {
        foreach (bool known in new[] { false, true })
        foreach (long end in new long[] { 16, 19 })
        {
            var t = new TownOpening();
            var caller = new Background(1, "caller");
            caller.Care("welcome");
            caller.Experienced("welcome", "playing", 1);
            caller.AssociateTime("welcome", 11, "arrival");
            caller.ExpectTime(0, 30);
            var play = new Operation(71, "play", 4).Change(10, "playing", 1).Lasts(10, "playing", 5);
            caller.Learned(play);
            t.Define(play, 1);
            t.Put(10, 1, "playing", 0);
            t.Put(11, 1, "arrival", 20);
            t.Add(caller, "caller", 1, body: new Body(100, 100, 3, 1, 1, 2, 1, 1));
            t.Look(0, 1, 10);
            t.Look(0, 1, 11);
            t.Occupy(1, 14, end, known);
            t.Track(new ConditionWindow(1, 10, "playing", 1, 20, 20));

            var clerk = new Background(2, "clerk");
            clerk.Care("record");
            clerk.Experienced("record", "signed", 1);
            clerk.ExpectTime(0, 30);
            var sign = new Operation(72, "sign", 5).Change(12, "signed", 1);
            clerk.Learned(sign);
            t.Define(sign, 1);
            t.Put(12, 1, "signed", 0);
            t.Add(clerk, "clerk", 1);
            t.Look(0, 2, 12);

            var world = Clock();
            var log = world.OpenTown(t);
            world.AdvanceToSecond(12);
            check(log.Quantity(12, "signed") == 1 && log.Worked(2) == 5 && log.Worked(1) == 0 &&
                log.Condition(1).Reserve == 88, "another person works and the waiting body pays basal costs");
            var opening = log.Proposals.Single(p => p.Actor == 1).Intent;
            check(known ? end == 16 ? opening.ReconsiderAt == 16 : opening.Opportunities.Count == 0
                    : opening.Opportunities.Single().Earliest == 12 && opening.Opportunities.Single().Latest == 16,
                "private availability differs from actual occupation");
            world.AdvanceToSecond(20);
            var work = log.Receipts.Where(r => r.Actor == 1).OrderBy(r => r.From).ToArray();
            long spent = end == 16 ? 4 : known ? 0 : 2;
            check(log.Worked(1) == spent && log.Condition(1).Reserve == 80 - 2 * spent &&
                log.ClosedConditions.Single().Lost == (end == 19), "a missed opportunity does not refund effort");
            if (!known)
                check(work[0].From == 12 && work[0].Until == 14 && work[0].Outcome == Result.Interrupted &&
                    log.Proposals.Single(p => p.Actor == 1 && p.At == 12).Intent.ExpectedFinish == 16,
                    "the original forecast survives a later interruption");
            if (end == 16)
                check(work.Last().From == 16 && work.Last().Until == (known ? 20 : 18) &&
                    work.Last().Outcome == Result.Done, "only interrupted work gives paid credit");
        }
    }

    // Vary information, actual duration and the audit independently.
    static void Perception(Action<bool, string> check)
    {
        foreach (string mode in new[] { "usual", "brief", "durable", "slow", "hidden", "indifferent", "unobserved" })
        {
            var opening = new TownOpening();
            var clerk = new Background(7, "clerk");
            if (mode != "indifferent") clerk.Care("legible");
            clerk.Experienced("legible", "contrast", 1);
            clerk.AssociateTime("legible", 11, "exam");
            clerk.ExpectTime(0, 20);
            Operation Ink(long seconds, long lasts) => new Operation(71, "ink", seconds)
                .Change(10, "contrast", 1).Lasts(10, "contrast", lasts).UseOnce(10, "sheet");
            long learned = mode == "durable" ? 20 : 4;
            clerk.Learned(Ink(2, learned));
            opening.Define(Ink(mode == "slow" ? 6 : 2, mode == "brief" ? 2 : learned), 1);
            opening.Put(10, 1, "contrast", 0);
            opening.Put(10, 1, "sheet", 1);
            opening.Put(11, 1, "exam", 12);
            opening.Add(clerk, "clerk", 1);
            opening.Look(0, 7, 10);
            if (mode != "hidden") opening.Look(0, 7, 11);
            if (mode != "unobserved") opening.Track(new ConditionWindow(31, 10, "contrast", 1, 12, 12));
            var clock = Clock();
            var audit = clock.OpenTown(opening);
            clock.AdvanceToSecond(15);
            if (mode == "hidden" || mode == "indifferent")
            {
                check(audit.Worked(7) == 0 && audit.Quantity(10, "sheet") == 1 &&
                    audit.ClosedConditions.Single().Lost, "a tracker cannot supply knowledge or interest");
                continue;
            }
            var receipt = audit.Receipts.Single();
            var intent = audit.Proposals.Single(p => p.Intent.Step != null).Intent;
            check(receipt.From == (mode == "durable" ? 0 : 7) && intent.ExpectedFinish == receipt.From + 2 &&
                audit.Worked(7) == (mode == "slow" ? 6 : 2) && audit.Quantity(10, "sheet") == 0,
                "actual speed and persistence are available only after committing effort");
            if (mode != "unobserved")
                check(audit.ClosedConditions.Single().Lost == (mode == "brief" || mode == "slow"),
                    "a successful use of the sheet can still miss the viewing");
        }
    }

    static void Freshness(Action<bool, string> check)
    {
        foreach (long life in new long[] { 2, 3, 20 })
        {
            var t = new TownOpening();
            var smith = new Background(1, "smith");
            smith.Care("shape");
            smith.Experienced("shape", "bend", 1);
            smith.AssociateTime("shape", 11, "fitting");
            smith.ExpectTime(0, 30);
            var fire = new Operation(81, "fire", 2).Change(10, "hot", 1).Lasts(10, "hot", life)
                .Change(10, "fuel", -1);
            var bend = new Operation(82, "bend", 3).Require(10, "hot", 1)
                .Change(10, "bend", 1).Lasts(10, "bend", 1);
            t.Define(fire, 1);
            t.Define(bend, 1);
            smith.Learned(fire);
            smith.Learned(bend);
            t.Add(smith, "smith", 1);
            t.Put(10, 1, "bend", 0);
            t.Put(10, 1, "hot", 0);
            t.Put(10, 1, "fuel", 1);
            t.Put(11, 1, "fitting", 20);
            t.Look(0, 1, 10);
            t.Look(0, 1, 11);
            t.Track(new ConditionWindow(1, 10, "bend", 1, 20, 20));
            var world = Clock();
            var a = world.OpenTown(t);
            world.AdvanceToSecond(20);
            if (life < 3)
                check(a.Worked(1) == 0 && a.Quantity(10, "fuel") == 1 && a.ClosedConditions.Single().Lost,
                    "a preparation that cannot survive the next step is ruled out");
            else
                check(a.Receipts.Single(r => r.Operation == 81).From == (life == 3 ? 15 : 0) &&
                    a.Receipts.Single(r => r.Operation == 82).From == 17 &&
                    !a.ClosedConditions.Single().Lost && a.Worked(1) == 5,
                    "prepare late enough for the hot workpiece to last through shaping");
        }
    }

    static void Ranges(Action<bool, string> check)
    {
        foreach (var (range, delta, feasible) in new[]
        {
            (new QuantityRange(null, 7), -4, true),
            (new QuantityRange(5, 7), -4, true),
            (new QuantityRange(5, 7, true, false), -3, false),
            (new QuantityRange(6, 7, false), -4, false)
        })
        {
            var t = new TownOpening();
            var tender = new Background(1, "tender");
            tender.Care("safe");
            tender.Experienced("safe", "level", range);
            tender.AssociateTime("safe", 11, "arrive", "leave");
            tender.ExpectTime(0, 30);
            var drain = new Operation(1, "drain", 2).Change(10, "level", delta).Lasts(10, "level", 9)
                .UseOnce(10, "plug");
            tender.Learned(drain);
            t.Add(tender, "tender", 1);
            t.Put(10, 1, "level", 10);
            t.Put(10, 1, "plug", 1);
            t.Put(11, 1, "arrive", 10);
            t.Put(11, 1, "leave", 15);
            t.Look(0, 1, 10);
            t.Look(0, 1, 11);
            t.Define(drain, 1);
            t.Track(new ConditionWindow(1, 10, "level", range, 10, 15));
            var world = Clock();
            var audit = world.OpenTown(t);
            world.AdvanceToSecond(16);
            check(audit.ClosedConditions.Single().Lost != feasible && audit.Worked(1) == (feasible ? 2 : 0) &&
                audit.Quantity(10, "plug") == (feasible ? 0 : 1) && audit.Quantity(10, "level") == 10,
                "the known quantity predicate also governs the actual interval and the paid use");
        }
    }

    static void Layers(Action<bool, string> check)
    {
        foreach (string mode in new[] { "timed", "untimed", "replaced" })
        {
            bool timed = mode == "timed";
            bool replaced = mode == "replaced";
            var t = new TownOpening();
            var keeper = new Background(1, "keeper");
            keeper.Care("visible");
            keeper.Experienced("visible", "light", replaced ? 1 : 2);
            keeper.ExpectTime(0, timed || replaced ? 18 : 2);
            if (timed) keeper.AssociateTime("visible", 10, "viewing");
            var add = new Operation(1, "ignite", 1).Change(10, "light", 1)
                .Lasts(10, "light", 4).Change(10, "wick", -1);
            if (replaced) add.Require(10, "light", 0, 0);
            keeper.Learned(add);
            t.Define(add, 1);
            t.Put(10, 1, "light", 0);
            t.Put(10, 1, "wick", 2);
            t.Put(10, 1, "viewing", 10);
            t.Add(keeper, "keeper", 1);
            t.Look(0, 1, 10);
            if (replaced) t.Change(5, 10, "light", 1);
            t.Track(timed ? new ConditionWindow(1, 10, "light", 2, 10, 10) :
                new ConditionWindow(1, 10, "light", new QuantityRange(1, null), 2, 8));
            var world = Clock();
            var audit = world.OpenTown(t);
            world.AdvanceToSecond(timed ? 10 : 4);
            check(audit.Quantity(10, "light") == (replaced ? 1 : 2) &&
                audit.Receipts.Min(r => r.From) == (timed ? 6 : 0), "the earliest contribution must still count");
            world.AdvanceToSecond(timed ? 11 : 5);
            check(audit.Quantity(10, "light") == 1, "a subsequent addition preserves the earlier expiry");
            world.AdvanceToSecond(timed ? 12 : 8);
            check(audit.Quantity(10, "light") == (replaced ? 1 : 0) &&
                audit.Quantity(10, "wick") == (replaced ? 1 : 0) &&
                audit.ClosedConditions.Single().FirstUnmetAt == (timed || replaced ? (long?)null : 6),
                "each part lapses once and spent resources stay spent");
            if (replaced)
                check(audit.Worked(1) == 1 && audit.Witness(1).Count(x => x == "10/light=0") == 1,
                    "same-cut replacement does not show a transient lapse");
        }
    }

    static void Consumption(Action<bool, string> check)
    {
        bool rejected = false;
        try { new Operation(1, "seal", 1).UseOnce(10, "seal").Lasts(10, "seal", 3); }
        catch (ArgumentException) { rejected = true; }
        check(rejected, "a spent seal cannot be set to reappear");
        foreach (bool ticket in new[] { false, true })
        {
            var opening = new TownOpening();
            var sip = new Operation(1, "sip", 1).Change(10, "water", -1).Lasts(10, "water", 3);
            if (ticket) sip.Change(10, "ticket", -1);
            opening.Put(10, 1, "water", 1);
            opening.Put(10, 1, "ticket", 1);
            opening.Add(new Background(1, "visitor"), "visitor", 1, body: new Body(10, 10, 3, 1, 1, 2, 1, 1));
            opening.Define(sip, 1, drinker: 1, intake: 1);
            rejected = false;
            try { Clock().OpenTown(opening); }
            catch (ArgumentException) { rejected = true; }
            check(rejected, "an equal payment cannot mask a reversible intake");
        }
    }

    static void Sustaining(Action<bool, string> check)
    {
        foreach (int direction in new[] { -1, 1 })
        foreach (string mode in new[] { "open", "busy", "short", "unseen", "changed", "requires gap", "early close", "last cut" })
        {
            var t = new TownOpening();
            var keeper = new Background(1, "keeper");
            keeper.Care("safe");
            keeper.Experienced("safe", "pressure", 4);
            keeper.AssociateTime("safe", 10, "open", "close");
            keeper.ExpectTime(0, 42);
            if (mode == "early close" || mode == "last cut")
                keeper.ExpectClose(10, "pressure", mode == "early close" ? 24 : 25);
            var adjust = new Operation(1, "adjust", 3).Change(10, "pressure", direction)
                .Lasts(10, "pressure", 7).Change(10, "charge", -1);
            if (mode == "requires gap") adjust.Require(10, "pressure", 4 - direction, 4 - direction);
            t.Put(10, 1, "pressure", 4 - direction);
            t.Put(10, 1, "charge", mode == "short" ? 2 : 3);
            t.Put(10, 1, "open", 12);
            t.Put(10, 1, "close", 32);
            keeper.Learned(adjust);
            t.Add(keeper, "keeper", 1);
            t.Define(adjust, 1);
            t.Look(0, 1, 10);
            if (mode == "busy") t.Occupy(1, 16, 20, true);
            if (mode == "unseen" || mode == "changed") t.Change(14, 10, "charge", 0);
            if (mode == "changed") t.Look(14, 1, 10);
            t.Track(new ConditionWindow(1, 10, "pressure", 4, 12, 32));
            var world = Clock();
            var audit = world.OpenTown(t);
            world.AdvanceToSecond(32);
            bool feasible = mode == "open" || mode == "last cut";
            bool interrupted = mode == "changed" || mode == "unseen";
            check(audit.ClosedConditions.Single().FirstUnmetAt == (feasible ? (long?)null : interrupted ? 18 : 12),
                "coverage depends on real renewals, available time and remaining material");
            if (feasible)
            {
                check(audit.Receipts.Select(r => r.Until).OrderBy(x => x).SequenceEqual(new long[] { 11, 18, 25 }) &&
                    audit.Worked(1) == 9 && audit.Quantity(10, "charge") == 0,
                    "each new contribution is paid for at the predecessor's expiry");
                check(!audit.Witness(1).Contains($"10/pressure={4 + direction}") &&
                    !audit.Proposals.Any(x => x.Intent.Restoring), "renewal creates no apparent spike or outage");
            }
            else if (mode == "busy")
                check(audit.Worked(1) == 3 && audit.Receipts.Single().From == 22 &&
                    audit.Proposals.Single(x => x.Intent.Step != null).Intent.Restoring,
                    "after returning, only the remainder can be restored");
            else if (interrupted)
                check(audit.Worked(1) == (mode == "unseen" ? 6 : 3) &&
                    audit.Receipts.Count(r => r.Outcome == Result.Blocked) == (mode == "unseen" ? 1 : 0),
                    "an unseen shortage costs a failed use, an expiry alone does not restore the input");
            else check(audit.Worked(1) == 0, "a known shortage, gap or early close prevents commitment");
        }
    }

    static void Recall(Action<bool, string> check)
    {
        var b = new Background(1, "keeper");
        b.Care("timber");
        b.Experienced("timber", "dry", 2);
        b.ExpectTime(2, 10);
        b.ExpectTime(0, 2);
        b.Learned(new Operation(1, "warm", 3).Change(10, "dry", 1).Lasts(10, "dry", 4));
        var person = new Resident(b);
        person.Notice(10, "dry", 0);
        for (int i = 1; i <= 2; i++)
        {
            var use = person.Consider(3 * (i - 1), 1);
            check(use.Step?.Id == 1, "adjacent free records permit continuous work");
            person.Notice(10, "dry", i, false, use, 3 * i);
            person.Feedback(use, i, 0, 1, true, 3 * i);
        }
        check(person.NextReview(6) == 7, "the earliest loss remains due");
        person.Notice(10, "dry", 1, true, null, 7);
        check(person.ChecksDue(9).Count == 0 && person.ChecksDue(10).Single() == (10L, "dry"),
            "observing one expected loss preserves the estimate for a later contribution");
    }
}
