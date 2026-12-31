using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class RoleChecks
{
    const long Day = World.SecondsPerDay;
    const long Worker = 7;
    const long Duration = 5;

    static long At(int day) => day * Day + 11;

    // The shutter is local to each building. Two later shutters in the
    // third building have distinct IDs, isolating place from an individual jam.
    static (World Clock, TownAudit Audit) Open(string secondRole = null, string thirdRole = null,
        bool failed = false, bool inspectThird = true, bool reverse = false)
    {
        var t = new TownOpening();
        var p = new Background(Worker, "keeper");
        p.Care("air");
        p.Experienced("air", "closed", 0);
        long[] sites = { 1, 2, 3, 3, 4 };
        for (int i = 0; i < sites.Length; i++)
        {
            long obj = 51 + i;
            long site = sites[i];
            long arrival = At(i) - 1;
            if (i > 0 && sites[i - 1] != site)
                t.Travel(Worker, arrival - 10, arrival, site, i == 1 ? secondRole : i == 2 ? thirdRole : null);
            t.Put(obj, site, "closed", 1);
            t.Put(obj, site, "slack", 0);
            var pull = new Operation(obj * 10, "pull", Duration).Change(obj, "closed", -1);
            var push = new Operation(obj * 10 + 1, "push", Duration).Change(obj, "closed", -1);
            if (i >= 2 && reverse) p.Learned(push);
            p.Learned(pull);
            if (i >= 2 && !reverse) p.Learned(push);
            t.Define(i == 2 && failed
                ? new Operation(pull.Id, pull.Name, Duration).Change(obj, "slack", 1)
                : pull, site);
            if (i >= 2) t.Define(push, site);

            // Open the time window before arrival. No binding is justified
            // during the trip or on arrival without the following observation.
            p.ExpectTime(arrival - 3, At(i) + Duration);
            if (i != 2 || inspectThird) t.Look(At(i), Worker, obj);
        }
        // Remove yesterday's unmet need from the next comparison by an
        // observed physical change, without supplying a personal success.
        t.Change(At(3) - 6, 53, "closed", 0);
        t.Look(At(3) - 5, Worker, 53);
        t.Add(p, "keeper:7", 1);
        var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (world, world.OpenTown(t));
    }

    public static void Run(Action<bool, string> check)
    {
        foreach (bool reverse in new[] { false, true })
        {
            foreach (var (second, third, transferred) in new[]
            {
                ((string)null, (string)null, true),
                (null, "helper", false),
                ("helper", "keeper", false),
                ("helper", null, false)
            })
            {
                var (time, audit) = Open(second, third, reverse: reverse);
                time.AdvanceToSecond(At(2) + Duration + 1);
                var initial = audit.Proposals.Where(x => x.At < At(2) && x.Intent.Step != null).ToArray();
                check(initial.Select(x => x.At).SequenceEqual(new[] { At(0), At(1) }) &&
                    initial.All(x => !x.Intent.Automatic) && audit.Quantity(51, "closed") == 0 &&
                    audit.Quantity(52, "closed") == 0, "Two local, autonomous openings on different days");
                var decision = audit.Proposals.Single(x => x.At == At(2)).Intent;
                check(transferred
                    ? decision.Automatic && decision.Step?.Id == 530 && audit.Quantity(53, "closed") == 0
                    : !decision.Automatic && decision.Step == null && decision.Reason == "undetermined" &&
                        audit.Quantity(53, "closed") == 1,
                    "Transfer needs a stable role across the contrasted sites and the new site");
                check(audit.Worked(Worker) == (transferred ? 3 : 2) * Duration,
                    "No extra work during travel or hesitation");
            }

            var (blindTime, blind) = Open(inspectThird: false, reverse: reverse);
            blindTime.AdvanceToSecond(At(2) + Duration + 1);
            check(blind.Receipts.Count == 2 && blind.Quantity(53, "closed") == 1,
                "Arrival alone did not reveal the third shutter");

            foreach (bool failure in new[] { false, true })
            {
                var (time, audit) = Open(failed: failure, reverse: reverse);
                time.AdvanceToSecond(At(4) + Duration + 1);
                var attempt = audit.Receipts.Single(r => r.Operation == 530);
                check(attempt.Outcome == Result.Done && attempt.Until - attempt.From == Duration &&
                    attempt.Changes.Single().Property == (failure ? "slack" : "closed"),
                    "Same paid action can produce a different physical effect");
                var local = audit.Proposals.Single(x => x.At == At(3)).Intent;
                check(failure
                    ? local.Step == null && local.Reason == "undetermined" && audit.Quantity(54, "closed") == 1
                    : local.Automatic && local.Step?.Id == 540 && audit.Quantity(54, "closed") == 0,
                    "Failed benefit suspends the opening at this site, even with a new object");
                var away = audit.Proposals.Single(x => x.At == At(4)).Intent;
                check(away.Automatic && away.Step?.Id == 550 && audit.Quantity(55, "closed") == 0,
                    "A local failure leaves transfer elsewhere intact");
            }
        }
    }
}
