using MingMo.Core;

internal static partial class Program
{
    // Replay an otherwise identical read cut with an earlier growing
    // interval missing. Only the untouched proposal goes back to World.
    static DomainPlan CompareHarvest(MonthInput input)
    {
        var factual = EnvironmentRules.Plan(input);
        if (input.Month != 4) return factual;
        var id = factual.Regions.First(k => k.Value.Produced > 0).Key;
        var window = input.Environment.Rows["field/" + id];
        var previous = window.Numbers["prod_cycle_limit"];
        long seconds = window.Numbers["prod_cycle_seconds"];
        window.Numbers["prod_cycle_seconds"] = window.Numbers["prod_cycle_limit"] = 0;
        var missed = EnvironmentRules.Plan(input);
        // Same land, water and final workforce. A partial earlier month
        // bounds the actual grain receipt even with no whole worker credit.
        const int shift = 8 * 3600;
        window.Numbers["prod_cycle_seconds"] = 29 * shift;
        var partial = EnvironmentRules.Plan(input);
        Check(partial.Regions[id].Produced > 0 && partial.Regions[id].Produced < factual.Regions[id].Produced &&
            partial.Regions[id].Consumed == factual.Regions[id].Consumed &&
            partial.Regions[id].NonfarmWorkers == factual.Regions[id].NonfarmWorkers,
            "partial agricultural time was lost, rounded to a full crop or spent on past meals");
        window.Numbers["prod_cycle_limit"] = previous;
        window.Numbers["prod_cycle_seconds"] = seconds;
        Check(missed.Regions[id].Produced == 0 && missed.Regions[id].AbleWorkers == factual.Regions[id].AbleWorkers &&
            missed.Regions[id].WaterPercent == factual.Regions[id].WaterPercent &&
            missed.Regions[id].Consumed == factual.Regions[id].Consumed,
            "an earlier missed stage was erased by harvest labor or changed past meals");
        return factual;
    }

    static IEnumerable<DomainRule> Rules()
    {
        yield return new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan);
        yield return new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan);
        yield return new DomainRule("environment","environment/1",EnvironmentRules.Initial,CompareHarvest)
            { PublishesPopulationReceipts=true };
        yield return new DomainRule("history","history/1",History.Initial,History.Plan);
        yield return new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan);
        yield return new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan);
        yield return new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan);
    }

    static void Trial()
    {
        var options = Game.PrepareNewOptions(new WorldOptions { StartYear=1627 }, Game.WorldBaseline);
        var opening = Geography.Create(options);
        const string id = "songjiang";
        var site = opening.Regions[id];
        site.Fiber = 4;
        site.Yarn = 0;
        site.Numbers["sector_enabled"] = 0;
        var w = new World(opening, options, Rules());
        w.AdvanceTo(60);
        var state = w.State;
        var batch = state.Batches[2];
        var local = state.Domains[World.DayFrame].Rows["local/" + id];
        var work = batch.Industry[id];
        var paid = batch.Facts["settlement"].Where(f => f.Subject == id && f.Topic == "private_wage_settled")
            .Sum(f => f.N("worked_hours"));
        Check(work.YarnProduced == 4 && work.FiberUsed == 4 && work.WorkersUsed == 4 &&
            local.N("prod_candidate_days") == 30 && local.N("prod_work_days") == 120 &&
            local.N("prod_unposted_slots") == 0 && work.ClothProduced == 0 &&
            state.Accounts[id].Yarn == 4 && paid == 0,
            "a conditional trial duplicated or displaced regular production");
        w.AdvanceTo(120);
        var closed = w.State;
        foreach (var region in opening.Regions.Values.Where(r => r.HarvestMonths.Contains(4)))
        {
            var receipt = closed.Domains[World.DayFrame].Rows["local/" + region.Id];
            var field = closed.Batches[4].Facts["environment"].Single(f =>
                f.Subject == region.Id && f.Topic == "field_work");
            Check(receipt.N("prod_cut/4") == 120 && receipt.N("prod_history_cut") == 0 &&
                receipt.N("prod_yield/4", -1) == closed.Batches[4].Regions[region.Id].Produced &&
                receipt.N("prod_seconds/4", -1) == field.N("cycle_intensity_seconds", field.N("cycle_seconds")) &&
                receipt.N("prod_workers/4", -1) == field.N("cycle_intensity", field.N("cycle_limit")),
                "seasonal receipt diverged from local settlement or altered its own plan");
        }
        Console.WriteLine("PASS trial candidates, four spindles, no duplicate pay and earlier field interruption");
    }
}
