using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

internal static class PracticeChecks
{
    // The keeper knows one brazier and how to cut kindling, but no
    // procedure for the other rooms. Each attempt spends real wood.
    const long Day = World.SecondsPerDay;
    public static void Run(Action<bool, string> check)
    {
        Weaving(check);
        foreach (var mode in new[] { "practice", "once", "cold", "short" })
        {
            var t = new TownOpening();
            var keeper = new Background(1, "keeper");
            keeper.Care("warmth");
            keeper.Experienced("warmth", "warm", 1);
            t.Add(keeper, "keeper", 1);
            t.Put(20, 1, "wood", mode == "short" ? 2 : 3);
            t.Put(21, 1, "wrap", 1);
            t.Look(0, 1, 20);
            for (int n = 0; n < 4; n++)
            {
                long room = 10 + n;
                long morning = n * Day;
                keeper.ExpectTime(morning, morning + 12);
                t.Put(room, 1, "warm", 0);
                t.Put(room, 1, "flue", 1);
                t.Put(room, 1, "kindling", n == 0 ? 1 : 0);
                if (n != 2 || mode != "once") t.Look(morning, 1, room);
                var light = new Operation(30 + n, "light", 3).Change(room, "kindling", -1);
                if (n != 3 || mode != "cold") light.Change(room, "warm", 1);
                t.Define(light, 1);
                t.DescribeMotion(light.Id, "turn damper");
                if (n == 0) keeper.Learned(light);
                else
                {
                    var split = new Operation(40 + n, "split", 2).Change(20, "wood", -1)
                        .Require(room, "kindling", 0, 0).Change(room, "kindling", 1);
                    keeper.Learned(split);
                    t.Define(split, 1);
                }
            }
            var wrap = new Operation(50, "wrap", 5).Change(21, "wrap", -1).Change(13, "warm", 1);
            keeper.Learned(wrap);
            t.Define(wrap, 1);
            t.Look(3 * Day, 1, 21);
            var w = Game.OpenWorld(new WorldOptions());
            var log = w.OpenTown(t);
            w.AdvanceToSecond(Day + 3);
            check(log.Quantity(20, "wood") == (mode == "short" ? 1 : 2) &&
                log.Quantity(11, "kindling") == 1 && log.Quantity(11, "warm") == 0,
                "making fuel has a cost and cannot establish a successful heating method");
            w = World.RestoreTown(w.Save(), out log);
            w.AdvanceToSecond(3 * Day + 1);
            var next = log.Proposals.Single(p => p.Actor == 1 && p.At == 3 * Day).Intent;
            bool habitual = mode == "practice" || mode == "cold";
            check(next.Automatic == habitual && next.Step?.Id == (habitual ? 43 : 50),
                "two independent uses can suggest the composite method when the inputs still exist");
            w.AdvanceToSecond(3 * Day + 5);
            bool cold = mode == "cold";
            check(log.Quantity(13, "warm") == (cold ? 0 : 1) &&
                log.Quantity(20, "wood") == (mode == "once" ? 2 : 0),
                "the prediction does not supply heat or refund fuel");
            w = World.RestoreTown(w.Save(), out log);
            w.AdvanceToSecond(3 * Day + 12);
            check(log.Quantity(13, "warm") == 1 && log.Quantity(21, "wrap") == (mode == "practice" ? 1 : 0) &&
                log.Worked(1) == (cold ? 23 : mode == "once" ? 13 : 18),
                "the failed attempt and a different response both cost time");
        }
    }

    // The first three pieces admit two explanations. The worker sees
    // another person's results, then risks a strip of their own to tell
    // the explanations apart. No one supplies a rule about which traits matter.
    static void Weaving(Action<bool, string> check)
    {
        var t = new TownOpening();
        var visitor = new Background(1, "visitor");
        var worker = new Background(2, "weaver");
        worker.Care("fit");
        worker.Experienced("fit", "width", 3);
        worker.ExpectTime(10, 12);
        worker.ExpectTime(Day, Day + 2);
        t.Add(visitor, "visitor", 1, player: true);
        t.Add(worker, "weaver", 1);
        t.Put(20, 1, "strip", 5);
        t.Look(0, 1, 20);
        t.Look(0, 2, 20);
        void Piece(long id, long damp, long loose, long fine, long gain)
        {
            t.Put(id, 1, "width", 1);
            t.Put(id, 1, "damp", damp);
            t.Put(id, 1, "loose", loose);
            t.Put(id, 1, "fine", fine);
            var stretch = new Operation(id + 100, "stretch", 2)
                .Change(id, "width", gain).Change(20, "strip", -1);
            if (id == 11)
            {
                // Two pieces stretched in the same frame are still only
                // one demonstration, even with a reading from each.
                foreach (string field in new[] { "width", "damp", "loose", "fine" })
                    t.Put(16, 1, field, 1);
                t.Look(0, 1, 16);
                t.Look(0, 2, 16);
                stretch.Change(16, "width", gain);
            }
            t.Define(stretch, 1);
            t.DescribeMotion(stretch.Id, "draw across");
            if (id <= 13)
            {
                visitor.Learned(stretch);
                t.Look(0, 1, id);
                worker.ExpectClose(id, "width", 8);
            }
            t.Look(id <= 13 ? 0 : id == 14 ? 10 : Day, 2, id);
        }
        Piece(11, 1, 1, 1, 2);
        Piece(12, 0, 1, 1, 1);
        Piece(13, 1, 0, 0, 1);
        Piece(14, 1, 0, 1, 1);
        Piece(15, 1, 1, 0, 2);
        var world = Game.OpenWorld(new WorldOptions());
        var log = world.OpenTown(t);
        for (long n = 1; n <= 3; n++)
        {
            check(world.TryTownWork(n, 1, 110 + n), "the visitor works on their own piece");
            world.AdvanceToSecond(n * 2);
        }
        world.AdvanceToSecond(11);
        var guess = log.Proposals.Single(p => p.Actor == 2 && p.At == 10).Intent.Probe;
        check(guess.Discriminates && guess.Hypotheses.Count(h => h.Viable && h.Conditions.Count == 2) == 2 &&
            guess.Witnesses.Count == 1 && guess.OwnWitnesses.Count == 0 && guess.ObservedWitnesses.Count == 3,
            "several things changed together and the observer has not yet tested either explanation");
        world = World.RestoreTown(world.Save(), out log);
        world.AdvanceToSecond(Day + 2);
        var revised = log.Proposals.Single(p => p.Actor == 2 && p.At == Day).Intent.Probe;
        var kept = revised.Hypotheses.Single(h => h.Viable);
        check(kept.Conditions.Count == 2 && kept.Conditions.ContainsKey("loose") &&
            kept.Conditions.ContainsKey("damp") && revised.OwnWitnesses.Count == 1 &&
            !revised.Confirmed && log.Worked(2) == 4 && log.Quantity(14, "width") == 2 &&
            log.Quantity(20, "strip") == 0 && log.Quantity(15, "width") == 3,
            "the failed piece cost a strip and changed the next prediction without proving it");
    }
}
