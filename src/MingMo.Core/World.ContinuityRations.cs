using System;
using System.Collections.Generic;
using System.Numerics;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A household choice, not a new asset. Grain not drawn remains
        // subject to the existing regional custody and sale rules.
        public const string RationPacing = "v5/grain/pacing";
        private long deferLimit;
        private static readonly string[] PaceFields = {
            "pace_until","pace_forecast","pace_gap","pace_eligible","pace_rate_bp","pace_prior",
            "pace_carry","paced_grain","paced_total","pace_stock","pace_source_day"
        };

        private void OpenRationPacing()
        {
            if (!options.Parameters.TryGetValue(RationPacing, out var row)) return;
            if (row == null || row.Text.Count != 0 || row.Refs.Count != 0 || row.Numbers.Count != 1 ||
                (deferLimit = row.N("max_defer_bp",-1)) < 0 || deferLimit > 10000 ||
                deferLimit != 0 && !seasonalProvision)
                throw new ArgumentException("Ration pacing requires a crop horizon and max_defer_bp in 0..10000.");
        }

        // At the instant the meal is planned, only today's privately covered
        // portion, stores in hand and the crop calendar are known. An expected
        // harvest, an offer or a shipment cannot feed anybody here.
        private long DrawStaple(Account a, RationPosting meal, int day, long need, long carry,
            long ordinary, long available)
        {
            long ceiling=HouseholdCeiling(a.Id,day);
            var forecast = UntilHarvest(a.Id, a.People, day, carry, available, true);
            long demand = checked(forecast.need + ordinary);
            long gap = Math.Max(0,demand - available);
            bool protect = gap > 0 && forecast.cut > day && a.N(AidStock) == 0 &&
                a.N(GardenClock.Stock) == 0 && available > 0 && available >= ordinary;
            // Round cumulative fractions of a grain unit, never debt in grain.
            // Stop at the last meal, when supply recovers or relief takes over.
            long rate = protect ? Math.Min(ceiling,(long)((BigInteger)gap*10000/demand)) : 0;
            long prior = rate > 0 && a.N("pace_until") == forecast.cut ? a.N("pace_carry") : 0;
            if (prior < 0 || prior >= 10000) throw new InvalidOperationException("Invalid ration fraction.");
            long amount = (long)BigInteger.DivRem((BigInteger)ordinary*rate + prior,10000,out var remainder);
            long eligible = Math.Min(ordinary,available);
            long kept = Math.Min(amount,Math.Max(0,need-1)); // never cause an empty meal
            var q=meal.Quantities;
            q["pace_source_day"]=day-1;
            q["pace_until"]=forecast.cut;
            q["pace_stock"]=available;
            q["pace_forecast"]=demand;
            q["pace_gap"]=gap;
            q["pace_eligible"]=eligible;
            q["pace_rate_bp"]=rate;
            q["pace_prior"]=prior;
            q["pace_carry"]=(long)remainder;
            q["paced_grain"]=kept;
            q["paced_total"]=checked(a.N("paced_total")+kept);
            return eligible-kept;
        }

        private static void DescribePacing(IDictionary<string,long> source,Record target)
        {
            if(!source.ContainsKey("paced_grain"))return;
            foreach(string name in PaceFields)target.Numbers[name]=source[name];
        }
    }
}
