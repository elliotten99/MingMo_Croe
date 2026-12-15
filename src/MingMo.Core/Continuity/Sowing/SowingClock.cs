using System;

namespace MingMo.Core.Continuity
{
    // Synthetic, indivisible ordinary grain. One unit covers at most twelve
    // land units. An unfinished unit of area earns no planted area. The
    // afternoon is a subdivision of work already assigned to the main crop.
    internal static class SowingClock
    {
        internal const string Row = "sowing/", Held = "sowing_held", Used = "sowing_used";
        private const int Days = 5, PerSeed = 12, SecondsPerArea = 14400;
        internal const string Option = "v5/sowing";

        internal static bool Enabled(WorldOptions options)
        {
            if (!options.Parameters.TryGetValue(Option, out var setting)) return false;
            if (setting == null || setting.Numbers.Count != 1 || setting.Text.Count != 0 ||
                setting.Refs.Count != 0 || setting.N("enabled",-1) < 0 || setting.N("enabled") > 1)
                throw new ArgumentException("Expected v5/sowing with enabled = 0 or 1.");
            return setting.N("enabled") == 1;
        }

        internal static Record Opening() => new Record
        {
            Text = { ["basis"]="synthetic-main-cereal/1", ["source"]="ordinary_untagged_grain", ["state"]="idle" },
            Numbers = { ["area_per_seed"]=PerSeed, ["seconds_per_area"]=SecondsPerArea, ["window_days"]=Days }
        };

        internal static Record Start(int day, RegionSpec region, int season, Record old, Record field)
        {
            var row = Opening();
            var n = row.Numbers;
            n["day"] = day;
            n["seed_total"] = old.N("seed_total");
            n["month_seed"] = day % ProductionClock.Period == 1 ? 0 : old.N("month_seed");
            if (field.S("prod_stage") == "outside_calendar") return row;
            long start = n["start_day"] = field.N("prod_crop_start");
            n["right"] = field.N("prod_area");
            if (start == day)
            {
                // A standing crop at an interrupted opening is inherited from
                // the existing production model. It is never a seed receipt.
                if (day == 1 && FieldArea.Inherited(region, season))
                {
                    n["opening_area"] = n["right"];
                    row.Text["origin"] = "opening_unobserved";
                }
                else
                {
                    row.Text["origin"] = "local";
                    n["deadline"] = field.S("prod_stage") == "growing" ? start + Days - 1 : start - 1;
                }
            }
            else
            {
                if (start <= 0 || start != old.N("start_day"))
                    throw new InvalidOperationException("Detached sowing cycle");
                row.Text["origin"] = old.S("origin");
                foreach (string key in new[]{"deadline","opening_area","area","cycle_seed","cycle_work","last_used_at"})
                    n[key] = old.N(key);
            }
            row.Text["state"] = row.S("origin") == "opening_unobserved" ? "standing" :
                row.N("area") >= n["right"] ? "sown" : day <= row.N("deadline") ? "window" :
                row.N("area") == 0 ? "missed" : "partial";
            return row;
        }

        private static long Seeds(long area) => area / PerSeed + (area % PerSeed == 0 ? 0 : 1);

        internal static void Reserve(Record row, long at, Record field, long tagged, long freight, long garden, long food)
        {
            var n = row.Numbers;
            n["after_meal"] = field.N("grain_after_ration");
            n["tagged"] = tagged;
            n["freight"] = freight;
            n["garden"] = garden;
            n["protected"] = food;
            n["free"] = Math.Max(0,checked(n["after_meal"] - tagged - freight - garden - food));
            long possible = Math.Min(n["right"] - row.N("area"),field.N("prod_farm"));
            n["held"] = n["reserved_today"] = Math.Min(n["free"], Seeds(possible));
            n["crew"] = Math.Min(possible,checked(n["held"] * PerSeed));
            row.Text["state"] = n["free"] == 0 ? "no_seed" : possible == 0 ? "no_crew" : "reserved";
            if (n["held"] > 0) n["reserve_at"] = at;
        }

        internal static void Finish(Record row, long at)
        {
            checked
            {
                var n = row.Numbers;
                long planted = n["work_today"] / SecondsPerArea;
                long used = Seeds(planted);
                n["used_today"] = used;
                n["released_today"] = n["held"] - used;
                n["held"] = 0;
                n["settled_at"] = at;
                n["area"] = row.N("area") + planted;
                n["cycle_work"] = row.N("cycle_work") + n["work_today"];
                n["cycle_seed"] = row.N("cycle_seed") + used;
                n["seed_total"] += used;
                n["month_seed"] += used;
                if (used > 0) n["last_used_at"] = at;
                row.Text["state"] = used == 0 ? "stopped" : n["area"] == n["right"] ? "sown" : "partial";
            }
        }

        internal static void Project(Record row, Record field)
        {
            if (row.N("start_day") == 0) return;
            long planted = checked(row.N("area") + row.N("opening_area"));
            field.Numbers["prod_cycle_area"] = Math.Min(planted, field.N("prod_cycle_area", planted));
        }
    }
}
