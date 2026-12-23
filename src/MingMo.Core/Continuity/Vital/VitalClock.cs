using System;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // One synthetic full-day exposure per resident at the preceding closed cut.
    // Births, deaths and arrivals are posted at the end of this interval. A
    // settlement day is neither an observed birthday nor a time of death.
    internal static class VitalClock
    {
        internal const long Unit = 30L * 10000 * 10000;
        internal const string Prefix = "vital/";
        internal const string Event = "life_day/";
        internal static readonly string[] Totals = {
            "exposed", "eligible", "dependents", "births", "deaths", "matured",
            "clerical_deaths", "qualified_deaths", "dependent_deaths", "training_deaths",
            "ordinary_deaths", "incoming", "outgoing", "qualified_out", "training_out",
            "identity_out", "clerical_in", "clerical_out"
        };

        static void Need(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException(why);
        }

        static string Stamp(long n) => n.ToString(CultureInfo.InvariantCulture);

        static long Accumulate(Record today, Record prior, string kind, BigInteger amount)
        {
            string key = kind + "_remainder";
            long old = prior.N(key);
            Need(amount >= 0 && old >= 0 && old < Unit, "Invalid daily exposure carry");
            long count = EnvironmentRules.Quotient(amount + old, Unit, out long carry);
            today.Numbers[key] = carry;
            return count;
        }

        internal static Record Propose(int day, Record policy, Record old, Record household,
            Record previous, Account residents, Record family, bool soleFood)
        {
            long people = residents.People;
            long children = family.N("dependents");
            long adults = people - children;
            long unpaired = family.N("pending_adults");
            long units = family.N("household_units");
            Need(day == old.N("day") + 1 && day == previous.N("day") + 1 &&
                household.N("day") == day && household.N("opened_people") == people &&
                people == family.N("observed_people") && residents.Births == family.N("seen_births") &&
                residents.Deaths == family.N("seen_deaths") && residents.MigrationIn == family.N("seen_migration_in") &&
                residents.MigrationOut == family.N("seen_migration_out") &&
                children >= 0 && adults >= unpaired && unpaired >= 0 && units >= 0 && units <= people,
                "Daily vital exposure requires the same closed resident census");
            var row = new Record();
            var n = row.Numbers;
            n["day"] = day;
            n["exposed"] = people;
            n["dependents"] = children;
            n["qualified"] = family.N("qualified");
            n["clerical"] = family.N("clerical_qualified");
            n["next_maturity"] = previous.N("next_maturity");
            row.Text["basis"] = "synthetic_household_pairs_daily_exposure";
            // There are no spouse, sex or pregnancy observations in this
            // opening. Count only potential co-resident adult pairs, bounded
            // by existing households. No named parent or prior birth is inferred.
            // Synthetic recovery: one local pair slot per recent live birth
            // stays unavailable for 30 days. This is a regional constraint,
            // not a transferable medical history or household identifier.
            long resting = 0;
            string expired = "rest/" + Stamp(day - 31);
            foreach (var p in previous.Numbers.Where(p => p.Key.StartsWith("rest/", StringComparison.Ordinal)))
                if (p.Key != expired)
                {
                    n.Add(p.Key, p.Value);
                    resting = checked(resting + p.Value);
                }
            n["resting"] = resting;
            long pairs = Math.Min(units, (adults - unpaired) / 2);
            long eligible = n["eligible"] = 2 * Math.Max(0, pairs - resting);

            // The previous closed meal and the accumulated household burden
            // overlap. Never add them or read today's uncommitted ration.
            long need = old.N("need"), eaten = old.N("eaten");
            long load = household.N("house_health_load", -1);
            Need(need >= eaten && eaten >= 0 && load >= 0 && load <= 10000, "Missing daily nutrition exposure");
            long entrants = checked(previous.N("births") + previous.N("incoming"));
            long affected = Math.Max(0, people - entrants);
            long away = old.N("ration_away"), due = old.N("ration_away_need");
            long exposed = Math.Max(1,old.N("opened_people"));
            BigInteger homeUnit = Math.Max(1,need), packUnit = Math.Max(1,due);
            BigInteger missed = (exposed-away)*(BigInteger)(need-eaten)*packUnit +
                away*(BigInteger)(due-old.N("ration_away_served"))*homeUnit;
            long gap = (long)(missed*10000*affected / (homeUnit*packUnit*exposed*Math.Max(1,people)));
            long risk = n["risk_bp"] = Math.Max(gap, load);
            n["ration_day"] = day - 1;
            n["births"] = Accumulate(row, previous, "birth",
                (BigInteger)eligible * policy.N("birth_rate_bp") * (10000 - risk));
            // Synthetic duration sensitivity, not a historical mortality
            // estimate. The first ten ration-days use the policy as supplied.
            // Beyond that, scale its hunger term by 1 + excess_days². Use the
            // very same outstanding debt during recovery. A zero-rate control
            // remains zero and a day can at most exhaust the exposed people.
            long debt = n["debt_milli"] = household.N("house_debt_milli", load);
            Need(debt >= load && debt <= 30000, "Invalid unresolved ration exposure");
            Need(!soleFood || household.Numbers.ContainsKey("house_debt_milli"), "Missing long nutrition record");
            n["sole_food"] = soleFood ? 1 : 0;
            long excess = soleFood ? Math.Max(0, debt - 10000) : 0;
            long hunger = policy.N("hunger_death_rate_bp") * risk;
            long baseRate = policy.N("base_death_rate_bp") * 10000;
            long effective = n["death_rate_units"] = Math.Min(Unit,
                checked(baseRate + hunger + hunger * excess * excess / 1000000));
            n["deaths"] = Accumulate(row, previous, "death", (BigInteger)people * effective);
            Need(n["births"] <= eligible / 2 && n["deaths"] <= people, "Vital event exceeds exposed cohort");
            if (n["births"] > 0) n["rest/" + Stamp(day)] = n["births"];
            bool first = day % 30 == 1;
            n["opening_people"] = first ? people : previous.N("opening_people");
            foreach (string kind in new[] { "birth", "death" })
            {
                string opening = "month_initial_" + kind + "_remainder";
                n[opening] = first ? previous.N(kind + "_remainder") : previous.N(opening);
            }
            n["month_days"] = (first ? 0 : previous.N("month_days")) + 1;
            foreach (string key in Totals) n["month_" + key] = first ? 0 : previous.N("month_" + key);
            return row;
        }

        internal static void RecordDay(DomainState frame, string id, Record row)
        {
            foreach (string key in Totals)
                row.Numbers["month_" + key] = checked(row.N("month_" + key) + row.N(key));
            if (row.N("births") + row.N("deaths") + row.N("matured") == 0) return;
            var receipt = frame.Row(Event + id + "/" + Stamp(row.N("day")));
            receipt.Text["region"] = id;
            foreach (string key in new[] { "day", "exposed", "eligible", "risk_bp", "debt_milli", "death_rate_units", "births", "deaths", "matured",
                "dependent_deaths", "training_deaths", "ordinary_deaths", "qualified_deaths", "clerical_deaths" })
                receipt.Numbers[key] = row.N(key);
        }

        internal static void Reconcile(Record row, Account account, int day)
        {
            long births = row.N("month_births"), deaths = row.N("month_deaths");
            Need(row.N("day") == day && row.N("month_days") == (day - 1) % 30 + 1 &&
                row.N("birth_remainder", -1) >= 0 && row.N("birth_remainder") < Unit &&
                row.N("death_remainder", -1) >= 0 && row.N("death_remainder") < Unit &&
                row.N("month_exposed") >= row.N("month_eligible") && row.N("month_eligible") >= 0 &&
                deaths == checked(row.N("month_ordinary_deaths") + row.N("month_dependent_deaths") +
                    row.N("month_training_deaths") + row.N("month_qualified_deaths")) &&
                row.N("month_clerical_deaths") <= row.N("month_qualified_deaths") &&
                (BigInteger)row.N("opening_people") + births - deaths + row.N("month_incoming") -
                    row.N("month_outgoing") == account.People && births <= account.Births && deaths <= account.Deaths,
                "Daily census does not balance");
        }
    }
}
