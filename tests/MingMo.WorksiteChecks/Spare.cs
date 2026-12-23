using MingMo.Core;

internal static partial class Program
{
    static void Spare()
    {
        SpareLimits();
        const string site = "liaodong";
        var world = Game.OpenNew(new WorldOptions { StartYear = 1627 }, Game.WorldBaseline);
        world.AdvanceTo(31);
        var start = world.State.Domains[World.DayFrame].Rows;
        var shifts = start["local/" + site];
        world.AdvanceTo(59);
        var before = world.State.Domains[World.DayFrame].Rows;
        world.AdvanceTo(60);
        var state = world.State;
        var rows = state.Domains[World.DayFrame].Rows;
        var stock = rows["resource/" + site];
        var diet = rows["diet/" + site];
        var work = state.Batches[2].Industry[site];
        var local = rows["local/" + site];
        int dressed = 0, eaten = 0;
        const int until = 72;
        for (int d = 61; d <= until; d++)
        {
            world.AdvanceTo(d);
            var kitchen = world.ReadWorldDay().Rows["diet/" + site];
            if (d == 70)
                Check(kitchen.N("live") == 2 && kitchen.N("next_stock") >= kitchen.N("next_need"),
                    "processed livestock before immediate food pressure");
            if (kitchen.N("dressed") == 1 && kitchen.N("dress_workers") == 1) dressed = d;
            if (kitchen.N("livestock_eaten") == 1) eaten = d;
        }
        var end = world.State.Domains[World.DayFrame].Rows;
        var meal = end["diet/" + site];
        var pasture = end["resource/" + site];
        Console.WriteLine($"Liaodong requested {shifts.N("prod_requested")} assigned {shifts.N("prod_industry")}" +
            $" shifts {local.N("prod_work_days")} fish {diet.N("landed_fish")} cloth {work.ClothProduced}" +
            $" livestock {diet.N("landed_livestock")} standing {stock.N("standing/livestock")}" +
            $" eaten {meal.N("month_livestock_eaten")} live {meal.N("live")} feed {pasture.N("feed_used")}" +
            $" dressed D{dressed} served D{eaten}");
        Check(shifts.N("prod_requested") == 4 && shifts.N("prod_industry") == 4 &&
            shifts.N("prod_wip/01/fish") == 2 && shifts.N("prod_wip/01/weave") == 1 &&
            shifts.N("prod_wip/01/livestock") == 1 && shifts.N("harvest_gap") > 0,
            "a feasible food shift sat idle or displaced committed work");
        Check(before["resource/" + site].N("standing/livestock") == 2 &&
            before["diet/" + site].N("live") == 1 && before["local/" + site].N("prod_wip/29/livestock") == 1,
            "work in progress leaked to the kitchen");
        Check(local.N("prod_work_days") == 120 && work.WorkersUsed == 4 && work.ClothProduced == 1 &&
            diet.N("landed_fish") == 2 && diet.N("landed_livestock") == 1 && diet.N("live") == 2 &&
            stock.N("standing/livestock") == 1 && stock.N("taken/livestock") == 1,
            "unbacked landing or diverted workers");
        Check(pasture.N("age/livestock") == (until - 60) * World.SecondsPerDay &&
            pasture.N("feed_used") - stock.N("feed_used") == 2 * (until - 60) * World.SecondsPerDay,
            "replacement calf did not require grazing time and feed");
        Check(dressed > 60 && eaten > dressed && meal.N("month_livestock_eaten") == 1 && meal.N("live") == 1 &&
            end["local/" + site].N("extract/livestock") == 0, "missing meal or reused breeding stock");
    }

    static void SpareLimits()
    {
        Record Offer(long gap = 10, long fish = 2, long herd = 1, long medicine = 0, bool sparse = false)
        {
            var plot = new Sample(sparse ? 5 : 2);
            plot.Spec.Numbers["sector_enabled"] = 1;
            plot.Local.Grain = plot.Local.Fiber = 0;
            plot.Local.Yarn = 1;
            plot.Local.SectorStock["livestock"] = 2;
            long planted = sparse ? plot.Spec.N("land_units") / 10 : 0;
            if (sparse)
            {
                plot.Row.Numbers["prod_cycle_intensity"] = 6;
                plot.Row.Numbers["prod_cycle_area"] = planted;
                plot.Row.Text["prod_stage"] = "growing";
            }
            return plot.Step(sparse ? 10 : 4, standing: planted, prepare: row =>
            {
                row.Numbers["harvest_gap"] = gap;
                row.Numbers["extract/fish"] = fish;
                row.Numbers["extract/livestock"] = herd;
                row.Numbers["extract/medicine"] = medicine;
            });
        }
        var extra = Offer();
        Check(extra.N("prod_industry") == 4 && extra.N("prod_wip/01/livestock") == 1 &&
            Offer(gap: 0).N("prod_industry") == 3 && Offer(herd: 0).N("prod_industry") == 3 &&
            Offer(medicine: 1).N("prod_industry") == 3 && Offer(fish: 3).N("prod_wip/01/fish") == 3,
            "optional shift ignored pressure, resource limits or a better feasible alternative");
        var prior = Offer(0, 0, 6, sparse: true);
        var stand = Offer(10, 0, 6, sparse: true);
        Check(prior.N("prod_intensity_seconds") > 0 && prior.N("prod_idle_days") > 0 &&
            prior.N("prod_farm") == stand.N("prod_farm") &&
            prior.N("prod_intensity_seconds") == stand.N("prod_intensity_seconds"),
            "idle request displaced tending on a sparse stand");
        Console.WriteLine("PASS food priority, depletion and sparse field care");
    }
}
