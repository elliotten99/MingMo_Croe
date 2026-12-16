using MingMo.Core;

internal static class OfficeClosureChecks
{
    internal static void Run()
    {
        // Same published composition and register profile as RegisterRoleChecks.
        // This is not the unconfigured ordinary household trajectory.
        var options = new WorldOptions { StartYear = 1627, Seed = 29, HistoryEnabled = false };
        foreach (string key in new[] { "building_assets", "outcome_feedback", "cabinet_opportunity", "repair_procurement" })
            options.Parameters[key] = new Record { Numbers = { ["enabled"] = 1 } };
        options.Parameters["repair_procurement"].Text["mode"] = "purchase";
        var composition = new Record { Numbers = { ["enabled"] = 1, ["opening_year"] = 1627 } };
        foreach (string region in Geography.Create(options).Regions.Keys)
            composition.Numbers["initial_clerical/" + region] = region == "central_plains" ? 4 : 2;
        options.Parameters["population_composition"] = composition;
        options.Parameters["regional_office"] = new Record { Numbers = { ["role_decisions"] = 1 } };

        var world = Game.Open(options);
        world.AdvanceTo(360);
        var state = world.State;
        int rows = 0, losses = 0, shared = 0;
        foreach (var batch in state.Batches.Values)
        foreach (var social in batch.Facts["environment"].Where(fact => fact.Topic == "region_social_settled"))
        {
            string region = social.Subject;
            var actual = batch.Regions[region];
            long before = social.N("qualified", -1), closing = social.N("closing_qualified", -1);
            long usedByPublic = batch.OfficeHoursUsed.GetValueOrDefault(region);
            long usedByMarket = batch.EconomyOfficeHoursUsed.GetValueOrDefault(region);
            if (before < 0 || closing < 0 || closing != actual.QualifiedWorkers ||
                actual.QualifiedServiceWorkers > closing || usedByPublic + usedByMarket > actual.QualifiedServiceWorkers)
                throw new InvalidOperationException($"Inconsistent settled qualifications and actual office work in {region}/M{batch.Month}.");
            rows++;
            if (closing < before)
            {
                losses++;
                Console.WriteLine($"Qualification loss {region}/M{batch.Month}: {before}->{closing}; " +
                    $"office {actual.QualifiedServiceWorkers}, public {usedByPublic}, market {usedByMarket}; source {batch.Id}");
            }
            if (usedByPublic > 0 && usedByMarket > 0) shared++;
        }
        if (losses == 0 || shared == 0)
            throw new InvalidOperationException("No actual qualification loss or shared office work was covered.");
        Console.WriteLine($"1627/seed29 composition register scenario: {rows} rows, {losses} actual qualification losses, " +
            $"{shared} public-and-market shared uses, no office limit exceeds actual qualified residents. D360 state {world.StateHash()}.");
    }
}
