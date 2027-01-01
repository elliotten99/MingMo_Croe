using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class WitnessChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (var mode in new[] { "answer", "no witness", "no trust", "unwilling", "unchanged", "late", "masked", "walk", "split" })
        {
            var t = new TownOpening();
            var keeper = new Background(1, "keeper");
            keeper.Care("safe");
            keeper.Experienced("safe", "lit", 1);
            keeper.ExpectTime(0, 200000);
            keeper.Language.Recognize("灯", 10);
            if (mode != "no trust") keeper.Language.Remember(2, "oil", true);
            var light = new Operation(44, "light", 4).Change(10, "oil", -1).Change(10, "lit", 1);
            keeper.Learned(light);
            t.Define(light, 6);
            t.Put(10, 6, "oil", 0);
            t.Put(10, 6, "lit", 0);
            var neighbour = new Background(2, "neighbour");
            neighbour.Language.Learn("oil", mode != "unwilling", false, 1);
            neighbour.Language.Recognize("灯", 10);
            t.Add(neighbour, "neighbour", 7);
            t.Add(keeper, "keeper", 6, masked: mode == "masked" ? new[] { 2 } : Array.Empty<int>());
            var guest = new Background(3, "guest");
            bool walking = mode is "walk" or "split";
            if (walking)
            {
                keeper.Language.Remember(3, "oil", true);
                guest.KnowWay(6, 7, 5);
                t.Passage(6, 7, 5);
            }
            t.Add(guest, "guest", 6, player: true);
            t.Look(0, 1, 10);
            t.Travel(2, 1, 86401, 6);
            if (mode != "unchanged") t.Change(86400, 10, "oil", 1);
            if (mode != "no witness") t.Look(86401, 2, 10);
            if (mode == "late") t.Change(86408, 10, "oil", 0);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var a = w.OpenTown(t);
            w.AdvanceToSecond(86400);
            check(!a.Spoken.Any() && !a.Receipts.Any(), "unseen changes cannot be the motive for a new question");
            w.AdvanceToSecond(86403);
            w = World.RestoreTown(w.Save(), out a);
            if (walking)
            {
                w.AdvanceToSecond(86410);
                check(!a.Spoken.Any() && w.WalkTo(1, 3, 7), "no arbitrary choice between two witnesses");
                if (mode == "split")
                {
                    w.AdvanceToSecond(86411);
                    w.AdvanceToSecond(86412);
                    w = World.RestoreTown(w.Save(), out a);
                }
            }
            w.AdvanceToSecond(86430);
            if (walking)
                check(a.Spoken.First().At == 86411 && a.Receipts.Single().Until == 86424,
                    "the first second away, not a host poll, lets the keeper ask the remaining witness");
            bool answered = mode is not ("no trust" or "no witness" or "unwilling");
            check(a.Spoken.Count == (answered ? 2 : mode == "no trust" ? 0 : 1) && !a.Kept.Any(),
                "meet a familiar witness and ask once without creating an obligation");
            check(a.Inspections.Count == (walking || mode is "answer" or "late" ? 1 : 0),
                "only a personally understood difference leads to checking");
            check(a.Quantity(10, "lit") == (walking || mode == "answer" ? 1 : 0),
                "a report can prompt an independent check but cannot supply oil");
            if (mode == "answer")
                check(a.Spoken[0].Kind == Saying.Inquire && a.Spoken[1].Kind == Saying.Report &&
                    a.Inspections.Single().From == 86407 && a.Receipts.Single().From == 86410 &&
                    a.Receipts.Single().Until == 86414, "question, answer, verification and work have separate costs");
        }
        // A recurring need and a separate, intermittently present source.
        // Only the first introduction comes from the player. Later days
        // depend on the keeper's own encounters with the other witness.
        {
            var t = new TownOpening();
            var keeper = new Background(4, "night watch");
            keeper.ExpectTime(0, 5 * World.SecondsPerDay);
            keeper.Care("visible");
            keeper.Experienced("visible", "bright", 1);
            var light = new Operation(50, "light", 5).Change(20, "fuel", -1).Change(21, "bright", 1);
            t.Put(20, 1, "fuel", 0);
            t.Put(21, 1, "bright", 0);
            t.Define(light, 1);
            keeper.Learned(light);
            var other = new Background(5, "porter");
            var guest = new Background(6, "visitor");
            foreach (var p in new[] { keeper, other, guest }) p.Language.Recognize("油壶", 20);
            other.Language.Learn("fuel", true, false, 1);
            t.Add(keeper, "keeper", 1);
            t.Add(other, "porter", 1);
            t.Add(guest, "visitor", 1, player: true);
            t.Look(0, 4, 20);
            t.Look(0, 4, 21);
            t.Change(1, 20, "fuel", 1);
            t.Look(1, 5, 20);
            for (long day = 1; day <= 3; day++)
            {
                long dawn = day * World.SecondsPerDay;
                t.Travel(5, dawn - 60, dawn + 2, 1);
                t.Change(dawn, 21, "bright", 0);
                t.Look(dawn, 4, 21);
                t.Change(dawn + 1, 20, "fuel", 1);
                t.Look(dawn + 2, 5, 20);
            }
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var a = w.OpenTown(t);
            w.AdvanceToSecond(1);
            check(w.InquireTown(1, 6, 5, 20, "fuel"), "ask the first question");
            for (long day = 0; day <= 3; day++)
            {
                long dawn = day * World.SecondsPerDay;
                w.AdvanceToSecond(dawn + 6);
                w = World.RestoreTown(w.Save(), out a);
                w.AdvanceToSecond(dawn + 20);
                check(a.Receipts.Count == day + 1 && a.Inspections.Count == day + 1 &&
                    a.Spoken.Count(x => x.Kind == Saying.Inquire && x.Speaker == 4) == day &&
                    a.Quantity(21, "bright") == 1 && a.Quantity(20, "fuel") == 0,
                    "repeated meetings can motivate personally verified work on later days");
            }
            check(a.Proposals.Where(p => p.Actor == 4 && p.Intent.Step != null)
                .Select(p => p.Intent.Automatic).SequenceEqual(new[] { false, false, true, true }),
                "the question did not teach the method, two days of doing it did");
        }
    }
}
