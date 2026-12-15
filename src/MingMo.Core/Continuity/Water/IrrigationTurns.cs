using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // Synthetic right attached to operating land for active crops. No
    // independent winter storage mandate or inter-village agreement is
    // registered. The shared gate is the basin release, not a shared branch.
    internal static class IrrigationTurns
    {
        internal const string Prefix = "irrigation/";

        internal static bool Enabled(Opening opening, WorldOptions options) =>
            opening.Metadata.S("atlas") == Spatial.Atlas.Model &&
            (!options.Parameters.TryGetValue("v5/autonomy", out var mode) || mode.N("enabled") == 1);

        internal static Record Review(WorldState closed, DomainState frame, RegionSpec cfg, long occupied, long other)
        {
            string id = cfg.Id;
            var land = closed.Domains["land"].Rows;
            var parcel = land["parcel/" + id + "/holding"];
            var area = land["area/" + id];
            long unaffected = area.N("unaffected_land_units");
            long holding = parcel.N("land_units");
            long period = closed.Month + 1L;
            if (closed.Month > 0)
            {
                var prior = closed.Batches[closed.Month].Land[id];
                holding = prior.N("case_operating_units");
                if (holding + unaffected != prior.N("operating_units") || holding > parcel.N("land_units") ||
                    prior.S("operating_holder") != parcel.S("operating_holder"))
                    throw new InvalidOperationException("Inconsistent operating register for " + id);
            }
            if (other < 0 || occupied < other || occupied > unaffected + holding || holding < 0 ||
                unaffected < 0 || unaffected + parcel.N("land_units") != cfg.N("land_units"))
                throw new InvalidOperationException("Inconsistent irrigable area for " + id);

            // A change of title alone cannot cancel the operating term. The
            // interim register already limits the area of the disputed holding.
            long through = Math.Max(parcel.N("operating_expires"), parcel.N("interim_through"));
            long permitted = through >= period ? holding : 0;
            // Fibre occupies the registered holding first. Its lost right
            // cannot be replaced by an unused cereal right elsewhere.
            long areaAllowed = Math.Min(other, permitted) +
                Math.Min(occupied - other, unaffected + Math.Max(0, permitted - other));
            var row = frame.Row(Prefix + id);
            row.Text["source"] = cfg.Basin;
            row.Text["parcel"] = parcel.S("parcel_id");
            row.Text["operator"] = parcel.S("operating_holder");
            row.Text["standing_operator"] = area.S("unaffected_operator");
            row.Numbers["day"] = closed.Day + 1L;
            row.Numbers["operating_version"] = parcel.N("operating_version");
            row.Numbers["expires"] = parcel.N("operating_expires");
            row.Numbers["interim_through"] = parcel.N("interim_through");
            row.Numbers["holding_allowed"] = permitted;
            row.Numbers["unaffected"] = unaffected;
            row.Numbers["occupied"] = occupied;
            row.Numbers["permitted_area"] = areaAllowed;
            var previous = closed.Domains[World.DayFrame].Rows;
            if (areaAllowed > 0 && previous.TryGetValue(Prefix + id, out var last) &&
                last.N("day") == closed.Day && last.N("permitted_area") > 0 &&
                last.N("operating_version") == parcel.N("operating_version") &&
                last.N("holding_allowed") == permitted && last.S("source") == cfg.Basin)
            {
                row.Numbers["waiting"] = last.N("waiting_next");
                row.Numbers["prior_unmet"] = last.N("unmet");
                row.Numbers["prior_shortfall"] = previous["local/" + id].N("water_shortfall");
            }
            return row;
        }

        // Only positive, feasible draws join the queue. A real release
        // consumes a turn even if lost in transit. An unserved request waits
        // only while it remains feasible. No historical deficit adds water
        // to today's demand, and no provisional award spends the basin twice.
        internal static void Allocate(Opening opening, DomainState frame, Dictionary<string,long> requests,
            long available, List<WaterRequest> draws)
        {
            Record Turn(string id) => frame.Rows[Prefix + id];
            var order = requests.Keys.OrderByDescending(id => Turn(id).N("waiting"))
                .ThenByDescending(id => Turn(id).N("prior_shortfall"))
                .ThenByDescending(id => Turn(id).N("prior_unmet"))
                .ThenBy(id => id, StringComparer.Ordinal);
            long remaining = available, rank = 0;
            foreach (string id in order)
            {
                var row = Turn(id);
                long amount = requests[id];
                long grant = Math.Min(remaining, amount);
                row.Numbers["requested"] = amount;
                row.Numbers["gate"] = available;
                if (amount > 0) row.Numbers["rank"] = ++rank;
                row.Numbers["grant"] = grant;
                remaining -= grant;
                draws.Add(new WaterRequest { Id = "field/" + id, Field = id, Source = row.S("source"),
                    Authorized = row.N("permitted_area") > 0, Amount = grant, Capacity = grant,
                    Loss = opening.Regions[id].N("canal_loss") });
            }
        }

        internal static void Settle(Record row, Record dispatch)
        {
            long released = dispatch.N("released"), asked = row.N("requested");
            if (released != row.N("grant")) throw new InvalidOperationException("Unsettled irrigation grant");
            row.Numbers["released"] = released;
            row.Numbers["sent"] = dispatch.N("sent");
            row.Numbers["loss"] = dispatch.N("loss");
            row.Numbers["unmet"] = asked - released;
            row.Numbers["waiting_next"] = asked > 0 && released == 0 ? checked(row.N("waiting") + 1) : 0;
            row.Text["reason"] = row.N("occupied") == 0 ? "idle" : row.N("permitted_area") == 0 ? "expired" :
                row.N("demand") == 0 ? "satisfied" : asked == 0 ? "canal" :
                released < asked ? "gate" : released < row.N("demand") ? "canal" : "fulfilled";
        }
    }
}
