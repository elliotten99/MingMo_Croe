using System;
using System.Collections.Generic;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // With observed sowing, yesterday's stand is the authority for today's
    // roots. Today's work and new seed cannot request a delivery in advance.
    internal static class FieldArea
    {
        private const long Full = 10000;
        private static readonly string[] Crops = { "grain", "cotton", "bast", "garden" };

        internal static bool Inherited(RegionSpec cfg, int season)
        {
            int previous = season == 1 ? 12 : season - 1;
            return cfg.HarvestMonths.Contains(season) ||
                cfg.GrowingMonths.Contains(previous) && !cfg.HarvestMonths.Contains(previous);
        }

        internal static long Demand(WorldState closed, RegionSpec cfg, int year, int season, int date,
            Record ledger, Record row, out long occupied)
        {
            string id = cfg.Id;
            var frame = closed.Domains[World.DayFrame].Rows;
            var seed = frame[SowingClock.Row + id];
            var old = frame["local/" + id];
            var land = closed.Domains["land"].Rows["area/" + id];
            long total = land.N("land_units");
            long operating = closed.Batches.TryGetValue(closed.Month, out var prior)
                ? prior.Land[id].N("operating_units") : total;
            long bast = Math.Min(operating, land.N("locked_bast"));
            bool locked = land.N("fiber_cycle") == year;
            long cotton = locked ? Math.Min(operating - bast, land.N("locked_fiber")) : 0;
            long right = operating - bast - cotton;
            if (locked) right = Math.Min(right, land.N("locked_grain"));
            long garden = 0;
            if (frame.TryGetValue(GardenClock.Plot(id), out var plot) && closed.Day < plot.N("main_cut"))
            {
                long reserved = Math.Min(right, plot.N("area"));
                right -= reserved;
                if (closed.Day < plot.N("last_day")) garden = reserved;
            }

            bool growing = cfg.GrowingMonths.Contains(season);
            bool active = growing || cfg.HarvestMonths.Contains(season);
            long standing = 0;
            if (closed.Day == 0 && active && Inherited(cfg, season)) standing = right;
            else if (active && !(date == 1 && old.S("prod_stage") == "harvest"))
                standing = Math.Min(right, Math.Min(old.N("prod_cycle_area", right),
                    checked(seed.N("opening_area") + seed.N("area"))));
            var cuts = PlantMaterials.Calendar(cfg, year, season);
            if (season < cuts.N("bast_start_month") || season > cuts.N("bast_harvest_month")) bast = 0;
            if (season < cfg.N("fiber_start_month") || season > cfg.N("fiber_harvest_month")) cotton = 0;
            row.Numbers["standing_grain"] = standing;
            row.Numbers["standing_other"] = cotton + bast;
            row.Numbers["standing_garden"] = garden;
            occupied = (growing ? standing : 0) + garden + cotton + bast;
            if (occupied > total) throw new InvalidOperationException("Overlapping daily crop rights");

            // Integrate the 2/4/3 ten-day profile separately for each crop.
            // Half-unit rounding preserves small garden plots. A change in
            // area affects only this day and never re-prices past exposure.
            int weight = date <= 10 ? 2 : date <= 20 ? 4 : 3;
            long denominator = checked(total * Full * 90);
            long Due(string crop, long area, long rate)
            {
                string key = crop + "_fraction";
                long due = EnvironmentRules.Quotient((BigInteger)cfg.WaterNeed * area * rate * weight +
                    ledger.N(key, denominator / 2), denominator, out long remainder);
                ledger.Numbers[key] = remainder;
                row.Numbers[crop + "_need_today"] = due;
                return due;
            }
            long need = checked(Due("grain", growing ? standing : 0, Full) + Due("cotton", cotton, Full)
                + Due("bast", bast, cuts.N("bast_water_need_bp")) + Due("garden", garden, Full));
            ledger.Numbers["demand"] = checked(ledger.N("demand") + need);
            return need;
        }

        // Keep the short crop's existing first claim on actual uptake. Share
        // the balance only among crops that were thirsty on this very day.
        internal static void Split(Record old, Record row, int elapsed)
        {
            long used = row.N("water_used");
            long garden = Math.Min(used, row.N("garden_need_today"));
            var uses = EnvironmentRules.Allocate(used - garden, new Dictionary<string,long>(StringComparer.Ordinal)
            {
                ["grain"] = row.N("grain_need_today"), ["cotton"] = row.N("cotton_need_today"),
                ["bast"] = row.N("bast_need_today")
            });
            uses.Add("garden", garden);
            foreach (string crop in Crops)
            {
                string need = crop + "_need", use = crop + "_used";
                row.Numbers[use + "_today"] = uses[crop];
                row.Numbers[need] = checked((elapsed == 0 ? 0 : old.N(need)) + row.N(need + "_today"));
                row.Numbers[use] = checked((elapsed == 0 ? 0 : old.N(use)) + uses[crop]);
            }
        }

        internal static void Project(Record row, Record window)
        {
            foreach (string crop in Crops)
            {
                if (crop == "garden") continue;
                window.Numbers[crop + "_need"] = row.N(crop + "_need");
                window.Numbers[crop + "_used"] = row.N(crop + "_used");
            }
            foreach (string key in new[] { "prod_intensity_seconds", "prod_cycle_intensity" })
                if (row.Numbers.TryGetValue(key, out long value)) window.Numbers[key] = value;
        }
    }
}
