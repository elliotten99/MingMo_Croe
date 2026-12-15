using MingMo.Core;

internal static class CareHealthChecks
{
    static void Check(bool valid, string why)
    {
        if (!valid) throw new InvalidOperationException(why);
    }

    internal static void Run()
    {
        // Controlled quantities, not estimated population or treatment rates.
        const string r = "test";
        var cfg = new EnvironmentDefinition { Policy = new NaturePolicy {
            BirthRateBp = 0, BaseDeathRateBp = 0, HungerDeathRateBp = 0, WeatherVariationBp = 0 } };
        cfg.Basins.Add("water", new BasinDefinition());
        cfg.Regions.Add(r, new RegionEnvironmentDefinition {
            ReferencePeople = 100, Basin = "water", NeedPerMonth = 10,
            YieldPerHarvest = 100, HarvestMonths = new[] { 4 },
            YieldByMonthBp = Enumerable.Repeat(10000, 12).ToArray(),
            Society = new SocietyProfile { CareNeedBp = 100, CareSlots = 2 } });

        EnvironmentPlan Step(EnvironmentState prior, int m, long completed, long outflow = 0, long consumed = 10)
        {
            var service = new Record();
            service.Numbers["care_units"] = completed;
            var residents = new PopulationSnapshot { People = 100-outflow, MigrationOut = outflow, Need = 10,
                PublicLaborDue = m == 2 ? 9 : 0 };
            return EnvironmentRules.PlanMonth(cfg, prior, new Dictionary<string, PopulationSnapshot> { [r] = residents },
                Array.Empty<EnvironmentalModifier>(), m, m*30, 1640, m, 0,
                recovery: new Dictionary<string, Record> { [r] = service },
                dailyRations: new Dictionary<string,(long Need,long Consumed)> { [r] = (10,consumed) });
        }

        var start = EnvironmentRules.InitialState(cfg);
        start.Pressure[r].Numbers["frailty_bp"] = 800;
        var first = Step(start,1,0,consumed:0);
        var second = Step(first.State,2,0);
        var third = Step(second.State,3,0);
        long Waiting(EnvironmentPlan plan) => plan.State.Society[r].CareWaiting;
        long Recovered(EnvironmentPlan plan) => plan.State.Pressure[r].N("report/frailty_recovered_bp");
        SocietyAudit Audit(EnvironmentPlan plan) => plan.State.Society[r].Ledger["4"];
        var due = Waiting(third);
        var none = Step(third.State,4,0);
        var exact = Step(third.State,4,due);
        var excess = Step(third.State,4,due+1);
        Check(Audit(excess).ExternalCareCompleted == due && Recovered(excess) == Recovered(exact) &&
            Audit(excess).ProductiveWorkers == Audit(exact).ProductiveWorkers,
            "An extra service without an outstanding patient improved health or labor");
        Check(Recovered(none) == 200 && Recovered(exact) > Recovered(none) && Waiting(none) > Waiting(exact) &&
            Audit(none).ProductiveWorkers < Audit(exact).ProductiveWorkers &&
            exact.Regions[r].Produced > none.Regions[r].Produced && Audit(exact).PublicLaborUsed == 0,
            "Public work must affect later care and production without a second worker charge");
        var half = Step(third.State,4,due,50);
        var afterExit = Step(third.State,4,due-due/2,50);
        Check(Audit(half).ExternalCareCompleted == due-due/2 && Recovered(half) == Recovered(afterExit) &&
            Recovered(half) == Math.Min(800, (due-due/2)*10000/50),
            "Exited residents still credited with recovery");
        var hungry = Step(second.State,3,0,consumed:0);
        var noFood = Step(hungry.State,4,due);
        Check(Recovered(noFood) == 0 && Audit(noFood).ExternalCareCompleted > 0,
            "Receiving care alone cannot replace actual food");
        Console.WriteLine($"Controlled M4 due={due}, no/exact/excess recovered bp={Recovered(none)}/{Recovered(exact)}/{Recovered(excess)}, " +
            $"labor={Audit(none).ProductiveWorkers}/{Audit(exact).ProductiveWorkers}, crop={none.Regions[r].Produced}/{exact.Regions[r].Produced}, " +
            $"after exit served={Audit(half).ExternalCareCompleted}, without food recovered={Recovered(noFood)}.");
    }
}
