using System;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // Synthetic scale. An issued cloth unit is already a bundle of household
    // wraps/bedding, usable without a tailoring or repair operation. It covers
    // the same 160 residents as the textile quota, for 180 mild uses apiece.
    // Cold windows require two layers of service per user. No grade premium.
    internal static class WearClock
    {
        internal const string Prefix = "wear/", Lot = Prefix+"lot/", Need = "wear_need";
        internal const int Places = 160, Life = 180;
        private const string Balance = "life/";
        private const int Period = ProductionClock.Period;

        internal static bool Enabled(WorldOptions options)
        {
            if (!options.Parameters.TryGetValue("v5/wear",out var p)) return false;
            if (p == null || p.Text.Count != 0 || p.Refs.Count != 0 || p.Numbers.Count != 1 ||
                p.N("enabled",-1) < 0 || p.N("enabled") > 1)
                throw new ArgumentException("Expected v5/wear with enabled = 0 or 1.");
            return p.N("enabled") == 1;
        }

        internal static Record Open(long people) => new Record
        {
            Text = {["basis"]="synthetic-household-wraps/1",["custody"]="regional_household_pool"},
            Numbers = {["day"]=0,["remaining"]=0,["places_per_unit"]=Places,["life_per_place"]=Life,
                ["next_need"]=TradeRules.Need(people,Places)}
        };

        private static int Rate(int season) => season <= 2 || season >= 11 ? 2 : 1;
        private static string Bin(int life) => Balance+life.ToString("D3",CultureInfo.InvariantCulture);
        private static int LifeLeft(string key) =>
            int.Parse(key.Substring(Balance.Length),CultureInfo.InvariantCulture);

        internal static Record Issue(string id, string grade, int day, long units, string basis)
        {
            long places = checked(units*Places);
            return new Record
            {
                Text = {["region"]=id,["grade"]=grade,["batch"]=basis},
                Numbers = {["issue_day"]=day,["units"]=units,[Bin(Life)]=places,
                    ["remaining"]=checked(places*Life)}
            };
        }

        // Use the most worn places within each lot first. A place serves
        // at most one resident per day. The final half-day in a cold window
        // contributes one credit only, with the other recorded as a gap.
        internal static void Use(int day, long people, int season, Record book, Record[] lots)
        {
            if (book.N("day") != day-1 || people < 0)
                throw new InvalidOperationException("Missing clothing close.");
            int rate = Rate(season);
            long left = people, used = 0, retired = 0;
            foreach (var lot in lots)
            {
                if (lot.N("issue_day") >= day) throw new InvalidOperationException("Premature household issue.");
                long debit = 0;
                foreach (var part in lot.Numbers.Where(p=>p.Key.StartsWith(Balance,StringComparison.Ordinal)).ToArray())
                {
                    if (left == 0) break;
                    int life = LifeLeft(part.Key);
                    long count = Math.Min(left,part.Value);
                    if (count == part.Value) lot.Numbers.Remove(part.Key);
                    else lot.Numbers[part.Key] -= count;
                    if (life > rate)
                    {
                        string key = Bin(life-rate);
                        lot.Numbers[key] = checked(lot.N(key)+count);
                    }
                    else retired = checked(retired+count);
                    left -= count;
                    debit = checked(debit+count*Math.Min(life,rate));
                }
                lot.Numbers["used"] = debit;
                lot.Numbers["remaining"] -= debit;
                if (debit > 0) lot.Numbers["last_use_day"] = day;
                used = checked(used+debit);
            }
            var n = book.Numbers;
            n["day"] = day;
            n["people"] = people;
            n["season"] = season;
            n["rate"] = rate;
            n["users"] = people-left;
            n["used"] = used;
            n["gap"] = checked(people*rate-used);
            n["total_gap"] = checked(book.N("total_gap")+n["gap"]);
            n["retired"] = retired;
            n["total_retired"] = checked(book.N("total_retired")+retired);
            n["total_used"] = checked(book.N("total_used")+used);
            n["opening"] = book.N("remaining");
            n["requested"] = book.N("next_need");
            n["issued"] = 0;
        }

        // Tomorrow's estimate reserves one durable place per resident through
        // the next issue interval. Count a short-lived place for actual service
        // today, but don't bet on it lasting through the whole interval. Only
        // the known seasonal calendar and closed stock enter this forecast.
        internal static void Close(Opening opening, int day, long residents, Record book, Record[] lots)
        {
            int month = day/Period+1;
            long horizon = (Period-day%Period)*Rate(SeasonalWindow.At(opening,month).Season)
                + Period*Rate(SeasonalWindow.At(opening,month+1).Season);
            long remaining = 0, places = 0, durable = 0;
            foreach (var lot in lots)
            {
                long value = 0;
                foreach (var part in lot.Numbers)
                {
                    if (!part.Key.StartsWith(Balance,StringComparison.Ordinal)) continue;
                    int life = LifeLeft(part.Key);
                    if (life <= 0 || life > Life || part.Value <= 0)
                        throw new InvalidOperationException("Invalid household service.");
                    places = checked(places+part.Value);
                    value = checked(value+part.Value*life);
                    if (life >= horizon) durable = checked(durable+part.Value);
                }
                if (value != lot.N("remaining")) throw new InvalidOperationException("Mismatched clothing lot.");
                remaining = checked(remaining+value);
            }
            long issued = book.N("issued"), total = checked(book.N("total_issued")+issued);
            if (remaining != checked(book.N("opening")-book.N("used")+issued*Places*Life) ||
                remaining != checked(total*Places*Life-book.N("total_used")) ||
                places != checked(total*Places-book.N("total_retired")))
                throw new InvalidOperationException("Clothing service does not reconcile.");
            var n = book.Numbers;
            n["remaining"] = remaining;
            n["places"] = places;
            n["total_issued"] = total;
            n["horizon_cost"] = horizon;
            n["residents"] = residents;
            n["durable"] = durable;
            n["next_need"] = TradeRules.Need(Math.Max(0,residents-durable),Places);
        }
    }
}
