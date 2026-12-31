using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class RepeatChecks
{
    public static void Run(Action<bool, string> check)
    {
        var opening = new TownOpening();
        void Add(long id, bool single = false, long gap = 2, Authority authority = Authority.Unrestricted)
        {
            var keeper = new Background(id, "lock keeper");
            keeper.Care("clear");
            keeper.Experienced("clear", "obstruction", 0);
            keeper.ExpectTime(0, 10);
            var lift = new Operation(id, "lift", 5).Change(id, "obstruction", -1)
                .Change(id, "charges", -1);
            if (single) lift.UseOnce(id, "intact");
            keeper.Learned(lift);
            opening.Put(id, id, "obstruction", gap);
            opening.Put(id, id, "charges", 2);
            opening.Put(id, id, "intact", 1);
            opening.Define(lift, id, authority);
            if (authority != Authority.Unrestricted) opening.Allow(id, id, 0, 10);
            opening.Add(keeper, $"lock keeper {id}", id);
            opening.Look(0, id, id);
        }
        Add(1);
        Add(2, single: true);
        Add(3, single: true, gap: 1);
        Add(4);
        Add(5, authority: Authority.Issue);
        Add(6, authority: Authority.Use);
        opening.Change(7, 4, "charges", 0);
        opening.Track(new CompletionWindow(10, 1, 1, 1, "obstruction", 1, 5));
        opening.Track(new CompletionWindow(11, 1, 1, 1, "obstruction", 0, 10, from: 5));
        var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        var a = world.OpenTown(opening);
        world.AdvanceToSecond(5);
        var first = a.Receipts.Single(x => x.Actor == 1);
        check(first.Until == 5 && a.Quantity(1, "obstruction") == 1 &&
            a.ClosedWindows.Single().Attempt == first.Attempt, "one paid use in the first window");
        check(a.Worked(2) == 0 && a.Quantity(2, "intact") == 1 &&
            a.Worked(3) == 5 && a.Quantity(3, "intact") == 0, "only an intact seal can be spent");
        world.AdvanceToSecond(10);
        var second = a.Receipts.Single(x => x.Actor == 1 && x.From == 5);
        check(second.Operation == first.Operation && second.Attempt != first.Attempt &&
            a.ClosedWindows.Single(x => x.Id == 11).Attempt == second.Attempt &&
            a.Retry(first.Attempt, 1, 1) == first && a.Retry(second.Attempt, 1, 1) == second &&
            a.Worked(1) == 10 && a.Quantity(1, "charges") == 0 && a.Quantity(1, "obstruction") == 0,
            "two executions pay twice, reading either receipt pays nothing");
        WorkReceipt Last(long id) => a.Receipts.Single(r => r.Actor == id && r.From == 5);
        check(Last(4).Outcome == Result.Blocked && a.Worked(4) == 7 && a.Quantity(4, "obstruction") == 1,
            "lost fuel interrupts only the second lift");
        check(Last(5).Outcome == Result.Ineffective && a.Quantity(5, "obstruction") == 1 &&
            Last(6).Outcome == Result.UnauthorizedUse && a.Quantity(6, "obstruction") == 0 &&
            a.Worked(5) == 10 && a.Worked(6) == 10, "recheck permission on each use at its real completion");

        foreach (bool grant in new[] { false, true })
        {
            var town = new TownOpening();
            var keeper = new Background(7, "gate keeper");
            keeper.Care("passage");
            keeper.Experienced("passage", "closed", 0);
            keeper.ExpectTime(0, 5);
            var open = new Operation(71, "open one gate", 2).Require(8, "keys", 1, 1)
                .Change(8, "keys", -1).Change(9, "closed", -1);
            var issue = new Operation(72, "issue spare key", 1).Require(8, "keys", 0, 0)
                .Change(8, "keys", 1).UseOnce(8, "spare");
            keeper.Learned(open);
            keeper.Learned(issue);
            town.Put(8, 1, "keys", 1);
            town.Put(8, 1, "spare", 1);
            town.Put(9, 1, "closed", 2);
            town.Define(open, 1);
            town.Define(issue, 1, Authority.Issue);
            town.Allow(7, 72, 0, grant ? 4 : 3);
            town.Add(keeper, "keeper", 1);
            town.Look(0, 7, 8);
            town.Look(0, 7, 9);
            var clock = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var audit = clock.OpenTown(town);
            clock.AdvanceToSecond(2);
            check(audit.Worked(7) == 2 && audit.Quantity(9, "closed") == 1 &&
                audit.Quantity(8, "keys") == 0 && audit.Quantity(8, "spare") == 1,
                "use the key in hand before requesting the spare");
            clock.AdvanceToSecond(3);
            var middle = audit.Receipts.Single(r => r.Operation == 72);
            check(middle.From == 2 && middle.Until == 3 && audit.Worked(7) == 3 &&
                middle.Outcome == (grant ? Result.Done : Result.Ineffective) &&
                audit.Quantity(8, "keys") == (grant ? 1 : 0) && audit.Quantity(8, "spare") == (grant ? 0 : 1),
                "the intervening issue still has to pass a live authority check");
            clock.AdvanceToSecond(5);
            check(audit.Worked(7) == (grant ? 5 : 3) && audit.Quantity(8, "keys") == 0 &&
                audit.Quantity(9, "closed") == (grant ? 0 : 1) && audit.Receipts.Count == (grant ? 3 : 2) &&
                audit.Retry(middle.Attempt, 7, 72) == middle,
                "only the actual spare can open the second gate, paid work remains either way");
        }

        // The deficit can move from left to right and back in two separate
        // exchanges. Comparing only adjacent uses misses this longer cycle.
        foreach (long cost in new long[] { 1, 2 })
        {
            var mind = new Methods();
            mind.See(10, "work", 0);
            mind.Value("finish");
            mind.Experience("finish", "work", 1);
            mind.See(11, "left", 0);
            mind.See(12, "right", 0);
            mind.Learn(new Operation(11, "exchange", 1).Change(11, "left", 1).Change(12, "right", -cost));
            mind.Learn(new Operation(12, "return", 1).Change(12, "right", 1).Change(11, "left", -1));
            mind.Learn(new Operation(13, "use", 1).Change(11, "left", -2).Change(10, "work", 1));
            check(mind.Plans(mind.Concerns().Single(), long.MaxValue).Count == 0,
                "even an unlimited window cannot fund a cycle of equal or growing deficits");
        }
    }
}
