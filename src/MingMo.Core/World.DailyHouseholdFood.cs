using System;
using System.Collections.Generic;
using System.Numerics;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        public const string DailyHouseholdFoodOption = "daily_household_food";
        private const string RationDay = "daily_household_day";
        private const string RationNeed = "daily_household_need";
        private const string RationUsed = "daily_household_consumed";
        private const string MonthNeed = "daily_household_month_need";
        private const string MonthUsed = "daily_household_month_consumed";
        private const string Remainder = "daily_household_remainder";
        private const string RationWageBasis = "daily_household_wage_basis";
        private const string RationWage = "daily_household_wage_grain";
        private const string RationWagePresent = "daily_household_wage_present_lower_bound";
        private const string MonthWageRations = "daily_household_month_wage_grain";
        private const string MonthPublicRations = "daily_household_month_public_grain";
        private const string MonthOpeningGrain = "daily_household_month_opening_grain";

        private bool UsesDailyHouseholdFood =>
            options.Parameters.TryGetValue(DailyHouseholdFoodOption, out var selected) && selected.N("enabled") == 1;

        // Developer evidence. This does not grant a region or person knowledge.
        // Only the most recent committed daily debit is kept in the hot accounts.
        public Fact ReadDailyHouseholdRation(string region)
        {
            if (!opening.Regions.ContainsKey(region)) throw new ArgumentException("Unknown resident region", nameof(region));
            var account = state.Accounts[region];
            // At noon this debit is already real. Day counts only closed dates.
            long mealDay = account.N(RationDay);
            if (!UsesDailyHouseholdFood || mealDay == 0) return null;
            var fact = new Fact { Topic = "daily_household_ration", Subject = region,
                Basis = Key("household-ration", Number(mealDay), region) };
            fact.Numbers["day"] = mealDay;
            fact.Numbers["need"] = account.N(RationNeed);
            fact.Numbers["consumed"] = account.N(RationUsed);
            fact.Numbers["shortfall"] = account.N(RationNeed) - account.N(RationUsed);
            DescribePacing(account.Numbers,fact);
            long food=UsesWorldDay?DescribeDietMeal(account,fact)+DescribeGardenMeal(account,fact):0;
            if(EarnedLivelihood)
            {
                fact.Numbers["wage_grain"]=account.N(RationWage);
                if(UsesEmployment)fact.Numbers["beneficiary_grain"]=account.N(TrialGrain);
                long aid=UsesWorldDay?account.N(IssuedToday):0;
                if(UsesWorldDay)fact.Numbers["relief_grain"]=aid;
                fact.Numbers["regional_grain"]=account.N(RationUsed)-account.N(RationWage)-account.N(TrialGrain)-aid-food;
                fact.Numbers["worker_presence_lower_bound"]=account.N(RationWagePresent);
                if(account.N(RationWage)>0)fact.Refs.Add(account.S(RationWageBasis));
            }
            return fact;
        }

        internal sealed class RationPosting
        {
            public long Grain, Consumed;
            public SortedDictionary<string,Record> TrialFood;
            public string WageHolder="", WageSource="";
            public long WageGrain, WageCarry;
            public SortedDictionary<string,long> Quantities=new SortedDictionary<string,long>(StringComparer.Ordinal);
        }

        private void SettleDailyHouseholdFood(SortedDictionary<string,Account> accounts,int day) =>
            ApplyHouseholdRations(accounts,PrepareHouseholdRations(accounts,day));

        // Planners may project another issue using the same fractional rule.
        // Only settlement brings in returning travellers' accrued fractions.
        private static long HouseholdPortions(RegionSpec profile,long present,BigInteger carry,out long remainder)
        {
            var units=(BigInteger)profile.NeedPerMonth*present+carry;
            var count=BigInteger.DivRem(units,checked(30L*profile.People),out var fraction);
            remainder=(long)fraction;
            return (long)count;
        }

        private SortedDictionary<string,RationPosting> PrepareHouseholdRations(
            SortedDictionary<string,Account> accounts,int day)
        {
            var postings=new SortedDictionary<string,RationPosting>(StringComparer.Ordinal);
            var detailedMeals=new List<(Account Account,string Person,long Need,long Used)>();
            bool firstDay=(day-1)%30==0;
            var wallets=UsesEmployment && EarnedLivelihood ? accounts.Values
                .Where(a=>a.S("account_type")=="employment_beneficiary" && (a.Grain>0 || QuoteDue(a,day)))
                .ToLookup(TrialSite,StringComparer.Ordinal) : null;
            // Preflight every region before applying any part of the write set.
            foreach(var entry in opening.Regions)
            {
                var account=accounts[entry.Key];
                var profile=entry.Value;
                long denominator=checked(30*profile.People);
                long priorCarry=account.N(Remainder);
                if(account.N(RationDay)!=day-1 || denominator<=0 || priorCarry<0 ||
                   priorCarry>=denominator || account.People<0 || account.Grain<0)
                    throw new InvalidOperationException("Daily household settlement needs consecutive, valid custody");
                long away=atlas==null?0:state.Domains[DayFrame].Rows["local/"+entry.Key].N("crew_away");
                if(away<0 || away>account.People)throw new InvalidOperationException("Invalid absent population");
                var accrued=(BigInteger)priorCarry+account.N(CrewCarry);
                if(UsesWorldDay)accrued+=account.N(Continuity.TravelFood.Next);
                long need=HouseholdPortions(profile,account.People-away,accrued,out long carry);
                var posting=new RationPosting();
                long privateGrain=0, presence=0;
                if(EarnedLivelihood)
                {
                    var workers=accounts[WageHolder(account.Id)];
                    if(workers.Grain>0 && People.Livelihood.WageFoodLot.IsBackedByClosedPay(state,account,workers,day))
                        privateGrain=PrepareWageShare(account,workers,day,
                            need,profile.NeedPerMonth,denominator,posting,out presence);
                }
                long sold=0, trialGrain=0;
                if(wallets!=null)
                {
                    trialGrain=PrepareTrialFood(account,wallets[account.Id],day,need-privateGrain,
                        profile.NeedPerMonth,denominator,posting,out sold);
                    posting.Quantities[TrialGrain]=trialGrain;
                    posting.Quantities[MonthlyTrialSales]=checked((firstDay?0:account.N(MonthlyTrialSales))+sold);
                }
                long other=UsesWorldDay?PrepareDietMeal(account,posting,day,need-privateGrain-trialGrain,account.Grain-sold):0;
                long publicGrain=Math.Min(account.Grain-sold,need-privateGrain-trialGrain-other);
                if(UsesWorldDay && (deferLimit>0 || HouseholdDeliberation))
                    publicGrain=DrawStaple(account,posting,day,need,carry,need-privateGrain-trialGrain-other,account.Grain-sold);
                long used=checked(publicGrain+privateGrain+trialGrain+other);
                long garden=PrepareGardenMeal(account,posting,need-used);
                used=checked(used+garden);
                long aid=UsesWorldDay?PrepareReliefMeal(account,posting,need-used):0;
                used=checked(used+aid);
                posting.Grain=account.Grain-publicGrain-sold;
                posting.Consumed=checked(account.Consumed+used);
                if(account.N(CrewCarry)>0)posting.Quantities[CrewCarry]=0;
                posting.Quantities[RationDay]=day;
                posting.Quantities[RationNeed]=need;
                posting.Quantities[RationUsed]=used;
                posting.Quantities[MonthNeed]=checked((firstDay?0:account.N(MonthNeed))+need);
                posting.Quantities[MonthUsed]=checked((firstDay?0:account.N(MonthUsed))+used);
                if(posting.Quantities.TryGetValue("paced_grain",out long kept))
                {
                    if(kept<0 || kept>need-used)
                        throw new InvalidOperationException("Deferred staple cannot exceed actual uneaten portions.");
                    posting.Quantities[MonthDeferred]=checked((firstDay?0:account.N(MonthDeferred))+kept);
                }
                posting.Quantities[Remainder]=carry;
                if(UsesWorldDay && account.N(Continuity.TravelFood.Next)>0)
                    posting.Quantities[Continuity.TravelFood.Next]=0;
                if(EarnedLivelihood)
                {
                    posting.Quantities[RationWage]=privateGrain;
                    posting.Quantities[RationWagePresent]=presence;
                    posting.Quantities[MonthWageRations]=checked((firstDay?0:account.N(MonthWageRations))+privateGrain);
                    posting.Quantities[MonthPublicRations]=checked((firstDay?0:account.N(MonthPublicRations))+publicGrain);
                    posting.Quantities[MonthOpeningGrain]=firstDay?account.Grain:account.N(MonthOpeningGrain);
                    PrepareDailyGrainCost(account,checked(publicGrain+sold),posting.Quantities);
                }
                postings.Add(entry.Key,posting);
                PlanDetailedRations(account,day,need,publicGrain+aid+other+garden,detailedMeals);
            }
            foreach(var meal in detailedMeals)
            {
                // These bounded slices identify the one regional debit.
                var quantities=postings[meal.Account.Id].Quantities;
                quantities[ResidentMealDay+meal.Person]=day;
                quantities[ResidentMealNeed+meal.Person]=meal.Need;
                quantities[ResidentMealConsumed+meal.Person]=meal.Used;
            }
            return postings;
        }

        private static void ApplyHouseholdRations(SortedDictionary<string,Account> accounts,
            SortedDictionary<string,RationPosting> postings)
        {
            foreach(var entry in postings)
            {
                var account=accounts[entry.Key];
                ApplyTrialFood(accounts,account,entry.Value);
                ApplyDietMeal(account,entry.Value);
                account.Grain=entry.Value.Grain;
                account.Consumed=entry.Value.Consumed;
                foreach(var field in entry.Value.Quantities)
                {
                    if(field.Value==0 && field.Key.StartsWith(StockBook+"grain/",StringComparison.Ordinal))
                        account.Numbers.Remove(field.Key);
                    else account.Numbers[field.Key]=field.Value;
                }
                if(entry.Value.Quantities.ContainsKey(RationWage))
                {
                    if(entry.Value.WageSource.Length>0)account.Text[RationWageBasis]=entry.Value.WageSource;
                    else account.Text.Remove(RationWageBasis);
                }
                if(entry.Value.WageHolder.Length>0)
                {
                    var worker=accounts[entry.Value.WageHolder];
                    worker.Grain=entry.Value.WageGrain;
                    worker.Numbers[WorkerFoodFraction]=entry.Value.WageCarry;
                    worker.Numbers[WorkerFoodFractionPresent]=entry.Value.Quantities[RationWagePresent];
                }
            }
        }

        private void ReadMonthlyHouseholdRations(MonthInput input)
        {
            foreach (var region in opening.Regions.Keys)
            {
                var account = input.Accounts[region];
                if (account.N(RationDay) != input.Day)
                    throw new InvalidOperationException("Monthly assessment needs the committed daily ration interval");
                input.DailyHouseholdRations.Add(region, (account.N(MonthNeed), account.N(MonthUsed)));
            }
        }
    }
}
