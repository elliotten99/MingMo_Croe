using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

internal static class CommitmentChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (string mode in new[] { "exact", "short", "last", "later", "later last", "interrupt",
            "three", "three last", "split", "whole" })
        {
            bool later = mode.StartsWith("later", StringComparison.Ordinal);
            bool interrupt = mode == "interrupt";
            bool scarce = mode == "last" || mode == "later last";
            bool three = mode == "three" || mode == "three last";
            bool split = mode == "split" || mode == "whole";
            bool tryFirst = !scarce && mode != "short" && !three && mode != "split";
            long end = interrupt ? 25 : mode == "short" ? 21 : 22;
            var t = new TownOpening();
            var guest = new Background(1, "boatman");
            var worker = new Background(2, "joiner");
            worker.Care("seal");
            worker.Experienced("seal", "dry", 1);
            worker.Experienced("bind", "bound", 1);
            worker.Language.Recognize("chest", 12);
            worker.Language.Learn("bind", true, true, 6);
            worker.Language.Learn("paint", false, true, 1);
            long start = three ? 23 : 11;
            worker.ExpectClose(11, "dry", start + (interrupt ? 8 : 5));
            worker.ExpectTime(start, three ? (mode == "three" ? 41 : 60) : split ? 18 : later ? 16 : end);
            if (later || split) worker.ExpectTime(20, mode == "split" ? 24 : 26);

            // The demonstration and the promised repair draw from one pot.
            // Only the boatman knows how he sealed the first piece.
            var sample = new Operation(31, "press", 5).Change(10, "dry", 1).Change(13, "pitch", -1);
            var test = new Operation(32, "press", 5).Change(11, "dry", 1).Change(13, "pitch", -1);
            var bind = new Operation(33, "bind", split ? 4 : 6).Change(12, "bound", 1).Change(13, "pitch", -1);
            if (split)
            {
                // Two seconds left here and four later cannot launch a
                // route which the worker needs six continuous seconds to plan.
                var prepare = new Operation(34, "prepare", 2).Change(12, "ready", 1);
                t.Put(12, 1, "ready", 0);
                worker.Learned(prepare);
                t.Define(prepare, 1);
                bind.Require(12, "ready", 1);
            }
            if (three)
            {
                // Each job still fits individually after the trial. Together
                // they require all eighteen seconds or the last three drops.
                worker.ExpectClose(12, "bound", 34);
                foreach (long id in new long[] { 14, 15 })
                {
                    worker.Language.Recognize("box" + id, id);
                    worker.ExpectClose(id, "bound", (mode == "three" ? 35 : 41) + (id - 14) * (mode == "three" ? 6 : 7));
                    var repair = new Operation(30 + id, "bind", 6).Change(id, "bound", 1).Change(13, "pitch", -1);
                    worker.Learned(repair);
                    t.Define(repair, 1);
                    t.Put(id, 1, "bound", 0);
                    t.Look(0, 2, id);
                }
            }
            guest.Learned(sample);
            worker.Learned(bind);
            foreach (var op in new[] { sample, test, bind }) t.Define(op, 1);
            t.DescribeMotion(31, "press");
            t.DescribeMotion(32, "press");
            t.Add(guest, "guest", 1, player: true);
            t.Add(worker, "shop", 1);
            foreach (long id in new long[] { 10, 11 })
            {
                t.Put(id, 1, "dry", 0);
                t.Put(id, 1, "grain", 1);
                t.Put(id, 1, "dye", id == 10 ? 0 : 1);
            }
            t.Put(12, 1, "bound", 0);
            long initial = mode == "three" ? 5 : mode == "three last" ? 4 : scarce ? 2 : 3;
            t.Put(13, 1, "pitch", initial);
            foreach (long id in new long[] { 10, 11, 12, 13 }) t.Look(0, 2, id);
            t.Look(0, 1, 10);
            t.Look(0, 1, 13);
            var w = Game.OpenWorld(new WorldOptions());
            var log = w.OpenTown(t);
            check(w.TryTownWork(1, 1, 31), "the guest demonstrates the movement");
            w.AdvanceToSecond(5);
            check(w.Ask(2, 1, 2, 12, "chest", "bind"), "the guest requests a separate repair");
            w.AdvanceToSecond(11);
            if (three)
                foreach (long id in new long[] { 14, 15 })
                {
                    check(w.Ask(id, 1, 2, id, "box" + id, "bind"), "another independent request");
                    w.AdvanceToSecond(w.ElapsedSeconds + 6);
                }
            var promises = log.Spoken.Where(s => s.Kind == Saying.Accept && s.Complete).Select(s => s.Id).ToArray();
            check(promises.Length == (three ? 3 : 1) && !log.Kept.Any() && log.Worked(2) == 0,
                "the promise precedes both choices");
            if (interrupt)
            {
                check(w.Ask(3, 1, 2, 12, "chest", "paint"), "another request takes time to reach the worker");
                w.AdvanceToSecond(14);
                check(log.Receipts.Any(r => r.Operation == 32 && r.Outcome == Result.Interrupted &&
                    r.From == 11 && r.Until == 14) && log.Quantity(13, "pitch") == 2,
                    "the interrupted trial spent three seconds but consumed no pitch yet");
                w = World.RestoreTown(w.Save(), out log);
            }
            w.AdvanceToSecond(three ? 60 : 27);
            var attempts = log.Proposals.Where(p => p.Actor == 2 && p.Intent.Probe != null).ToArray();
            check(attempts.Length == (interrupt ? 2 : tryFirst ? 1 : 0) &&
                attempts.All(p => p.Intent.Probe.Object == 11),
                "only an affordable attempt on the unfamiliar joint is proposed: " + mode);
            if (interrupt)
                check(log.Spoken.Last().Kind == Saying.Refuse && log.Spoken.Last().Complete &&
                    attempts.Length == 2 && attempts[0].Intent.Step.Id == attempts[1].Intent.Step.Id &&
                    attempts[1].Intent.ExpectedFinish == 19,
                    "the answer consumes three seconds and the original trial has two left");
            var trials = log.Receipts.Where(r => r.Operation == 32 && r.Outcome == Result.Done).ToArray();
            check(tryFirst ? trials.Length == 1 && trials[0].From == (interrupt ? 17 : 11) &&
                trials[0].Until == (interrupt ? 19 : 16) : !log.Receipts.Any(r => r.Operation == 32),
                "a trial needs time and pitch beyond the repair, counting paid effort once: " + mode);
            check(log.Kept.OrderBy(id => id).SequenceEqual(promises) && log.Quantity(12, "bound") == 1 &&
                log.Quantity(11, "dry") == (tryFirst ? 1 : 0) && log.Quantity(13, "pitch") == initial - 1 - promises.Length - trials.Length &&
                log.Worked(2) == 6 * promises.Length + (tryFirst ? 5 : 0),
                "one real repair and only the affordable trial are charged: " + mode);
        }
    }
}
