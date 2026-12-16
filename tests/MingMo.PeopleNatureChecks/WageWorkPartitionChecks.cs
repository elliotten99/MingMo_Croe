using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class WageWorkPartitionChecks
{
    private static void Require(bool ok, string problem)
    {
        if (!ok) throw new InvalidOperationException(problem);
    }

    private static void Reject(Action invalid)
    {
        try { invalid(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Invalid worker assignment accepted.");
    }

    public static void Run()
    {
        const string region = "sample";
        var choice = new Fact { Topic = "private_wage_labor_available", Subject = region, Basis = "wage-choice/sample/3" };
        var pay = new Fact { Topic = "private_wage_settled", Subject = region, Basis = "sample/pay/3" };
        foreach (var row in new[] { choice, pay })
        {
            row.Numbers["as_of"] = 3;
            row.Text["worker_group"] = WageLivelihoodRules.Group;
            row.Text["task"] = WageLivelihoodRules.Task;
        }
        choice.Numbers["nonfarm_workers"] = 7;
        choice.Numbers["trial_workers"] = 2;
        choice.Numbers["renewal_willing_lower_bound"] = 3;
        choice.Numbers["workers"] = 5;
        choice.Numbers["source_paid_month"] = 2;
        choice.Numbers["source_worked_hours"] = choice.Numbers["source_paid_silver"] = 4;
        choice.Numbers["feedback_enabled"] = 1;
        choice.Numbers["all_resident_exits_since_pay"] = 1;
        choice.Numbers["paid_workers_remaining_lower_bound"] = 3;
        choice.Refs.Add("sample/pay/2");
        pay.Text["recipient"] = WageGroupCustody.HolderId(region);
        pay.Text["employer"] = region;
        pay.Numbers["unit_wage"] = 1;
        pay.Refs.Add(choice.Basis);
        ResidentProjection Read() => WageWorkPartition.Read(region, 3, 7, choice, pay);
        void Work(long n) => pay.Numbers["worked_hours"] = pay.Numbers["paid_silver"] =
            pay.Numbers["fiber_used"] = pay.Numbers["output_units"] = n;
        Work(4);
        var partial = Read();
        Require(WageWorkPartition.Bounds(choice, 4) == (1L, 2L, 2L, 3L) &&
            partial.Slices.Single(s => s.Labels.ContainsKey("pay_basis")).Labels["choice"] == "unknown_mix",
            "Partial pooled payroll assigned an unproven worker type.");
        Work(5);
        var full = Read();
        var actual = full.Slices.Where(s => s.Labels.ContainsKey("pay_basis")).ToArray();
        Require(actual.Single(s => s.Labels["choice"] == "trial").People == 2 &&
            actual.Single(s => s.Labels["choice"] == "renewal").People == 3 &&
            full.Slices.Single(s => !s.Labels.ContainsKey("choice")).People == 2,
            "Confirmed work did not preserve the choice split.");
        Work(6);
        Reject(() => Read());
        Work(5);
        Reject(() => WageWorkPartition.Read(region, 4, 7, choice, pay));
        Reject(() => WageWorkPartition.Read(region, 3, 8, choice, pay));
        choice.Numbers["all_resident_exits_since_pay"] = 2;
        Reject(() => Read());
        choice.Numbers["all_resident_exits_since_pay"] = 1;
        pay.Refs.Clear();
        Reject(() => Read());
        Console.WriteLine("Controlled: 7 nonfarm, trial 2 + renewal 3; paid 4 ambiguous, paid 5 attributed; rejected overuse, wrong cutoff, pool, exits and reference.");

        var world = Game.OpenNew(new WorldOptions { StartYear = 1640, Seed = 0, HistoryEnabled = true });
        world.AdvanceTo(240);
        int rows = 0, care = 0, settled = 0;
        foreach (var batch in world.State.Batches.Values)
        {
            var env = batch.Facts["environment"].ToLookup(f => f.Subject);
            foreach (var row in batch.Facts["environment"].Where(f => f.Topic == "private_wage_labor_available"))
            {
                string rid = row.Subject;
                var social = env[rid].Single(f => f.Topic == "region_social_settled");
                var work = env[rid].SingleOrDefault(f => f.Topic == "industrial_labor");
                var paid = batch.Facts.Values.SelectMany(facts => facts).SingleOrDefault(f => f.Topic == "private_wage_settled" && f.Subject == rid);
                long pool = batch.Regions[rid].NonfarmWorkers;
                var view = WageWorkPartition.Read(rid, batch.Month, pool, row, paid);
                Require(pool == (work?.N("workers") ?? 0) && view.Slices.Sum(s => s.People) == pool &&
                    view.Slices.All(s => s.Labels["qualification"] == "qualification_unknown") &&
                    view.Slices.Where(s => s.Labels.ContainsKey("choice")).Sum(s => s.People) == row.N("workers") &&
                    view.Slices.Where(s => s.Labels.ContainsKey("pay_basis")).Sum(s => s.People) == (paid?.N("worked_hours") ?? 0),
                    "Existing allocation, willingness or payroll changed in projection.");
                long spent = new[] { "care_need", "care_workers", "students", "teachers", "qualified_service_workers",
                    "household_formation_workers", "public_labor_used", "service_workers", "productive_workers" }
                    .Sum(key => social.Numbers[key]);
                Require(spent <= social.N("working_age") && pool <= social.N("productive_workers"),
                    "Reused care, health or nonfarm workforce.");
                if (social.N("care_workers") > 0 && pool > 0) care++;
                if (paid != null)
                {
                    settled++;
                    Console.WriteLine($"{rid} M{batch.Month}: nonfarm {pool}, willing {row.N("workers")}, paid {paid.N("worked_hours")}, basis {paid.Basis}");
                }
                rows++;
            }
        }
        Console.WriteLine($"Ordinary 1640/0 D240: rows {rows}, care with industry {care}, settled {settled}.");
        Require(rows > 0 && settled > 0, "Missing ordinary pay evidence.");
    }
}
