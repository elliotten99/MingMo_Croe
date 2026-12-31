using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class DemandChecks
{
    public static void Run(Action<bool, string> check)
    {
        const long day = World.SecondsPerDay;
        var seed = new TownOpening();

        // Separate sites and routes. Each firing takes four seconds and consumes one bundle.
        void Add(long person, bool minimum, long gain, long bundles, long seconds, bool daily = false)
        {
            long jar = 100 + person, fuel = 200 + person;
            var cook = new Background(person, "cook");
            cook.Care("serve");
            if (minimum)
            {
                var share = new Provision(person, person, "portions", 0, 0);
                share.Need(1, 3 * day, 2);
                check(share.Forecast(0).RequiredNow == 2, $"cook {person} needs two portions");
                cook.DependOn(jar, share, "serve");
            }
            else cook.Experienced("serve", "portions", 2);

            var batch = new Operation(300 + person, "cook batch", 4)
                .Require(fuel, "bundles", 1).Change(fuel, "bundles", -1)
                .Change(jar, "portions", gain);
            seed.Put(jar, person, "portions", 0);
            seed.Put(fuel, person, "bundles", bundles);
            seed.Define(batch, person);
            cook.Learned(batch);
            seed.Look(0, person, fuel);
            for (long at = 0; at <= (daily ? 2 * day : 0); at += day)
            {
                cook.ExpectTime(at, at + seconds);
                // A new observation of the empty jar opens each independent trial.
                if (at > 0) seed.Change(at, jar, "portions", 0);
                seed.Look(at, person, jar);
            }
            seed.Add(cook, $"cook-{person}", person);
        }

        Add(1, true, 3, 4, 8, daily: true);
        Add(2, false, 3, 3, 8);
        Add(3, true, 1, 2, 8);
        Add(4, true, 1, 2, 7);
        Add(5, true, 1, 1, 8);
        Add(6, false, 1, 2, 8);
        Add(7, true, 2, 4, 8, daily: true);
        var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        var audit = world.OpenTown(seed);
        bool Stock(long person, long portions, long bundles) =>
            audit.Quantity(100 + person, "portions") == portions &&
            audit.Quantity(200 + person, "bundles") == bundles;
        WorkReceipt[] Work(long person) => audit.Receipts.Where(r => r.Actor == person)
            .OrderBy(r => r.From).ToArray();

        world.AdvanceToSecond(4);
        check(Stock(1, 3, 3) && Work(1).Length == 1, "one batch of three covers a minimum of two");
        foreach (long p in new long[] { 3, 6 })
            check(Stock(p, 1, 1) && Work(p).Length == 1, $"cook {p} first batch uses one bundle");

        world.AdvanceToSecond(9);
        foreach (long p in new long[] { 3, 6 })
        {
            var work = Work(p);
            check(Stock(p, 2, 0) && audit.Worked(p) == 8 && work.Length == 2 &&
                work[0].Attempt != work[1].Attempt &&
                work.All(r => r.Operation == 300 + p && r.Outcome == Result.Done) &&
                work[0].From == 0 && work[0].Until == 4 && work[1].From == 4 && work[1].Until == 8,
                $"cook {p} independently completes two batches at the exact time limit");
        }
        void NoStart(long p, long fuel, string reason)
        {
            var initial = audit.Proposals.Single(x => x.Actor == p && x.At == 0).Intent;
            check(initial.Concerns.Single().Target == 2 && initial.Step == null &&
                Work(p).Length == 0 && audit.Worked(p) == 0 &&
                Stock(p, 0, fuel), reason);
        }
        NoStart(2, 3, "an exact target of two cannot be met with a batch of three");
        NoStart(4, 2, "seven seconds cannot cover two four-second batches");
        NoStart(5, 1, "a consumed bundle cannot supply the second batch");

        world.AdvanceToSecond(2 * day + 9);
        foreach (long p in new long[] { 1, 7 })
        {
            var work = Work(p);
            check(work.Length == 3 && work.All(r => r.Outcome == Result.Done && r.Operation == 300 + p) &&
                work.Select(r => r.Until).SequenceEqual(new[] { 4L, day + 4, 2 * day + 4 }) &&
                audit.Worked(p) == 12 && Stock(p, p == 1 ? 3 : 2, 1),
                $"cook {p} stops after meeting each daily minimum");
            var plans = audit.Proposals.Where(x => x.Actor == p && x.Intent.Step != null)
                .OrderBy(x => x.At).Select(x => x.Intent).ToArray();
            check(plans.All(x => x.Concerns.Single().Target == 2) &&
                plans.Select(x => x.Automatic).SequenceEqual(new[] { false, false, true }),
                $"cook {p} learns only after two personally confirmed days");
        }
    }
}
