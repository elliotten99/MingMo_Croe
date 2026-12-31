using System;
using MingMo.People.Agency.Living;

static class CommonTailChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (bool shared in new[] { true, false })
        {
            var who = new Background(10, "keeper");
            who.ExpectTime(0, 3);
            who.Care("cover");
            who.Experienced("cover", "gap", 0);
            who.Learned(new Operation(11, "open", 1).Change(30, "ready", 1));
            var patch = new Operation(12, "patch", 2).Require(30, "ready", 1).Change(20, "gap", -1);
            if (shared) patch.Change(21, "gap", -1);
            else who.Learned(new Operation(13, "patch", 2).Require(30, "ready", 1).Change(21, "gap", -1));
            who.Learned(patch);
            who.Learned(new Operation(14, "plug", 3).Change(21, "gap", -1));
            var mind = new Resident(who);
            mind.Notice(20, "gap", 1);
            mind.Notice(21, "gap", 1);
            mind.Notice(30, "ready", 0);
            var first = mind.Consider(0, 1);
            check(shared ? first.Step?.Id == 11 : first.Reason == "no_joint_window",
                "one patch closes both gaps only when its changes cover both");
            if (!shared || first.Step == null) continue;
            mind.Notice(30, "ready", 1, own: first);
            mind.Feedback(first, 1, 0, 1, true);
            var next = mind.Consider(1, 1);
            check(next.Step?.Id == 12 && next.Concerns.Count == 2,
                "the single remaining patch must actually serve both ends");
        }
    }
}
