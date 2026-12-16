using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string Weather = "weather";
        private ExposureClock exposure;

        private void OpenExposure()
        {
            exposure = new ExposureClock(options, opening);
            if (exposure.Events.Count == 0) return;
            var ledger = new DomainState();
            state.Domains.Add(Weather, ledger);
            foreach (var e in exposure.Events)
                if (e.From == 0) ledger.Rows.Add(e.Source, e.Observation(false));
        }

        private long FarmLost(string id, int day, int throughSecond) =>
            exposure.Lost(id, day, throughSecond, false);

        private long IndustryLost(string id, int day, int throughSecond) =>
            exposure.Lost(id, day, throughSecond, true);

        // The day proposal is private until execution. Rosters are unchanged.
        // Only the water cutoff may release measured rain. After 21:00 the
        // remaining rain belongs to the following observation, even at month end.
        private void PlanExposureDay(int day, WorldState closed, DomainState plan)
        {
            long through = CloseAt(day - 1) + FieldClose;
            long from = Math.Max(0, through - SecondsPerDay);
            foreach (var id in exposure.Regions)
            {
                var old = closed.Domains[DayFrame].Rows["local/" + id];
                var row = plan.Rows["local/" + id];
                long amount = checked(old.N("weather_remainder") + exposure.Rain(id, from, through));
                long rain = amount / ExposureClock.Hour;
                if (amount != 0)
                {
                    row.Numbers["weather_rain"] = rain;
                    row.Numbers["weather_remainder"] = amount % ExposureClock.Hour;
                    if (rain != 0) Add(plan.Row("weather/basin/" + opening.Regions[id].Basin), "rain", rain);
                }
                long farm = FarmLost(id, day, SecondsPerDay);
                long shop = IndustryLost(id, day, SecondsPerDay);
                if (farm > 0) row.Numbers["weather_farm_lost"] = farm;
                if (shop > 0) row.Numbers["weather_industry_lost"] = shop;
                void Total(string key, long n)
                {
                    long value = checked((day % 30 == 1 ? 0 : old.N(key)) + n);
                    if (value > 0) row.Numbers[key] = value;
                }
                Total("weather_rain_total", rain);
                Total("weather_farm_seconds", farm);
                Total("weather_industry_seconds", shop);
            }
        }

        // Retain the actual window and its witnesses with the normal closed
        // facts. Never turn references into additional physical modifiers.
        private void AttachExposureEvidence(int day, DomainPlan result)
        {
            if (!state.Domains.TryGetValue(Weather, out var ledger)) return;
            long start = CloseAt(day - 30);
            long WorkThrough(long at) => at / SecondsPerDay * World.ProductiveSeconds(SecondsPerDay) +
                World.ProductiveSeconds((int)(at % SecondsPerDay));
            foreach (var fact in result.Facts)
            {
                if (fact.Topic == "field_work")
                {
                    var row = reservedDay.Rows["local/" + fact.Subject];
                    foreach (string key in new[] { "weather_farm_seconds", "weather_industry_seconds",
                        "prod_farm_remainder", "prod_land_remainder", "prod_establish_remainder",
                        "prod_farm_short_remainder", "prod_industry_remainder" })
                        if (row.N(key) != 0) fact.Numbers[key] = row.N(key);
                    if (row.N("weather_farm_seconds") == 0) continue;
                    foreach (var p in ledger.Rows)
                        if (p.Value.S("region") == fact.Subject &&
                            WorkThrough(Math.Min(CloseAt(day), p.Value.N("until", long.MaxValue))) >
                            WorkThrough(Math.Max(start, p.Value.N("from"))))
                            fact.Refs.Add("weather/" + p.Key);
                }
                if (fact.Topic == "basin_water_settled")
                {
                    long actual = exposure.Regions.Where(id => opening.Regions[id].Basin == fact.Subject)
                        .Sum(id => reservedDay.Rows["local/" + id].N("weather_rain_total"));
                    if (actual == 0) continue;
                    fact.Numbers["weather_rain"] = actual;
                    long lag = SecondsPerDay - FieldClose;
                    foreach (var p in ledger.Rows)
                        if (p.Value.N("rain_per_hour") > 0 && opening.Regions[p.Value.S("region")].Basin == fact.Subject &&
                            p.Value.N("from") < CloseAt(day) - lag && p.Value.N("until", long.MaxValue) > start - lag)
                            fact.Refs.Add("weather/" + p.Key);
                }
            }
        }

        private void ScheduleExposureDay(int day, Action<int, int, string, Action> at)
        {
            long start = CloseAt(day - 1);
            foreach (var e in exposure.Events)
            {
                if (e.From > start && e.From <= start + SecondsPerDay)
                    at((int)(e.From - start), -1, "weather/start/" + e.Source, () => PostExposure(e, false));
                if (e.Until > start && e.Until <= start + SecondsPerDay)
                    at((int)(e.Until - start), -2, "weather/end/" + e.Source, () => PostExposure(e, true));
            }
        }

        private void PostExposure(ExposureClock.Event e, bool ended)
        {
            var events = new SortedDictionary<string, Record>(state.Domains[Weather].Rows, StringComparer.Ordinal);
            if (ended != events.ContainsKey(e.Source))
                throw new InvalidOperationException("Duplicate or missing local weather event");
            events[e.Source] = e.Observation(ended);
            state.Domains[Weather] = new DomainState { Rows = events };
        }

        private void ReadExposureTime(DomainState view)
        {
            if (!state.Domains.TryGetValue(Weather, out var ledger)) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in ledger.Rows)
            {
                var row = view.Rows["weather/" + p.Key] = WorldSave.Copy(p.Value);
                row.Numbers["elapsed"] = row.N("until", ElapsedSeconds) - row.N("from");
                seen.Add(row.S("region"));
            }
            bool working = ProductiveSeconds(secondInDay + 1) > ProductiveSeconds(secondInDay);
            foreach (string id in seen)
            {
                var row = view.Row("exposure/work/" + id);
                row.Numbers["farm_lost"] = FarmLost(id, Day + 1, secondInDay);
                row.Numbers["industry_lost"] = IndustryLost(id, Day + 1, secondInDay);
                row.Numbers["farm_stopped"] = working && exposure.Stopped(id, ElapsedSeconds, false) ? 1 : 0;
                row.Numbers["industry_stopped"] = working && exposure.Stopped(id, ElapsedSeconds, true) ? 1 : 0;
                bool posted = secondInDay >= FieldClose;
                var local = (posted ? reservedDay : LatestClose.Domains[DayFrame]).Rows["local/" + id];
                long measured = Math.Max(0, CloseAt(Day - (posted ? 0 : 1)) + FieldClose);
                row.Numbers["rain_posted"] = local.N("weather_rain");
                row.Numbers["rain_at"] = measured;
                long pending = local.N("weather_remainder") + exposure.Rain(id, measured, ElapsedSeconds);
                row.Numbers["rain_pending"] = pending / ExposureClock.Hour;
                row.Numbers["rain_remainder"] = pending % ExposureClock.Hour;
            }
        }
    }
}
