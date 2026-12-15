using System;
using System.IO;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool soilEnabled;

        private void OpenSoil(DomainState frame)
        {
            soilEnabled = SoilClock.Enabled(options);
            if (!soilEnabled) return;
            frame.Rows.Add("soil_policy", SoilClock.Profile());
            foreach (string id in opening.Regions.Keys)
            {
                var land = state.Domains["land"].Rows["area/" + id];
                var soil = SoilClock.Open(land.N("land_units"));
                frame.Rows.Add(SoilClock.Row + id, soil);
                frame.Rows["local/" + id].Numbers["soil_next_bp"] = soil.N("yield_bp");
            }
        }

        private Record SoilThrough(string id, WorldState closed, Record work, int through)
        {
            long earned = ProductiveSeconds(through) - FarmLost(id, checked(closed.Day + 1), through);
            return SoilClock.Advance(closed.Domains[DayFrame].Rows[SoilClock.Row + id], work,
                through, earned, FieldClose, closed.Domains["environment"].Rows["region/" + id].N("soil_water"));
        }

        private void PlanSoilDay(int day, WorldState closed, DomainState plan)
        {
            if (!soilEnabled) return;
            plan.Rows.Add("soil_policy", SoilClock.Profile());
            foreach (string id in opening.Regions.Keys)
            {
                var work = plan.Rows["local/" + id];
                var soil = SoilThrough(id, closed, work, SecondsPerDay);
                if (soil.N("day") != day) throw new InvalidOperationException("Invalid soil window");
                plan.Rows.Add(SoilClock.Row + id, soil);
            }
        }

        private void DeliverSoilDay(int day, DomainState frame)
        {
            if (!soilEnabled) return;
            bool posted = day % ProductionClock.Period == 0;
            foreach (string id in opening.Regions.Keys)
            {
                var work = frame.Rows["local/" + id];
                var soil = frame.Rows[SoilClock.Row + id];
                if (posted)
                {
                    var industry = state.Batches[state.Month].Industry[id];
                    long shortCrop=gardenSites.Contains(id) ? frame.Rows[GardenClock.Plot(id)].N("harvest_today") : 0;
                    SoilClock.Harvest(soil, checked(work.N("prod_grain_posted")+shortCrop), industry.FiberProduced, industry.BastFiberProduced);
                    if(shortCrop>0)soil.Numbers["garden_grain"]=shortCrop;
                }
                bool open = work.S("prod_stage") == "outside_calendar" || (posted && work.S("prod_stage") == "harvest");
                work.Numbers["soil_next_bp"] = soil.N(open ? "yield_bp" : "cycle_bp");
            }
            ValidateSoil(frame);
        }

        private void ValidateSoil(DomainState frame)
        {
            if (!soilEnabled) return;
            foreach (var region in opening.Regions.Values)
                if (!frame.Rows.TryGetValue(SoilClock.Row + region.Id, out var soil) ||
                    !SoilClock.Balanced(soil, region.N("land_units"), state.Day))
                    throw new InvalidDataException("Unreconciled soil nutrients at " + region.Id);
        }

        private void ReadSoilTime(DomainState view)
        {
            if (!soilEnabled) return;
            view.Rows.Add("soil_policy", SoilClock.Profile());
            foreach (string id in opening.Regions.Keys)
            {
                string key = SoilClock.Row + id;
                view.Rows[key] = secondInDay == 0 ? WorldSave.Copy(LatestClose.Domains[DayFrame].Rows[key]) :
                    SoilThrough(id, LatestClose, reservedDay.Rows["local/" + id], secondInDay);
            }
        }
    }
}
