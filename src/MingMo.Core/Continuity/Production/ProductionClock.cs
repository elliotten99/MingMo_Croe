using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // Synthetic person-days. Land work and workshop time are subdivisions of
    // the same net household offer. They never debit residents or inventory.
    internal static partial class ProductionClock
    {
        internal const int Period = 30;
        internal static long PeriodSeconds => (long)Period * Shift;

        // Older windows only carry whole worker equivalents. An observed
        // zero is a real limit. A missing stage has no limit yet.
        private static long CycleSeconds(Record row, bool measured, long fallback)
        {
            string key = measured ? "prod_cycle_intensity_seconds" : "prod_cycle_seconds";
            if (row.Numbers.TryGetValue(key, out long seconds)) return seconds;
            return row.Numbers.TryGetValue(measured ? "prod_cycle_intensity" : "prod_cycle_limit", out long workers)
                ? checked(workers * PeriodSeconds) : fallback;
        }

        private static long RoundUp(BigInteger amount, BigInteger per) =>
            checked((long)((amount + per - 1) / per));

        // Retain one settlement per local harvest season. It is posted at the
        // close, so today's plan can only consult the previous day's record.
        internal static void RecordHarvest(Record row, int season, long day, long grain, long seconds)
        {
            string suffix = season.ToString(System.Globalization.CultureInfo.InvariantCulture);
            row.Numbers["prod_last_cut"] = row.Numbers["prod_cut/" + suffix] = day;
            row.Numbers["prod_last_yield"] = row.Numbers["prod_yield/" + suffix] = grain;
            row.Numbers["prod_last_workers"] = row.Numbers["prod_workers/" + suffix] = seconds / PeriodSeconds;
            row.Numbers["prod_last_seconds"] = row.Numbers["prod_seconds/" + suffix] = seconds;
        }

        // A sales reserve protects a seller. It cannot tell a farmer how
        // long the next crop must feed the district. No future harvest,
        // pending consignment or proposed purchase counts as stock here.
        private static long GrainTarget(RegionSpec r, Account a, Record old, Record row,
            Opening opening, SeasonalWindow physical, int period, int elapsed, long area)
        {
            if (area <= 0 || a.People == 0 || r.YieldPerMonth <= 0) return 0;
            var (harvest,due,next) = physical.Crops(opening,r);
            BigInteger daily = (BigInteger)r.NeedPerMonth * a.People;
            long until, bridge, stock;
            if (row.Numbers.TryGetValue("harvest_cut",out long cut))
            {
                if (cut != (long)due * Period) throw new InvalidOperationException("Inconsistent local harvest calendar.");
                until = row.N("harvest_need");
                long days = checked(row.N("harvest_meals") + (long)(next-due)*Period);
                // Carry the fractional meal through the cut, rounding only
                // after counting the two intervals on the same clock.
                bridge = checked((long)((daily*days + row.N("meal_carry")) / ((BigInteger)Period*r.People)) - until);
                stock = checked(row.N("grain_after_ration") + row.N("garden_after_ration") + row.N("relief_after_ration"));
                row.Numbers["prod_next_cut"] = checked((long)next * Period);
                row.Numbers["prod_bridge_need"] = bridge;
            }
            else
            {
                until = RoundUp(daily * ((due-period+1)*Period-elapsed), (BigInteger)Period*r.People);
                bridge = RoundUp(daily * Math.Min(next-due, r.SaleReserveMonths), r.People);
                stock = a.Grain;
            }
            long gap = Math.Max(0, bridge - Math.Max(0, stock - until));
            row.Numbers["prod_grain_gap"] = gap;
            // Past production is already in stock. Count it once, as food
            // above the current crop's requirements. Using the same posted
            // yield to raise the compulsory floor would reward a good crop
            // with extra work and reduce the target after a total crop loss.
            // The rest of the next interval competes for discretionary time.
            long near = RoundUp(daily * Math.Min(next-due, r.SaleReserveMonths), r.People);
            long protectedNeed = Math.Min(bridge,near);
            gap = Math.Max(0,protectedNeed-Math.Max(0,stock-until));
            row.Numbers["prod_protected_gap"] = gap;
            long reference = r.People - (long)((BigInteger)r.People * r.N("dependent_share_bp") / 10000);
            BigInteger potential = (BigInteger)r.YieldPerMonth * area * r.YieldByMonthBp[harvest - 1];
            if (old.Numbers.TryGetValue("soil_next_bp", out long yieldBp))
                potential = SoilClock.ApplyYield(potential, yieldBp);
            if (potential <= 0) return 0;
            // Keep the agronomic estimate distinct from its conversion to whole
            // workers and from the higher historical minimum, when applicable.
            int shift = World.ProductiveSeconds(World.SecondsPerDay);
            long target = RoundUp((BigInteger)gap * reference * r.N("land_units") * 10000 * shift, potential);
            row.Numbers["prod_crop_required_seconds"] = target;
            // Until the first comparable crop, the latest local settlement
            // still informs the work rate. A known zero is not a missing cut,
            // nor does it define a usable conversion from workers to grain.
            string suffix = harvest.ToString(System.Globalization.CultureInfo.InvariantCulture);
            bool same = old.Numbers.TryGetValue("prod_cut/" + suffix, out long prior);
            long receipt = same ? prior : old.N("prod_last_cut");
            if (receipt > 0)
            {
                long grain = same ? old.Numbers["prod_yield/" + suffix] : old.N("prod_last_yield");
                long workers = same ? old.Numbers["prod_workers/" + suffix] : old.N("prod_last_workers");
                long seconds = old.N(same ? "prod_seconds/" + suffix : "prod_last_seconds", checked(workers * PeriodSeconds));
                row.Numbers["prod_history_seconds"] = seconds;
                row.Numbers["prod_history_cut"] = receipt;
                row.Numbers["prod_history_yield"] = grain;
                row.Numbers["prod_history_workers"] = workers;
                if (same) row.Numbers["prod_history_gap"] = Math.Max(0, row.N("prod_grain_gap") - grain);
                if (grain > 0)
                    target = Math.Max(target, RoundUp((BigInteger)gap * seconds, (BigInteger)grain * Period));
            }
            row.Numbers["prod_target_seconds"] = Math.Min(checked(a.People * shift), target);
            return RoundUp(row.N("prod_target_seconds"), shift);
        }

        // Each settled stage bounds this crop's yield. Work already done
        // this period counts against that bound, not against the next crop.
        // In a measured stand the settlement uses full-area intensity, not
        // the smaller roster or a second multiplication by planted area.
        private static long StageRoom(Record old, Record row, int elapsed, long net, ref long cap, ref long target)
        {
            bool observed = row.Numbers.ContainsKey("prod_standing");
            long limit = CycleSeconds(old, observed, -1);
            if (limit < 0) return cap;
            long crew = row.N("prod_sowing_crew");
            if (old.N("prod_cycle_area", row.N("prod_area")) == 0) limit = 0;
            long worked = elapsed == 0 ? 0 : observed ? old.N("prod_intensity_seconds") : Seconds(old, "prod_farm");
            long left = Math.Max(0, checked(limit - worked));
            row.Numbers["prod_stage_left_seconds"] = left;

            // Spare hands can work ahead against interruptions. When a
            // workshop actually competes, protect the pace still needed on
            // the remaining days. Today's weather has not happened yet.
            long pace = RoundUp(left, (Period - elapsed) * Shift);
            long useful = observed
                ? RoundUp((BigInteger)left * (row.N("prod_standing") + crew), (BigInteger)row.N("prod_area") * Shift)
                : RoundUp(left, Shift);
            cap = Math.Min(cap, Math.Max(crew, useful));
            long reserve = Math.Max(crew, pace);
            // The planted share scales the actual field crew only. The
            // intensity ceiling below also depends on net minus shop slots.
            // Keep that many slots clear even on a sparse stand.
            if (observed) reserve = cap == 0 ? 0 : Math.Min(net, reserve);
            target = Math.Min(target, reserve);
            row.Numbers["prod_target_seconds"] = Math.Min(row.N("prod_target_seconds"), checked(reserve * Shift));
            row.Numbers["prod_stage_pace"] = pace;
            return observed ? reserve : Math.Min(cap, reserve);
        }

        internal static void Plan(int day, Opening opening, WorldOptions options, WorldState closed, DomainState frame,
            Func<string,long> sowingCrew) =>
            PlanShifts(day, opening, options, closed, frame, sowingCrew, null);

        internal static void PlanShifts(int day, Opening opening, WorldOptions options, WorldState closed,
            DomainState frame, Func<string,long> sowingCrew, Func<string,string,long,bool> keepForField)
        {
            if (closed.Day != day - 1 || closed.Month != closed.Day / Period || frame == closed.Domains[World.DayFrame])
                throw new InvalidOperationException("Production requires the last closed day.");
            int elapsed = closed.Day % Period;
            var physical = SeasonalWindow.At(opening,closed.Month+1);
            var cut = new MonthInput { Month = closed.Month + 1, MonthOfYear = physical.Season,
                Year = physical.Year, Options = options };
            foreach (var p in closed.Known)
                if (p.Value.Topic == "craft_report") cut.Known.Add(p.Key, p.Value);
            foreach (var r in opening.Regions.Values)
            {
                string id = r.Id;
                var a = closed.Accounts[id];
                var old = closed.Domains[World.DayFrame].Rows["local/" + id];
                var row = frame.Rows["local/" + id];
                long Last(string k) => elapsed == 0 ? 0 : old.N(k);
                void Count(string k, long value) => row.Numbers[k] = checked(Last(k) + value);
                long canal = row.N("canal_workers") - Last("canal_workers");
                long duty = checked(row.N("public_today") + row.N("service_today"));
                long privateShifts = HouseholdShifts.Private(row);
                long free = HouseholdShifts.Left(row);
                if (canal != row.N("canal_today") || free + privateShifts + duty + canal != row.N("house_work_cap"))
                    throw new InvalidOperationException("Inconsistent daily attendance for "+id);
                if (duty < 0 || canal < 0 || row == old || row.N("day") != day || free < 0 || free > row.N("house_work_cap") ||
                    Last("prod_days") != elapsed || old.N("day") != closed.Day)
                    throw new InvalidOperationException("Detached consecutive production window required.");

                int season = cut.MonthOfYear;
                bool harvest = r.HarvestMonths.Contains(season);
                bool active = harvest || r.GrowingMonths.Contains(season);
                // Use rights already in force. The cutoff may restrict them
                // further, but cannot confer a past season's work retroactively.
                var land = closed.Domains["land"].Rows["area/" + id];
                long operating = land.N("land_units");
                if (closed.Batches.TryGetValue(closed.Month, out var prior))
                    operating = prior.Land[id].N("operating_units");
                long bast = Math.Min(operating, land.N("locked_bast"));
                bool locked = land.N("fiber_cycle") == cut.Year;
                long cotton = locked ? Math.Min(operating - bast, land.N("locked_fiber")) : 0;
                long grain = locked ? Math.Min(operating - bast - cotton, land.N("locked_grain")) : operating - bast;
                var cuts = PlantMaterials.Calendar(r, cut.Year, season);
                bool fiberActive = cotton > 0 && season >= r.N("fiber_start_month") && season <= r.N("fiber_harvest_month");
                bool bastActive = bast > 0 && season >= cuts.N("bast_start_month") && season <= cuts.N("bast_harvest_month");
                long field = active || fiberActive || bastActive ? Math.Min(free, r.N("land_labor_due")) : 0;
                bool observed = row.Numbers.ContainsKey("standing_grain");
                if (observed)
                {
                    FieldArea.Split(old, row, elapsed);
                    long occupied = row.N("standing_grain") + row.N("standing_other");
                    // Preparation is indivisible. Carry its fractional days
                    // within the window, separately from actual sowing shifts.
                    long due = EnvironmentRules.Quotient((BigInteger)occupied * r.N("land_labor_due") +
                        Last("prod_prep_fraction"), land.N("land_units"), out long fraction);
                    row.Numbers["prod_prep_fraction"] = fraction;
                    field = Math.Min(free, due);
                }
                long establish = 0;
                if (bastActive && season == cuts.N("bast_first_start_month"))
                {
                    var water = closed.Domains["environment"].Rows["region/" + id];
                    long established = water.N("bast_stand_year") == land.N("fiber_cycle") ? water.N("bast_established_units") : 0;
                    long cost = cuts.N("bast_establishment_labor_per_land");
                    establish = Math.Min(Math.Max(0, bast - established), (free - field) / cost) * cost;
                }
                long net = free - field - establish;
                if(frame.Rows.TryGetValue(GardenClock.Plot(id),out var plot))
                {
                    GardenClock.Reserve(day,r,opening,closed,row,plot,ref grain,ref net);
                    GardenClock.Finish(day,r,plot,row);
                }
                bool newCrop = elapsed == 0 && old.S("prod_stage") == "harvest";
                row.Text["prod_stage"] = harvest ? "harvest" : active ? "growing" : "outside_calendar";
                row.Numbers["prod_crop_start"] = active && (newCrop || old.N("prod_crop_start") == 0)
                    ? day : newCrop ? 0 : old.N("prod_crop_start");
                row.Numbers["prod_area"] = grain;
                long cap = active && grain > 0 ? net : 0;
                long planted = Math.Min(grain, row.N("standing_grain"));
                long crew = 0;
                if (observed)
                {
                    // Ask the same reservation rule as the noon posting using
                    // the meal, freight and garden holds. No future work or
                    // weather is read. Preparation and sowing share one shift.
                    row.Numbers["prod_farm"] = cap;
                    crew = sowingCrew(id);
                    long tending = grain == 0 ? 0 : RoundUp((BigInteger)net * planted, grain);
                    cap = Math.Min(cap, checked(crew + tending));
                    row.Numbers["prod_standing"] = planted;
                    row.Numbers["prod_sowing_crew"] = crew;
                }
                long target = active && (!observed || planted + crew > 0)
                    ? GrainTarget(r, a, old, row, opening, physical, cut.Month, elapsed, grain) : 0;
                long competing = active && !newCrop && grain > 0
                    ? StageRoom(old, row, elapsed, net, ref cap, ref target)
                    : cap;
                if (observed)
                {
                    target = Math.Min(competing, Math.Max(crew, target));
                    row.Numbers["prod_target_seconds"] = Math.Min(competing * Shift,
                        Math.Max(crew * Shift, row.N("prod_target_seconds")));
                }
                var workshop = closed.Domains["nonfarm"].Rows[id];
                long wanted = workshop.N("labor_requested");
                long offer = Math.Min(wanted, Math.Max(0, net - target));
                long picking = season == r.N("fiber_harvest_month") ? cotton : 0;
                if (picking > 0 && options.Parameters.TryGetValue("nonfarm/raw/" + id, out var limit))
                    picking = Math.Min(picking, RoundUp(limit.N("harvest_capacity", picking * IndustryCapacity.FiberPerWorker),
                        IndustryCapacity.FiberPerWorker));
                long cutting = season == cuts.N("bast_harvest_month") ? bast : 0;
                if (cutting > 0)
                    cutting = Math.Min(cutting, closed.Domains["environment"].Rows["region/" + id].N("bast_established_units"));
                var supply = a;
                if (row.N("timber_held") > 0)
                {
                    supply = a.ForDay();
                    if (!supply.SectorStock.TryGetValue("timber",out long stock) || stock < row.N("timber_held"))
                        throw new InvalidOperationException("Overcommitted workshop timber for "+id);
                    supply.SectorStock["timber"] = stock-row.N("timber_held");
                }
                // Preserve both actual field shifts and the work intensity
                // on sparse stands before offering idle time to a second task.
                long served = planted + crew;
                long protectedWork = cap;
                if (observed && served > 0)
                    protectedWork = Math.Max(cap, (long)BigInteger.Min(net, ((BigInteger)cap * grain + served - 1) / served));
                long assigned = Workshops(cut, r, supply, workshop, old, row, elapsed, ref offer, picking, cutting,
                    net - competing, net - protectedWork, keepForField);
                long farm = Math.Min(cap, net - assigned);
                if (observed)
                {
                    // Yield already multiplies by planted area. Measure work
                    // intensity on that share, never post it as extra shifts.
                    long worked = Shift - row.N("weather_farm_lost");
                    long intensity = served == 0 ? 0 : (long)BigInteger.Min(
                        (BigInteger)(net - assigned) * worked, (BigInteger)farm * worked * grain / served);
                    Count("prod_intensity_seconds", intensity);
                }
                if (assigned < 0 || assigned > offer || farm + assigned > net)
                    throw new InvalidOperationException("Concurrent occupations exceed net household time.");

                if (old.Numbers.ContainsKey("soil_next_bp"))
                    row.Numbers["soil_other_area"] = (fiberActive ? cotton : 0) + (bastActive ? bast : 0) + row.N("garden_live");
                if (!newCrop && old.Numbers.ContainsKey("prod_cycle_limit"))
                {
                    if (observed)
                    {
                        row.Numbers["prod_cycle_intensity"] = old.N("prod_cycle_intensity");
                        row.Numbers["prod_cycle_intensity_seconds"] = CycleSeconds(old, true, 0);
                    }
                    row.Numbers["prod_cycle_seconds"] = CycleSeconds(old, false, 0);
                    row.Numbers["prod_cycle_limit"] = old.N("prod_cycle_limit");
                    row.Numbers["prod_cycle_area"] = old.N("prod_cycle_area");
                }
                foreach (int month in r.HarvestMonths)
                {
                    string suffix = month.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (!old.Numbers.TryGetValue("prod_cut/" + suffix, out long priorCut)) continue;
                    row.Numbers["prod_cut/" + suffix] = priorCut;
                    row.Numbers["prod_yield/" + suffix] = old.Numbers["prod_yield/" + suffix];
                    row.Numbers["prod_workers/" + suffix] = old.Numbers["prod_workers/" + suffix];
                    if (old.Numbers.TryGetValue("prod_seconds/" + suffix, out long work))
                        row.Numbers["prod_seconds/" + suffix] = work;
                }
                row.Numbers["prod_last_cut"] = old.N("prod_last_cut");
                row.Numbers["prod_last_yield"] = old.N("prod_last_yield");
                row.Numbers["prod_last_workers"] = old.N("prod_last_workers");
                if (old.Numbers.TryGetValue("prod_last_seconds", out long recent))
                    row.Numbers["prod_last_seconds"] = recent;
                row.Numbers["prod_requested"] = wanted;
                row.Numbers["prod_prep"] = checked(field + establish);
                row.Numbers["prod_farm"] = farm;
                row.Numbers["prod_industry"] = assigned;
                row.Numbers["prod_target"] = target;
                Count("prod_days", 1);
                Count("prod_net_days", free + privateShifts);
                Count("prod_public_days", duty);
                Count("prod_target_days", target);
                // Only actual roster slots can accrue lost farm shifts.
                long rosterTarget = observed ? Math.Min(cap, target) : target;
                CountExposedWork(old, row, elapsed, field, establish, farm, rosterTarget, assigned);
                Count("prod_unfilled_days", wanted - offer);
                Count("prod_idle_days", offer - assigned);
                Count("prod_stopped_days", active && (farm == 0 || row.N("weather_farm_lost") == Shift) ? 1 : 0);
                Count("prod_water_need", row.N("water_need"));
                Count("prod_water_used", row.N("water_used"));
            }
        }

        internal static long FieldWork(Record window, string key, long available) =>
            window == null || !window.Numbers.ContainsKey("prod_days") ? available :
            Math.Min(available, window.N(key) / Period);

        internal static long GrainArea(Record window, long area) =>
            window == null || !window.Numbers.ContainsKey("prod_days") ? area :
            Math.Min(area, Math.Min(window.N("prod_area"), window.N("prod_cycle_area", area)));

        // The existing social and shelter settlement may have reduced the
        // month's usable workforce. Do not deduct the daily holds again.
        internal static long Allocate(Record window, long workers, long requested, long area,
            string id, int day, int month, List<EnvironmentFact> facts, out long grainSeconds)
        {
            grainSeconds = 0;
            if (window == null || !window.Numbers.ContainsKey("prod_days")) return requested;
            if (window.N("prod_days") != Period || window.N("prod_requested") != requested ||
                window.N("prod_farm_days") + window.N("prod_industry_days") + window.N("prod_land_days") +
                window.N("prod_establish_days") + window.N("garden_held_days") > window.N("prod_net_days"))
                throw new InvalidOperationException("Unreconciled daily production window.");
            long target = RoundUp(window.N("prod_target_days"), Period);
            long offered = Math.Min(requested, window.N("prod_industry_days") / Period);
            long effective = Math.Min(offered, Math.Max(0, workers - target));
            bool active = window.S("prod_stage") != "outside_calendar";
            // Apply both the social cutoff and the weakest stage in units
            // of work, before projecting whole workers for public reports.
            long available = checked((workers - effective) * PeriodSeconds);
            long stage = Math.Min(available, Seconds(window, "prod_farm"));
            if (active) grainSeconds = Math.Min(stage, CycleSeconds(window, false, stage));
            var fact = new EnvironmentFact { Kind = "field_work", Subject = id, Day = day, Month = month };
            var values = fact.Values;
            foreach (var entry in window.Numbers)
                if (entry.Key.StartsWith("soil_", StringComparison.Ordinal)) values[entry.Key] = entry.Value;
            values["farm_target"] = target;
            values["requested"] = requested;
            values["workshop_limit"] = offered;
            values["effective_request"] = effective;
            values["excluded_window"] = requested - offered;
            values["excluded_at_cutoff"] = offered - effective;
            values["farm_window"] = stage / PeriodSeconds;
            values["farm_window_seconds"] = stage;
            values["cycle_limit"] = grainSeconds / PeriodSeconds;
            values["cycle_seconds"] = grainSeconds;
            values["cycle_area"] = active ? GrainArea(window, area) : 0;
            if (active && window.Numbers.TryGetValue("prod_intensity_seconds", out long seconds))
            {
                long intensity = Math.Min(available, seconds);
                grainSeconds = Math.Min(intensity, CycleSeconds(window, true, intensity));
                values["cycle_intensity"] = grainSeconds / PeriodSeconds;
                values["cycle_intensity_seconds"] = grainSeconds;
                values["prod_intensity_seconds"] = seconds;
            }
            values["active"] = active ? 1 : 0;
            foreach (string key in FieldKeys) values[key] = window.N(key);
            facts.Add(fact);
            return effective;
        }

        internal static readonly string[] FieldKeys = { "prod_days", "prod_crop_start", "prod_grain_gap", "prod_target_days",
            "prod_net_days", "prod_public_days", "prod_land_days", "prod_establish_days", "prod_farm_days", "prod_farm_short_days",
            "prod_stopped_days", "prod_water_need", "prod_water_used", "prod_industry_days", "prod_unfilled_days", "prod_idle_days" };
    }
}
