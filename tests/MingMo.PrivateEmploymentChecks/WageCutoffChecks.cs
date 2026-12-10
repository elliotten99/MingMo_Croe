#nullable enable
using MingMo.Core;

// Synthetic checkpoints drive the production livelihood planner. The paid
// receipts and population counters are fixtures, not a replay of World.Clear.
internal static class WageCutoffChecks
{
    private const string Region = "r";
    private const string Wallet = "wage:r:textile_workers";
    private const string PayId = "settled-pay/r/1";

    private static DomainPlan Plan(int month, long deaths = 0, long departures = 0,
        DomainState? previousState = null, Fact? previousPay = null, Account? wallet = null)
    {
        var input = new MonthInput { Month = month, State = previousState ?? new DomainState() };
        input.Options.Parameters["private_employment"] = new Record();
        input.Options.Parameters["private_employment"].Numbers["enabled"] = 1;
        input.Options.Parameters["private_employment"].Numbers["trial_workers"] = 3;
        input.Options.Parameters["earned_livelihood"] = new Record();
        input.Options.Parameters["earned_livelihood"].Numbers["enabled"] = 1;
        input.Opening.Regions[Region] = new RegionSpec { Id = Region, People = 100, SaleReserveMonths = 2 };
        input.Accounts[Region] = new Account
        {
            Id = Region, People = 100 - deaths - departures, Grain = 40, Need = 10,
            Deaths = deaths, MigrationOut = departures
        };
        input.Accounts[Wallet] = wallet ?? new Account { Id = Wallet, Location = Region };
        input.Assets["r/housing"] = new AssetStock
        {
            Region = Region, Family = "housing", CapacityUnit = "resident_place",
            Sound = 100, Opening = 100, CapacityPerUnit = 1
        };
        if (previousPay != null)
            input.PreviousFacts["settlement"] = new List<Fact> { previousPay };
        var plan = new DomainPlan();
        plan.Regions[Region] = new RegionSettlement { NonfarmWorkers = 6, Consumed = 10, Need = 10 };
        WageLivelihoodRules.Plan(input, plan);
        return plan;
    }

    private static Fact Pay(long hours = 1, long? deathsAtPay = null, long? departuresAtPay = null)
    {
        var pay = new Fact { Topic = "private_wage_settled", Subject = Region, Basis = PayId };
        pay.Text["employer"] = Region;
        pay.Text["worker_group"] = "textile_workers";
        pay.Text["recipient"] = Wallet;
        pay.Text["task"] = "cotton_spinning";
        pay.Numbers["as_of"] = 1;
        pay.Numbers["worked_hours"] = hours;
        pay.Numbers["paid_silver"] = hours;
        pay.Numbers["output_units"] = hours;
        if (deathsAtPay.HasValue) pay.Numbers["resident_deaths_at_pay"] = deathsAtPay.Value;
        if (departuresAtPay.HasValue) pay.Numbers["resident_migration_out_at_pay"] = departuresAtPay.Value;
        return pay;
    }

    private static Account PaidWallet(long hours, long deathsAtPay)
    {
        var wallet = new Account { Id = Wallet, Location = Region, Silver = hours };
        wallet.Text["last_wage_basis"] = PayId;
        wallet.Numbers["last_wage_month"] = 1;
        wallet.Numbers["last_wage_hours"] = hours;
        wallet.Numbers["last_wage_deaths"] = deathsAtPay;
        wallet.Numbers["last_wage_migration_out"] = 0;
        return wallet;
    }

    private static void Expect(DomainPlan plan, long hours, long present, long renewal, long allPriorExits)
    {
        var work = plan.Facts.Single(f => f.Topic == "private_wage_labor_available");
        var food = plan.Facts.Single(f => f.Topic == "worker_food_choice");
        var seen = (work.N("source_worked_hours"), food.N("present_paid_workers_lower_bound"),
            work.N("renewal_willing_lower_bound"), work.N("all_resident_exits"));
        if (seen != (hours, present, renewal, allPriorExits))
            throw new InvalidOperationException(
                $"expected hours/present/renewal/all exits {(hours, present, renewal, allPriorExits)}, observed {seen}");
        if (hours > 0 && (!work.Refs.Contains(PayId) || work.N("source_paid_silver") != hours))
            throw new InvalidOperationException("missing actual prior wage citation");
    }

    private static void RejectPartial(DomainState previous)
    {
        try
        {
            Plan(2, deaths: 2, previousState: previous, previousPay: Pay(deathsAtPay: 2), wallet: PaidWallet(1, 2));
        }
        catch (InvalidOperationException e) when (e.Message.Contains("incomplete exit counters"))
        {
            return;
        }
        throw new InvalidOperationException("accepted half a paycheck cutoff");
    }

    public static void Run()
    {
        Console.WriteLine($"Synthetic wage scenarios over rules {SourceIdentity.Sha256}");
        var initial = Plan(1).State;
        var cases = new (string Name, Action Run)[]
        {
            ("same batch death before pay", () =>
                Expect(Plan(2, deaths: 2, previousState: initial,
                    previousPay: Pay(deathsAtPay: 2, departuresAtPay: 0), wallet: PaidWallet(1, 2)), 1, 1, 1, 2)),
            ("same batch departure after pay", () =>
                Expect(Plan(2, departures: 1, previousState: initial,
                    previousPay: Pay(deathsAtPay: 0, departuresAtPay: 0), wallet: PaidWallet(1, 0)), 1, 0, 0, 1)),
            ("later departure first counts in the next opening", () =>
            {
                var wallet = PaidWallet(1, 0);
                var second = Plan(2, previousState: initial,
                    previousPay: Pay(deathsAtPay: 0, departuresAtPay: 0), wallet: wallet);
                Expect(second, 1, 1, 1, 0);
                Expect(Plan(3, departures: 1, previousState: second.State, wallet: wallet), 0, 0, 0, 1);
            }),
            ("three departures against two paid shifts clamp at zero", () =>
                Expect(Plan(2, departures: 3, previousState: initial,
                    previousPay: Pay(2, 0, 0), wallet: PaidWallet(2, 0)), 2, 0, 0, 3)),
            ("legacy receipt uses conservative opening counters", () =>
                Expect(Plan(2, deaths: 1, previousState: initial,
                    previousPay: Pay(), wallet: PaidWallet(1, 0)), 1, 0, 0, 1)),
            ("half a cutoff is rejected", () => RejectPartial(initial)),
            ("reservation and cash without actual pay create no anchor", () =>
            {
                var reservation = Pay();
                reservation.Topic = "private_wage_reserved";
                Expect(Plan(2, previousState: initial, previousPay: reservation,
                    wallet: new Account { Id = Wallet, Location = Region, Silver = 5 }), 0, 0, 0, 0);
            })
        };
        int failures = 0;
        foreach (var test in cases)
        {
            try
            {
                test.Run();
                Console.WriteLine($"PASS {test.Name}");
            }
            catch (Exception e)
            {
                failures++;
                Console.WriteLine($"FAIL {test.Name}: {e.Message}");
            }
        }
        Console.WriteLine($"Wage timing: {cases.Length - failures}/{cases.Length} passed");
        Environment.ExitCode = failures == 0 ? 0 : 1;
    }
}
