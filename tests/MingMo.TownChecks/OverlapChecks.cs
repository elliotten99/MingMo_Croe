using System;
using System.Linq;
using MingMo.People.Agency.Living;

static class OverlapChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (bool reverse in new[] { false, true })
        foreach (bool swap in new[] { false, true })
        foreach (string mode in new[] { "minimum", "exact", "both" })
        {
            var cook = new Background(7, "cook");
            cook.Care("serve");
            cook.ExpectTime(0, 1);
            if (mode != "minimum") cook.Experienced("serve", "portions", 2);
            if (mode != "exact")
            {
                var share = new Provision(7, 1, "portions", 0, 0);
                share.Need(1, 1, 2);
                cook.DependOn(10, share, "serve");
            }
            var pair = new Operation(swap ? 92 : 41, "pair", 1).Change(10, "portions", 2);
            var triple = new Operation(swap ? 41 : 92, "triple", 1).Change(10, "portions", 3);
            cook.Learned(reverse ? triple : pair);
            cook.Learned(reverse ? pair : triple);
            var mind = new Resident(cook);
            mind.Notice(10, "portions", 0);
            var intent = mind.Consider(0, 1);
            check(mode == "minimum" ? intent.Step == null && intent.Reason == "undetermined"
                    : intent.Step?.Id == pair.Id,
                $"{mode} reverse={reverse} swap={swap} actual={intent.Step?.Name ?? intent.Reason}");
        }
    }
}

static class SeparateChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (bool reverse in new[] { false, true })
        foreach (bool swap in new[] { false, true })
        foreach (string mode in new[] { "minimum", "exact", "both" })
        {
            var cook = new Background(7, "cook");
            cook.Care("serve");
            cook.ExpectTime(0, 1);
            // A learned exact level applies to every observed field of that name.
            // Use separate properties to keep exactly one goal on each vessel.
            if (mode != "minimum") cook.Experienced("serve", "portions", 2);
            if (mode != "exact")
            {
                var share = new Provision(7, 1, "rations", 0, 0);
                share.Need(1, 1, 2);
                cook.DependOn(11, share, "serve");
            }
            var pair = new Operation(swap ? 92 : 41, "pair", 1).Change(10, "portions", 2);
            var triple = new Operation(swap ? 41 : 92, "triple", 1).Change(10, "portions", 3);
            var rationPair = new Operation(swap ? 94 : 43, "ration pair", 1).Change(11, "rations", 2);
            var rationTriple = new Operation(swap ? 43 : 94, "ration triple", 1).Change(11, "rations", 3);
            var skills = new[] { pair, triple, rationPair, rationTriple };
            foreach (var op in reverse ? skills.Reverse() : skills) cook.Learned(op);
            var mind = new Resident(cook);
            mind.Notice(10, "portions", 0);
            mind.Notice(11, "rations", 0);
            var intent = mind.Consider(0, 1);
            bool pass = mode == "exact" ? intent.Step?.Id == pair.Id :
                mode == "minimum" ? intent.Step == null && intent.Reason == "undetermined" :
                intent.Step == null && intent.Reason == "no_joint_window" && intent.Concerns.Count == 2;
            check(pass, $"separate {mode} reverse={reverse} swap={swap} actual={intent.Step?.Name ?? intent.Reason}");
        }
    }
}
