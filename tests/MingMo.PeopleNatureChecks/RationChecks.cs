using MingMo.Core;

internal static class RationChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        var options = new WorldOptions { StartYear = 1640, Seed = 0, HistoryEnabled = false };
        World old = Game.Open(options);
        var enabled = new Record();
        enabled.Numbers.Add("enabled", 1);
        options.Parameters.Add(World.DailyHouseholdFoodOption, enabled);
        World daily = Game.Open(options);
        var regions = Geography.Create(options).Regions.Keys.ToArray();
        var totals = regions.ToDictionary(region => region, _ => (Need: 0L, Eaten: 0L));
        bool foundShortfall = false;
        long cumulative = 0;
        long provision = 0;
        long openingGrain = daily.Conservation().N("grain");
        for (int day = 1; day <= 120; day++)
        {
            daily.AdvanceTo(day);
            foreach (string region in regions)
            {
                var ration = daily.ReadDailyHouseholdRation(region);
                Check(ration.N("day") == day, "Stale daily food read");
                long need = ration.N("need"), eaten = ration.N("consumed");
                var prior = totals[region];
                totals[region] = (prior.Need + need, prior.Eaten + eaten);
                cumulative += eaten;
            }
            if (day % 30 != 0) continue;
            var state = daily.State;
            var batch = state.Batches[day / 30];
            foreach (string region in regions)
            {
                var expected = totals[region];
                var actual = batch.Regions[region];
                Fact assessed = batch.Facts["environment"].Single(f =>
                    f.Topic == "region_environment_settled" && f.Subject == region);
                Check(actual.Need == expected.Need && actual.Consumed == expected.Eaten &&
                    assessed.N("hunger_shortfall") == expected.Need - expected.Eaten &&
                    assessed.S("ration_basis") == "committed_daily_household_window",
                    "Environment failed to consume the committed actual daily window");
                if (expected.Need > expected.Eaten && !foundShortfall)
                {
                    Console.WriteLine($"{region}/D{day} actual need={expected.Need} eaten={expected.Eaten} " +
                        $"shortfall={assessed.N("hunger_shortfall")}");
                    foundShortfall = true;
                }
                totals[region] = default;
            }
            provision += batch.Provisions.Sum(p => p.Grain);
            Check(state.Accounts.Values.Sum(a => a.ProvisionConsumed) == provision,
                "Settled public grain does not reconcile");
            Check(state.Accounts.Values.Sum(a => a.Consumed) == cumulative + provision,
                "World charged already committed grain again");
            Check(daily.Conservation().N("grain") ==
                openingGrain + state.Accounts.Values.Sum(a => a.Produced) - cumulative - provision,
                "Household and public consumption do not reconcile against real stocks");
        }
        Check(foundShortfall, "The short window did not exercise actual ration shortage");

        old.AdvanceTo(30);
        Check(old.ReadDailyHouseholdRation(regions[0]) == null &&
            old.State.Batches[1].Facts["environment"].All(f => f.S("ration_basis") == ""),
            "Opt-out must retain the previous monthly path");
        Console.WriteLine($"PM-NAT daily assessed windows=4 regions={regions.Length} " +
            $"actual household grain={cumulative} public grain={provision} D120 state={daily.StateHash()}");
    }
}
