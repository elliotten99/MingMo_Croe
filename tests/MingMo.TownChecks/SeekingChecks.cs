using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class SeekingChecks
{
    static (World, TownAudit) Start(string variant)
    {
        var t = new TownOpening();
        var traveller = new Background(1, "messenger");
        traveller.Care("relief");
        traveller.Experienced("relief", "dry", 0);
        traveller.ExpectTime(0, variant == "short" ? 16 : 80);
        if (variant != "lost") traveller.KnowWay(20, 10, 4);
        if (variant != "closed") t.Passage(20, 10, 4);
        var take = new Operation(7, "sip", 2).Change(30, "cup", -2);
        t.Define(take, 10, drinker: 1, intake: 2, light: true);
        traveller.Learned(take.Change(1, "dry", -1));
        t.Add(traveller, "messenger", 10, variant == "player", new Body(8, 12, 4, 2, 10, 2, 1, 1));
        t.Put(30, 10, "cup", 2);
        t.Put(1, 10, "unseen", 99);
        t.SenseReserve(1, 7, "dry");
        if (variant != "unknown") t.Look(0, 1, 30);
        t.Travel(1, 1, 4, 20);
        if (variant == "stale") t.Change(7, 30, "cup", 0);
        var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (w, w.OpenTown(t));
    }

    public static void Run(Action<bool, string> check)
    {
        foreach (string variant in new[] { "remember", "stale", "short", "closed", "lost", "unknown" })
        {
            var (w, a) = Start(variant);
            w.AdvanceToSecond(10);
            check(a.Place(1) == 20 && a.Walked(1) == 0, "remembering a remedy is not a reason to leave");
            w.AdvanceToSecond(13);
            bool leaves = variant == "remember" || variant == "stale" || variant == "closed";
            check(leaves ? a.Place(1) == null && a.Walked(1) == 2 : a.Place(1) == 20 && a.Walked(1) == 0,
                "only personal experience, a believed way and a fitting window support a journey");
            if (leaves) w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(19);
            check(!a.Witness(1).Contains("1/unseen=99"), "a private sensation is not a familiar public object");
            if (!leaves) continue;
            check(a.Walked(1) == 4 && a.Walks.Count == 1 && a.Place(1) == (variant == "closed" ? 20 : 10),
                "a mistaken journey costs real time and is not automatically repeated");
            check(variant == "remember" ? a.Worked(1) == 2 && a.Condition(1).Reserve >= 7 :
                a.Worked(1) == 0 && a.Condition(1).Reserve < 7,
                "fresh observation on arrival, not the old impression, supplies the next step");
        }
        var (player, audit) = Start("player");
        player.AdvanceToSecond(11);
        check(player.WalkTo(4, 1, 10) && !player.TryTownWork(4, 1, 7) &&
            !player.Ask(5, 1, 2, 30, "cup", "fill"), "one player cannot work or speak while travelling");
        player.AdvanceToSecond(13);
        player = World.RestoreTown(player.Save(), out audit);
        check(player.Withdraw(4, 1) && player.Withdraw(4, 1) && audit.Walked(1) == 2 &&
            audit.Place(1) == 20 && player.WalkTo(5, 1, 10), "stopping does not refund a paid interval");
        player = World.RestoreTown(player.Save(), out audit);
        player.AdvanceToSecond(17);
        check(audit.Walked(1) == 6 && audit.Place(1) == 10 && player.TryTownWork(6, 1, 7),
            "a new journey can arrive, with no callback from the abandoned one");
    }
}
