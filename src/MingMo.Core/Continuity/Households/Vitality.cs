using System;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // A synthetic exposure model, not a mortality rule or another food account.
    // One missed ration day adds 1000 milli-days. Keep the old ten-day pressure
    // signal for choices but retain a full month's burden for physical recovery.
    internal static class Vitality
    {
        private const long Day = NutritionCohorts.Day;

        internal static long Assess(Record previous, Account residents, long adults, long waiting, Record today)
        {
            long need = previous.N("need"), eaten = previous.N("eaten");
            long recorded = previous.N("house_debt_milli");
            long burden = Math.Max(recorded, previous.N("house_health_load"));
            if (need < 0 || eaten < 0 || eaten > need || burden < 0 || burden > NutritionCohorts.Month ||
                adults < 0 || adults > residents.People)
                throw new ArgumentException("Invalid previous nutrition exposure.");

            // World has already applied the prior issue, deaths, maturation and
            // physical transfers at P2. A standalone HouseholdClock history
            // without a settlement can also be projected from its prior cut.
            bool detailed = previous.Numbers.ContainsKey("nutrition_people") &&
                previous.N("nutrition_people") == residents.People && burden == recorded;
            var book = detailed ? NutritionCohorts.Read(previous)
                : NutritionCohorts.Opening(residents.People,adults,burden);
            var audit = previous;
            if (!detailed || previous.N("nutrition_posted") == 0)
            {
                audit = new Record();
                book = book.Issue(need,eaten,waiting,checked((int)previous.N("day")),audit);
            }
            book.Reconcile(residents.People,adults,checked((int)previous.N("day")));
            book.Write(today);
            long added = checked(residents.MigrationIn - previous.N("house_seen_arrivals") +
                residents.Births - previous.N("house_seen_births"));
            long staying = Math.Max(0,residents.People - added);
            long Streak(string key,bool ended) => staying == 0 || ended ? 0 :
                checked(previous.N(key) + (need > 0 ? 1 : 0));
            var n = today.Numbers;
            n["house_short_streak"] = Streak("house_short_streak",need > 0 && eaten == need);
            n["house_no_food_streak"] = Streak("house_no_food_streak",eaten > 0);
            n["house_debt_milli"] = book.Mean;
            n["house_adult_fed_min"] = Math.Min(adults,audit.N("nutrition_present_min",audit.N("nutrition_fed_min")));
            n["house_adult_fed_max"] = Math.Min(adults,audit.N("nutrition_present_max",audit.N("nutrition_fed_max")));
            var fit = book.Fit();
            n["house_light_fit"] = fit.Light;
            n["house_full_fit"] = fit.Full;
            return Math.Min(n["house_debt_milli"],10000);
        }

        // The current debit belongs to the closing window only. It will first
        // affect choices at tomorrow's read cut. Zero-need days do not heal.
        internal static void Accumulate(Record row, Action<string, long> count)
        {
            long need = row.N("need"), gap = need - row.N("eaten");
            long away = row.N("ration_away"), due = row.N("ration_away_need"), taken = row.N("ration_away_served");
            if (away < 0 || away > row.N("opened_people") || taken < 0 || taken > due)
                throw new InvalidOperationException("Invalid traveller exposure");
            count("house_unfed_milli_days", checked((long)(
                (BigInteger)(row.N("opened_people")-away) * Day * gap / Math.Max(1,need) +
                (BigInteger)away * Day * (due-taken) / Math.Max(1,due))));
            count("house_missed_days", need > 0 && gap == need ? 1 : 0);
            count("house_light_days", row.N("house_light_fit"));
            count("house_full_days", row.N("house_full_fit"));
        }
    }
}
