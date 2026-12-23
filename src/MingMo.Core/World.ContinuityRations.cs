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
        private const string MonthDeferred = "daily_household_month_deferred";

        // Eating less always counts against nutrition. Only the part actually
        // set aside at the meal can be distinguished from a supply failure.
        private static void RecordMealCauses(MonthInput input, DomainPlan natural)
        {
            foreach(var fact in natural.Facts)
            {
                if(fact.Topic!="region_environment_settled") continue;
                var account=input.Accounts[fact.Subject];
                long deferred=account.N(MonthDeferred);
                long missed=checked(account.N(MonthNeed)-account.N(MonthUsed));
                if(missed!=fact.N("hunger_shortfall") || deferred<0 || deferred>missed)
                    throw new InvalidOperationException("Unreconciled household meal window.");
                fact.Numbers["meal_deferred"]=deferred;
                fact.Numbers["meal_supply_gap"]=missed-deferred;
            }
        }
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

        // Shared by the household's conditional estimate and the noon debit.
        // Only a fractional entitlement carries. A whole unit that would
        // empty today's meal cannot be moved into a later day's allowance.
        private static (long rate,long prior,long remainder,long kept) DeferredPortions(
            long ordinary,long need,long demand,long gap,long ceiling,long fraction)
        {
            long rate=gap>0 && ceiling>0 ? Math.Min(ceiling,(long)((BigInteger)gap*10000/demand)) : 0;
            long prior=rate>0 ? fraction : 0;
            if(prior<0 || prior>=10000)throw new InvalidOperationException("Invalid ration fraction.");
            long amount=(long)BigInteger.DivRem((BigInteger)ordinary*rate+prior,10000,out var remainder);
            return (rate,prior,(long)remainder,Math.Min(amount,Math.Max(0,need-1)));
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
            var (rate,prior,remainder,kept)=DeferredPortions(ordinary,need,demand,gap,
                protect?ceiling:0,a.N("pace_until")==forecast.cut?a.N("pace_carry"):0);
            long eligible = Math.Min(ordinary,available);
            var q=meal.Quantities;
            q["pace_source_day"]=day-1;
            q["pace_until"]=forecast.cut;
            q["pace_stock"]=available;
            q["pace_forecast"]=demand;
            q["pace_gap"]=gap;
            q["pace_eligible"]=eligible;
            q["pace_rate_bp"]=rate;
            q["pace_prior"]=prior;
            q["pace_carry"]=remainder;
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
