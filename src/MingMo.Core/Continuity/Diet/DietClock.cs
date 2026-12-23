using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // These are ages of physical SectorStock, never additional food. Each
    // synthetic district lot yields one ration-equivalent per unit. Fresh
    // supplies last three local days (two in warm months), one application
    // of salt and a completed shift protect a unit for one accounting period.
    internal static class DietClock
    {
        internal const string Prefix = "diet/", Meal = "v5/diet/";
        internal const string Fresh = "fresh/", Salted = "salted/", Meat = "meat/";
        private static readonly string[] Kinds = { Fresh, Salted, Meat };

        internal static void Land(Record row, string kind, int day, long units)
        {
            if (units > 0) row.Numbers.Add(kind+day.ToString("D10",CultureInfo.InvariantCulture),units);
        }

        private static IEnumerable<KeyValuePair<string,long>> Lots(Record row,string kind) =>
            row.Numbers.Where(p => p.Key.StartsWith(kind,StringComparison.Ordinal));

        internal static long Quantity(Record row,string kind) => Lots(row,kind).Sum(p => p.Value);

        private static int Origin(string key) =>
            int.Parse(key.Substring(key.IndexOf('/')+1),CultureInfo.InvariantCulture);

        private static bool LastDay(string key,int day,int life) =>
            day-Origin(key) >= (key.StartsWith(Salted,StringComparison.Ordinal) ? ProductionClock.Period : life);

        // The next meal is after tonight's discard. Today's unfinished
        // preservation work and tomorrow's possible landings are not supply.
        internal static long KeptOvernight(Record row,int day,int life) =>
            Kinds.SelectMany(kind => Lots(row,kind)).Where(p => !LastDay(p.Key,day,life)).Sum(p => p.Value);

        internal static int Life(Opening opening,int day)
        {
            int? month = HistoricalCalendar.Read(opening,(day-1L)*World.SecondsPerDay).Gregorian?.Month;
            return month >= 5 && month <= 8 ? 2 : 3;
        }

        // Eat the most perishable portions first. Keep preserved food until
        // staple stores run short, or until its final usable meal.
        internal static long Serve(Record old,int day,long need,long staple,SortedDictionary<string,long> q)
        {
            long meat = Math.Min(need,Quantity(old,Meat));
            long fresh = Math.Min(need-meat,Quantity(old,Fresh));
            long gap = need-meat-fresh;
            long urgent = Lots(old,Salted).Where(p => LastDay(p.Key,day,0)).Sum(p => p.Value);
            long salted = Math.Min(Quantity(old,Salted),Math.Min(gap,Math.Max(urgent,gap-staple)));
            q[Meal+"fresh"] = fresh;
            q[Meal+"salted"] = salted;
            q[Meal+"meat"] = meat;
            return fresh+salted+meat;
        }

        private static void Use(Record row,string kind,long quantity)
        {
            if (quantity == 0) return;
            foreach (var pair in Lots(row,kind).ToArray())
            {
                long used = Math.Min(quantity,pair.Value);
                if (used == pair.Value) row.Numbers.Remove(pair.Key);
                else row.Numbers[pair.Key] = pair.Value-used;
                quantity -= used;
                if (quantity == 0) return;
            }
            throw new InvalidOperationException("Meal exceeded landed food");
        }

        internal static Record AfterMeal(Record old,SortedDictionary<string,long> q)
        {
            var row = new Record();
            foreach (string kind in Kinds)
            {
                foreach (var p in Lots(old,kind)) row.Numbers.Add(p.Key,p.Value);
                Use(row,kind,q[Meal+kind.TrimEnd('/')]);
            }
            var n = row.Numbers;
            n["fresh_eaten"] = q[Meal+"fresh"];
            n["salted_eaten"] = q[Meal+"salted"];
            n["fish_eaten"] = checked(n["fresh_eaten"]+n["salted_eaten"]);
            n["livestock_eaten"] = q[Meal+"meat"];
            n["food_eaten"] = checked(n["fish_eaten"]+n["livestock_eaten"]);
            return row;
        }

        // One worker and one real unit per operation. The roster is fixed
        // before interruption is measured. No issue until the 17:00 check.
        internal static void Work(Record row,Record prior,int day,string task,long seconds,long shift)
        {
            bool cure = task == "cure";
            string material = cure ? Lots(row,Fresh).First().Key : "livestock";
            row.Text[task+"_input"] = material;
            long carried = prior.S(task+"_input") == material && prior.S("authority") == row.S("authority") &&
                prior.N("controller_since") == row.N("controller_since") ? prior.N(task+"_carry") : 0;
            long done = Math.Min(shift-carried,seconds);
            row.Numbers[task+"_opening"] = carried;
            row.Numbers[task+"_worked"] = done;
            row.Numbers[task+"_carry"] = carried+done < shift ? carried+done : 0;
            if (carried+done != shift) return;
            if (cure)
            {
                Use(row,Fresh,1);
                Land(row,Salted,day,1);
                row.Numbers["salt_used"] = 1;
            }
            else
            {
                Land(row,Meat,day,1);
                row.Numbers["dressed"] = 1;
            }
        }

        internal static void Expire(Record row,int day,int life)
        {
            foreach (string kind in Kinds)
            {
                long lost = 0;
                foreach (var p in Lots(row,kind).Where(p => LastDay(p.Key,day,life)).ToArray())
                {
                    if (row.S("cure_input") == p.Key) row.Numbers["cure_carry"] = 0;
                    row.Numbers.Remove(p.Key);
                    lost = checked(lost+p.Value);
                }
                row.Numbers[kind.TrimEnd('/')+"_lost"] = lost;
            }
            row.Numbers["fish_lost"] = checked(row.N("fresh_lost")+row.N("salted_lost"));
            row.Numbers["livestock_lost"] = row.N("meat_lost");
        }

        // The closed ledger uses landing day keys. During an open day
        // expose only lots left after the handovers that have actually run.
        internal static void DescribeLots(Record prior, Record view, int day)
        {
            if (prior != view)
            {
                foreach (string kind in Kinds)
                    foreach (var p in Lots(prior,kind)) view.Numbers.Add(p.Key,p.Value);
                Use(view,Fresh,view.N("fresh_eaten")+view.N("salt_used"));
                Use(view,Salted,view.N("salted_eaten"));
                Use(view,Meat,view.N("livestock_eaten"));
                Land(view,Salted,day,view.N("salt_used"));
                Land(view,Meat,day,view.N("dressed"));
            }
            foreach (string kind in Kinds)
            {
                string oldest = Lots(view,kind).FirstOrDefault().Key;
                if (oldest != null) view.Numbers["oldest_"+kind.TrimEnd('/')+"_day"] = Origin(oldest);
            }
        }

        internal static void CheckLots(Record row,int day)
        {
            foreach (string kind in Kinds)
                foreach (var p in Lots(row,kind))
                    if (p.Value <= 0 || Origin(p.Key) > day || Origin(p.Key) < 0 ||
                        LastDay(p.Key,day,checked((int)row.N("life",3))))
                        throw new InvalidOperationException("Invalid kitchen lot or age");
        }
    }
}
