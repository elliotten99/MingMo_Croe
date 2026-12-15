using System;
using System.IO;

namespace MingMo.Core.Continuity
{
    // Regional lots, before extraction. One replacement lot of each kind
    // can grow at a time. The rates below are scenario assumptions, separate
    // from the opening's regional access limits and from delivered goods.
    internal static class ResourceClock
    {
        internal const string Row = "resource/";
        internal static readonly string[] Kinds = { "fish", "livestock", "timber", "ore", "medicine", "salt" };
        private const long Day = World.SecondsPerDay, Full = 10000;
        private const long FeedDays = 90, Hunger = 15 * Day;
        private const long Fish = 60 * Day, Herd = 180 * Day, Timber = 720 * Day, Herbs = 90 * Day;
        private const long Salt = 15 * 12 * 3600;
        private static long Duration(string kind) => kind == "fish" ? Fish : kind == "livestock" ? Herd :
            kind == "timber" ? Timber : kind == "medicine" ? Herbs : kind == "salt" ? Salt : 0;
        private static long Reserve(string kind) => kind == "ore" || kind == "salt" ? 0 : 1;

        internal static Record Profile() => new Record {
            Text = { ["basis"]="synthetic-regional-growth/1", ["feed_unit"]="head_second",
                ["age_unit"]="effective_second", ["salt"]="drying_works", ["ore"]="finite_deposit",
                ["water"]="prior_residual_habitat" },
            Numbers = { ["fish"]=Fish, ["livestock"]=Herd, ["timber"]=Timber, ["medicine"]=Herbs,
                ["salt"]=Salt, ["feed_days"]=FeedDays, ["hunger_per_loss"]=Hunger, ["breeding_reserve"]=1 }
        };

        // Optional opening ages and reduced mature stocks describe a prior
        // use history. A salt works starts without a batch of concentrated brine.
        internal static Record Open(RegionSpec site, Record legacy)
        {
            var r = new Record();
            foreach (string k in Kinds)
            {
                long capacity = site.N("ecology/" + k);
                long stock = legacy.N("standing/" + k, k == "salt" ? 0 : capacity);
                if (site.Numbers.TryGetValue("resource_open/" + k, out long supplied))
                {
                    if (legacy.Numbers.ContainsKey("standing/" + k) && stock != supplied)
                        throw new ArgumentException("Competing opening stocks at " + site.Id + "/" + k);
                    stock = supplied;
                }
                long age = site.N("resource_age/" + k);
                if (stock < 0 || stock > capacity || age < 0 ||
                    age != 0 && (age >= Duration(k) || stock == capacity || stock < Reserve(k)))
                    throw new ArgumentException("Invalid opening resource at " + site.Id + "/" + k);
                r.Numbers["capacity/" + k] = capacity;
                r.Numbers["opening/" + k] = r.Numbers["standing/" + k] = stock;
                if (age > 0) r.Numbers["age/" + k] = age;
            }
            long days = site.N("resource_feed_days", FeedDays);
            if (days < 0 || days > FeedDays) throw new ArgumentException("Invalid winter forage at " + site.Id);
            r.Numbers["feed_opening"] = r.Numbers["feed_remaining"] =
                checked(days * Day * site.N("ecology/livestock"));
            return r;
        }

        private static void Add(Record r, string key, long amount)
        {
            if (amount != 0) r.Numbers[key] = checked(r.N(key) + amount);
        }

        // Sub-second fractions of effective growth survive arbitrary reads.
        // Neither a full stand nor an empty breeding stock banks recovery.
        private static long Scale(Record r, string key, long amount, long bp)
        {
            long value = checked(amount * bp + r.N(key));
            if (value % Full != 0) r.Numbers[key] = value % Full;
            else r.Numbers.Remove(key);
            return value / Full;
        }

        private static void Grow(Record r, RegionSpec site, string kind, long seconds, long rate = Full)
        {
            string key = "standing/" + kind;
            long limit = site.N("ecology/" + kind);
            if (seconds <= 0 || r.N(key) < Reserve(kind) || r.N(key) >= limit) return;
            string age = "age/" + kind;
            Add(r, age, Scale(r, "fraction/" + kind, seconds, rate));
            long period = Duration(kind);
            if (r.N(age) < period) return;
            Add(r, key, 1);
            Add(r, "renewed/" + kind, 1);
            if (r.N(key) < limit) Add(r, age, -period);
            else
            {
                r.Numbers.Remove(age);
                r.Numbers.Remove("fraction/" + kind);
            }
        }

