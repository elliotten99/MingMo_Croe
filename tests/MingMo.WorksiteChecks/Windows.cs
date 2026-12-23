using System.Reflection;
using MingMo.Core;

internal static partial class Program
{
    // Exercise isolated proposals with controlled histories. No alternate
    // production rule or mutable access to the live World is needed.
    private static T Clock<T>(string method) where T : Delegate =>
        typeof(World).Assembly.GetType("MingMo.Core.Continuity.ProductionClock", true)
            .GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate<T>();

    private sealed class Sample
    {
        const string Id = "songjiang";
        readonly WorldOptions options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        readonly Opening opening = new();
        readonly WorldState closed = new();
        readonly Action<int,Opening,WorldOptions,WorldState,DomainState,Func<string,long>> plan =
            Clock<Action<int,Opening,WorldOptions,WorldState,DomainState,Func<string,long>>>("Plan");
        internal RegionSpec Spec => opening.Regions[Id];
        internal Account Local => closed.Accounts[Id];
        internal Record Row => closed.Domains[World.DayFrame].Rows["local/" + Id];

        internal Sample(int season = 1)
        {
            var region = Geography.Create(options).Regions[Id];
            region.MarketContacts.Clear();
            region.Numbers["sector_enabled"] = 0;
            region.Numbers["textile_frames"] = 40;
            opening.StartMonth = season;
            opening.Regions[Id] = region;
            closed.Accounts[Id] = new Account { Id = Id, People = region.People, Grain = 1000,
                Need = region.NeedPerMonth, Fiber = 40 };
            closed.Domains["land"] = LandTenure.Initial(opening);
            closed.Domains["nonfarm"] = Nonfarm.Initial(opening);
            closed.Domains["nonfarm"].Rows[Id].Numbers["labor_requested"] = 40;
            closed.Domains[World.DayFrame] = new DomainState();
            closed.Domains[World.DayFrame].Row("local/" + Id);
        }

        internal Record Step(long workers = 40, long held = 0, long duty = 0, long lost = 0,
            Func<string, string, long, bool> preferField = null, long? standing = null, Action<Record> prepare = null)
        {
            var frame = new DomainState();
            var local = frame.Row("local/" + Id);
            local.Numbers["day"] = closed.Day + 1;
            local.Numbers["house_work_cap"] = workers;
            if (standing.HasValue) local.Numbers["standing_grain"] = standing.Value;
            local.Numbers["public_today"] = duty;
            if (lost > 0) local.Numbers["weather_farm_lost"] = lost;
            local.Numbers["canal_today"] = held;
            local.Numbers["canal_workers"] = (closed.Day % 30 == 0 ? 0 : Row.N("canal_workers")) + held;
            prepare?.Invoke(local);
            var previous = Row;
            long before = Local.Fiber;
            if (preferField == null) plan(closed.Day + 1, opening, options, closed, frame, _ => 0);
            else Clock<Action<int, Opening, WorldOptions, WorldState, DomainState, Func<string, long>,
                Func<string, string, long, bool>>>("PlanShifts")(closed.Day + 1, opening, options, closed, frame, _ => 0, preferField);
            Check(previous.N("day") == closed.Day && Local.Fiber == before, "mutated a closed day");
            Check(local.N("prod_farm") + local.N("prod_industry") + held + duty <= workers, "labor overbooked");
            closed.Day++;
            closed.Month = closed.Day / 30;
            closed.Domains[World.DayFrame] = frame;
            return Row;
        }

        internal DomainPlan Propose(long water = 0)
        {
            var input = new MonthInput { Month = 1, Day = 30, MonthOfYear = opening.StartMonth, Opening = opening,
                State = closed.Domains["nonfarm"], Options = options };
            var view = new Account { Id=Id, NonfarmWorkers=40, Grain=Local.Grain, People=Local.People,
                Need=Local.Need, Fiber=Local.Fiber, BastFiber=Local.BastFiber, Yarn=Local.Yarn,
                Cloth=Local.Cloth, SectorStock=Local.SectorStock };
            input.Environment.Row("region/" + Id).Numbers["bast_processing_water"] = water;
            input.Accounts.Add(Id, view);
            Clock<Action<Record,MonthInput,string>>("ProjectShop")(Row, input, Id);
            return Nonfarm.Plan(input);
        }

        internal IndustrySettlement Result => Propose().Industry[Id];

        internal void Bast()
        {
            Local.Fiber = 0;
            Local.BastFiber = 40;
            closed.Domains["nonfarm"].Rows[Id].Numbers["bast_input_requested"] = 40;
        }

