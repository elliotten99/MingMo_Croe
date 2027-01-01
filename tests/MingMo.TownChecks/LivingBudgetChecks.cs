using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class LivingBudgetChecks
{
    const long Day = World.SecondsPerDay;

    static (World, TownAudit) Start()
    {
        var t = new TownOpening();
        var person = new Background(1, "watch");
        var visitor = new Background(2, "boatman");
        var share = new Provision(1, 1, "water", 0, 0);
        for (int day = 0; day < 3; day++)
        {
            var dawn = day * Day;
            share.IntakeNeed(10 + day, dawn, dawn + Day, 2);
            share.Expect("delivery", 20 + day, 0, 1, 1, dawn + 100, 2, 2);
        }
        person.DependOn(10, share, "stay supplied", "delivery");
        person.Care("stay supplied");
        person.Care("relief");
        person.Experienced("relief", "thirst", 0);
        person.ExpectTime(0, 3 * Day);
        t.Put(10, 1, "water", 0);
        t.Put(11, 1, "well", 6);
        t.Put(12, 1, "keg", 2);
        var draw = new Operation(1, "draw", 5).Change(11, "well", -2).Change(10, "water", 2);
        var serve = new Operation(2, "pour", 5).Change(12, "keg", -2).Change(10, "water", 2);
        var drink = new Operation(3, "drink", 3).Change(10, "water", -2);
        t.Define(draw, 1);
        t.Define(serve, 1);
        t.Define(drink, 1, drinker: 1, intake: 2, light: true);
        person.Learned(draw);
        person.Learned(drink.Change(1, "thirst", -1));
        visitor.Learned(serve);
        t.Add(person, "watch", 1, body: new Body(8, 12, 4, 2, Day / 2, 2, 1, 1));
        t.SenseReserve(1, 7, "thirst");
        t.Add(visitor, "boatman", 1, player: true);
        t.Look(0, 1, 10);
        t.Look(0, 1, 11);
        t.Look(0, 2, 12);
        t.Look(0, 2, 10);
        var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (world, world.OpenTown(t));
    }

    public static void Run(Action<bool, string> check)
    {
        var (w, log) = Start();
        w.AdvanceToSecond(99);
        check(log.Quantity(10, "water") == 0 && !log.Receipts.Any(), "expected deliveries are not real provisions");
        w.AdvanceToSecond(106);
        check(log.Receipts.Single().From == 100 && log.Quantity(11, "well") == 4,
            "an expected delivery falling through can reopen work without a new order or inspection");
        w.AdvanceToSecond(Day + 95);
        check(log.Receipts.Count == 2 && log.Quantity(10, "water") == 0,
            "drinking meets this day's requirement without creating a second demand");
        var fork = World.RestoreTown(w.Save(), out var other);
        check(w.TryTownWork(1, 2, 2), "visitor can bring the second day's supply");
        w.AdvanceToSecond(Day + 97);
        w = World.RestoreTown(w.Save(), out log);
        w.AdvanceToSecond(3 * Day);
        fork.AdvanceToSecond(3 * Day);
        check(log.Receipts.Where(r => r.Operation == 1).Select(r => r.From)
                .SequenceEqual(new[] { 100L, 2 * Day + 100 }) &&
            log.Receipts.Count(r => r.Operation == 3) == 3 && log.Quantity(10, "water") == 0 &&
            log.Quantity(11, "well") == 2 && log.Quantity(12, "keg") == 0,
            "only the two missed deliveries require personal work, each day consumes one real portion");
        check(other.Quantity(11, "well") == 0 && other.Quantity(12, "keg") == 2 &&
            other.Worked(1) == log.Worked(1) + 5 && other.Receipts.Count(r => r.Operation == 3) == 3,
            "the alternative life pays the extra effort and exhausts a different supply");
    }
}
