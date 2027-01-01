using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class PaidWorkChecks
{
    static (World, TownAudit) Start(string mode)
    {
        var t = new TownOpening();
        var owner = new Background(1, "ferryman");
        var hand = new Background(2, "wright");
        owner.Care("cross");
        owner.Experienced("cross", "clear", 1);
        owner.Language.Remember(2, "cross", true);
        owner.Language.Recognize("gangway", 10);
        owner.Language.Recognize("tool bag", 12);
        owner.OfferFor("cross", new Compensation("tool bag", "pegs", 2));
        hand.Language.Recognize("gangway", 10);
        hand.Language.Recognize("tool bag", 12);
        hand.Language.Learn("cross", false, true, 4);
        hand.Experienced("cross", "clear", 1);
        hand.Care("repair");
        var share = new Provision(2, 1, "pegs", 0, 0);
        share.Need(1, 100, 2);
        hand.DependOn(12, share, "repair");
        var lift = new Operation(41, "lift plank", 4).Change(10, "clear", 1);
        var pay = new Operation(42, "hand over", 3).Change(11, "pegs", -2).Change(12, "pegs", 2);
        hand.Learned(lift);
        owner.Learned(pay);
        owner.ExpectTime(0, 200);
        hand.ExpectTime(0, 200);
        t.Put(10, 1, "clear", 0);
        t.Put(11, 1, "pegs", 2);
        t.Put(12, 1, "pegs", mode == "supplied" ? 2 : 0);
        t.Define(lift, 1, mode == "blocked" ? Authority.Issue : Authority.Unrestricted);
        t.Define(pay, 1);
        t.Transfer(42, 1, 2, 11, 12, "pegs", 2);
        t.Add(owner, "boat", 1, player: mode == "player");
        t.Add(hand, "bank", 1, masked: mode == "missed" ? new[] { 2 } : Array.Empty<int>());
        foreach (long person in new long[] { 1, 2 })
        {
            t.Look(0, person, 10);
            t.Look(0, person, 12);
        }
        t.Look(0, 1, 11);
        if (mode == "withdrawn") t.Change(10, 11, "pegs", 0);
        if (mode == "gone") t.Travel(2, 13, 25, 1);
        var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (w, w.OpenTown(t));
    }

    public static void Run(Action<bool, string> check)
    {
        foreach (string mode in new[] { "both", "supplied", "missed", "blocked", "withdrawn", "gone", "player" })
        {
            var (w, a) = Start(mode);
            bool player = mode == "player";
            if (player)
            {
                check(w.Ask(4, 1, 2, 10, "gangway", "cross", pay: new Compensation("tool bag", "pegs", 2)) &&
                    !w.Ask(4, 1, 2, 10, "gangway", "cross", pay: new Compensation("tool bag", "pegs", 1)),
                    "changing compensation is a different request");
                w.AdvanceToSecond(3);
                w = World.RestoreTown(w.Save(), out a);
            }
            w.AdvanceToSecond(8);
            check(!a.Kept.Any() && !a.Paid.Any() && a.Quantity(11, "pegs") == 2,
                "negotiation neither moves stock nor performs a service");
            if (mode == "missed" || mode == "supplied")
            {
                w.AdvanceToSecond(18);
                check(!a.Receipts.Any() && (mode == "missed" ? a.Spoken.Count == 1 :
                    a.Spoken.Last().Kind == Saying.Refuse), "missing terms and declining them are different");
                continue;
            }
            long reply = a.Spoken.Single(s => s.Kind == Saying.Accept).Id;
            w.AdvanceToSecond(12);
            check(!a.Paid.Any() && (mode == "blocked" ? !a.Kept.Any() : a.Kept.Single() == reply),
                "the real service precedes consideration");
            if (player) check(w.TryTownWork(5, 1, 42), "payment is a separate player decision");
            w.AdvanceToSecond(13);
            if (mode == "both" || mode == "player") w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(18);
            bool paid = mode == "both" || player;
            check(paid ? a.Paid.Single() == reply && a.Quantity(11, "pegs") == 0 &&
                a.Quantity(12, "pegs") == 2 && a.Worked(1) == 3 && a.Worked(2) == 4 :
                !a.Paid.Any() && a.Quantity(12, "pegs") == 0, "only an actual handover pays for the work: " + mode);
        }
    }
}
