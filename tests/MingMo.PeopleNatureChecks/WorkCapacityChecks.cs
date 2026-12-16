using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class WorkCapacityChecks
{
    internal static void Run()
    {
        var world = Game.OpenNew(new WorldOptions { StartYear = 1640, Seed = 0, HistoryEnabled = true });
        world.AdvanceTo(60);
        var before = world.StateHash();
        var batches = world.State.Batches;
        foreach (var batch in batches.Values)
        {
            int careAndWork = 0, used = 0, combined = 0;
            long paid = 0;
            foreach (string rid in batch.Regions.Keys)
            {
                var view = CommittedWorkCapacity.Read(batch, rid);
                paid += view.PaidWork;
                if (view.Nonfarm.People != view.NonfarmUnused + view.OtherNonfarmUsed + view.PaidWork ||
                    view.Nonfarm.Slices.Any(s => s.Labels.ContainsKey("household")))
                    throw new InvalidOperationException("Work was duplicated or assigned to an unknown household.");
                if (view.NonfarmUsed > 0) used++;
                if (view.Society.OrdinaryCareWorkerMonths == 0 || view.Nonfarm.People == 0) continue;
                careAndWork++;
                if (view.NonfarmUsed > 0) combined++;
                if (careAndWork == 1)
                    Console.WriteLine($"Ordinary {rid} M{batch.Month}: adults {view.Society.Margins["working_age"]}, unavailable {view.UnavailableBeforeAssignments}, " +
                        $"care {view.Society.Margins["care_workers"]}, productive {view.Society.Margins["productive_workers"]}, " +
                        $"nonfarm {view.Nonfarm.People}, used {view.NonfarmUsed}, paid {view.PaidWork}, household unknown.");
            }
            Console.WriteLine($"Ordinary 1640/0 M{batch.Month}: {batch.Regions.Count} reconciled, {careAndWork} ordinary care plus industrial allocation, {used} actual industrial users, paid {paid}.");
            if ((batch.Month == 1 && (used != 0 || paid != 0)) || (batch.Month == 2 && combined == 0))
                throw new InvalidOperationException("Ordinary no-work or care with actual industry window changed.");
        }
        if (world.StateHash() != before) throw new InvalidOperationException("Projection mutated World.");

        // Mutations are confined to detached observations, not World.
        void Reject(string name, Action<Batch> change)
        {
            var copy = world.State.Batches[1];
            change(copy);
            try { CommittedWorkCapacity.Read(copy, "liaodong"); }
            catch (ArgumentException) { Console.WriteLine($"Rejected {name}."); return; }
            throw new InvalidOperationException("Invalid capacity accepted: " + name);
        }
        Fact Social(Batch b) => b.Facts["environment"].Single(f => f.Subject == "liaodong" && f.Topic == "region_social_settled");
        Reject("double use of actual care", b => Social(b).Numbers["productive_workers"] += Social(b).N("care_workers"));
        Reject("unknown care workers", b => Social(b).Numbers.Remove("care_workers"));
        Reject("inconsistent patient backlog", b => Social(b).Numbers["care_waiting"]++);
        Reject("different cutoff", b => Social(b).Numbers["day"]--);
        Reject("overbooked industry", b => b.Industry["liaodong"].WorkersUsed = b.Regions["liaodong"].NonfarmWorkers + 1);
        if (world.StateHash() != before) throw new InvalidOperationException("Negative checks changed World.");
    }
}
