using System;
using System.Linq;
using MingMo.People.Agency.Living;

static class RouteChoiceChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (bool reverse in new[] { false, true })
        foreach (bool swap in new[] { false, true })
        foreach (bool spare in new[] { false, true })
        {
            var who = new Background(10, "watchman");
            who.ExpectTime(0, 4);
            who.ExpectClose(31, "dark", 2);
            who.ExpectClose(32, "silent", 4);
            foreach (var term in reverse ? new[] { "silent", "dark" } : new[] { "dark", "silent" })
            {
                who.Care(term);
                who.Experienced(term, term, 0);
            }
            var light = new Operation(swap ? 99 : 1, "light", 2).Change(31, "dark", -1);
            var bell = new Operation(swap ? 1 : 99, "bell", 2).Change(32, "silent", -1);
            var drum = new Operation(50, "drum", 2).Change(32, "silent", -1);
            var skills = spare ? new[] { light, bell, drum } : new[] { light, bell };
            foreach (var op in reverse ? skills.Reverse() : skills) who.Learned(op);
            who.Reason(new Ground(1, 10, bell.Id, drum.Id, 83));
            var person = new Resident(who);
            person.Notice(31, "dark", 1);
            person.Notice(32, "silent", 1);
            var opening = person.Consider(0, 1);
            check(opening.Step?.Id == light.Id, "a second signal method does not consume a third slot");
            person.Notice(31, "dark", 0);
            person.Feedback(opening, 1, 0, 1, true);
            var next = person.Consider(2, 1);
            check(spare ? next.Step == null && next.Reason == "undetermined" : next.Step?.Id == bell.Id,
                "time feasibility did not choose the future signal");
            person.Notice(new ChoiceEvidence(83, 10, bell.Id, drum.Id, 2, 4));
            check(person.Consider(2, 1).Step?.Id == bell.Id, "only then can a personal ground distinguish the two");
        }

        foreach (long available in new long[] { 5, 6 })
        {
            var who = new Background(10, "keeper");
            who.ExpectTime(0, available);
            who.Care("cover");
            who.Experienced("cover", "gap", 0);
            who.Learned(new Operation(1, "open case", 2).Change(20, "ready", 1));
            foreach (long obj in new long[] { 21, 22 })
                who.Learned(new Operation(obj, "patch", 2).Require(20, "ready", 1).Change(obj, "gap", -1));
            who.ExpectClose(21, "gap", 4);
            var person = new Resident(who);
            person.Notice(20, "ready", 0);
            person.Notice(21, "gap", 1);
            person.Notice(22, "gap", 1);
            var first = person.Consider(0, 1);
            check(available == 6 ? first.Step?.Id == 1 : first.Reason == "no_joint_window",
                "charge the common preparation once and both separate repairs");
        }
        foreach (bool witness in new[] { true, false })
        {
            var who = new Background(10, "keeper");
            who.ExpectTime(0, 4);
            who.Care("seal");
            who.Experienced("seal", "leak", 0);
            who.Learned(new Operation(1, "unlock", 1).Change(20, "ready", 1));
            who.Learned(new Operation(2, "mend", 3).Require(20, "ready", 1).Change(21, "leak", -1));
            who.Learned(new Operation(3, "plug", 2).Change(21, "leak", -1));
            if (witness)
            {
                who.Learned(new Operation(4, "shut", 1).Require(20, "ready", 1).Change(22, "leak", -1));
                who.ExpectClose(22, "leak", 2);
            }
            else
            {
                who.Learned(new Operation(4, "shut", 1).Change(22, "leak", -1));
                who.ExpectClose(22, "leak", 2);
            }
            var person = new Resident(who);
            person.Notice(20, "ready", 0);
            person.Notice(21, "leak", 1);
            person.Notice(22, "leak", 1);
            check(person.Consider(0, 1).Step?.Id == (witness ? 1 : 4),
                "shared opening must serve one end while leaving a faster independent repair possible");
        }

        // Waiving the fast route cannot lend its time bound to the slower
        // retained route when another obligation is waived as well.
        {
            var who = new Background(10, "watchman");
            who.ExpectTime(0, 4);
            who.Care("signal");
            who.Experienced("signal", "silent", 0);
            who.Learned(new Operation(1, "light", 2).Change(31, "silent", -1));
            who.Learned(new Operation(2, "bell", 2).Change(32, "silent", -1));
            who.Learned(new Operation(3, "drum", 3).Change(32, "silent", -1));
            who.Learned(new Operation(4, "flag", 2).Change(33, "silent", -1));
            who.Reason(new Ground(1, 10, 1, 2, 71, true));
            who.Reason(new Ground(2, 10, 1, 4, 72, true));
            var person = new Resident(who);
            foreach (long id in new long[] { 31, 32, 33 }) person.Notice(id, "silent", 1);
            person.Notice(new ChoiceEvidence(71, 10, 1, 2, 0, 4, true));
            person.Notice(new ChoiceEvidence(72, 10, 1, 4, 0, 4, true));
            check(person.Consider(0, 1).Reason == "no_joint_window", "retained methods have their own time cost");
        }

        var guard = new Background(10, "watchman");
        guard.ExpectTime(0, 3);
        guard.Care("warn");
        guard.Care("light");
        guard.Experienced("warn", "silent", 0);
        guard.Experienced("light", "dark", 0);
        guard.Learned(new Operation(1, "light", 2).Change(31, "dark", -1));
        guard.Learned(new Operation(2, "bell", 2).Change(32, "silent", -1));
        guard.Learned(new Operation(3, "drum", 2).Change(32, "silent", -1));
        guard.Reason(new Ground(40, 10, 2, 1, 92, true));
        var resident = new Resident(guard);
        resident.Notice(31, "dark", 1);
        resident.Notice(32, "silent", 1);
        check(resident.Consider(0, 1).Reason == "no_joint_window", "no implicit waiver of lighting");
        resident.Notice(new ChoiceEvidence(92, 10, 2, 1, 0, 2, true));
        check(resident.Consider(0, 1).Step?.Id == 2, "only the expressly permitted loss releases time");
    }
}
