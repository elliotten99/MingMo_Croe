using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class ProbeChecks
{
    public static void Run(Action<bool, string> check)
    {
        const long day = World.SecondsPerDay;
        foreach (var mode in new[] { "trace", "refuse", "outside help", "interrupted", "unseen", "no time" })
        {
            var town = new TownOpening();
            var learner = new Background(1, "mender");
            var other = new Background(2, "joiner");
            var seal = new Measure("joint", "sealed", "unit");
            var grain = new Measure("wood", "grain", "class");
            var charge = new Measure("joint", "pitch", "drop");
            learner.Care("dry");
            learner.Experienced("dry", seal.Key, 1);
            learner.ExpectTime(day, day + 14);
            learner.ExpectTime(day + 15, day * 5);
            if (mode == "trace" || mode == "refuse")
            {
                learner.ExpectClose(11, seal.Key, day + (mode == "trace" ? 40 : 20));
                learner.Language.Recognize("joint", 11);
                learner.Language.Remember(3, "dry", true);
                var smith = new Background(3, "smith");
                smith.Language.Recognize("joint", 11);
                smith.Language.Learn("dry", true, true, 6);
                smith.Experienced("dry", seal.Key, 1);
                smith.ExpectTime(day, day + 60);
                var band = new Operation(35, "fit band", 6).Change(11, seal.Key, 1);
                smith.Learned(band);
                town.Define(band, 3);
                town.Add(smith, "smith", 3);
                town.Look(day, 3, 11);
            }
            if (mode == "no time") learner.ExpectClose(11, seal.Key, day + 3);

            // Only the material provider knows which kind of surface binds.
            // Both outcomes spend pitch. Neither one names a person or a task.
            foreach (long value in new[] { 0L, 1L })
            {
                var rule = new Affordance(201 + value, "press", 4).Slot("item")
                    .Require("item", grain, value, value).Require("item", seal, 0, 0)
                    .Change("item", charge, -1);
                if (value == 1) rule.Change("item", seal, 1);
                town.Define(rule, 3);
                town.DescribeMotion(rule.Id, "press down");
            }
            var guide = new Operation(11, "rub", 4)
                .Change(10, charge.Key, -1).Change(10, seal.Key, 1);
            town.Define(guide, 2);
            town.DescribeMotion(guide.Id, "press down");
            other.Learned(guide);
            town.Add(other, "joiner", 2, player: true);
            town.Add(learner, "mender", 2);
            for (long id = 10; id <= 14; id++)
            {
                long place = id == 10 ? 2 : 3;
                town.Put(id, place, grain.Key, id == 11 || id == 14 ? 0 : 1);
                town.Put(id, place, "dye", id == 12 || id == 13 ? 2 : 1);
                town.Put(id, place, seal.Key, 0);
                town.Put(id, place, charge.Key, 1);
                if (id != 10 || mode != "unseen") town.Look((id - 10) * day, 1, id);
            }
            if (mode == "outside help") town.Change(day + 2, 11, seal.Key, 1);
            town.Travel(1, 12, 20, 3);
            town.Look(0, 2, 10);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var a = w.OpenTown(town);
            check(w.TryTownWork(1, 2, 11), "the other person demonstrates only a movement");
            if (mode == "interrupted")
            {
                w.AdvanceToSecond(2);
                check(w.Withdraw(1, 2), "a partial demonstration is not a result");
            }
            w.AdvanceToSecond(day + 2);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(day + 6);
            if (mode == "outside help")
            {
                w.AdvanceToSecond(2 * day + 1);
                var next = a.Proposals.Last(x => x.Actor == 1 && x.Intent.Probe != null).Intent.Probe;
                check(next.Object == 12 && !next.Confirmed && next.Witnesses.Count == 1 &&
                    next.Counterexamples.Count == 0, "a concurrent repair is no evidence of this method");
                continue;
            }
            if (mode != "trace" && mode != "refuse")
            {
                check(a.Worked(1) == 0 && a.Quantity(11, charge.Key) == 1,
                    "no trial without sufficient personal evidence and time");
                continue;
            }
            check(a.Worked(1) == 4 && a.Quantity(11, charge.Key) == 0 && a.Quantity(11, seal.Key) == 0,
                "a plausible guess costs labour and pitch but can fail to seal");
            w.AdvanceToSecond(day + 11);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(day + 30);
            check(a.Spoken.Count >= 3 && a.Spoken[1].Kind == Saying.Counter &&
                a.Spoken[1].Due == day + 26, "the smith proposes a feasible date after the costly failed trial");
            check(mode == "trace" ? a.Kept.Count == 1 && a.Quantity(11, seal.Key) == 1 :
                a.Spoken[2].Kind == Saying.Refuse && !a.Kept.Any() && a.Quantity(11, seal.Key) == 0,
                "the learner's own limit governs whether the new date is acceptable");
            w.AdvanceToSecond(4 * day + 8);
            var probes = a.Proposals.Where(x => x.Actor == 1 && x.Intent.Probe != null)
                .Select(x => x.Intent.Probe).ToArray();
            check(probes.Select(p => p.Object).SequenceEqual(new long[] { 11, 12, 13 }) &&
                !probes[0].Confirmed && probes[2].Confirmed && probes[2].Features.ContainsKey(grain.Key) &&
                !probes[2].Features.ContainsKey("dye") && probes[2].Counterexamples.Count == 1,
                "visible contrast separates a useful property from an incidental resemblance");
            check(a.Quantity(13, seal.Key) == 1 && a.Quantity(14, charge.Key) == 1 &&
                a.Worked(1) == 12, "apply on unfamiliar material and leave an excluded one alone");
        }
        Dates(check);
    }
    static void Dates(Action<bool,string> check)
    {
        foreach (bool agree in new[] { true, false })
        {
            var t = new TownOpening();
            t.Put(12, 1, "clear", 0);
            var traveller = new Background(3, "traveller");
            traveller.Language.Recognize("path", 12);
            var worker = new Background(4, "porter");
            worker.Language.Recognize("path", 12);
            worker.Language.Learn("cross", true, true, 6);
            worker.Experienced("cross", "clear", 1);
            worker.ExpectTime(0, 100);
            var move = new Operation(77, "clear stones", 6).Change(12, "clear", 1);
            worker.Learned(move);
            t.Define(move, 1);
            t.Add(traveller, "traveller", 1, player: true);
            t.Add(worker, "porter", 1);
            t.Look(0, 4, 12);
            var w = Game.OpenWorld(new WorldOptions());
            var log = w.OpenTown(t);
            check(w.Ask(1, 3, 4, 12, "path", "cross", 10), "the player asks for a date");
            w.AdvanceToSecond(7);
            check(!w.AnswerTownRequest(2, 3, w.ReadTownHearing().Single().Id, agree),
                "a fragment cannot settle terms");
            w.AdvanceToSecond(8);
            var counter = w.ReadTownHearing().Single();
            check(counter.Kind == Saying.Counter && counter.Due == 22 && !log.Kept.Any() &&
                w.AnswerTownRequest(2, 3, counter.Id, agree), "a later feasible date needs a fresh decision");
            w.AdvanceToSecond(10);
            w = World.RestoreTown(w.Save(), out log);
            check(w.AnswerTownRequest(2, 3, counter.Id, agree) &&
                !w.AnswerTownRequest(2, 3, counter.Id, !agree) &&
                !w.Ask(2, 3, 4, 12, "path", "cross", 22), "replayed response has one meaning");
            w.AdvanceToSecond(22);
            check(agree ? log.Kept.Count == 1 && log.Receipts.Single().Until == 22 :
                !log.Receipts.Any() && !log.Kept.Any() && log.Spoken.Last().Kind == Saying.Refuse,
                "declining the counter leaves the work undone");
        }
    }
}
