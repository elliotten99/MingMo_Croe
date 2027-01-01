using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class JointChecks
{
    const long Day = World.SecondsPerDay;
    static World Clock() => Game.OpenWorld(new WorldOptions { StartYear = 1627 });

    public static void Run(Action<bool, string> check)
    {
        NightWatch(check);
        DelayedStart(check);
        Drying(check);
        Fitting(check);
        Concession(check);
    }

    // The same attendant hears a neighbour, tends a brazier and notices an
    // unsealed door. Only the caller's presence, words and history vary.
    static void NightWatch(Action<bool, string> check)
    {
        foreach (string mode in new[] { "read", "distant", "heard", "decline", "partial", "late" })
        {
            var t = new TownOpening();
            var keeper = new Background(1, "attendant");
            keeper.ExpectTime(0, Day + 12);
            keeper.Care("shelter");
            keeper.Experienced("shelter", "hot", 1);
            keeper.AssociateTime("shelter", 12, "begin", "end");
            keeper.Care("security");
            keeper.Experienced("security", "sealed", 1);
            keeper.AssociateTime("security", 12, "round");
            var heat = new Operation(7, "stoke", 4).Change(10, "hot", 1)
                .Lasts(10, "hot", 6).Change(10, "coal", -1);
            var seal = new Operation(8, "seal", 2).Change(11, "sealed", 1);
            foreach (var op in new[] { seal, heat })
            {
                keeper.Learned(op);
                t.Define(op, 1);
            }
            keeper.Language.Recognize("door", 11);
            keeper.Language.Learn("seal", true, true, 2);
            keeper.Language.Remember(3, "seal", false);
            keeper.Language.Remember(2, "seal", mode != "decline");
            var neighbour = new Background(3, "neighbour");
            neighbour.Care("seal");
            neighbour.Experienced("seal", "sealed", 1);
            neighbour.ExpectTime(0, Day + 12);
            neighbour.Language.Recognize("door", 11);
            neighbour.Language.Remember(1, "seal", true);
            t.Add(keeper, "attendant", 1);
            t.Add(new Background(2, "visitor"), "visitor", mode == "distant" ? 2 : 1, player: true);
            t.Add(neighbour, "neighbour", 1);
            t.Put(10, 1, "hot", 0);
            t.Put(10, 1, "coal", 2);
            t.Put(11, 1, "sealed", 0);
            t.Put(12, 1, "begin", Day - 4);
            t.Put(12, 1, "end", Day + 8);
            t.Put(12, 1, "round", Day + 9);
            t.Look(0, 1, 10);
            t.Look(0, 1, 12);
            t.Look(0, 3, 11);
            t.Look(mode == "late" ? Day : Day - 2, 1, 11);
            t.Track(new ConditionWindow(1, 10, "hot", 1, Day - 4, Day + 8));
            t.Track(new ConditionWindow(2, 11, "sealed", 1, Day + 9, Day + 9));
            var world = Clock();
            var log = world.OpenTown(t);
            world.AdvanceToSecond(Day - 4);
            check(log.Spoken.Count == 2 && log.Spoken[0].Speaker == 3 && log.Spoken[1].Kind == Saying.Refuse &&
                log.Receipts.Single().From == Day - 8 && log.Quantity(10, "coal") == 1,
                "the neighbour can ask and be refused before the watch");
            int views = log.Proposals.Count;
            var page = world.ReadTownPage();
            check(!page.Any(x => x.Contains("coal") || x.Contains("stoke")) && log.Proposals.Count == views &&
                world.ElapsedSeconds == Day - 4, "reading does not disclose a private plan or call the worker");
            if (mode != "read" && mode != "late")
                check(world.Ask(33, 2, 1, 11, "door", "seal") && world.Ask(33, 2, 1, 11, "door", "seal"),
                    "one request can be retried without another call");
            world.AdvanceToSecond(Day - 2);
            if (mode == "partial") check(world.Withdraw(33, 2), "the caller can leave a fragment");
            world.AdvanceToSecond(Day + 2);
            bool interrupted = mode == "heard" || mode == "decline";
            check(log.Proposals.Single(x => x.Actor == 1 && x.At == Day - 2).Intent.Step?.Id == 7 &&
                log.Quantity(10, "hot") == (interrupted ? 0 : 1) && log.Kept.Count == 0,
                "seeing a second need does not displace the scheduled renewal");
            if (interrupted)
                check(log.Receipts.Single(r => r.Outcome == Result.Interrupted).Until == Day - 1 &&
                    log.Spoken.Last().Kind == (mode == "heard" ? Saying.Accept : Saying.Refuse),
                    "the attendant's own answer interrupts paid work");
            world.AdvanceToSecond(7 * Day);
            var warmth = log.ClosedConditions.Single(w => w.Id == 1);
            var first = log.Receipts.Single(r => r.From == Day - 8);
            check(warmth.FirstUnmetAt == (interrupted ? Day + 2 : (long?)null) &&
                !log.ClosedConditions.Single(w => w.Id == 2).Lost &&
                log.Retry(first.Attempt, 1, 7) == first && log.Quantity(10, "coal") == 0 &&
                log.Worked(1) == (interrupted ? 11 : 10) && log.Kept.Count == (mode == "heard" ? 1 : 0),
                "a repair cannot erase the outage or refund lost work, and a refusal makes no promise");
            check(log.Spoken.Count(x => x.Kind == Saying.Clarify) == (mode == "partial" ? 1 : 0) &&
                log.Spoken.Count(x => x.Speaker == 2) == (mode == "read" || mode == "late" ? 0 : 1),
                "only the audible fragment can prompt a later question, with no automatic player reply");
        }
    }

    // Starting immediately is individually viable. The next use would
    // overlap the signal. Both can be kept by waiting inside the start range.
    static void DelayedStart(Action<bool, string> check)
    {
        foreach (bool reverse in new[] { false, true })
        {
            var t = new TownOpening();
            var person = new Background(1, "caller");
            person.Care("crossing");
            person.Experienced("crossing", "lit", 1);
            person.AssociateTime("crossing", 10, "from", "until");
            person.Care("notice");
            person.Experienced("notice", "sound", 1);
            person.AssociateTime("notice", 10, "signal");
            person.ExpectTime(0, 20);
            var light = new Operation(2, "ignite", 2).Change(10, "lit", 1).Lasts(10, "lit", 5);
            var bell = new Operation(1, "strike", 2).Change(10, "sound", 1).Lasts(10, "sound", 1);
            foreach (var op in reverse ? new[] { light, bell } : new[] { bell, light })
            {
                t.Define(op, 1);
                person.Learned(op);
            }
            t.Put(10, 1, "lit", 0);
            t.Put(10, 1, "sound", 0);
            t.Put(10, 1, "from", 4);
            t.Put(10, 1, "until", 12);
            t.Put(10, 1, "signal", 7);
            t.Add(person, "caller", 1);
            t.Look(0, 1, 10);
            t.Track(new ConditionWindow(1, 10, "lit", 1, 4, 12));
            t.Track(new ConditionWindow(2, 10, "sound", 1, 7, 7));
            var world = Clock();
            var log = world.OpenTown(t);
            if (reverse) for (long i = 1; i <= 12; i++) world.AdvanceToSecond(i);
            else world.AdvanceToSecond(12);
            var first = log.Proposals.First().Intent;
            check(first.Step == null && first.ReconsiderAt == 2 &&
                log.Receipts.OrderBy(r => r.From).Select(r => r.From).SequenceEqual(new long[] { 2, 5, 7 }) &&
                log.Worked(1) == 6 && log.ClosedConditions.All(r => !r.Lost),
                "reconsider at the first joint opportunity, even inside an otherwise open window");
        }
    }

    static void Drying(Action<bool, string> check)
    {
        // A known absence or a meeting can occupy the only ordinary
        // treatment slot. A second application costs a second sheet.
        foreach (string mode in new[] { "free", "absent", "short", "meeting", "unseen" })
        {
            var t = new TownOpening();
            var clerk = new Background(1, "clerk");
            clerk.ExpectTime(0, 36);
            clerk.Care("legible");
            clerk.Experienced("legible", "dry", 1);
            clerk.AssociateTime("legible", 10, "start", "finish");
            var blot = new Operation(1, "blot", 4).Change(10, "dry", 1).Lasts(10, "dry", 10)
                .Change(10, "sheet", -1);
            t.Put(10, 1, "dry", 0);
            t.Put(10, 1, "start", 20);
            t.Put(10, 1, "finish", 30);
            t.Put(10, 1, "sheet", mode == "short" ? 1 : 2);
            t.Define(blot, 1);
            clerk.Learned(blot);
            if (mode == "meeting" || mode == "unseen")
            {
                clerk.Care("announce");
                clerk.Experienced("announce", "flag", 1);
                clerk.AssociateTime("announce", 10, "start");
                var raise = new Operation(2, "raise", 6).Change(11, "flag", 1).Lasts(11, "flag", 1);
                t.Define(raise, 1);
                clerk.Learned(raise);
                t.Put(11, 1, "flag", 0);
                if (mode == "meeting") t.Look(0, 1, 11);
                t.Track(new ConditionWindow(2, 11, "flag", 1, 20, 20));
            }
            if (mode == "absent" || mode == "short") t.Occupy(1, 14, 20, true);
            t.Add(clerk, "clerk", 1);
            t.Look(0, 1, 10);
            t.Track(new ConditionWindow(1, 10, "dry", 1, 20, 30));
            var world = Clock();
            var log = world.OpenTown(t);
            world.AdvanceToSecond(20);
            var opening = log.Proposals.First().Intent;
            bool early = mode == "meeting" || mode == "absent";
            if (mode == "meeting")
                check(opening.ReconsiderAt == 7 && log.Proposals.Single(x => x.At == 7).Intent.ReconsiderAt == 10,
                    "a first usable slot prompts review, the joint opening can be later");
            check(mode == "short" ? opening.Opportunities.Count == 0 && log.Worked(1) == 0 :
                log.Receipts.Single(r => r.Operation == 1).From == (early ? 10 : 16),
                "use an earlier phase only if both the conflict and the necessary material are known");
            world.AdvanceToSecond(30);
            check(log.ClosedConditions.Single(r => r.Id == 1).Lost == (mode == "short") &&
                log.ClosedConditions.All(r => r.Id != 2 || r.Lost == (mode == "unseen")),
                "the same person keeps the interval even when another job occupies its ordinary start");
            if (mode == "short") continue;
            check(log.Quantity(10, "sheet") == (early ? 0 : 1) &&
                log.Worked(1) == (early ? 8 : 4) + (mode == "meeting" ? 6 : 0),
                "every real renewal consumes time and another sheet");
        }
    }

    static void Fitting(Action<bool, string> check)
    {
        const long until = 1000000002;
        foreach (long life in new long[] { 4, 5 })
        {
            var p = new Background(1, "smith");
            p.ExpectTime(0, until);
            p.Care("draught");
            p.Experienced("draught", "turning", 1);
            p.AssociateTime("draught", 10, "begin", "end");
            p.Care("fit");
            p.Experienced("fit", "bent", 1);
            p.ExpectClose(10, "bent", until - 5);
            p.Remember(10, "begin", 2);
            p.Remember(10, "end", until);
            foreach (var prop in new[] { "turning", "hot", "soft", "bent" }) p.Remember(10, prop, 0);
            p.Learned(new Operation(1, "turn", 2).Change(10, "turning", 1).Lasts(10, "turning", 5));
            p.Learned(new Operation(2, "fire", 2).Change(10, "hot", 1).Lasts(10, "hot", 4));
            p.Learned(new Operation(3, "press", 2).Require(10, "hot", 1)
                .Change(10, "soft", 1).Lasts(10, "soft", life));
            p.Learned(new Operation(4, "bend", 2).Require(10, "soft", 1).Change(10, "bent", 1));
            var first = new Resident(p).Consider(0, 1);
            check(life == 5 ? first.Step?.Id == 1 : first.Step == null && first.Reason == "no_joint_window",
                "a long series cannot create enough time to use an expired intermediate");
        }
    }

    static void Concession(Action<bool, string> check)
    {
        foreach (bool inspected in new[] { false, true })
        foreach (bool waived in new[] { false, true })
        {
            var p = new Background(1, "keeper");
            p.ExpectTime(0, 14);
            p.Care("protection");
            p.Experienced("protection", "shade", 1);
            p.AssociateTime("protection", 10, "open", "close");
            p.Care("warning");
            p.Experienced("warning", "raised", 1);
            p.ExpectClose(11, "raised", 2);
            p.Learned(new Operation(1, "cover", 2).Change(10, "shade", 1).Lasts(10, "shade", 4));
            p.Learned(new Operation(2, "warn", 2).Change(11, "raised", 1));
            p.Remember(10, "shade", 0);
            p.Remember(10, "open", 2);
            p.Remember(10, "close", 10);
            p.Remember(11, "raised", 0);
            p.Reason(new Ground(1, 1, 2, 1, 44, true));
            var person = new Resident(p);
            if (inspected) person.Notice(12, "flood", 1);
            if (waived) person.Notice(new ChoiceEvidence(44, 1, 2, 1, 0, 2, true).When(12, "flood", 1));
            var now = person.Consider(0, 1);
            check(inspected && waived ? now.Step?.Id == 2 && now.Reason == "accepted_risk"
                : now.Step == null && now.Reason == "no_joint_window",
                "a visible exception and a personally accepted concession are both required");
        }
    }
}
