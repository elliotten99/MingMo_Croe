using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class TimberChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (bool reverse in new[] { false, true })
        {
            var mind = new Methods();
            mind.Value("repair");
            mind.Experience("repair", "plank", 2);
            mind.See(4, "plank", 0);
            mind.See(4, "log", 1);
            mind.See(5, "unused", 1);
            var saw = new Operation(41, "saw", 1).Change(4, "log", -1).Change(4, "plank", 1);
            var redeem = new Operation(42, "redeem old agreement", 1).UseOnce(5, "unused")
                .Change(4, "plank", -1).Change(4, "log", 2);
            foreach (int available in new[] { 3, 4 })
                InTown(check, reverse ? redeem : saw, reverse ? saw : redeem, available);
            mind.Learn(reverse ? redeem : saw);
            mind.Learn(reverse ? saw : redeem);
            var goal = mind.Concerns().Single();
            check(mind.Plans(goal, 3).Count == 0, "a plank must be sawn before redeeming it");
            check(mind.Plans(goal, 4).Any(r => r.Seconds == 4 &&
                r.Steps.Select(o => o.Id).SequenceEqual(new long[] { 41, 42, 41, 41 })),
                "trade the first plank for two logs and saw each with the same tool");
            // After the first cut the only plank must be traded away.
            // Remembering an infeasibly slow source must not hide the exchange.
            mind.See(4, "log", 0);
            mind.See(4, "plank", 1);
            mind.Learn(new Operation(43, "fetch distant logs", 6).Change(4, "log", 2));
            check(mind.Plans(goal, 3).Any(r => r.Steps.Select(o => o.Id)
                .SequenceEqual(new long[] { 42, 41, 41 })), "replace stock spent on the missing input");
            mind.Forget(43);
            mind.See(4, "log", 1);
            mind.See(4, "plank", 0);
            mind.See(5, "unused", 0);
            check(mind.Plans(goal, 8).Count == 0, "an old agreement already redeemed supplies no logs");
            mind.See(5, "unused", 1);
            mind.See(4, "log", 0);
            check(mind.Plans(goal, 8).Count == 0, "a promise of logs cannot supply its own first plank");
            mind.See(4, "log", 1);
            mind.Experience("repair", "plank", 3);
            var third = mind.Concerns().Single(a => a.Target == 3);
            check(mind.Plans(third, 8).Count == 0, "a second exchange would need a fresh agreement");
        }
    }

    static void InTown(Action<bool, string> check, Operation first, Operation second, int available)
    {
        var town = new TownOpening();
        var carpenter = new Background(7, "carpenter");
        carpenter.Care("repair");
        carpenter.Experienced("repair", "plank", 2);
        carpenter.ExpectTime(0, available);
        foreach (var op in new[] { first, second }) { carpenter.Learned(op); town.Define(op, 1); }
        town.Put(4, 1, "plank", 0);
        town.Put(4, 1, "log", 1);
        town.Put(5, 1, "unused", 1);
        town.Add(carpenter, "carpenter", 1);
        town.Look(0, 7, 4);
        town.Look(0, 7, 5);
        var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        var audit = world.OpenTown(town);
        bool Stock(long boards, long logs, long unused) => audit.Quantity(4, "plank") == boards &&
            audit.Quantity(4, "log") == logs && audit.Quantity(5, "unused") == unused;
        if (available == 3)
        {
            world.AdvanceToSecond(4);
            check(audit.Receipts.Count == 0 && audit.Worked(7) == 0 && Stock(0, 1, 1),
                "three seconds cannot cover the trade and all three cuts");
            return;
        }

        int at = 0;
        foreach (var (op, boards, logs, unused) in new[] { (41, 1, 0, 1), (42, 0, 2, 0),
            (41, 1, 1, 0), (41, 2, 0, 0) })
        {
            world.AdvanceToSecond(++at);
            var receipt = audit.Receipts.SingleOrDefault(r => r.From == at - 1);
            check(receipt != null && receipt.Actor == 7 && receipt.Operation == op &&
                receipt.Until == at && receipt.Outcome == Result.Done &&
                audit.Receipts.Select(r => r.Attempt).Distinct().Count() == at &&
                audit.Worked(7) == at && Stock(boards, logs, unused),
                $"learned {first.Id} first, second {at} must pay once for operation {op}");
        }
    }
}
