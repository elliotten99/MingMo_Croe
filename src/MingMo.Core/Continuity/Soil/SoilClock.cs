using System;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // Synthetic regional accounting, not a historical soil assay. The original
    // land profile uses a unit of area per reference resident. One person-day
    // can disturb at most one of those units. Keep half the baseline potential
    // independent of the recoverable nutrient pool to avoid a zero-yield trap.
    internal static class SoilClock
    {
        internal const string Option = "v5/soil";
        internal const string Row = "soil/";
        private const int Full = 10000, Floor = Full / 2;
        private const int WorkCost = 1, RestGain = 10, FloodLoss = 100;
        private const int GrainCost = 100, CottonCost = 100, BastCost = 100;
        private static readonly int Shift = World.ProductiveSeconds(World.SecondsPerDay);

        // Explicit order-of-magnitude scenario assumptions. One full worked
        // area-day costs one point, ten moist fallow days restore one percent
        // of that unit's pool. Each unit removed at harvest or exposed to
        // overflow exports one percent of a single area unit's pool.
        internal static Record Profile() => new Record
        {
            Text = { ["basis"] = "synthetic-regional-nutrients/1", ["unit"] = "land_unit_times_bp" },
            Numbers = { ["full_per_area"] = Full, ["yield_floor_bp"] = Floor,
                ["work_per_shift"] = WorkCost, ["rest_per_moist_area_day"] = RestGain,
                ["loss_per_new_flood_water"] = FloodLoss, ["loss_per_grain"] = GrainCost,
                ["loss_per_cotton"] = CottonCost, ["loss_per_bast"] = BastCost }
        };

        internal static bool Enabled(WorldOptions options)
        {
            if (!options.Parameters.TryGetValue(Option, out var rule)) return true;
            if (rule == null || rule.Numbers.Count != 1 || rule.Text.Count != 0 || rule.Refs.Count != 0 ||
                (rule.N("enabled", -1) != 0 && rule.N("enabled") != 1))
                throw new ArgumentException("Expected v5/soil with enabled = 0 or 1");
            return rule.N("enabled") == 1;
        }

        internal static Record Open(long area)
        {
            if (area <= 0) throw new ArgumentException("Missing physical land area");
            long capacity = checked(area * Full);
            return new Record { Numbers = { ["area"] = area, ["capacity"] = capacity, ["stock"] = capacity,
                ["yield_bp"] = Full, ["cycle_bp"] = Full } };
        }

        private static long Fertility(Record r) =>
            Floor + (long)((BigInteger)(Full - Floor) * r.N("stock") / r.N("capacity"));

        private static void Post(Record r, string key, long amount)
        {
            if (amount < 0) throw new InvalidOperationException("Negative nutrient receipt");
            r.Numbers[key] = checked(r.N(key) + amount);
            r.Numbers[key + "_total"] = checked(r.N(key + "_total") + amount);
        }

        private static void Debit(Record r, string key, long requested)
        {
            long debit = Math.Min(r.N("stock"), requested);
            Post(r, key, debit);
            r.Numbers["stock"] = checked(r.N("stock") - debit);
            if (r.N("stock") == 0) r.Numbers["work_remainder"] = 0;
        }

        private static void Rest(Record r, int seconds, long liquid)
        {
            if (seconds <= 0 || liquid == 0) return;
            long areaTime = checked(r.N("fallow_area") * seconds);
            long total = checked(areaTime * RestGain + r.N("rest_remainder"));
            long gain = Math.Min(r.N("capacity") - r.N("stock"), total / World.SecondsPerDay);
            Post(r, "restored", gain);
            r.Numbers["moist_area_seconds"] = checked(r.N("moist_area_seconds") + areaTime);
            r.Numbers["stock"] = checked(r.N("stock") + gain);
            // A saturated plot cannot bank unused recovery against a later loss.
            r.Numbers["rest_remainder"] = r.N("stock") == r.N("capacity") ? 0 : total % World.SecondsPerDay;
        }

        // Re-evaluate any prefix from the prior immutable close. The field
        // observation changes moisture for the remaining hours only. A spill
        // is cumulative within the water ledger, so expose only its increment.
        internal static Record Advance(Record old, Record work, int through, long earned,
            int observation, long openingLiquid)
        {
            bool active = work.S("prod_stage") != "outside_calendar";
            long grain = active ? work.N("prod_standing", work.N("prod_area")) : 0;
            long other = work.N("soil_other_area");
            long occupied = checked(grain + other);
            if (old.N("day") + 1 != work.N("day") || occupied > old.N("area") ||
                earned < 0 || earned > Shift || grain < 0 || other < 0)
                throw new InvalidOperationException("Inconsistent field exposure");
            var r = Open(old.N("area"));
            r.Numbers["day"] = work.N("day");
            r.Numbers["through"] = through;
            r.Numbers["opening"] = r.Numbers["stock"] = old.N("stock");
            r.Numbers["grain_area"] = grain;
            r.Numbers["other_area"] = other;
            r.Numbers["fallow_area"] = old.N("area") - occupied;
            r.Numbers["active"] = active ? 1 : 0;
            r.Numbers["cycle_start"] = work.N("prod_crop_start");
            r.Numbers["cycle_bp"] = !active || old.N("active") == 0 || work.N("prod_crop_start") == work.N("day")
                ? old.N("yield_bp") : old.N("cycle_bp");
            foreach (string key in Carry) r.Numbers[key] = old.N(key);
            // Prior to the water observation, fallow replenishes only a deficit
            // present at dawn. It cannot prepay disturbance later in the shift.
            Rest(r, Math.Min(through, observation), openingLiquid);
            // Preparing a new plot disturbs soil even before it has roots.
            // Its crew already belongs to the farm roster.
            long workedArea = checked(occupied + work.N("prod_sowing_crew"));
            long crew = Math.Min(workedArea, checked(work.N("prod_farm") + work.N("prod_prep") + work.N("garden_workers")));
            long actual = checked(crew * earned);
            r.Numbers["work_seconds"] = actual;
            long workCost = checked(actual * WorkCost + old.N("work_remainder"));
            r.Numbers["work_remainder"] = workCost % Shift;
            Debit(r, "cultivated", workCost / Shift);
            long prior = work.N("prod_days") == 1 ? 0 : old.N("flood_seen");
            r.Numbers["flood_seen"] = prior;
            if (through >= observation)
            {
                long seen = Math.Max(prior, work.N("flood_exposure_water"));
                r.Numbers["flood_seen"] = seen;
                r.Numbers["new_flood"] = seen - prior;
                Debit(r, "eroded", checked((seen - prior) * FloodLoss));
                Rest(r, through - observation, work.N("soil_water"));
            }
            r.Numbers["yield_bp"] = Fertility(r);
            return r;
        }

        private static readonly string[] Carry = { "cultivated_total", "restored_total", "eroded_total",
            "removed_total", "rest_remainder", "last_harvest", "last_removed" };

        // No pre-harvest debit for a promised crop. The physical harvest has
        // already posted once. This receipt concerns only nutrients exported.
        internal static void Harvest(Record r, long grain, long cotton, long bast)
        {
            r.Numbers["grain"] = grain;
            r.Numbers["cotton"] = cotton;
            r.Numbers["bast"] = bast;
            long cost = checked(grain * GrainCost + cotton * CottonCost + bast * BastCost);
            Debit(r, "removed", cost);
            r.Numbers["yield_bp"] = Fertility(r);
            if (cost == 0) return;
            r.Numbers["last_harvest"] = r.N("day");
            r.Numbers["last_removed"] = r.N("removed");
        }

        // Carry the pre-removal budget with the existing field receipt. The
        // harvest itself is recorded in this batch's actual output accounts.
        internal static void Project(Record soil, Record window)
        {
            window.Numbers["soil_yield_bp"] = soil.N("cycle_bp");
            window.Numbers["soil_before_removal"] = soil.N("stock");
            foreach (string key in new[] { "capacity", "cultivated_total", "eroded_total", "restored_total", "removed_total" })
                window.Numbers["soil_" + key] = soil.N(key);
        }

        // Scale this crop's fixed-point numerator before rounding to whole
        // grain. A prior harvest's fractional balance is never scaled again.
        internal static BigInteger ApplyYield(BigInteger amount, long yieldBp)
        {
            if (yieldBp < Floor || yieldBp > Full) throw new InvalidOperationException("Invalid crop basis");
            return amount * yieldBp / Full;
        }

        internal static bool Balanced(Record r, long area, int day) =>
            r.N("day") == day && r.N("area") == area && r.N("capacity") == checked(area * Full) &&
            r.N("stock") >= 0 && r.N("stock") <= r.N("capacity") && r.N("yield_bp") == Fertility(r) &&
            r.N("cycle_bp") >= Floor && r.N("cycle_bp") <= Full &&
            r.N("work_remainder") >= 0 && r.N("work_remainder") < Shift &&
            r.N("rest_remainder") >= 0 && r.N("rest_remainder") < World.SecondsPerDay &&
            checked(r.N("capacity") + r.N("restored_total")) ==
            checked(r.N("stock") + r.N("cultivated_total") + r.N("eroded_total") + r.N("removed_total"));
    }
}
