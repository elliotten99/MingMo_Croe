using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // Anonymous strata of the existing resident census. These are exposure
    // histories, not mouths, inventories, or allocations to named households.
    internal sealed class NutritionCohorts
    {
        internal const long Day = 1000, Month = 30 * Day;
        private const string Prefix = "nutrition/";
        private readonly SortedDictionary<string,long> groups = new SortedDictionary<string,long>(StringComparer.Ordinal);

        // Child, adult, or adult with one shift's fresh support. The suffix
        // is an outstanding burden in milli-days. Equal histories coalesce.
        private static bool Adult(string key) => key[0] != 'c';
        private static long Load(string key) => long.Parse(key.Substring(1), CultureInfo.InvariantCulture);
        private static string Tag(char kind,long load) => kind + load.ToString("D5",CultureInfo.InvariantCulture);

        public long People => groups.Values.Sum();
        public long Adults => groups.Where(p => Adult(p.Key)).Sum(p => p.Value);
        public long Debt => groups.Sum(p => checked(p.Value * Load(p.Key)));
        public long Mean => Debt / Math.Max(1, People);

        private void Add(string key,long amount)
        {
            if (amount == 0) return;
            if (amount < 0 || Load(key) < 0 || Load(key) > Month ||
                (key[0] != 'c' && key[0] != 'a' && key[0] != 'f'))
                throw new ArgumentException("Invalid nutrition stratum");
            groups.TryGetValue(key, out long known);
            groups[key] = checked(known + amount);
        }

        public static NutritionCohorts Opening(long people,long adults,long load)
        {
            var book = new NutritionCohorts();
            book.Add(Tag('a',load),adults);
            book.Add(Tag('c',load),people - adults);
            return book;
        }

        public static NutritionCohorts Read(Record row)
        {
            var book = new NutritionCohorts();
            foreach (var p in row.Numbers)
                if (p.Key.StartsWith(Prefix,StringComparison.Ordinal))
                    book.Add(p.Key.Substring(Prefix.Length),p.Value);
            if (book.People != row.N("nutrition_people") || book.Adults != row.N("nutrition_adults") ||
                book.Debt != row.N("nutrition_debt_total"))
                throw new InvalidOperationException("Incomplete nutrition history");
            return book;
        }

        public void Write(Record row)
        {
            foreach (var key in row.Numbers.Keys.Where(k => k.StartsWith(Prefix,StringComparison.Ordinal)).ToArray())
                row.Numbers.Remove(key);
            foreach (var p in groups) row.Numbers.Add(Prefix + p.Key,p.Value);
            row.Numbers["nutrition_people"] = People;
            row.Numbers["nutrition_adults"] = Adults;
            row.Numbers["nutrition_debt_total"] = Debt;
        }

        // Proportionally select whole residents; rotate exact ties. A partial
        // ration is never rounded up into a fully supported adult.
        private NutritionCohorts Take(long count,int day,bool? adults = null)
        {
            var part = new NutritionCohorts();
            if (count == 0) return part;
            var eligible = groups.Where(p => adults == null || Adult(p.Key) == adults)
                .ToDictionary(p => p.Key,p => p.Value,StringComparer.Ordinal);
            if (count < 0 || count > eligible.Values.Sum())
                throw new InvalidOperationException("Nutrition withdrawal exceeds the census");
            foreach (var p in Economy.Apportion(eligible,count,day))
            {
                if (p.Value == 0) continue;
                part.Add(p.Key,p.Value);
                groups[p.Key] -= p.Value;
                if (groups[p.Key] == 0) groups.Remove(p.Key);
            }
            return part;
        }

        private void Include(NutritionCohorts source, Func<string,string> tag)
        {
            foreach (var p in source.groups) Add(tag(p.Key),p.Value);
        }

        // Daily nutrition uses only actual, already issued staple equivalents.
        // The same missed meal and recovery rates apply within each group.
        // Reserve slow recovery only for adults with an unserved care need.
        public NutritionCohorts Issue(long need,long eaten,long waiting,int day,Record audit,bool unknown = false)
        {
            if (need < 0 || eaten < 0 || eaten > need || waiting < 0)
                throw new ArgumentException("Invalid nutrition exposure");
            var result = new NutritionCohorts();
            long count = People, adults = Adults;
            long units = (long)BigInteger.DivRem((BigInteger)count * eaten,Math.Max(1,need),out var fraction);
            long guaranteed = Math.Max(0,units - (count - adults));
            long maximum = Math.Min(adults,units + (fraction == 0 ? 0 : 1));
            var n = audit.Numbers;
            n["nutrition_covered"] = units;
            n["nutrition_fraction"] = (long)fraction;
            n["nutrition_fed_min"] = guaranteed;
            n["nutrition_fed_max"] = maximum;
            if (need == 0)
            {
                result.Include(this,k => Tag(Adult(k) ? 'a' : 'c',Load(k)));
                return result;
            }

            // Select the actually covered portions before applying the
            // nonlinear response. Do not run Fit on a district-wide average.
            var fed = Take(units,day);
            long adultsFed = n["nutrition_fed_adults"] = fed.Adults;
            long slow = (long)((BigInteger)adultsFed * Math.Min(waiting,adults) / Math.Max(1,adults));
            var held = fed.Take(slow,day,true);
            var support = fed.Take(Math.Min(guaranteed,adultsFed - slow),day,true);
            long Recover(long debt,long relief) => Math.Max(0,debt - relief);
            long Miss(long debt) => unknown ? debt : Math.Min(Month,debt + Day);
            result.Include(held,k => Tag('a',Recover(Load(k),250)));
            result.Include(support,k => Tag('f',Recover(Load(k),500)));
            result.Include(fed,k => Tag(Adult(k) ? 'a' : 'c',Recover(Load(k),500)));
            if (fraction > 0)
            {
                var part = Take(1,day);
                result.Include(part,k => {
                    long debt = Load(k);
                    long recovered = Recover(debt,Adult(k) && waiting > 0 ? 250 : 500);
                    long next = (long)((fraction * recovered + (need - fraction) * Miss(debt)) / need);
                    return Tag(Adult(k) ? 'a' : 'c',next);
                });
            }
            result.Include(this,k => Tag(Adult(k) ? 'a' : 'c',Miss(Load(k))));
            if (result.People != count || result.Adults != adults || adultsFed < guaranteed || adultsFed > maximum)
                throw new InvalidOperationException("Nutrition issue changed the resident census");
            return result;
        }

        // These are two disjoint parts of the opening census. The home
        // issue and the pack use different denominators. Combine histories
        // and bounds only after the independent nonlinear responses.
        internal NutritionCohorts IssueResidents(Record local,int day,Record trip)
        {
            long away = local.N("ration_away");
            if ((trip == null) != (away == 0) || (away > 0 && trip.N("hands") != away))
                throw new InvalidOperationException("Missing crew nutrition history");
            NutritionCohorts travelling = null;
            if (away > 0)
            {
                // The trip records a subset of the single resident ledger.
                // Only its first meal selects a group. Thereafter subtract
                // those exact strata before issuing anything at home.
                if (!trip.Numbers.ContainsKey("nutrition_people"))
                    travelling = Take(away,day,true);
                else
                {
                    travelling = Read(trip);
                    if (travelling.Adults != away || travelling.People != away)
                        throw new InvalidOperationException("Crew census changed en route");
                    foreach (var p in travelling.groups)
                    {
                        if (!groups.TryGetValue(p.Key,out long count) || count < p.Value)
                            throw new InvalidOperationException("Missing resident exposure for traveller");
                        if (count == p.Value) groups.Remove(p.Key);
                        else groups[p.Key] = count - p.Value;
                    }
                }
            }
            var home = Issue(local.N("need"),local.N("eaten"),local.N("treatment_unserved"),day,local);
            if (travelling == null) return home;
            var receipt = new Record();
            var party = travelling.Issue(local.N("ration_away_need"),local.N("ration_away_served"),0,day,receipt);
            local.Numbers["nutrition_away_covered"] = receipt.N("nutrition_covered");
            local.Numbers["nutrition_away_fraction"] = receipt.N("nutrition_fraction");
            foreach (string key in new[]{"nutrition_fed_min","nutrition_fed_max","nutrition_fed_adults"})
                local.Numbers[key] = checked(local.N(key)+receipt.N(key));
            // Keep this subset out of local deaths and migration selection
            // until World reconciles the same census later in this close.
            party.Write(trip);
            return home;
        }

        // A private lot can feed only its actual adult owner. The ordinary
        // group receives only the common ration. No unobserved meal may
        // erase an earlier deficit. Missing supply is adverse only in the
        // explicitly labelled sole-food sensitivity run.
        internal NutritionCohorts Travel(long need, long taken, long privatePeople, long pending, long waiting,
            int day, bool empty, bool sole, Record receipt)
        {
            long people = People, adults = Adults;
            var privatePart = Take(privatePeople, day, true);
            var unissued = Take(pending, day, true);
            var owners = privatePart.Issue(privatePeople, privatePeople, Math.Min(privatePeople, waiting),
                day, new Record());
            if (need == 0 && empty && sole && People > 0)
            {
                // No whole unit fell due, but an empty bag under the sole
                // food assumption implies an unsupported day. No stock post.
                need = 1;
                receipt.Numbers["passage_empty_day"] = 1;
            }
            var rest = Issue(need, taken, Math.Max(0, waiting - privatePeople), day, new Record(), !sole);
            rest.Arrive(owners);
            rest.Include(unissued, k => Tag('a', Load(k)));
            if (rest.People != people || rest.Adults != adults)
                throw new InvalidOperationException("Passage changed the age margin");
            return rest;
        }

        public (long Light,long Full) Fit()
        {
            long Span(long debt,int intensity) => Math.Max(0,Month - Day - intensity * Math.Max(0,debt - Day));
            BigInteger light = 0, full = 0;
            foreach (var p in groups.Where(x => Adult(x.Key)))
            {
                long load = Load(p.Key);
                light += (BigInteger)p.Value * Span(load,1);
                full += (BigInteger)p.Value * Span(load,p.Key[0] == 'f' ? 1 : 2);
            }
            return ((long)(light / (Month - Day)),(long)(full / (Month - Day)));
        }

        public void Census(Record vital,int day)
        {
            long children = vital.N("dependent_deaths");
            long lost = Take(children,day,false).Debt + Take(vital.N("deaths") - children,day,true).Debt;
            vital.Numbers["nutrition_debt_removed"] = lost;
            // Newborns cannot be among the day's maturing dependents.
            Mature(vital.N("matured"),day);
            Add(Tag('c',0),vital.N("births"));
        }

        public NutritionCohorts Depart(long count,long children,int day)
        {
            var travel = new NutritionCohorts();
            travel.Include(Take(children,day,false),k => k);
            travel.Include(Take(count - children,day,true),k => Tag('a',Load(k)));
            return travel;
        }

        public void Mature(long count,int day) =>
            Include(Take(count,day,false),k => Tag('a',Load(k)));

        public void Arrive(NutritionCohorts travel) => Include(travel,k => k);

        // The daily census owns the age margin, including any conservative
        // reclassification of untagged exits.
        public void Reconcile(long people,long adults,int day)
        {
            if (people != People || adults < 0 || adults > people)
                throw new InvalidOperationException("Nutrition and residence disagree");
            long plus = adults - Adults;
            if (plus > 0) Mature(plus,day);
            if (plus < 0) Include(Take(-plus,day,true),k => Tag('c',Load(k)));
        }
    }
}
