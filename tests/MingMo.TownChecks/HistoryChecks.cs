using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class HistoryChecks
{
    const long Day = World.SecondsPerDay;

    public static void Run(Action<bool, string> check)
    {
        SameCut(check);
        foreach (string mode in new[] { "complete", "absent", "resume", "erased", "renewed", "replaced", "unrelated" })
        {
            var town = new TownOpening();
            var p = new Background(1, "keeper");
            p.Care("dry");
            p.Experienced("dry", "leak", 0);
            var prime = new Operation(11, "prime", 3).Require(4, "paste", 1)
                .Require(4, "coated", 0, 0).Change(4, "coated", 1);
            var seal = new Operation(12, "seal", 3).Require(4, "coated", 1)
                .Require(4, "press", 1).Change(4, "leak", -1);
            var plug = new Operation(13, "plug", 6).Require(4, "plug", 1).Change(4, "leak", -1);
            foreach (var op in new[] { prime, seal, plug }) { p.Learned(op); town.Define(op, 1); }
            town.Put(4, 1, "leak", 1);
            town.Put(4, 1, "paste", 1);
            town.Put(4, 1, "press", 1);
            town.Put(4, 1, "coated", 0);
            town.Put(4, 1, "plug", 0);
            for (int i = 0; i < 4; i++)
            {
                p.ExpectTime(i * Day, i * Day + 6);
                town.Look(i * Day, 1, 4);
            }
            town.Change(Day, 4, "coated", 0);
            town.Change(Day, 4, "leak", 1);
            if (mode != "complete") town.Occupy(1, Day + (mode == "absent" ? 0 : 3), Day + 6, false);

            // The current values at the next decision are identical for resume,
            // renewed and replaced. Only this intervening observation differs.
            if (mode == "renewed" || mode == "erased") town.Change(Day + 20, 4, "leak", 0);
            if (mode == "replaced" || mode == "erased") town.Change(Day + 20, 4, "coated", 0);
            town.Look(Day + 20, 1, 4);
            if (mode == "renewed") town.Change(Day + 21, 4, "leak", 1);
            if (mode == "replaced") town.Change(Day + 21, 4, "coated", 1);
            town.Look(Day + 21, 1, 4);
            bool usesSeal = mode == "resume" || mode == "renewed" || mode == "replaced";
            if (!usesSeal)
            {
                town.Change(2 * Day, 4, "leak", 1);
                town.Change(2 * Day, 4, "plug", 1);
                town.Change(2 * Day, 4, "press", 0);
            }
            town.Change(3 * Day, 4, "press", 1);
            town.Change(3 * Day, 4, "coated", 0);
            town.Change(3 * Day, 4, "leak", 1);
            town.Change(3 * Day, 4, "plug", 1);
            town.Add(p, "keeper", 1);
            var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var audit = world.OpenTown(town);
            world.AdvanceToSecond(Day + 22);
            check(audit.Worked(1) == (mode == "complete" ? 12 : mode == "absent" ? 6 : 9),
                mode + " real time spent must survive an abandoned attempt");
            world.AdvanceToSecond(3 * Day + 6);
            var third = audit.Receipts.Single(r => r.From / Day == 2);
            check(third.Outcome == Result.Done && third.Operation == (usesSeal ? 12 : 13),
                mode + " actual way of stopping the leak");
            var final = audit.Proposals.Single(x => x.At == 3 * Day).Intent;
            bool earned = mode == "complete" || mode == "resume";
            check(earned ? final.Automatic && final.Step?.Id == 11
                    : !final.Automatic && final.Step == null && final.Reason == "undetermined",
                mode + " only two independently successful, connected openings count");
        }
    }

    // No Consider, clock tick or intermediate proposal separates the two observations.
    static void SameCut(Action<bool, string> check)
    {
        foreach (bool renewed in new[] { false, true })
        {
            var p = new Background(1, "keeper");
            p.Care("dry");
            p.Experienced("dry", "leak", 0);
            p.ExpectTime(0, 3 * Day);
            p.Learned(new Operation(11, "prime", 3).Require(4, "coated", 0, 0).Change(4, "coated", 1));
            p.Learned(new Operation(12, "seal", 3).Require(4, "coated", 1).Change(4, "leak", -1));
            p.Learned(new Operation(13, "plug", 6).Require(4, "plug", 1).Change(4, "leak", -1));
            var mind = new Resident(p);
            mind.Notice(4, "plug", 0);
            for (int day = 0; day < 2; day++)
            {
                mind.Notice(4, "coated", 0);
                mind.Notice(4, "leak", 1);
                var prime = mind.Consider(day * Day, 1);
                mind.Notice(4, "coated", 1, own: prime);
                mind.Feedback(prime, day * 2 + 1, day, 1, true);
                if (day == 1 && renewed)
                {
                    mind.Notice(4, "leak", 0);
                    mind.Notice(4, "leak", 1);
                }
                var seal = mind.Consider(day * Day + 3, 1);
                check(seal.Step?.Id == 12, "Physical coating is still present");
                mind.Notice(4, "leak", 0, own: seal);
                mind.Feedback(seal, day * 2 + 2, day, 1, true);
            }
            mind.Notice(4, "coated", 0);
            mind.Notice(4, "leak", 1);
            mind.Notice(4, "plug", 1);
            var decision = mind.Consider(2 * Day, 1);
            check(renewed ? decision.Step == null : decision.Automatic && decision.Step?.Id == 11,
                "External closure and renewal in one cut must end prior credit");
        }
    }
}
