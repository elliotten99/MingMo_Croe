using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class AliasChecks
{
    static (World Time, TownAudit Log) Start(bool mask = false)
    {
        var seed = new TownOpening();
        var keeper = new Background(7, "keeper");
        keeper.Language.Recognize("东门", 17);
        keeper.Language.Recognize("木门", 17);
        keeper.Language.Learn("闩上", true, true, 10);
        keeper.Care("secure");
        keeper.Experienced("secure", "bolted", 1);
        keeper.ExpectTime(20, 40);
        var bolt = new Operation(51, "闩上", 10).Change(17, "bolted", 1);
        keeper.Learned(bolt);
        seed.Define(bolt, 1);
        seed.Put(17, 1, "bolted", 0);
        seed.Put(18, 1, "bolted", 0);
        seed.Add(keeper, "keeper", 1, masked: mask ? new[]{0} : Array.Empty<int>());
        seed.Add(new Background(8, "visitor"), "visitor", 1, player: true);
        seed.Look(0, 7, 17);
        var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (w, w.OpenTown(seed));
    }

    public static void Run(Action<bool,string> check)
    {
        // The automatic town reply is deliberately unqualified. Exercise
        // explicitly spoken deadlines through the actual expression API.
        {
            var worker = new Listener(7);
            worker.Recognize("东门", 17);
            worker.Learn("闩上", true, true, 10);
            var ask = new Utterance(1, 8, 7, 0, Saying.Ask, 17, "东门", "闩上", 40);
            var plan = worker.Decide(worker.Hear(ask), 4, 8);
            var guest = new Listener(8);
            var early = guest.Hear(plan.Say(2, 4, 21));
            var later = guest.Hear(plan.Say(3, 8, 32));
            var covered = guest.Hear(plan.Say(4, 12, 32), 2);
            check(early.Due == 21 && later.Due == 32 && early.Text != later.Text &&
                covered.Due == null && !covered.Complete, "only the deadline heard belongs to each answer");
        }
        foreach (var reverse in new[]{false, true})
        {
            var (w, audit) = Start();
            w.Ask(1, 8, 7, 17, reverse ? "东门" : "木门", "闩上", 40);
            w.AdvanceToSecond(7);
            w.Ask(2, 8, 7, 17, reverse ? "木门" : "东门", "闩上", 50);
            w.AdvanceToSecond(14);
            var answers = audit.Spoken.Where(x => x.Kind == Saying.Accept && x.Complete).ToArray();
            check(answers.Length == 2 && answers[0].Name != answers[1].Name &&
                answers.All(x => x.Target == 17 && x.Due == null) && audit.Kept.Count == 0,
                "two spoken descriptions, neither request deadline repeated as a term");
            w.AdvanceToSecond(40);
            check(audit.Kept.SequenceEqual(new[]{answers[0].Id}) && audit.Worked(7) == 10 &&
                audit.Quantity(17, "bolted") == 1, "one physical effect satisfies the original undertaking");
        }
        {
            var (w, audit) = Start();
            w.Ask(1, 8, 7, 18, "东门", "闩上");
            w.AdvanceToSecond(40);
            check(audit.Spoken.Last().Target == 17 && audit.Spoken.Last().Kind == Saying.Accept &&
                audit.Quantity(17, "bolted") == 1 && audit.Quantity(18, "bolted") == 0 &&
                audit.Kept.Count == 0, "a shared name cannot align different objects");
        }
        {
            var (w, audit) = Start(true);
            w.Ask(1, 8, 7, 17, "东门", "闩上");
            w.AdvanceToSecond(40);
            check(audit.Spoken.Count == 1 && audit.Kept.Count == 0 && audit.Worked(7) == 10,
                "unheard description cannot be supplied from the object id");
        }
        {
            var (w, audit) = Start();
            w.Ask(1, 8, 7, 17, "东门", "闩上", 16);
            w.AdvanceToSecond(7);
            w.Ask(2, 8, 7, 17, "木门", "闩上", 24);
            w.AdvanceToSecond(40);
            check(audit.Spoken[1].Kind == Saying.Refuse && audit.Spoken[3].Kind == Saying.Accept &&
                audit.Kept.SequenceEqual(new[]{audit.Spoken[3].Id}),
                "one second short is refused, an exact fit can be accepted without promising a deadline");
        }
    }
}
