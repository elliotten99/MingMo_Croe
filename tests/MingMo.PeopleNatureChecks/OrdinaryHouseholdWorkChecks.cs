using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class OrdinaryHouseholdWorkChecks
{
    private static void Require(bool ok, string problem)
    {
        if (!ok) throw new InvalidOperationException(problem);
    }

    internal static void Run()
    {
        var world = Game.OpenNew(new WorldOptions { StartYear = 1640, Seed = 0, HistoryEnabled = true });
        world.AdvanceTo(360);
        var state = world.State;
        int formedRows = 0, birthRows = 0, officeRows = 0;
        var offices = new HashSet<string>(StringComparer.Ordinal);
        foreach (var batch in state.Batches.Values)
        {
            var environment = batch.Facts["environment"].ToLookup(fact => fact.Subject, StringComparer.Ordinal);
            foreach (var social in batch.Facts["environment"].Where(fact => fact.Topic == "region_social_settled"))
            {
                string region = social.Subject;
                long householdWork = social.N("household_formation_workers", -1), newHouseholds = social.N("new_households", -1);
                var committed = CommittedSociety.Read(batch.Id, social);
                Require(householdWork == 2 * newHouseholds && newHouseholds >= 0 &&
                    newHouseholds <= committed.Margins["household_units"], "Ordinary household formation differs from settled worker-months.");
                long roster = social.N("qualified_service_workers", -1);
                long civil = batch.OfficeHoursUsed.GetValueOrDefault(region);
                long commercial = batch.EconomyOfficeHoursUsed.GetValueOrDefault(region);
                Require(roster >= 0 && civil >= 0 && commercial >= 0 && civil + commercial <= roster,
                    "Actual public and commercial office work did not share the one qualified roster.");
                if (civil + commercial > 0)
                {
                    officeRows++;
                    if (offices.Add(region) && offices.Count <= 3)
                        Console.WriteLine($"Office {region}/M{batch.Month}: qualified services {roster}, public {civil}, market {commercial}, source {batch.Id}");
                }
                if (newHouseholds > 0)
                {
                    formedRows++;
                    long beforeUses = social.N("productive_after_housing", social.N("productive_workers"));
                    long actualFarm = batch.Regions[region].AbleWorkers;
                    long actualIndustry = batch.Regions[region].NonfarmWorkers;
                    var industry = environment[region].SingleOrDefault(fact => fact.Topic == "industrial_labor");
                    long otherLand = industry?.N("land_labor_used") ?? 0;
                    long bast = industry?.N("bast_establishment_workers") ?? 0;
                    Require(beforeUses == checked(actualFarm + actualIndustry + otherLand + bast),
                        "The remaining actual workers were expanded or charged again downstream.");
                    Require(social.S("household") == "" && social.S("work_basis") == "" &&
                        !ResidentCareWork.HasHourlyCareSource(social), "Ordinary formation gave a personal work authority.");
                    if (formedRows <= 5)
                        Console.WriteLine($"Formed {region}/M{batch.Month}: {newHouseholds} households, {householdWork} worker-months; " +
                            $"productive {beforeUses}, agriculture {actualFarm}, industry {actualIndustry}, other land/bast {otherLand}/{bast}; source {batch.Id}");
                }
                long births = social.N("births");
                if (births > 0 && state.Batches.TryGetValue(batch.Month - 1, out var prior))
                {
                    var life = CommittedGroupLife.Read(prior, region, state.FlowPools).Single(fact => fact.Kind == GroupLifeKind.Birth);
                    Require(life.People == births && social.N("working_age") + social.N("dependents") == social.N("people"),
                        "Prior actual birth was not read by ordinary dependency accounting.");
                    birthRows++;
                    if (birthRows <= 3)
                        Console.WriteLine($"Birth {region}/M{batch.Month}: observed {births}, dependents {social.N("dependents")}, " +
                            $"household food need {social.N("household_food_need")}; source {life.Id}");
                }
            }
        }
        Require(formedRows > 0 && birthRows > 0 && officeRows > 0, "The real ordinary window did not exercise all three paths.");
        Console.WriteLine($"Ordinary 1640 seed0 M1–12: formation rows {formedRows}, birth-to-dependency rows {birthRows}, actual office rows {officeRows}; state {world.StateHash()}.");
    }
}
