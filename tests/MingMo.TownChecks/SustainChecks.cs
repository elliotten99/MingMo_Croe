using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

internal static class SustainChecks
{
    public static void Run(Action<bool, string> check)
    {
        // A real drink before work, a patient who needs relief throughout
        // the night and a chance to earn that closes during the watch.
        const long start = World.SecondsPerDay - 9;
        foreach (bool interrupted in new[] { false, true })
        {
            var t = new TownOpening();
            var hand = new Background(1, "hand");
            hand.ExpectTime(start, start + 40);
            hand.Care("drink");
            hand.Experienced("drink", "thirst", 0);
            hand.ExpectClose(1, "thirst", start + 2);
            hand.Care("relief");
            hand.Experienced("relief", "cool", 1);
            hand.AssociateTime("relief", 11, "begin", "end");
            hand.Care("earn");
            hand.Experienced("earn", "wages", 1);
            hand.ExpectClose(12, "wages", start + 11);

            var cup = new Operation(31, "drink", 2).Change(10, "water", -2);
            t.Define(cup, 1, drinker: 1, intake: 2, light: true);
            hand.Learned(cup.Change(1, "thirst", -1));
            var cloth = new Operation(32, "wet cloth", 3).Change(10, "water", -1)
                .Change(11, "cool", 1).Lasts(11, "cool", 10);
            var weave = new Operation(33, "weave", 5).Change(12, "wages", 1);
            foreach (var op in new[] { cloth, weave }) { hand.Learned(op); t.Define(op, 1); }
            t.Add(hand, "hand", 1, body: new Body(5, 12, 3, 2, 1000000, 2, 1, 1));
            t.SenseReserve(1, 6, "thirst");
            t.Put(10, 1, "water", 5);
            t.Put(11, 1, "cool", 0);
            t.Put(11, 1, "begin", start + 5);
            t.Put(11, 1, "end", start + 35);
            t.Put(12, 1, "wages", 0);
            foreach (long id in new long[] { 10, 11, 12 }) t.Look(start, 1, id);
            if (interrupted) t.Occupy(1, start + 14, start + 18, false);
            t.Track(new ConditionWindow(1, 11, "cool", 1, start + 5, start + 35));

            var world = Game.OpenWorld(new WorldOptions());
            var log = world.OpenTown(t);
            world.AdvanceToSecond(World.SecondsPerDay);
            check(log.Condition(1).Reserve == 6 && log.Quantity(10, "water") == 2 &&
                log.Quantity(11, "cool") == 1 && log.Quantity(12, "wages") == 0 && log.Worked(1) == 9,
                "at midnight the water is spent and the weaving is still unfinished");
            world = World.RestoreTown(world.Save(), out log);
            world.AdvanceToSecond(start + 18);
            check(log.Quantity(12, "wages") == 1 && log.Quantity(11, "cool") == (interrupted ? 0 : 1) &&
                log.Quantity(10, "water") == (interrupted ? 2 : 1),
                "a cut short attempt does not wet the cloth or erase wages");
            world = World.RestoreTown(world.Save(), out log);
            world.AdvanceToSecond(start + 40);
            var uses = log.Receipts.Where(r => r.Operation == 32 && r.Outcome == Result.Done);
            check(log.ClosedConditions.Single().FirstUnmetAt == (interrupted ? start + 15 : (long?)null) &&
                uses.Select(r => r.Until - start).SequenceEqual(interrupted
                    ? new long[] { 5, 21, 31 } : new long[] { 5, 15, 25 }) &&
                log.Quantity(10, "water") == 0 && log.Worked(1) == (interrupted ? 18 : 16),
                "the next use follows actual relief, without repairing the earlier gap");
        }
    }
}
