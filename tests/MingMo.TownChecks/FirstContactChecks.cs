using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class FirstContactChecks
{
    const long Day = World.SecondsPerDay;

    // The demonstrator acts for a reason of their own. No relationships,
    // requests, preferred helpers or outcomes are supplied at the opening.
    static Background Worker(TownOpening t, long id, long start)
    {
        var p = new Background(id, "boatman");
        p.Care("finish");
        p.Experienced("finish", "round", 1);
        p.Experienced("cross", "clear", 1);
        p.Language.Recognize("landing", 10);
        p.Language.Learn("cross", true, true, 4);
        p.ExpectTime(start, 4 * Day);
        t.Put(20 + id, 1, "round", 0);
        var pass = new Operation(30 + id, "move boat", 4)
            .Require(20 + id, "round", 0, 0).Change(20 + id, "round", 1).Change(10, "clear", 1);
        var help = new Operation(40 + id, "pull rope", 4).Change(10, "clear", 1);
        foreach (var op in new[] { pass, help })
        {
            p.Learned(op);
            t.Define(op, 1);
        }
        t.Look(start, id, 20 + id);
        t.Look(start, id, 10);
        t.Look(2 * Day, id, 10);
        return p;
    }

    public static void Run(Action<bool, string> check)
    {
        foreach (bool reverse in new[] { false, true })
        foreach (string history in new[] { "watched", "late", "elsewhere", "two", "one left", "changed alone" })
        {
            bool two = history == "two" || history == "one left";
            var t = new TownOpening();
            t.Put(10, 1, "clear", 0);
            var first = Worker(t, 1, history == "changed alone" ? 3 * Day : 0);
            var traveller = new Background(3, "passenger");
            traveller.Care("cross");
            traveller.Experienced("cross", "clear", 1);
            traveller.Language.Recognize("landing", 10);
            traveller.ExpectTime(2 * Day, 4 * Day);
            if (reverse) t.Add(first, "first", 1);
            t.Add(traveller, "passenger", 1);
            if (two)
            {
                t.Add(Worker(t, 2, Day), "second", 1);
                t.Change(Day, 10, "clear", 0);
                t.Look(Day, 3, 10);
                if (history == "one left") t.Travel(1, Day + 20, 3 * Day, 1);
            }
            if (!reverse) t.Add(first, "first", 1);
            if (history == "changed alone")
            {
                t.Change(4, 10, "clear", 1);
                t.Look(5, 3, 10);
            }
            if (history == "elsewhere") t.Travel(3, 2, 6, 1);
            t.Look(history == "late" ? 5 : 0, 3, 10);
            t.Change(2 * Day, 10, "clear", 0);
            t.Look(2 * Day, 3, 10);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var log = w.OpenTown(t);
            w.AdvanceToSecond(2 * Day);
            check(!log.Spoken.Any() && log.Worked(3) == 0,
                "watching an effect does not supply a method or start a request on its own");
            w.AdvanceToSecond(2 * Day + 15);
            long asked = history == "watched" ? 1 : history == "one left" ? 2 : 0;
            check(asked == 0 ? log.Spoken.Count == 0 && log.Quantity(10, "clear") == 0 :
                log.Spoken.Count == 2 && log.Spoken[0].Speaker == 3 && log.Spoken[0].To == asked &&
                log.Spoken[1].Kind == Saying.Accept && log.Kept.Single() == log.Spoken[1].Id &&
                log.Receipts.Last().Operation == 40 + asked && log.Quantity(10, "clear") == 1,
                "only one present, personally witnessed helper provides a basis for a first approach");
        }
    }
}
