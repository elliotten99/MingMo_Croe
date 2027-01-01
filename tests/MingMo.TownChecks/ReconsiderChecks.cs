using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class ReconsiderChecks
{
    static (World, TownAudit) Scene(bool urgent, bool seen)
    {
        var t = new TownOpening();
        var keeper = new Background(1, "keeper");
        keeper.Care("light");
        keeper.Experienced("light", "lit", 1);
        keeper.Care("call");
        keeper.Experienced("call", "rung", 1);
        keeper.ExpectTime(0, 15);
        keeper.ExpectClose(12, "rung", 6);
        var trim = new Operation(10, "trim wick", 6).Change(11, "trimmed", 1);
        var light = new Operation(11, "light", 2).Require(11, "trimmed", 1).Change(10, "lit", 1);
        var bell = new Operation(12, "ring", 2).Change(12, "rung", 1);
        foreach (var op in new[] { trim, light, bell })
        {
            t.Define(op, 1);
            keeper.Learned(op);
        }
        t.Add(keeper, "keeper", 1);
        t.Put(10, 1, "lit", 0);
        t.Put(11, 1, "trimmed", 0);
        t.Put(12, 1, "rung", 1);
        foreach (var obj in new long[] { 10, 11, 12 }) t.Look(0, 1, obj);
        t.Change(3, urgent ? 12 : 10, urgent ? "rung" : "lit", urgent ? 0 : 1);
        if (seen) t.Look(3, 1, urgent ? 12 : 10);
        var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (w, w.OpenTown(t));
    }

    public static void Run(Action<bool, string> check)
    {
        foreach (bool urgent in new[] { true, false })
        foreach (bool seen in new[] { true, false })
        {
            var (w, a) = Scene(urgent, seen);
            w.AdvanceToSecond(3);
            check(seen == a.Receipts.Any(r => r.Outcome == Result.SetAside) && a.Worked(1) == 3 &&
                a.Quantity(11, "trimmed") == 0, "respond only to personal evidence and retain all paid time");
            if (urgent && seen) w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(11);
            if (!seen)
                check(a.Receipts.First().Until == 6 && a.Receipts.First().Outcome == Result.Done,
                    "an unseen development cannot interrupt a private plan");
            else if (urgent)
                check(a.Worked(1) == 10 && a.Receipts.Select(r => (r.Operation, r.From, r.Until))
                    .SequenceEqual(new[] { (10L, 0L, 3L), (12L, 3L, 5L), (10L, 5L, 8L), (11L, 8L, 10L) }),
                    "ring before the window closes, then finish the remaining work and light the lamp");
            else
                check(a.Worked(1) == 3 && a.Receipts.Count == 1 && a.Quantity(11, "trimmed") == 0,
                    "a witnessed end of the need can stop an unfinished preparation");
        }
    }
}