        internal void Tools()
        {
            Local.Fiber = 0;
            Spec.Numbers["sector_enabled"] = Spec.Numbers["local_iron_skill"] = 1;
            foreach (var key in new[] { "salt", "medicine", "fish", "livestock", "ore", "timber" })
                Spec.Numbers["ecology/" + key] = 0;
            Local.SectorStock["ore"] = Local.SectorStock["timber"] = 2;
        }
    }

    static void Windows()
    {
        var full = new Sample();
        var late = new Sample();
        var release = new Sample();
        var broken = new Sample();
        var tools = new Sample();
        var noOre = new Sample();
        var replaced = new Sample();
        var fish = new Sample();
        var bast = new Sample();
        bast.Bast();
        tools.Tools();
        noOre.Tools();
        fish.Tools();
        fish.Spec.Numbers["ecology/fish"] = 1;
        fish.Local.Grain = 0;
        for (int d = 1; d <= 30; d++)
        {
            full.Step();
            bast.Step();
            late.Local.Fiber = d == 30 ? 40 : 0;
            late.Step();
            release.Step(40, d < 30 ? 25 : 0, d < 30 ? 15 : 0);
            broken.Step(d == 13 ? 0 : 40);
            tools.Step();
            noOre.Local.SectorStock["ore"] = d == 30 ? 2 : 0;
            noOre.Step();
            replaced.Local.Fiber = d == 20 ? 0 : 40;
            replaced.Step();
            fish.Step();
            if (d == 13) Check(broken.Row.N("prod_paused") == 40 &&
                broken.Row.S("prod_shop") == "interrupted", "failed to preserve interruption");
        }
        Check(full.Result.YarnProduced == 40 && full.Result.ClothProduced == 0, "same-window yarn woven");
        foreach (var sample in new[] { late, release })
            Check(sample.Row.N("prod_wip/01/spin") == 40 && sample.Result.YarnProduced == 0 &&
                sample.Result.FiberUsed == 0, "summed late pieces, assigned absent labor or spent early");
        Check(release.Row.N("prod_public_days") == 15 * 29 && release.Row.N("prod_net_days") == 40,
            "canal and public holds deducted twice or skipped");
        Check(broken.Row.N("prod_interrupted_days") == 1 && broken.Row.N("prod_wip/29/spin") == 40 &&
            broken.Result.YarnProduced == 0, "one-day interruption erased");
        Check(broken.Step(41).N("prod_ready/spin") == 40, "partial work did not survive the window");
        Check(replaced.Row.N("prod_input_lost_days") == 19 * 40 && replaced.Row.N("prod_wip/10/spin") == 40 &&
            replaced.Result.YarnProduced == 0, "a replacement lot inherited old preparation");
        var washed = bast.Propose(3).Industry["songjiang"];
        Check(bast.Row.N("prod_ready/bast") == 20 && bast.Result.BastFiberUsed == 0 &&
            washed.BastFiberUsed == 3 && washed.WorkersUsed == 6 && washed.YarnProduced == 3,
            "wet processing ignored extra labor, prior approval or actual water");
        var iron = tools.Result;
        Check(iron.SectorProduced["iron_tools"] == 2 && iron.SectorUsed["ore"] == 2 &&
            iron.SectorUsed["timber"] == 2, "tool inputs do not reconcile");
        Check(noOre.Result.SectorProduced.Count == 0 && noOre.Result.SectorUsed.Count == 0,
            "late ore became finished tools");
        var catchPlan = fish.Propose();
        Check(catchPlan.Industry["songjiang"].SectorProduced["fish"] == 1 &&
            catchPlan.State.Rows["songjiang"].N("standing/fish") == 0 && fish.Result.FoodDelivered == 0,
            "catch duplicated, prematurely eaten or exceeded source");

        var hungry = new Sample(5);
        var stocked = new Sample(5);
        hungry.Local.Grain = 0;
        var lack = hungry.Step(10);
        var plenty = stocked.Step(10);
        Check(lack.N("prod_target") > 0 && lack.N("prod_farm") > 0 && lack.N("prod_industry") == 0 &&
            plenty.N("prod_target") == 0 && plenty.N("prod_industry") > 0, "not responsive to usable grain");
        Check(hungry.Step(0).N("prod_farm") == 0 && hungry.Row.N("prod_stopped_days") == 1,
            "invented harvest labor");
        Console.WriteLine("PASS late inputs and workers, concurrent holds, interrupted preparation, timber and ore, wet processing, fishing, food choice");
    }
}
