using System.Linq;
using MingMo.Core;

internal static partial class Program
{
    private static void RationReserveAfterCommittedFood()
    {
        const string region = "test-region";
        const long ration = 8;

        long Read(long openingGrain, string committedRegion)
        {
            var input = new MonthInput { Month = 1 };
            var employment = new Record();
            employment.Numbers["enabled"] = 1;
            input.Options.Parameters["private_employment"] = employment;
            input.Opening.Regions[region] = new RegionSpec { Id = region, People = 20, SaleReserveMonths = 1 };
            input.Accounts[region] = new Account { Id = region, People = 20, Grain = openingGrain };
            if (committedRegion != null)
                input.DailyHouseholdRations.Add(committedRegion, (10, ration));
            var plan = new DomainPlan();
            plan.Regions[region] = new RegionSettlement { Produced = 1, Consumed = ration, Need = 10, NonfarmWorkers = 1 };
            WageLivelihoodRules.Plan(input, plan);
            Check(input.Accounts[region].Grain == openingGrain, "A reserve assessment must not post a physical debit.");
            return plan.Facts.Single(f => f.Topic == "private_wage_labor_available")
                .N("household_grain_after_consumption");
        }

        long legacy = Read(10, null);
        Check(legacy == 3, "A legacy unsettled ration is projected exactly once.");
        Check(Read(10, "other-region") == legacy, "A different area's daily receipt cannot cover this area.");
        Check(Read(2, region) == legacy, "The same real stock, after committed days, cannot have its ration subtracted again.");
    }
}
