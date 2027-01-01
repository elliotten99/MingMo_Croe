using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class ResponseChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (var mode in new[] { "tight", "plenty", "unknown", "depart", "late", "prepare" })
        {
            var t = new TownOpening();
            var worker = new Background(1, "watch");
            worker.Care("secure");
            worker.Experienced("secure", "latched", 1);
            worker.Experienced("serve", "ready", 1);
            worker.ExpectTime(0, 100);
            if (mode != "unknown") worker.ExpectClose(10, "latched", mode == "plenty" ? 11 : 8);
            worker.Language.Learn("serve", true, true, 3);
            worker.Language.Recognize("lamp", 11);
            t.Put(10, 1, "latched", 0);
            t.Put(11, 1, "ready", 0);
            var latch = new Operation(1, "latch", mode == "prepare" ? 3 : 8).Change(10, "latched", 1);
            if (mode == "prepare")
            {
                t.Put(10, 1, "aligned", 0);
                var align = new Operation(3, "align", 5).Change(10, "aligned", 1);
                t.Define(align, 1);
                worker.Learned(align);
                latch.Require(10, "aligned", 1);
            }
            var light = new Operation(2, "light", 3).Change(11, "ready", 1);
            foreach (var op in new[] { latch, light })
            {
                t.Define(op, 1);
                worker.Learned(op);
            }
            t.Add(worker, "keeper", 1);
            t.Add(new Background(2, "guest"), "guest", 1, player: true);
            if (mode == "depart") t.Travel(2, 6, 40, 1);
            t.Look(0, 1, 10);
            t.Look(0, 1, 11);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var a = w.OpenTown(t);
            w.AdvanceToSecond(1);
            check(w.Ask(100, 2, 1, 11, "lamp", "serve", mode == "late" ? 12 : null), "request during work");
            w.AdvanceToSecond(6);
            bool immediate = mode == "plenty" || mode == "unknown";
            check(a.Spoken.Count == (immediate ? 2 : 1) && a.Worked(1) == (immediate ? 4 : 6),
                "a private deadline can change the time of the answer");
            if (!immediate) w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(20);
            check(a.Quantity(10, "latched") == 1 && a.Receipts.Single(r =>
                r.Operation == 1 && r.Outcome == Result.Done).Until == (immediate ? 11 : 8),
                "the first task pays for exactly its own work");
            if (mode == "depart")
                check(a.Spoken.Count == 1 && !a.Kept.Any(), "a departed visitor cannot receive a queued reply");
            else
                check(a.Spoken.Last().At == (immediate ? 4 : 8) &&
                    a.Spoken.Last().Kind == (mode == "late" ? Saying.Refuse : Saying.Accept) &&
                    a.Kept.Count == (mode == "late" ? 0 : 1), "a later answer rechecks feasibility");
        }
    }
}
