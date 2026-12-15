using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // Synthetic travel times on existing directed edges. At most one
    // accounting period of daily batches can be in flight on each edge.
    internal static class RiverReaches
    {
        private const string Duration = "downstream_travel_days";
        private const string Prefix = "v5/reach/";
        internal const string Trip = "daily_trip/";

        private static IEnumerable<(BasinSpec Basin, long Days)> Settings(Opening opening, WorldOptions options)
        {
            foreach (var p in options.Parameters)
            {
                if (!p.Key.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                string source = p.Key.Substring(Prefix.Length);
                var row = p.Value;
                if (!WaterClock.Enabled(options) || string.IsNullOrWhiteSpace(source) ||
                    !opening.Basins.TryGetValue(source, out var b) || string.IsNullOrEmpty(b.Downstream) ||
                    source == b.Downstream || !opening.Basins.ContainsKey(b.Downstream) || b.N("downstream_capacity") <= 0 ||
                    row == null || row.Text.Count != 1 || row.Numbers.Count != 1 || row.Refs.Count != 0 ||
                    row.S("downstream") != b.Downstream || row.N("travel_days") < 1 || row.N("travel_days") > 30)
                    throw new ArgumentException("Invalid directed river reach " + source);
                yield return (b, row.N("travel_days"));
            }
        }

        // Only the fixed geography travels into monthly settlement. Scenario
        // options stay private to World, including future weather intervals.
        internal static void Configure(Opening opening, WorldOptions options)
        {
            foreach (var edge in Settings(opening, options))
                edge.Basin.Numbers.Add(Duration, edge.Days);
        }

        internal static void Validate(Opening opening, WorldOptions options)
        {
            int configured = 0;
            foreach (var edge in Settings(opening, options))
            {
                if (edge.Basin.N(Duration) != edge.Days)
                    throw new ArgumentException("Opening disagrees with river travel time");
                configured++;
            }
            if (configured != opening.Basins.Values.Count(b => b.Numbers.ContainsKey(Duration)))
                throw new ArgumentException("Unconfigured river travel time");
        }

        internal static long Days(BasinSpec basin) => basin.N(Duration, 1);

        // Retain the one-day identities of every unmodified channel.
        internal static string Batch(Record flow)
        {
            long departed = flow.N("departed_day");
            return flow.S("request") + (flow.N("due_day") == departed + 1 ? "" :
                "/" + departed.ToString(CultureInfo.InvariantCulture));
        }

        // All three callers inspect the state AFTER the given field posting:
        // prior close for planning, current close for settlement and restore.
        internal static List<Record> Pending(Opening opening, DomainState env, int posted)
        {
            var pending = new List<Record>();
            foreach (var p in env.Rows)
            {
                if (!p.Key.StartsWith(Trip, StringComparison.Ordinal)) continue;
                var f = p.Value ?? throw new ArgumentException("Missing water batch");
                string source = f.S("source"), field = f.S("field"), downstream = f.S("downstream");
                long departed = f.N("departed_day"), due = f.N("due_day");
                if (departed <= 0 || departed > posted || due <= posted || due > int.MaxValue ||
                    f.N("amount") <= 0 || p.Key != Trip + Batch(f) || !opening.Basins.TryGetValue(source, out var b))
                    throw new ArgumentException("Invalid pending water batch");
                if (field != "")
                {
                    if (downstream != "" || !opening.Regions.TryGetValue(field, out var r) || r.Basin != source ||
                        f.S("request") != "field/" + field || due != departed + 1)
                        throw new ArgumentException("Invalid field transfer");
                }
                else if (downstream == "" || downstream != b.Downstream || f.N("amount") > b.N("downstream_capacity") ||
                    f.S("request") != "river/" + source || due != departed + Days(b))
                    throw new ArgumentException("Invalid river transfer");
                pending.Add(f);
            }
            return pending;
        }
    }
}
