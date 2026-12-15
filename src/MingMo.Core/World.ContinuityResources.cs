using System.IO;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private void OpenResources(DomainState frame)
        {
            foreach (var site in opening.Regions.Values)
                if (site.N("sector_enabled") != 0)
                    frame.Rows.Add(ResourceClock.Row + site.Id, ResourceClock.Open(site, state.Domains["nonfarm"].Rows[site.Id]));
        }

        private Record ResourcesThrough(RegionSpec site, WorldState closed, int season, int through)
        {
            var prior = closed.Domains[DayFrame].Rows;
            var water = closed.Domains["environment"].Rows;
            string id = site.Id;
            int day = checked(closed.Day + 1);
            long fertility = prior.TryGetValue(SoilClock.Row + id, out var soil) ? soil.N("yield_bp") : 10000;
            long drying = site.N("ecology/salt") == 0 ? 0 :
                exposure.Outdoor(id, day, 6 * 3600, 18 * 3600, through, 1, 12 * 3600).Worked;
            return ResourceClock.Advance(site, prior[ResourceClock.Row + id], day, season, through,
                water["basin/" + site.Basin].N("water"), water["region/" + id].N("soil_water"), fertility, drying);
        }

        private void PlanResources(int day, WorldState closed, DomainState plan)
        {
            int season = SeasonalWindow.At(opening, BusinessMonthForDay(day)).Season;
            foreach (var site in opening.Regions.Values)
            {
                if (site.N("sector_enabled") == 0) continue;
                var source = ResourcesThrough(site, closed, season, SecondsPerDay);
                plan.Rows.Add(ResourceClock.Row + site.Id, source);
                var local = plan.Rows["local/" + site.Id];
                foreach (string k in ResourceClock.Kinds)
                    local.Numbers["extract/" + k] = source.N("offer/" + k);
            }
        }

        // Only a monthly proposal receives the final physical bound. Ready
        // work may lapse when its source was lost. It cannot claim today's
        // newly mature lots, or create stock from the preview's offers.
        private static void ProjectResources(MonthInput input, DomainState plan, string id)
        {
            if (!plan.Rows.TryGetValue(ResourceClock.Row + id, out var source)) return;
            var shop = input.Environment.Rows["production/" + id];
            foreach (string k in ResourceClock.Kinds)
            {
                shop.Numbers["extract/" + k] = ResourceClock.Limit(source, k);
                shop.Numbers["standing/" + k] = source.N("standing/" + k);
            }
        }

        private void DeliverResources(int day, DomainState frame)
        {
            if (day % ProductionClock.Period != 0) return;
            foreach (var site in opening.Regions.Values)
            {
                string id = site.Id;
                if (site.N("sector_enabled") == 0) continue;
                var source = frame.Rows[ResourceClock.Row + id];
                ResourceClock.Settle(source, state.Domains["nonfarm"].Rows[id], state.Batches[state.Month].Industry[id]);
            }
            ValidateResources(frame);
        }

        private void ValidateResources(DomainState frame)
        {
            foreach (var site in opening.Regions.Values)
            {
                if (site.N("sector_enabled") == 0) continue;
                if (!frame.Rows.TryGetValue(ResourceClock.Row + site.Id, out var source))
                    throw new InvalidDataException("Missing production site at " + site.Id);
                ResourceClock.Validate(site, source, state.Day);
            }
        }

        private void ReadResourceTime(DomainState view)
        {
            var closed = LatestClose;
            int season = SeasonalWindow.At(opening, closed.Month + 1).Season;
            view.Rows.Add("resource_policy", ResourceClock.Profile());
            foreach (var site in opening.Regions.Values)
            {
                if (site.N("sector_enabled") == 0) continue;
                string key = ResourceClock.Row + site.Id;
                view.Rows[key] = secondInDay == 0 ? WorldSave.Copy(closed.Domains[DayFrame].Rows[key]) :
                    ResourcesThrough(site, closed, season, secondInDay);
            }
        }
    }
}
