using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // Apply the existing monthly flood law to water already spilled. Until the
    // stock posting, this is a restriction on the next gate, never a second
    // debit. It resets with the monthly ledger when the asset balance takes
    // over. Classified works remain the sole responsibility of AssetExposure.
    internal static class FloodAccess
    {
        internal static long Limit(Record soil, long capacity)
        {
            long hold = soil.N("flood_hold");
            if (hold <= 0) return capacity;
            soil.Numbers["before_hold"] = capacity;
            return Math.Max(0, capacity - hold);
        }

        internal static void Observe(Opening opening, DomainState natural, DomainState frame,
            SortedDictionary<string, long> classified)
        {
            foreach (string id in opening.Basins.Keys)
            {
                long spill = natural.Rows["daily_basin/" + id].N("flood_water");
                if (spill <= 0) continue;
                var exposed = EnvironmentRules.Allocate(spill, opening.Regions.Where(p => p.Value.Basin == id)
                    .ToDictionary(p => p.Key, p => p.Value.SoilCapacity, StringComparer.Ordinal));
                foreach (var site in exposed)
                {
                    var soil = natural.Rows["daily_soil/" + site.Key];
                    var row = frame.Rows["local/" + site.Key];
                    row.Numbers["flood_exposure_water"] = site.Value;
                    if (classified.ContainsKey(site.Key)) continue;
                    long before = soil.N("before_hold", soil.N("capacity"));
                    long hold = Math.Min(before, (site.Value + 3) / 4);
                    row.Numbers["flood_hold"] = soil.Numbers["flood_hold"] = hold;
                    row.Numbers["canal_after_flood"] = before - hold;
                }
            }
        }
    }
}
