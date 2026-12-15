using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // One synthetic local observation per source. Times are absolute elapsed
    // seconds. Rates are additional measured water units/hour, independent of
    // the seasonal front and of historical multipliers on potential recharge.
    internal sealed class ExposureClock
    {
        internal const string Prefix = "v5/weather/";
        internal const int Hour = 3600;
        internal sealed class Event
        {
            internal readonly string Source, Region, Kind;
            internal readonly long From, Until, Rate;

            internal Event(string source, Record row, Opening opening)
            {
                if (string.IsNullOrWhiteSpace(source) || source.Any(c => !(char.IsLetterOrDigit(c) ||
                    c == '_' || c == '-' || c == '.')) || row == null || row.Refs.Count != 0 ||
                    row.Text.Count != 2 || row.Numbers.Count != 3 ||
                    !opening.Regions.ContainsKey(row.S("region")) ||
                    (row.S("kind") != "rain" && row.S("kind") != "gale") ||
                    row.N("from", -1) < 0 || row.N("until") <= row.N("from") ||
                    row.N("until") > (long)int.MaxValue * World.SecondsPerDay ||
                    row.N("rain_per_hour", -1) < (row.S("kind") == "rain" ? 1 : 0) ||
                    row.N("rain_per_hour") > Hour)
                    throw new ArgumentException("Invalid timed weather observation " + source);
                Source = source;
                Region = row.S("region");
                Kind = row.S("kind");
                From = row.N("from");
                Until = row.N("until");
                Rate = row.N("rain_per_hour");
            }

            internal Record Observation(bool ended)
            {
                var row = new Record { Text = { ["source"] = Source, ["region"] = Region, ["kind"] = Kind,
                    ["state"] = ended ? "ended" : "active" },
                    Numbers = { ["from"] = From, ["rain_per_hour"] = Rate } };
                if (ended) row.Numbers.Add("until", Until);
                return row;
            }
        }

        internal readonly List<Event> Events = new List<Event>();
        private readonly Dictionary<string, List<(long Start, long End, long Rate, bool Gale)>> intervals =
            new Dictionary<string, List<(long, long, long, bool)>>(StringComparer.Ordinal);
        internal IEnumerable<string> Regions => intervals.Keys;

        internal ExposureClock(WorldOptions options, Opening opening)
        {
            foreach (var p in options.Parameters.Where(p => p.Key.StartsWith(Prefix, StringComparison.Ordinal)))
                Events.Add(new Event(p.Key.Substring(Prefix.Length), p.Value, opening));

            // Multiple observations in one district describe one physical
            // exposure. Use the strongest current rain reading and suspend
            // a workstation at most once per second, regardless of witnesses.
            foreach (var region in Events.GroupBy(x => x.Region, StringComparer.Ordinal))
            {
                var periods = new List<(long, long, long, bool)>();
                intervals.Add(region.Key, periods);
                var active = new HashSet<Event>();
                long start = 0;
                foreach (var cut in region.SelectMany(e => new[] { (At: e.From, Item: e), (At: e.Until, Item: e) })
                    .OrderBy(t => t.At).GroupBy(t => t.At))
                {
                    if (active.Count > 0)
                        periods.Add((start, cut.Key, active.Max(x => x.Rate), active.Any(x => x.Kind == "gale")));
                    foreach (var edge in cut)
                        if (edge.Item.From == cut.Key) active.Add(edge.Item);
                        else active.Remove(edge.Item);
                    start = cut.Key;
                }
            }
        }

        internal long Lost(string id, int day, int throughSecond, bool indoor)
        {
            if (!intervals.TryGetValue(id, out var periods)) return 0;
            long dawn = (day - 1L) * World.SecondsPerDay;
            long now = dawn + throughSecond, lost = 0;
            foreach (var p in periods)
            {
                if (p.Start >= now) break;
                if (p.End <= dawn || (indoor && !p.Gale)) continue;
                lost += World.ProductiveSeconds((int)(Math.Min(now, p.End) - dawn)) -
                    World.ProductiveSeconds((int)(Math.Max(dawn, p.Start) - dawn));
            }
            return lost;
        }

        // One continuous outdoor shift. The crew owns its roster for the
        // day. Credit only elapsed person-seconds up to the current unit.
        // A storm beginning at or after completion cannot reopen the job.
        internal (long Worked, long Stopped, long FinishedAt) Outdoor(string id, int day,
            int start, int end, int through, long crew, long outstanding)
        {
            if (crew <= 0 || outstanding <= 0 || start < 0 || end <= start || end > World.SecondsPerDay)
                throw new ArgumentException("Invalid outdoor work window");
            long dawn = (day - 1L) * World.SecondsPerDay;
            long first = dawn + start, throughAt = dawn + Math.Max(start, Math.Min(through, end));
            long needed = 1 + (outstanding - 1) / crew, held = 0;
            if (intervals.TryGetValue(id, out var periods))
                foreach (var p in periods)
                {
                    if (p.Start >= throughAt || p.Start - first - held >= needed) break;
                    if (p.End <= first) continue;
                    held += Math.Min(throughAt, p.End) - Math.Max(first, p.Start);
                }
            long available = throughAt - first - held;
            return (available >= needed ? outstanding : checked(available * crew),
                checked(held * crew), available >= needed ? first + needed + held : 0);
        }

        internal bool Stopped(string id, long now, bool indoor) =>
            intervals.TryGetValue(id, out var periods) &&
            periods.Any(p => p.Start <= now && now < p.End && (!indoor || p.Gale));

        // Numerator in units * seconds/hour. The caller owns the remainder.
        internal long Rain(string id, long from, long through)
        {
            long result = 0;
            foreach (var p in intervals[id])
            {
                if (p.Start >= through) break;
                if (p.End <= from) continue;
                result = checked(result + p.Rate * (Math.Min(through, p.End) - Math.Max(from, p.Start)));
            }
            return result;
        }
    }
}
