using MingMo.Core;
using MingMo.Core.Continuity;

internal static class FieldAreaChecks
{
    private const int Day = World.SecondsPerDay, Hour = 3600;
    private static readonly Opening Map = Geography.Create(new WorldOptions { StartYear = 1627 });
    // Choose two different, initially bare sites with the same first harvest.
    private static readonly RegionSpec[] Sites = Map.Regions.Values.Where(r =>
        r.GrowingMonths.Contains(1) && !r.GrowingMonths.Contains(12) && r.HarvestMonths.Min() == 4)
        .OrderByDescending(r => r.N("land_units")).Take(2).ToArray();

    private static void Check(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static Record Flag(int value) => new Record { Numbers = { ["enabled"] = value } };

    private static World Open(int? gale)
    {
        var options = new WorldOptions { StartYear = Map.StartYear };
        options.Parameters["v5/sowing"] = Flag(1);
        options.Parameters["v5/garden"] = Flag(1);
        options.Parameters["v5/garden/" + Sites[0].Id] = Flag(0);
        // Preserve a second region with exhausted soil and a live short crop.
        options.Parameters["v5/canal/" + Sites[1].Id] = new Record
        {
            Numbers = { ["effective_day"] = 121, ["deadline_day"] = 150 }
        };
        if (gale != null)
            options.Parameters["v5/weather/field"] = new Record
            {
                Text = { ["region"] = Sites[0].Id, ["kind"] = "gale" },
                Numbers = { ["from"] = gale.Value * Hour, ["until"] = 5L * Day, ["rain_per_hour"] = 0 }
            };
        return Game.OpenWorld(options);
    }

    private static void Disabled()
    {
        var options = new WorldOptions { StartYear = Map.StartYear };
        var ordinary = Game.OpenWorld(options);
        options.Parameters["v5/sowing"] = Flag(0);
        var off = Game.OpenWorld(options);
        ordinary.AdvanceTo(2);
        off.AdvanceTo(2);
        var before = ordinary.ReadWorldDay().Rows;
        var after = off.ReadWorldDay().Rows;
        foreach (string id in Map.Regions.Keys)
        {
            var field = after["local/" + id];
            Check(!after.ContainsKey("sowing/" + id) && !field.Numbers.ContainsKey("prod_standing") &&
                field.Numbers.SequenceEqual(before["local/" + id].Numbers), "disabled fields " + id);
        }
    }

    private static long ExpectedFirstHarvest(Batch batch, RegionSpec cfg)
    {
        Fact Read(string topic) => batch.Facts["environment"].Single(f => f.Subject == cfg.Id && f.Topic == topic);
        var field = Read("field_work");
        var social = Read("region_social_settled");
        var water = Read("region_environment_settled");
        long workers = social.N("productive_workers");
        long housed = social.N("productive_after_housing", workers);
        long units = social.N("productive_units") * housed / Math.Max(1, workers);
        long seconds = field.N("cycle_intensity_seconds");
        Check(seconds / (30 * 8 * Hour) == field.N("cycle_intensity"), "whole intensity projection");
        long reference = cfg.People - cfg.People * cfg.N("dependent_share_bp") / 10000;
        long potential = cfg.YieldPerMonth * field.N("cycle_area") / cfg.N("land_units");
        long wet = water.N("crop_water_need") == 0 ? 10000 :
            water.N("crop_water_used") * 10000 / water.N("crop_water_need");
        var gross = (System.Numerics.BigInteger)potential * units * seconds * cfg.YieldByMonthBp[3] * wet /
            (Math.Max(1, housed) * 30 * 8 * Hour);
        return (long)(gross * field.N("soil_yield_bp", 10000) / 10000 / (reference * 10000 * 10000));
    }

    private static (long need, long work, long yield) Scenario(int? gale)
    {
        var w = Open(gale);
        string site = Sites[0].Id;
        long initial = w.Conservation().N("grain");
        w.AdvanceToSecond(13 * Hour - 1);
        var view = w.ReadWorldTime().Rows;
        var booking = view["sowing/" + site];
        Check(booking.N("crew") > 0 && booking.N("area") == 0 && booking.N("work_today") == 0 &&
            view["labour/" + site].N("farm") == booking.N("crew"), "unfunded initial work");
        w.AdvanceToSecond(21 * Hour - 1);
        Check(w.ReadWorldTime().Rows["region/" + site].N("field_day") == 0, "early water observation");
        w.AdvanceToSecond(21 * Hour);
        Check(w.ReadWorldTime().Rows["region/" + site].N("field_day") == 1, "late water observation");
        var resume = gale == 15 ? Game.Restore(w.Save()) : null;
        long water = 0, work = 0, first = 0, totalUse = 0, totalFarm = 0, totalSent = 0;
        bool dry = false, other = false;
        var forgone = Map.Regions.Keys.ToDictionary(id => id, _ => 0L);
        var misses = Map.Regions.Keys.ToDictionary(id => id, _ => 0L);
        bool chosen = false, involuntary = false;
        var accumulated = Map.Regions.Keys.ToDictionary(id => id, _ => 0L);
        var prior = Map.Regions.Keys.ToDictionary(id => id, _ => 0L);
        for (int day = 1; day <= 120; day++)
        {
            w.AdvanceTo(day);
            var rows = w.ReadWorldDay().Rows;
            var closed = day % 30 == 0 ? w.State.Batches[day / 30] : null;
            int date = (day - 1) % 30 + 1;
            foreach (var cfg in Map.Regions.Values)
            {
                string id = cfg.Id, tag = id + " D" + day;
                var local = rows["local/" + id];
                forgone[id] += local.N("paced_grain");
                misses[id] += local.N("need") - local.N("eaten");
                if (closed != null)
                {
                    var assessment = closed.Facts["environment"].Single(f => f.Subject == id &&
                        f.Topic == "region_environment_settled");
                    Check(assessment.N("hunger_shortfall") == misses[id] &&
                        assessment.N("meal_deferred", -1) == forgone[id] &&
                        assessment.N("meal_supply_gap", -1) == misses[id] - forgone[id] &&
                        misses[id] >= forgone[id], "different meal causes " + tag);
                    chosen |= forgone[id] > 0 && misses[id] == forgone[id];
                    involuntary |= misses[id] > forgone[id];
                    forgone[id] = misses[id] = 0;
                }
                var sow = rows["sowing/" + id];
                long live = local.N("standing_grain");
                Check(live <= prior[id] && local.N("prod_standing") <= live, "unobserved stand " + tag);
                prior[id] = Math.Min(sow.N("area"), local.N("prod_cycle_area", sow.N("area")));
                if (date == 1) accumulated[id] = 0;
                accumulated[id] += live * cfg.WaterNeed * (date <= 10 ? 2 : date <= 20 ? 4 : 3);
                long denominator = cfg.N("land_units") * 90;
                Check(local.N("grain_need") == (accumulated[id] + denominator / 2) / denominator,
                    "integrated stand " + tag);
                Check(local.N("prod_sowing_crew") == sow.N("crew") && sow.N("crew") <= local.N("prod_farm")
                    && sow.N("work_today") <= local.N("prod_farm") * (8 * Hour - local.N("weather_farm_lost")),
                    "sowing charged twice " + tag);
                var soil = rows["soil/" + id];
                Check(soil.N("grain_area") == local.N("prod_standing") &&
                    soil.N("work_seconds") >= sow.N("work_today"), "soil exposure " + tag);
                if (live == 0 && sow.N("crew") == 0)
                    Check(local.N("prod_farm") == 0 && local.N("prod_target") == 0, "idle main field " + tag);
                if (live + local.N("standing_other") + local.N("standing_garden") == 0)
                    Check(local.N("water_released") == 0 && local.N("water_need") == 0 &&
                        local.N("prod_prep") == 0, "empty field " + tag);
                long garden = local.N("garden_need_today");
                if (garden > 0 && local.N("water_used") < local.N("water_need")) dry = true;
                Check(local.N("garden_used_today") == Math.Min(garden, local.N("water_used")), "dry priority " + tag);
                if (local.N("bast_need_today") + local.N("cotton_need_today") > 0) other = true;
                foreach (string key in new[] { "need", "used" })
                    Check(new[] { "grain", "cotton", "bast", "garden" }.Sum(c => local.N(c + "_" + key + "_today"))
                        == local.N("water_" + key), "unbalanced water " + tag);
                totalUse += local.N("water_used");
                totalSent += local.N("water_sent");
                totalFarm += local.N("prod_farm");
                if (site != id) continue;
                if (day == 1) first = sow.N("area");
                if (day == 6 && gale == 15)
                    Check(local.N("prod_farm") > 0 && local.N("prod_farm") < local.N("house_work_cap") / 2,
                        "sparse stand still took a full roster");
                water += local.N("grain_need_today");
                work += local.N("prod_farm") * (8 * Hour - local.N("weather_farm_lost"));
            }
            if (day == 30 && resume != null)
            {
                resume.AdvanceTo(day);
                Check(w.StateHash() == resume.StateHash(), "reloaded partial sowing diverged");
            }
        }
        var state = w.State;
        Check(chosen && involuntary, "missing meal counterexample");
        var cut = state.Batches[4];
        var field = cut.Facts["environment"].Single(f => f.Topic == "field_work" && f.Subject == site);
        var output = cut.Regions[site].Produced;
        var balances = w.Conservation();
        Check(other && dry && balances.N("grain") + balances.N("consumed") - balances.N("produced") == initial,
            $"missing other crop, dry plot or grain custody other={other} dry={dry}");
        Check(output == ExpectedFirstHarvest(cut, Sites[0]), "incorrect area or work multiplier");
        if (gale == 15) Check(first == booking.N("crew") / 2 && field.N("cycle_area") == first &&
            field.N("cycle_intensity") > field.N("cycle_limit") && output > 0, "partial crop lost twice");
        if (gale == 8) Check(first == 0 && output == 0 && water == 0 && work == 0, "missed crop revived");
        Console.WriteLine($"D120 {site} gale={gale ?? 0} first={first} harvested_area={field.N("cycle_area")} " +
            $"need={water} work_seconds={work} yield={output} world_used={totalUse} sent={totalSent} farm={totalFarm}");
        return (water, work, output);
    }

    static void Main()
    {
        Check(Map.Regions.Count == 19, "missing region");
        LandMealChecks.Run(Map);
        Disabled();
        var control = Scenario(null);
        var partial = Scenario(15);
        var missed = Scenario(8);
        Check(control.need > partial.need && partial.need > missed.need && control.work > partial.work &&
            partial.work > missed.work && control.yield > partial.yield && partial.yield > missed.yield,
            "missing first harvest response");
        Console.WriteLine("PASS 19 regions, dated field and garden inputs, partial and failed planting, first harvest and reload");
    }
}
