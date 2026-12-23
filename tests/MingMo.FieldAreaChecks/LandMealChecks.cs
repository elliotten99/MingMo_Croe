using MingMo.Core;

internal static class LandMealChecks
{
    // Replay the first planting decision with the same five missed portions.
    // Only the reason, current grain or prior request varies between cases.
    internal static void Run(Opening map)
    {
        const string site = "songjiang";
        var input = new MonthInput
        {
            Opening = map, State = LandTenure.Initial(map), Month = 1, MonthOfYear = 1, Day = 30, Year = map.StartYear,
            Options = Game.PrepareNewOptions(new WorldOptions { StartYear = map.StartYear }, Game.WorldBaseline)
        };
        foreach (var (id, r) in map.Regions)
        {
            input.Accounts[id] = new Account { Id = id, Location = id, People = r.People, Grain = r.Grain,
                Need = r.NeedPerMonth, AbleWorkers = r.People };
            input.Jurisdictions[id] = new Jurisdiction { Region = id, Controller = r.Controller,
                Collector = r.Polity, LegalPolity = r.LegalPolity };
        }
        foreach (var (id, holder) in map.PrivateHolders)
            input.Accounts[id] = new Account { Id = id, Location = holder.Region, Silver = holder.OpeningSilver };
        input.State = LandTenure.Plan(input).State;
        input.Month = input.MonthOfYear = 2;
        input.Day = 60;
        var local = input.Accounts[site];
        local.Shortfall = 5;
        void Check(long? gap, long stock, long request, long cotton)
        {
            var meal = new Fact { Topic = "region_environment_settled", Subject = site,
                Numbers = { ["month"] = 1, ["hunger_shortfall"] = local.Shortfall } };
            if (gap.HasValue)
            {
                meal.Numbers["meal_supply_gap"] = gap.Value;
                meal.Numbers["meal_deferred"] = local.Shortfall - gap.Value;
            }
            input.PreviousFacts["environment"] = new() { meal };
            input.PreviousFacts["nonfarm"] = new() { new Fact { Topic = "nonfarm_labor_requested",
                Subject = site, Numbers = { ["workers"] = request } } };
            local.Grain = stock;
            var land = LandTenure.Plan(input).Land[site];
            if (land.N("fiber_land_units") != cotton || land.N("grain_land_units") + cotton != land.N("land_units") ||
                local.Grain != stock || local.Shortfall != 5)
                throw new InvalidOperationException($"Land decision gap={gap} grain={stock} request={request}");
        }
        Check(0, 95, 7, 2);
        Check(5, 95, 7, 0);
        Check(1, 95, 7, 0);
        Check(null, 95, 7, 0);
        Check(0, local.Need - 1, 7, 0);
        Check(0, local.Need, 7, 2);
        Check(0, 95, 0, 0);
        Console.WriteLine("PASS land respects meal causes, missing history, requests and current grain");
    }
}