        // The pasture is the regional grazing class. One adult or growing
        // lot uses one head-second per second. Wet growing time can support
        // the current herd plus an equal allowance for winter storage.
        private static void Feed(Record r, RegionSpec site, int through, bool green, long fertility)
        {
            long cap = site.N("ecology/livestock"), herd = r.N("standing/livestock");
            if (cap == 0) return;
            bool calf = herd > 0 && herd < cap;
            long need = checked((herd + (calf ? 1 : 0)) * through);
            long opening = r.N("feed_remaining");
            long supply = green ? Scale(r, "feed_fraction", checked(cap * 2 * through), fertility) : 0;
            long grown = Math.Min(supply, checked(cap * FeedDays * Day - opening + need));
            long used = Math.Min(need, checked(opening + grown));
            Add(r, "feed_grown", grown);
            Add(r, "feed_used", used);
            r.Numbers["feed_remaining"] = opening + grown - used;
            r.Numbers["feed_gap"] = need - used;
            // Retain the fed prefix even when the trough runs dry later.
            // A surviving calf occupies one lot throughout this duty day.
            if (calf) Grow(r, site, "livestock", used / (herd + 1));
            if (used == need)
            {
                r.Numbers.Remove("hunger");
                return;
            }
            // Unfilled feed accumulates only during a continuous shortage.
            // Lost adults and abandoned young stock never enter SectorStock.
            Add(r, "hunger", need - used);
            if (through != Day) return; // Loss is assessed at the daily livestock count.
            long loss = Math.Min(r.N("standing/livestock"), r.N("hunger") / Hunger);
            if (loss == 0) return;
            Add(r, "standing/livestock", -loss);
            Add(r, "livestock_lost", loss);
            r.Numbers["hunger"] = r.N("standing/livestock") == 0 ? 0 : r.N("hunger") % Hunger;
            r.Numbers.Remove("age/livestock");
        }

        // Moisture and water level are habitat observations from the last
        // close, not withdrawals. Crop consumption is already outside both.
        // Decisions use opening stock only. Today's growth first becomes
        // available to a new shift tomorrow.
        internal static Record Advance(RegionSpec site, Record old, int day, int season, int through,
            long basin, long moisture, long fertility, long drying)
        {
            if (old.N("day") != day - 1 || through < 0 || through > Day || fertility < 0 || fertility > Full)
                throw new InvalidOperationException("Non-consecutive resource clock");
            var r = EnvironmentRules.CloneRecord(old);
            r.Numbers["day"] = day;
            r.Numbers["elapsed"] = checked((day - 1L) * Day + through);
            r.Numbers["season"] = season;
            r.Numbers["habitat_water"] = basin;
            r.Numbers["moisture"] = moisture;
            r.Numbers["fertility_bp"] = fertility;
            bool open = season >= 2 && season <= 11;
            bool wet = moisture > 0 && season >= 3 && season <= 10;
            bool fish = open && basin > 0 && season != 5 && season != 6;
            foreach (string k in Kinds)
            {
                long usable = Math.Max(0, old.N("standing/" + k) - Reserve(k));
                r.Numbers["offer/" + k] = k == "fish" && !fish ? 0 : usable;
            }
            if (open && basin > 0) Grow(r, site, "fish", through);
            if (wet)
            {
                Grow(r, site, "timber", through, fertility);
                Grow(r, site, "medicine", through, fertility);
            }
            Feed(r, site, through, wet, fertility);
            // Capacity denotes the number of prepared lots the works can
            // hold. Dry daylight concentrates one batch at a time. No mine
            // balance or fresh-water credit is created by salt manufacture.
            if (open) Grow(r, site, "salt", drying);
            return r;
        }

        internal static long Limit(Record row, string k) =>
            Math.Min(row.N("offer/" + k), Math.Max(0, row.N("standing/" + k) - Reserve(k)));

        internal static void Settle(Record row, Record mirror, IndustrySettlement work)
        {
            foreach (string k in Kinds)
            {
                work.SectorProduced.TryGetValue(k, out long n);
                long posted = mirror.N("standing/" + k, -1);
                if (n < 0 || n > Limit(row, k) || posted != row.N("standing/" + k) - n)
                    throw new InvalidOperationException("Unmatched extraction of " + k);
                // Adopt the one posted result. The mirror is never a second source.
                row.Numbers["standing/" + k] = posted;
                Add(row, "taken/" + k, n);
            }
        }

        internal static void Validate(RegionSpec site, Record row, int day)
        {
            bool bad = row.N("day") != day || row.N("elapsed") != day * Day || row.N("feed_remaining") < 0 ||
                row.N("feed_remaining") > checked(site.N("ecology/livestock") * FeedDays * Day) ||
                checked(row.N("feed_opening") + row.N("feed_grown")) != checked(row.N("feed_used") + row.N("feed_remaining"));
            foreach (string k in Kinds)
            {
                long stock = row.N("standing/" + k), age = row.N("age/" + k), grown = row.N("renewed/" + k);
                long taken = row.N("taken/" + k), lost = k == "livestock" ? row.N("livestock_lost") : 0;
                if (row.N("capacity/" + k) != site.N("ecology/" + k) || row.N("opening/" + k) < 0 ||
                    row.N("opening/" + k) > row.N("capacity/" + k) ||
                    stock < 0 || stock > site.N("ecology/" + k) || age < 0 || age != 0 && age >= Duration(k) ||
                    grown < 0 || taken < 0 || lost < 0 || k == "ore" && grown != 0 ||
                    checked(stock + taken + lost) != checked(row.N("opening/" + k) + grown)) bad = true;
            }
            if (bad) throw new InvalidDataException("Unbalanced regional resources at " + site.Id);
        }
    }
}
