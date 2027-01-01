using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class JointInputChecks
{
    public static void Run(Action<bool, string> check)
    {
        // The guide spends one unit before the worker sees the three jobs.
        // The second opening holds exactly the last two jobs.
        foreach (var (end, oil, refill, probe, left) in new[]
        {
            (7, 5, false, true, 0),
            (6, 5, false, false, 1),
            (7, 4, false, false, 0),
            (7, 2, true, true, 0)
        })
        {
            var town = new TownOpening();
            var worker = new Background(1, "maker");
            var guide = new Background(2, "visitor");
            worker.Care("seal");
            worker.Experienced("seal", "cover", 1);
            worker.Care("mend");
            worker.Experienced("mend", "done", 1);
            worker.ExpectTime(2, end);
            worker.ExpectTime(9, 15);
            worker.ExpectClose(20, "cover", 4);
            town.Put(99, 1, "oil", oil);
            town.Look(0, 1, 99);
            town.Look(0, 2, 99);
            foreach (int id in new[] { 10, 20 })
            {
                town.Put(id, 1, "cover", 0);
                town.Put(id, 1, "hue", 3);
                town.Put(id, 1, "grain", id == 10 ? 3 : 4);
                var paint = new Operation(id, "paint", 2).Change(99, "oil", -1).Change(id, "cover", 1);
                town.Define(paint, 1);
                town.DescribeMotion(id, "daub");
                town.Look(id == 10 ? 0 : 2, 1, id);
                if (id == 10) guide.Learned(paint);
            }
            town.Look(0, 2, 10);
            foreach (var (id, due) in new[] { (32, 15), (31, 12), (30, 7) })
            {
                town.Put(id, 1, "done", 0);
                worker.ExpectClose(id, "done", due);
                var job = new Operation(id, "fix", 3).Change(id, "done", 1)
                    .Change(99, "oil", refill && id == 30 ? 2 : -1);
                worker.Learned(job);
                town.Define(job, 1);
                town.Look(2, 1, id);
            }
            town.Add(worker, "learner", 1);
            town.Add(guide, "guide", 1, player: true);
            var world = Game.OpenWorld(new WorldOptions());
            var audit = world.OpenTown(town);
            check(world.TryTownWork(1, 2, 10), "the guide demonstrates a movement");
            world.AdvanceToSecond(3);
            world = World.RestoreTown(world.Save(), out audit);
            world.AdvanceToSecond(16);
            var jobs = audit.Receipts.Where(r => r.Actor == 1).OrderBy(r => r.From).ToArray();
            var first = audit.Proposals.Single(p => p.Actor == 1 && p.At == 2).Intent;
            check((first.Probe?.Discriminates == true) == probe &&
                jobs.Select(r => r.Operation).SequenceEqual(probe ? new long[] { 20, 30, 31, 32 } : new long[] { 30, 31, 32 }) &&
                jobs.Select(r => r.From).SequenceEqual(probe ? new long[] { 2, 4, 9, 12 } : new long[] { 2, 9, 12 }) &&
                jobs.All(r => r.Outcome == Result.Done) && audit.Worked(1) == (probe ? 11 : 9) &&
                audit.Quantity(99, "oil") == left && audit.Quantity(20, "cover") == (probe ? 1 : 0) &&
                new[] { 30, 31, 32 }.All(id => audit.Quantity(id, "done") == 1),
                $"trial protects three jobs across two openings (end {end}, oil {oil}, refill {refill})");
        }
    }
}
