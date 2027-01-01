using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class ReturnToNeedChecks
{
    const long Day = World.SecondsPerDay;

    public static void Run(Action<bool, string> check)
    {
        foreach (bool stillNeeded in new[] { true, false })
        {
            var owner = new Background(1, "watch");
            var neighbour = new Background(2, "smith");
            owner.ExpectTime(0, Day * 3);
            owner.Care("quiet");
            owner.Experienced("quiet", "rattling", 0);
            owner.Language.Remember(2, "quiet", true);
            neighbour.ExpectTime(0, Day * 3);
            neighbour.Experienced("quiet", "rattling", 0);
            neighbour.Language.Learn("quiet", true, true, 4);
            foreach (var p in new[] { owner, neighbour }) p.Language.Recognize("latch", 10);
            var repair = new Operation(4, "shim", 4).Change(10, "rattling", -1);
            neighbour.Learned(repair);
            var t = new TownOpening();
            t.Put(10, 1, "rattling", 1);
            t.Define(repair, 1);
            t.Add(owner, "watch", 1);
            t.Add(neighbour, "smith", 1);
            t.Occupy(1, 2, 4, false);
            t.Look(0, 1, 10);
            t.Look(0, 2, 10);
            if (!stillNeeded) { t.Change(10, 10, "rattling", 0); t.Look(11, 1, 10); }
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var a = w.OpenTown(t);
            w.AdvanceToSecond(Day);
            check(!a.Spoken.Single().Complete && !a.Receipts.Any(), "an unfinished request cannot authorize a repair");
            w.AdvanceToSecond(Day + 4);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(Day + 20);
            check(a.Spoken[1].Kind == Saying.Clarify &&
                a.Spoken[2].Kind == (stillNeeded ? Saying.Ask : Saying.Refuse),
                "a renewed question depends on whether the original concern remains");
            check(stillNeeded ? a.Kept.Single() == a.Spoken.Last().Id && a.Worked(2) == 4 :
                !a.Kept.Any() && a.Worked(2) == 0, "a fresh agreement alone can lead to work");
        }

        {
            var t = new TownOpening();
            var neighbour = new Background(2, "porter");
            var player = new Background(1, "host");
            foreach (var p in new[] { player, neighbour }) p.Language.Recognize("gate", 20);
            neighbour.Language.Learn("open", true, true, 1);
            t.Add(player, "host", 1, player: true);
            t.Add(neighbour, "porter", 1);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var audit = w.OpenTown(t);
            check(w.Ask(1, 1, 2, 20, "gate", "open"), "a player starts to speak");
            w.AdvanceToSecond(2);
            check(w.Withdraw(1, 1), "stop before a complete request");
            w.AdvanceToSecond(Day + 4);
            var question = w.ReadTownHearing().Single();
            check(question.Kind == Saying.Clarify && audit.Spoken.Count == 2 &&
                w.AnswerTownRequest(2, 1, question.Id, true), "no automatic answer to a follow-up");
            w.AdvanceToSecond(Day + 5);
            w = World.RestoreTown(w.Save(), out audit);
            w.AdvanceToSecond(Day + 8);
            check(audit.Spoken.Last().Kind == Saying.Confirm && !audit.Kept.Any() &&
                !audit.Receipts.Any(), "confirming a referent is neither acceptance nor work");
        }

        foreach (bool watched in new[] { true, false })
        {
            var teacher = new Background(8, "owner");
            var learner = new Background(9, "traveller");
            learner.Care("relief");
            learner.Experienced("relief", "dryness", 0);
            learner.Experienced("full", "cup", 2);
            learner.ExpectTime(0, 100);
            learner.KnowWay(2, 1, 4);
            var t = new TownOpening();
            t.Put(10, 1, "cup", 0);
            t.Put(11, 1, "pad", 1);
            var catchRain = new Operation(1, "drain", 3).Require(11, "pad", 1).Change(10, "cup", 2);
            teacher.Learned(catchRain);
            t.Define(catchRain, 1);
            t.DescribeMotion(1, "wring");
            var take = new Operation(2, "sip", 1).Change(10, "cup", -2);
            t.Define(take, 1, drinker: 9, intake: 2, light: true);
            learner.Learned(take.Change(9, "dryness", -1));
            t.Add(teacher, "owner", 1, player: true);
            t.Add(learner, "traveller", 1, body: new Body(8, 12, 4, 2, 10, 2, 1, 1));
            t.SenseReserve(9, 7, "dryness");
            t.Passage(2, 1, 4);
            t.Look(0, 8, 10);
            t.Look(0, 8, 11);
            t.Look(watched ? 0 : 1, 9, 11);
            t.Look(0, 9, 10);
            t.Change(4, 10, "cup", 0);
            t.Look(4, 9, 10);
            t.Travel(9, 5, 7, 2);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var a = w.OpenTown(t);
            check(w.TryTownWork(1, 8, 1), "the owner acts for the player");
            w.AdvanceToSecond(9);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(19);
            check(watched ? a.Walked(9) == 4 && a.Worked(9) == 4 && a.Condition(9).Reserve >= 6 :
                a.Walked(9) == 0 && a.Worked(9) == 0,
                "remembering a personal trial can make a journey useful even when the last cup was empty");
        }
    }
}
