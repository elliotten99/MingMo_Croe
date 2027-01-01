using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class LightUseChecks
{
    static (World World, TownAudit Log) Start(long reserve, bool light, bool pause = false, bool denied = false,
        long basal = 2)
    {
        var town = new TownOpening();
        var person = new Background(1, "traveller");
        person.ExpectTime(0, 60);
        person.Care("relief");
        person.Experienced("relief", "dryness", 0);
        var sip = new Operation(1, "sip", 2).Change(11, "cup", -2);
        town.Define(sip, 1, denied ? Authority.Issue : Authority.Unrestricted,
            drinker: 1, intake: 2, light: light);
        person.Learned(sip.Change(1, "dryness", -1));
        town.Add(person, "traveller", 1, body: new Body(reserve, 9, 5, 2, 10, basal, 1, 1));
        town.SenseReserve(1, 6, "dryness");
        town.Put(11, 1, "cup", 2);
        town.Look(0, 1, 11);
        if (pause) town.Occupy(1, 1, 3, false);
        var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (world, world.OpenTown(town));
    }

    public static int Run()
    {
        int passed = 0;
        void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
            ++passed;
        }

        foreach (bool restore in new[] { false, true })
        {
            var (world, log) = Start(5, true);
            world.AdvanceToSecond(1);
            var body = log.Condition(1);
            Check(!body.CanWork && body.CanTake && body.Fraction == 9 && !log.Receipts.Any() &&
                log.Quantity(11, "cup") == 2, "light use crosses the labour floor without early intake");
            if (restore) world = World.RestoreTown(world.Save(), out log);
            world.AdvanceToSecond(2);
            var done = log.Receipts.Single();
            Check(done.Outcome == Result.Done && log.Worked(1) == 2 && log.Quantity(11, "cup") == 0 &&
                log.Condition(1).Reserve == 6 && log.Condition(1).Fraction == 8,
                "the two seconds of light use and one real portion survive a save");
            log.Retry(done.Attempt, done.Actor, done.Operation);
            Check(log.Receipts.Count == 1 && log.Condition(1).Reserve == 6 && log.Condition(1).Fraction == 8,
                "replaying a receipt cannot supply another portion");
        }

        foreach (bool light in new[] { false, true })
        {
            var (world, log) = Start(4, light);
            world.AdvanceToSecond(2);
            Check(log.Worked(1) == (light ? 2 : 0) && log.Quantity(11, "cup") == (light ? 0 : 2) &&
                log.Condition(1).Reserve == (light ? 5 : 3) && log.Condition(1).Fraction == 8,
                "a weak person can start only the light version of the same operation");
        }

        foreach (bool light in new[] { false, true })
        {
            var (world, log) = Start(light ? 2 : 5, light);
            world.AdvanceToSecond(2);
            var stop = log.Receipts.Single();
            Check(stop.Outcome == Result.Exhausted && stop.Until == 1 && log.Worked(1) == 1 &&
                stop.Changes.Count == 0 && log.Quantity(11, "cup") == 2 && !log.Condition(1).CanWork &&
                log.Condition(1).CanTake == !light, "each kind stops on the first second below its own floor");
        }

        {
            var (world, log) = Start(4, true, basal: 21);
            world.AdvanceToSecond(2);
            Check(!log.Condition(1).Alive && log.Worked(1) == 2 && log.Receipts.Single().Outcome == Result.Exhausted &&
                log.Quantity(11, "cup") == 2, "depletion cannot be reversed by a late intake");
        }
        {
            var (world, log) = Start(4, true, pause: true);
            world.AdvanceToSecond(4);
            Check(log.Receipts.Select(r => r.Outcome).SequenceEqual(new[] { Result.Interrupted, Result.Done }) &&
                log.Worked(1) == 2 && log.Quantity(11, "cup") == 0 && log.Condition(1).Reserve == 5 &&
                log.Condition(1).Fraction == 6, "interruption preserves effort and charges the portion once");
        }
        {
            var (world, log) = Start(4, true, denied: true);
            world.AdvanceToSecond(2);
            Check(log.Receipts.Single().Outcome == Result.Ineffective && log.Worked(1) == 2 &&
                log.Quantity(11, "cup") == 2 && log.Condition(1).Reserve == 3 &&
                log.Condition(1).Fraction == 8, "a light attempt still needs the right to take the portion");
        }
        return passed;
    }
}
