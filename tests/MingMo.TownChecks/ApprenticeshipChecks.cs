using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class ApprenticeshipChecks
{
    const long Day = World.SecondsPerDay;

    static (World, TownAudit) Start(string mode)
    {
        var t = new TownOpening();
        var player = new Background(1, "guide");
        var learner = new Background(2, "watch");
        var open = new Operation(37, "internal mechanism", 4).Require(11, "pin", 1)
            .Change(10, "raised", 1);
        player.Learned(open);
        t.Define(open, 1, Authority.Issue);
        if (mode != "concealed") t.DescribeMotion(37, "turn and lift");
        t.Allow(1, 37, 0, 20);
        if (mode != "denied") t.Allow(2, 37, 20, 4 * Day);
        t.Put(10, 1, "raised", 0);
        t.Put(11, 1, "pin", 1);
        t.Add(player, "guide", 1, player: true);
        t.Look(0, 1, 10);
        t.Look(0, 1, 11);
        learner.Care("signal");
        if (mode != "unrecognized") learner.Experienced("signal", "raised", 1);
        learner.ExpectTime(Day, 4 * Day);
        t.Add(learner, "watch", 1);
        t.Look(mode == "late" ? 1 : 0, 2, 10);
        if (mode != "partial") t.Look(0, 2, 11);
        if (mode == "distracted") t.Occupy(2, 1, 3, false);
        if (mode == "absent") t.Travel(2, 1, 3, 1);
        if (mode == "hidden change") t.Change(Day, 11, "pin", 0);
        for (int day = 1; day <= 3; day++)
        {
            t.Change(day * Day, 10, "raised", 0);
            t.Look(day * Day, 2, 10);
        }
        var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (w, w.OpenTown(t));
    }

    public static void Run(Action<bool, string> check)
    {
        foreach (var mode in new[] { "observe", "late", "partial", "distracted", "absent", "unrecognized",
            "concealed", "denied", "hidden change", "interrupted" })
        {
            var (w, a) = Start(mode);
            check(w.TryTownWork(1, 1, 37), "the player chooses to act");
            w.AdvanceToSecond(2);
            if (mode == "interrupted")
                check(w.Withdraw(1, 1) && w.TryTownWork(2, 1, 37), "a resumed fragment is not a full demonstration");
            if (mode == "observe") w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(5);
            check(a.Quantity(10, "raised") == 1 && a.Worked(2) == 0, "observation does not command work");
            w.AdvanceToSecond(Day + 4);
            var first = a.Receipts.SingleOrDefault(x => x.Actor == 2);
            if (mode == "observe" || mode == "denied" || mode == "hidden change")
            {
                var proposal = a.Proposals.Single(p => p.At == Day && p.Actor == 2).Intent;
                check(proposal.Step.Name == "turn and lift" && proposal.Step.Id != 37 && !proposal.Automatic &&
                    proposal.Step.Requirements.All(r => r.Property != "pin"),
                    "a first trial uses the witnessed motion and measurable change, never the hidden rule");
                var result = mode == "denied" ? Result.Ineffective :
                    mode == "hidden change" ? Result.Blocked : Result.Done;
                check(first.Outcome == result && first.Operation == 37 && a.Worked(2) == 4 &&
                    a.Quantity(10, "raised") == (result == Result.Done ? 1 : 0),
                    "a trial must pay for its own physical and legal outcome");
                if (mode != "observe") continue;
                w.AdvanceToSecond(2 * Day + 1);
                w = World.RestoreTown(w.Save(), out a);
                w.AdvanceToSecond(3 * Day + 4);
                check(a.Proposals.Where(p => p.Actor == 2 && p.Intent.Step != null)
                    .Select(p => p.Intent.Automatic).SequenceEqual(new[] { false, false, true }),
                    "only two different days of first-hand success establish the method");
            }
            else check(first == null, "mere sight of the result is insufficient for imitation");
        }
    }
}
