using MingMo.Core;

internal static partial class Program
{
    // Same people, supplies and autumn result. Only the local spring
    // settlement varies. Exercise the full window down to finished yarn.
    static void CropHistory()
    {
        Sample Season(long? spring, long autumn, long? springSeconds = null)
        {
            var field = new Sample(2);
            field.Local.Grain = 0;
            for (int day = 1; day <= 360; day++)
            {
                var row = field.Step(100);
                if ((day == 120 && spring.HasValue) || day == 270)
                {
                    int month = day == 120 ? 5 : 10;
                    long grain = day == 120 ? spring.Value : autumn;
                    row.Numbers["prod_last_cut"] = row.Numbers[$"prod_cut/{month}"] = day;
                    row.Numbers["prod_last_yield"] = row.Numbers[$"prod_yield/{month}"] = grain;
                    row.Numbers["prod_last_workers"] = row.Numbers[$"prod_workers/{month}"] = 50;
                    if (day == 120 && springSeconds.HasValue) row.Numbers["prod_seconds/5"] = springSeconds.Value;
                }
            }
            for (int day = 1; day <= 30; day++) field.Step(100);
            return field;
        }
        var low = Season(50, 100);
        var rich = Season(100, 100);
        const long shift = 8 * 3600;
        var fraction = Season(50, 100, (50 * 30 + 15) * shift);
        Check(fraction.Row.N("prod_history_seconds") == (50 * 30 + 15) * shift &&
            fraction.Row.N("prod_target_seconds") == 909 * shift / 10 && fraction.Row.N("prod_target") == 91,
            "same-season history dropped the fractional intensity before scheduling");
        var failed = Season(0, 50);
        var unknown = Season(null, 50);
        Check(low.Row.N("prod_target") == 90 && rich.Row.N("prod_target") < 90 &&
            low.Result.YarnProduced < rich.Result.YarnProduced,
            "spring planning used the intervening autumn instead of the local spring settlement");
        Check(failed.Row.N("prod_target_seconds") == failed.Row.N("prod_crop_required_seconds") &&
            failed.Row.N("prod_history_cut") == 120 && failed.Row.N("prod_history_yield") == 0 &&
            unknown.Row.N("prod_history_cut") == 270 && unknown.Row.N("prod_target") == 90,
            "a recorded crop failure borrowed a different season's work rate");
        foreach (var field in new[] {low, rich, failed, unknown})
            Check(field.Row.N("prod_grain_gap") == 90 && field.Local.Grain == 0 &&
                field.Row.N("prod_last_cut") == 270, "old output counted as available food or altered the latest receipt");
        Console.WriteLine($"PASS spring history: farm {low.Row.N("prod_target")}/{rich.Row.N("prod_target")}, yarn {low.Result.YarnProduced}/{rich.Result.YarnProduced}");
        LossChoice();
    }

    // Isolate a fresh textile shift with a known shortage beyond the
    // protected interval. A missing receipt carries no evidence of failure.
    static void LossChoice()
    {
        const string id = "songjiang";
        var world = Game.OpenNew(new WorldOptions { StartYear = 1627 }, Game.WorldBaseline);
        var plan = typeof(World).GetMethod("PlanProductionDay", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic).CreateDelegate<Action<int,WorldState,DomainState>>(world);
        var record = Clock<Action<Record,int,long,long,long>>("RecordHarvest");
        (Record choice, Record local) At(long? spring)
        {
            var closed = world.State;
            closed.Month = 13;
            closed.Day = 390;
            var frame = new DomainState();
            foreach (string site in closed.Domains[World.DayFrame].Rows.Keys.Where(k => k.StartsWith("local/")))
            {
                closed.Domains[World.DayFrame].Rows[site].Numbers["day"] = 390;
                frame.Row(site).Numbers["day"] = 391;
            }
            var old = closed.Domains[World.DayFrame].Rows["local/" + id];
            if (spring.HasValue) record(old, 5, 150, spring.Value, spring == 0 ? 0 : 150L * 30 * 8 * 3600);
            record(old, 10, 300, 200, 100L * 30 * 8 * 3600);
            var now = frame.Rows["local/" + id];
            now.Numbers["house_work_cap"] = 100;
            now.Numbers["harvest_cut"] = 510;
            now.Numbers["harvest_meals"] = 119;
            now.Numbers["harvest_need"] = 178;
            now.Numbers["harvest_gap"] = 78;
            now.Numbers["grain_after_ration"] = 100;
            closed.Domains["nonfarm"].Rows[id].Numbers["labor_requested"] = 6;
            closed.Accounts[id].Grain = 100;
            closed.Accounts[id].Yarn = 2;
            plan(391, closed, frame);
            return (frame.Rows["field_choice/" + id], now);
        }
        var loss = At(0);
        var unknown = At(null);
        var ample = At(230);
        Check(loss.choice.S("choice") == "field" && unknown.choice.S("choice") == "workshop" &&
            loss.choice.N("score:field") == unknown.choice.N("score:field") + 1 &&
            ample.choice.N("score:field") == unknown.choice.N("score:field") &&
            loss.local.N("prod_farm") == unknown.local.N("prod_farm") + 1 &&
            loss.local.N("prod_industry") == unknown.local.N("prod_industry") - 1,
            "comparable crop loss did not change the marginal decision");
        Console.WriteLine("PASS known crop loss redirected one fresh workshop shift");
    }
}
