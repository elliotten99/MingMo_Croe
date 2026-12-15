using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // A proposal on World's day boundary. Only the physical rows and the
    // current month's receipts change. Older ledgers remain shared read-only.
    public static class WaterClock
    {
        private const string Window = "daily_water";
        private const string Basin = "daily_basin/";
        private const string Soil = "daily_soil/";

        internal static bool Enabled(WorldOptions options) => Game.ReadBaseline(options) == "daily-world-v5";

        private static void Require(bool ok, string reason)
        {
            if (!ok) throw new ArgumentException(reason);
        }

        private static Record Edit(DomainState state, string key)
        {
            return state.Rows[key] = EnvironmentRules.CloneRecord(state.Rows[key]);
        }

        private static void Add(Record row, string key, long n)
        {
            row.Numbers[key] = checked(row.N(key) + n);
        }

        private static long Rate(Record stock, string remainder, long n, long bp)
        {
            long result = EnvironmentRules.ApplyRate(n, checked((int)bp), stock.N(remainder), out long rem);
            stock.Numbers[remainder] = rem;
            return result;
        }

        private static long Scale(long n, long part, long whole) =>
            EnvironmentRules.Quotient((BigInteger)n * part, whole, out _);

        // Synthetic within-month demand and evaporative exposure. Uptake rises
        // through the middle ten days then eases. Differences of cumulative
        // weights preserve small integral crops and never spend future rain.
        private static long Exposure(long total, int date)
        {
            int Cumulative(int d) => d <= 10 ? d * 2 : d <= 20 ? 20 + (d - 10) * 4 : 60 + (d - 20) * 3;
            return Scale(total, Cumulative(date), 90) - Scale(total, Cumulative(date - 1), 90);
        }

        // One two-day weather front per ten-day period. The onset is shared
        // across catchments with one day of local lead/lag. All six pulses
        // together consume exactly the declared seasonal input; modifiers
        // and fixed-point remainders apply only as each pulse occurs.
        private static long Rain(BasinSpec cfg, string id, long seed, int month, SeasonalWindow window, int date,
            int variation, Record stock, Record ledger)
        {
            int slot = (date - 1) / 10;
            string phase = "front/" + slot.ToString(CultureInfo.InvariantCulture);
            if ((date - 1) % 10 == 0)
                ledger.Numbers["onset"] = 5 + EnvironmentRules.Variation(seed, phase, month, 3)
                    + EnvironmentRules.Variation(seed, phase + "/" + id, month, 1);
            long age = (date - 1) % 10 + 1 - ledger.N("onset");
            if (age < 0 || age > 1) return 0;
            int before = slot * 3 + (age == 0 ? 0 : 2);
            long input = window.Share(cfg.RechargeByMonth[window.Season - 1]);
            long pulse = Scale(input, before + (age == 0 ? 2 : 1), 9) - Scale(input, before, 9);
            return Rate(stock, "recharge_remainder", pulse,
                10000 + EnvironmentRules.Variation(seed, id, month, variation));
        }

        // Use only the last committed area and operating rights. A new land
        // decision at cutoff cannot retroactively order a water delivery.
        private static long Demand(WorldState closed, RegionSpec cfg, string id, int year, int season,
            out long occupied, out long other)
        {
            occupied = other = 0;
            bool grain = cfg.GrowingMonths.Contains(season);
            if (!closed.Domains.TryGetValue("land", out var land) ||
                !land.Rows.TryGetValue("area/" + id, out var area))
                return grain ? cfg.WaterNeed : 0;
            long total = area.N("land_units");
            long operating = closed.Batches.TryGetValue(closed.Month, out var prior) &&
                prior.Land.TryGetValue(id, out var title) ? title.N("operating_units") : total;
            long bast = Math.Min(operating, area.N("locked_bast"));
            long fiber = area.N("fiber_cycle") == year && season <= cfg.N("fiber_harvest_month")
                ? Math.Min(operating - bast, area.N("locked_fiber")) : 0;
            long cereal = operating - fiber - bast;
            if (area.N("fiber_cycle") == year) cereal = Math.Min(cereal, area.N("locked_grain"));
            cereal-=GardenClock.Resting(closed,id);
            other = season >= cfg.N("fiber_start_month") ? fiber : 0;
            occupied = (grain ? cereal : 0) + other;
            long active = occupied;
            long weights = checked(active * 10000);
            if (bast > 0)
            {
                var calendar = PlantMaterials.Calendar(cfg, year, season);
                if (season >= calendar.N("bast_start_month") && season <= calendar.N("bast_harvest_month"))
                {
                    weights = checked(weights + bast * calendar.N("bast_water_need_bp"));
                    occupied += bast;
                    other += bast;
                }
            }
            return Scale(cfg.WaterNeed, weights / total, 10000);
        }

        private const string RootFraction = "root_access_remainder";

        // Accumulate fractional access on days with actual liquid water.
        // The numerator is measured in units of water times soil capacity.
        // DailyWater still caps uptake by today's need and available water.
        private static long RootLimit(Record region, long capacity, long frozen, long need, long liquid)
        {
            if (frozen == 0) return need;
            long previous = region.N(RootFraction);
            Require(previous >= 0 && previous < capacity, "Invalid fractional root exposure");
            var supported = BigInteger.Min((BigInteger)need * (capacity - frozen), (BigInteger)liquid * capacity);
            long limit = EnvironmentRules.Quotient(supported + previous, capacity, out long rem);
            if (rem == 0) region.Numbers.Remove(RootFraction);
            else region.Numbers[RootFraction] = rem;
            return limit;
        }

        private static long Capacity(WorldState closed, RegionSpec cfg, string id, Record region,
            SortedDictionary<string, long> classified, IEnumerable<EnvironmentalModifier> active)
        {
            long damage = 0;
            if (closed.Domains.TryGetValue("day_frame", out var past) &&
                past.Rows.TryGetValue("local/" + id, out var local)) damage = local.N("canal_damage");
            Require(damage >= 0, "Negative canal damage");
            if (!classified.TryGetValue(id, out long capacity))
            {
                capacity = cfg.N("irrigation_asset_units", cfg.WaterNeed);
                long broken = region.N("infrastructure_damage");
                if (closed.Batches.TryGetValue(closed.Month, out var previous) &&
                    previous.Facts.TryGetValue("public", out var facts))
                {
                    var work = facts.SingleOrDefault(f => f.Topic == "local_recovery_completed" && f.Subject == id);
                    if (work != null && work.N("as_of") == closed.Month)
                        broken -= Math.Min(broken, Math.Max(0, work.N("reconstruction_units")));
                }
                foreach (var shock in active.Where(m => m.Channel == "infrastructure_shock_bp" && m.Target == "region/" + id))
                {
                    string key = "shock/" + Uri.EscapeDataString(shock.Source) + "/" + Uri.EscapeDataString(id);
                    if (!closed.Domains["environment"].Rows.ContainsKey(key))
                        broken += Scale(Math.Max(0, capacity - broken), shock.Value, 10000);
                }
                capacity = Math.Max(0, capacity - broken);
            }
            return Math.Max(0, capacity - damage);
        }

        public static DomainState Plan(int day, Opening opening, WorldOptions options, WorldState closed, DomainState frame)
        {
            Require(Enabled(options) && day > 0 && closed.Day == day - 1 && closed.Month == (day - 1) / 30,
                "Daily water requires the next V5 World day");
            RiverReaches.Validate(opening, options);
            int month = closed.Month + 1, date = day - closed.Month * 30;
            var physical = SeasonalWindow.At(opening,month);
            int year = physical.Year, season = physical.Season;
            var old = closed.Domains["environment"];
            Require(old.Rows["meta"].N("last_month") == closed.Month && (date == 1 ?
                !old.Rows.ContainsKey(Window) : old.Rows[Window].N("day") == day - 1), "Missing or stale water window");
            var next = new DomainState { Rows = new SortedDictionary<string, Record>(old.Rows, StringComparer.Ordinal) };
            var window = date == 1 ? (next.Rows[Window] = EnvironmentRules.Scalars(new WaterBudget())) : Edit(next, Window);
            window.Numbers["day"] = day;
            var totals = Edit(next, "water_totals");
            var transit = RiverReaches.Pending(opening, old, day - 1);
            var incoming = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var f in transit)
            {
                next.Rows.Remove(RiverReaches.Trip + RiverReaches.Batch(f));
                // DailyWater carries all batches. Only today's receipts can
                // support a grant, suffer evaporation or open a lower gate.
                if (f.N("due_day") != day) continue;
                string target = f.S("field") == "" ? "basin/" + f.S("downstream") : "region/" + f.S("field");
                incoming.TryGetValue(target, out long prior);
                incoming[target] = checked(prior + f.N("amount"));
            }
            var modifiers = closed.Modifiers.Where(m => m.StartMonth <= month && month <= m.EndMonth)
                .Select(m => new EnvironmentalModifier { Source=m.Source, Target=m.Target, StartMonth=m.StartMonth,
                    EndMonth=m.EndMonth, Value=checked((int)m.Value), Channel=m.Channel }).ToList();
            var active = modifiers.Count == 0 ? modifiers :
                EnvironmentRules.ActiveModifiers(EnvironmentRules.Definition(opening), modifiers, month);
            long Bp(string target, string channel) => Math.Min(10000, active.Where(m => m.Target == target &&
                m.Channel == channel).Sum(m => (long)m.Value));
            var limits = AssetExposureRules.WaterLimits(new MonthInput { Opening=opening, Options=options, Assets=closed.Assets });
            var fields = new List<WaterField>();
            var sources = new List<WaterSource>();
            var draws = new List<WaterRequest>();
            var wanted = new Dictionary<string, long>(StringComparer.Ordinal);
            bool sown = SowingClock.Enabled(options);
            bool turns = IrrigationTurns.Enabled(opening, options);
            long ice = 0;
            checked
            {
                foreach (var pair in opening.Regions)
                {
                    string id = pair.Key, target = "region/" + id;
                    var cfg = pair.Value;
                    var r = Edit(next, target);
                    var ledger = date == 1 ? next.Rows[Soil + id] = EnvironmentRules.Scalars(new SoilWaterLedger
                        { OpeningSoil = r.N("soil_water"), OpeningFrozen = r.N("frozen_water") }) : Edit(next, Soil + id);
                    long occupied = 0, other = 0;
                    long need = sown ? FieldArea.Demand(closed, cfg, year, season, date, ledger,
                        frame.Row("local/" + id), out occupied) : 0;
                    if (!sown && (date == 1 || turns))
                    {
                        long monthly = Demand(closed, cfg, id, year, season, out occupied, out other);
                        if (date == 1) ledger.Numbers["demand"] = monthly;
                    }
                    if (date == 1)
                    {
                        // Carry across a month boundary only for a continuing
                        // growing season. A new crop cannot inherit exposure.
                        if ((sown ? occupied : ledger.N("demand")) == 0 || !cfg.GrowingMonths.Contains(season) ||
                            !cfg.GrowingMonths.Contains(season == 1 ? 12 : season - 1))
                            r.Numbers.Remove(RootFraction);
                    }
                    long cold = Bp(target, "freeze_water_bp");
                    long frozen = r.N("frozen_water");
                    long thaw = cold == 0 && date == 1 ? (frozen + 3) / 4 : 0;
                    Add(ledger, "thawed", thaw);
                    frozen -= thaw;
                    ice += frozen;
                    long soil = r.N("soil_water") + thaw;
                    long evaporation = Rate(r, "soil_evaporation_remainder", soil, Exposure(cfg.SoilEvaporationBp, date));
                    incoming.TryGetValue(target, out long arrived);
                    long liquid = soil - evaporation + arrived;
                    long pressure = Rate(r, "pressure_remainder", liquid, date == 1 ? Bp(target, "water_loss_bp") : 0);
                    // The cold modifier is a fraction per period. Expose the
                    // opening stock and each new delivery once, not the same
                    // surviving soil water again every day.
                    long exposed = date == 1 ? liquid - pressure : arrived;
                    long freeze = Math.Min(cfg.SoilCapacity - frozen, Rate(r, "freeze_remainder", exposed, cold));
                    if (!sown) need = Exposure(ledger.N("demand"), date);
                    long root = RootLimit(r, cfg.SoilCapacity, frozen + freeze, need, liquid - pressure - freeze);
                    fields.Add(new WaterField { Id=id, Soil=soil, SoilCapacity=cfg.SoilCapacity - frozen, Need=need,
                        Evaporation=evaporation, PressureLoss=pressure, Freeze=freeze, RootLimit=root });
                    r.Numbers["frozen_water"] = frozen + freeze;
                    long capacity = FloodAccess.Limit(ledger, Capacity(closed, cfg, id, r, limits, active));
                    ledger.Numbers["capacity"] = capacity;
                    long free = Math.Max(0, capacity - ledger.N("released"));
                    // Replenish storage only to the occupied share. Keep all
                    // soil and deliveries in custody even when plants disappear.
                    long storage = cfg.SoilCapacity - frozen - freeze;
                    long replacement = root;
                    Record turn = null;
                    if (turns)
                    {
                        if (sown) other = frame.Rows["local/" + id].N("standing_other");
                        turn = IrrigationTurns.Review(closed, frame, cfg, occupied, other);
                        long area = turn.N("permitted_area");
                        storage = Scale(storage, area, cfg.N("land_units"));
                        replacement = occupied == 0 ? 0 : Scale(root, area, occupied);
                    }
                    else if (sown) storage = Scale(storage, occupied, cfg.N("land_units"));
                    long demand = Math.Max(0, storage - (liquid - pressure - freeze) + replacement);
                    if (turn != null) turn.Numbers["demand"] = demand;
                    wanted.Add(id, Math.Min(free, demand));
                }
                foreach (var pair in opening.Basins)
                {
                    string id = pair.Key, target = "basin/" + id;
                    var cfg = pair.Value;
                    var b = Edit(next, target);
                    var ledger = date == 1 ? next.Rows[Basin + id] = EnvironmentRules.Scalars(new BasinWaterLedger
                        { OpeningWater = b.N("water") }) : Edit(next, Basin + id);
                    long rain = Rain(cfg, id, options.Seed, month, physical, date,
                        (int)opening.NaturePolicy.N("weather_variation_bp", 500), b, ledger);
                    long lossRate = CompoundExperiment.RechargeLoss(options, day, id, b, rain, Bp(target, "recharge_loss_bp"), frame);
                    long lost = Rate(b, "recharge_loss_remainder", rain, lossRate);
                    if (id == "huai_lower" && frame.Rows.TryGetValue("compound/rain", out var receipt))
                    {
                        receipt.Numbers["lost"] = lost;
                        receipt.Numbers["rem"] = b.N("recharge_loss_remainder");
                    }
                    long extra = Rate(b, "recharge_gain_remainder", rain, Bp(target, "recharge_gain_bp"));
                    if (frame.Rows.TryGetValue("weather/basin/" + id, out var measured))
                        extra += measured.N("rain");
                    long recharge = rain - lost + extra;
                    Add(ledger, "potential_recharge", rain);
                    Add(ledger, "recharge_foregone", lost);
                    Add(ledger, "recharge_added", extra);
                    ledger.Numbers["extra_today"] = extra;
                    incoming.TryGetValue(target, out long arrived);
                    long available = b.N("water") + recharge + arrived;
                    long pressure = Rate(b, "pressure_remainder", available, date == 1 ? Bp(target, "water_loss_bp") : 0);
                    long evaporation = Rate(b, "evaporation_remainder", available - pressure, Exposure(cfg.EvaporationBp, date));
                    long free = cfg.ReleaseCapacity - ledger.N("released");
                    long downstream = string.IsNullOrEmpty(cfg.Downstream) ? 0 : cfg.N("downstream_capacity") - ledger.N("outflow");
                    var source = new WaterSource { Id=id, Water=b.N("water"), StorageCapacity=cfg.StorageCapacity,
                        Recharge=recharge, Evaporation=evaporation, PressureLoss=pressure, Capacity=free + downstream };
                    sources.Add(source);
                    var requests = opening.Regions.Where(r => r.Value.Basin == id)
                        .ToDictionary(r => r.Key, r => wanted[r.Key], StringComparer.Ordinal);
                    long supply = Math.Min(free, available - pressure - evaporation);
                    if (turns) IrrigationTurns.Allocate(opening, frame, requests, supply, draws);
                    else
                    {
                        foreach (var grant in EnvironmentRules.Allocate(supply, requests))
                            draws.Add(new WaterRequest { Id="field/" + grant.Key, Field=grant.Key, Source=id, Authorized=true,
                                Amount=grant.Value, Capacity=grant.Value, Loss=opening.Regions[grant.Key].N("canal_loss") });
                    }
                    if (downstream > 0 && (recharge > 0 || arrived > 0 || date == 30))
                        draws.Add(new WaterRequest { Id="river/" + id, Source=id, Downstream=cfg.Downstream, Priority=-1,
                            TravelDays=RiverReaches.Days(cfg), Amount=downstream, Capacity=downstream, Authorized=true });
                }
                var result = DailyWater.Plan(day, sources, fields, draws, transit);
                Store(result, opening, next, totals, window, ice, date, frame);
                FloodAccess.Observe(opening, next, frame, limits);
            }
            return next;
        }

        private static void Store(WaterDay result, Opening opening, DomainState next, Record totals, Record window,
            long ice, int date, DomainState frame)
        {
            var budget = result.Budget;
            long openingWater = checked(budget.OpeningWater + ice);
            if (date == 1) window.Numbers["opening_water"] = openingWater;
            else Require(window.N("closing_water") == openingWater, "Discontinuous physical water");
            window.Numbers["closing_water"] = checked(budget.ClosingWater + ice);
            foreach (var item in EnvironmentRules.Scalars(budget).Numbers)
            {
                if (item.Key == "opening_water" || item.Key == "closing_water") continue;
                Add(window, item.Key, item.Value);
                Add(totals, item.Key, item.Value);
            }
            Require((BigInteger)totals.N("initial_water") + totals.N("recharge") == (BigInteger)window.N("closing_water")
                + totals.N("evaporation") + totals.N("pressure_loss") + totals.N("crop_use") + totals.N("processing_use")
                + totals.N("spill"), "Daily water totals do not reconcile");
            foreach (var flow in result.Transit) next.Rows.Add(RiverReaches.Trip + RiverReaches.Batch(flow), flow);
            foreach (var pair in budget.Basins)
            {
                string id = pair.Key;
                var b = pair.Value;
                var ledger = next.Rows[Basin + id];
                next.Rows["basin/" + id].Numbers["water"] = ledger.Numbers["closing_water"] = b.ClosingWater;
                Add(ledger, "incoming", b.Incoming);
                Add(ledger, "recharge", b.Recharge);
                Add(ledger, "evaporation", b.Evaporation);
                Add(ledger, "pressure_loss", b.PressureLoss);
                Add(ledger, "irrigation", b.Irrigation);
                Add(ledger, "outflow", b.Outflow);
                Add(ledger, "spill", b.Spill);
                Add(ledger, "flood_water", Math.Min(b.Spill, ledger.N("extra_today")));
                Add(ledger, "released", result.Sources[id].N("released") - b.Outflow);
            }
            foreach (var pair in budget.Regions)
            {
                string id = pair.Key;
                var soil = pair.Value;
                var field = result.Fields[id];
                var ledger = next.Rows[Soil + id];
                var r = next.Rows["region/" + id];
                var dispatch = result.Requests["field/" + id];
                if (frame.Rows.TryGetValue(IrrigationTurns.Prefix + id, out var turn))
                    IrrigationTurns.Settle(turn, dispatch);
                var basin = budget.Basins[opening.Regions[id].Basin];
                Add(ledger, "need", field.N("need"));
                Add(ledger, "released", dispatch.N("released"));
                Add(ledger, "irrigation", soil.Irrigation);
                Add(ledger, "pressure_loss", soil.PressureLoss);
                Add(ledger, "crop_use", soil.CropUse);
                Add(ledger, "evaporation", soil.Evaporation);
                Add(ledger, "runoff", soil.Runoff);
                Add(ledger, "frozen", soil.Frozen);
                ledger.Numbers["closing_soil"] = r.Numbers["soil_water"] = soil.ClosingSoil;
                ledger.Numbers["closing_frozen"] = r.N("frozen_water");
                var local = frame.Row("local/" + id).Numbers;
                local["water_need"] = field.N("need");
                local["water_used"] = soil.CropUse;
                local["water_shortfall"] = field.N("shortfall");
                local["water_due"] = local["water_sent"] = dispatch.N("sent");
                local["water_due_day"] = dispatch.N("due_day");
                local["water_released"] = dispatch.N("released");
                local["water_arrived"] = soil.Irrigation;
                local["water_loss"] = dispatch.N("loss");
                local["soil_water"] = soil.ClosingSoil;
                local["frozen_water"] = r.N("frozen_water");
                local["canal_capacity"] = ledger.N("capacity");
                local["basin_recharge"] = basin.Recharge;
                local["basin_water"] = basin.ClosingWater;
            }
        }

        internal static void Close(MonthInput input, EnvironmentState state)
        {
            var rows = input.State.Rows;
            Require(input.Day == checked(input.Month * 30) && rows.TryGetValue(Window, out var stamp)
                && stamp.N("day") == input.Day && state.PendingFlows.Count == 0, "Missing completed daily water window");
            foreach (var flow in RiverReaches.Pending(input.Opening, input.State, input.Day))
                state.DailyTransit = checked(state.DailyTransit + flow.N("amount"));
            var budget = state.DailyWindow = EnvironmentRules.ReadScalars<WaterBudget>(rows[Window]);
            Require(budget.ClosingWater == EnvironmentRules.WaterInCustody(state) && budget.ProcessingUse == 0,
                "Mismatch at daily water cutoff");
            foreach (var pair in state.Basins)
            {
                var b = EnvironmentRules.ReadScalars<BasinWaterLedger>(rows[Basin + pair.Key]);
                Require(b.ClosingWater == pair.Value.Water && (BigInteger)b.OpeningWater + b.Incoming + b.Recharge ==
                    (BigInteger)b.ClosingWater + b.PressureLoss + b.Evaporation + b.Irrigation + b.Outflow + b.Spill,
                    "Basin day ledger does not balance");
                budget.Basins.Add(pair.Key, b);
            }
            foreach (var pair in state.Regions)
            {
                var row = rows[Soil + pair.Key];
                var soil = EnvironmentRules.ReadScalars<SoilWaterLedger>(row);
                var region = pair.Value;
                Require(soil.ClosingSoil == region.SoilWater && soil.ClosingFrozen == region.FrozenWater &&
                    row.N("need") == row.N("demand") && soil.CropUse >= 0 && soil.CropUse <= row.N("need") &&
                    (BigInteger)soil.OpeningSoil + soil.OpeningFrozen + soil.Irrigation == (BigInteger)soil.ClosingSoil +
                    soil.ClosingFrozen + soil.PressureLoss + soil.Evaporation + soil.CropUse + soil.Runoff,
                    "Field day ledger does not balance");
                region.WaterNeed = row.N("need");
                budget.Regions.Add(pair.Key, soil);
            }
            Require(budget.Regions.Values.Sum(r => r.CropUse) == budget.CropUse, "Missing region water use");
        }

        internal static void Carry(DomainState before, DomainState after)
        {
            long month = after.Rows["meta"].N("last_month");
            foreach (var pair in after.Rows)
                if (pair.Key.StartsWith("region/", StringComparison.Ordinal) && pair.Value.N("last_harvest_month") != month &&
                    before.Rows[pair.Key].Numbers.TryGetValue(RootFraction, out var fraction))
                    pair.Value.Numbers[RootFraction] = fraction;
            foreach (var item in before.Rows.Where(x => x.Key.StartsWith(RiverReaches.Trip, StringComparison.Ordinal)))
                after.Rows.Add(item.Key, EnvironmentRules.CloneRecord(item.Value));
        }
    }
}
