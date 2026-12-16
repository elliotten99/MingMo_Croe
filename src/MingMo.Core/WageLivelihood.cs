using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace MingMo.Core
{
    public sealed class WageHolding
    {
        internal WageHolding(Account wallet, int month, string payBasis, long payMonth, long payHours, long exits, long lowerBound, long upperBound, long spendable)
        {
            Holder = wallet.Id; Address = "group:" + wallet.Id; Region = wallet.Location; Month = month;
            Silver = wallet.Silver; SpendableSilver = spendable; Grain = wallet.Grain;
            UnitWage = wallet.N(WageGroupCustody.Rate, 1);
            PayBasis = payBasis; PayMonth = payMonth; PaidHours = payHours;
            ExitsSincePay = exits; PresentPaidWorkers = lowerBound; PresentPaidWorkersUpperBound = upperBound;
        }

        public string Holder { get; }
        public string Address { get; }
        public string Region { get; }
        public int Month { get; }
        public long Silver { get; }
        public long SpendableSilver { get; }
        public long Grain { get; }
        public string PayBasis { get; }
        public long PayMonth { get; }
        public long UnitWage { get; }
        public long PaidHours { get; }
        public long ExitsSincePay { get; }
        public long PresentPaidWorkers { get; }
        public long PresentPaidWorkersUpperBound { get; }
        public long PriorWorkThroughMonth => PayMonth == 0 ? 0 : PayMonth + 1;
        public bool PresenceUncertain => PresentPaidWorkers != PresentPaidWorkersUpperBound;
    }

    public static class WageGroupCustody
    {
        internal const string Rate = "last_wage_unit_wage";
        internal const string Total = "last_wage_silver";
        internal static bool Matches(long units, long rate, long silver) =>
            units > 0 && rate > 0 && silver > 0 && silver / units == rate && silver % units == 0;

        internal static bool Anchored(Account wallet, Fact pay)
        {
            long units = wallet.N("last_wage_hours"), rate = wallet.N(Rate, 1);
            return pay.Basis == wallet.S("last_wage_basis") && pay.N("as_of") == wallet.N("last_wage_month") &&
                pay.S("recipient") == wallet.Id && pay.N("worked_hours") == units &&
                pay.N("unit_wage", 1) == rate && pay.N("paid_silver") == wallet.N(Total, units) &&
                Matches(units, rate, pay.N("paid_silver"));
        }

        internal const string Unspent = "last_wage_unspent";
        public static string HolderId(string region) => "wage:" + region + ":" + WageLivelihoodRules.Group;

        public static WageHolding ReadHolding(string region, int month, Account residents, Account wallet)
            => ReadHolding(region, month, residents, wallet, false);

        // Legacy callers without attributed payroll keep their original wallet view.
        public static WageHolding ReadHolding(string region, int month, Account residents, Account wallet, bool requirePayShare)
        {
            if (month < 1 || wallet == null || residents == null || residents.Id != region
                || wallet.Id != HolderId(region) || wallet.Location != region || wallet.People != 0
                || wallet.Silver < 0 || wallet.WorkingCapital < 0 || wallet.WorkingCapital > wallet.Silver
                || wallet.Grain < 0 || residents.People < 0
                || residents.MigrationOut < 0 || residents.Deaths < 0)
                throw new ArgumentException("Wage custody requires the real local accounts.");
            string basis = wallet.S("last_wage_basis");
            long paidMonth = wallet.N("last_wage_month"), hours = wallet.N("last_wage_hours");
            long oldOut = wallet.N("last_wage_migration_out"), oldDeaths = wallet.N("last_wage_deaths");
            bool anchored = basis.Length > 0 || paidMonth > 0 || hours > 0;
            if (paidMonth < 0 || hours < 0 || oldOut < 0 || oldDeaths < 0
                || (anchored && (basis.Length == 0 || paidMonth < 1 || paidMonth >= month || hours == 0
                    || oldOut > residents.MigrationOut || oldDeaths > residents.Deaths)))
                throw new ArgumentException("Invalid completed wage anchor.");
            long rate = wallet.N(Rate, 1), total = wallet.N(Total, hours);
            if (wallet.Numbers.ContainsKey(Rate) != wallet.Numbers.ContainsKey(Total) ||
                (anchored ? !Matches(hours, rate, total) : wallet.Numbers.ContainsKey(Rate)))
                throw new ArgumentException("Inconsistent wage rate and balance.");
            long exits = anchored ? (long)BigInteger.Min(long.MaxValue,
                (BigInteger)residents.MigrationOut - oldOut + residents.Deaths - oldDeaths) : 0;
            // Current regional exits have no textile-holder provenance. They can lower
            // a guarantee, but cannot identify which workers left or rule out all of them.
            // Opening population only caps the bound. Arrivals do not renew this pay proof.
            long lowerBound = Math.Min(residents.People, hours - Math.Min(hours, exits));
            long upperBound = Math.Min(residents.People, hours);
            long spendable = wallet.Silver - wallet.WorkingCapital;
            if (wallet.Numbers.TryGetValue(Unspent, out long remaining))
            {
                if (!anchored || remaining < 0 || remaining > total || remaining > wallet.Silver)
                    throw new ArgumentException("Invalid unspent wage share.");
                // An unidentified exit might remove a full worker's pay even
                // after somebody else has spent part of the group's balance.
                long uncertain = checked((hours - lowerBound) * rate);
                spendable = Math.Min(spendable, Math.Max(0, remaining - uncertain));
            }
            else if (requirePayShare) spendable = 0;
            return new WageHolding(wallet, month, basis, paidMonth, hours, exits, lowerBound, upperBound, spendable);
        }

        public static string FoodInbox(MonthInput input, string region, string holder)
        {
            if (input.Options.Parameters.TryGetValue("earned_livelihood", out var policy)
                && policy.N("enabled") == 1 && policy.N("worker_group_delivery_enabled") == 1)
                return "group:" + holder;
            return "region:" + region;
        }

        internal static bool FoodQuote(Observation quote, string region, string holder, string inbox, int month)
        {
            string local = "region:" + region;
            var v = quote?.Values;
            // The historical envelope is the local office's. Only the
            // explicit buyer grant below can reach this group, never its
            // neighbours, all residents, or any individual worker.
            return v != null && quote.Status == "received" && quote.Topic == "worker_food_offer"
                && quote.Source == local && quote.Recipient == inbox && quote.ReceivedMonth > quote.SourceMonth
                && quote.SourceMonth >= 1 && quote.ReceivedMonth < month
                && quote.SourceMonth >= month - 3 && v.S("seller") == region && v.S("buyer") == holder
                && v.N("as_of") == quote.SourceMonth && v.N("grain") > 0 && v.N("unit_price") > 0
                && v.N("valid_until") >= month && v.N("valid_until") <= quote.SourceMonth + 3L;
        }
    }

    // A choice of work within the existing resident labour pool. No money, food,
    // occupation, migrant identity or employment settlement is created here.
    public static class WageLivelihoodRules
    {
        public const string Group = "textile_workers";
        public const string Task = "cotton_spinning";
        private const string Prefix = "wage-choice/";
        private static void Need(bool ok,string reason)
        { if(!ok)throw new InvalidOperationException("Wage livelihood: "+reason); }

        public static long Choose(long available,long trial,long paidHours,long exits,bool secure,bool feedback)
        {
            Need(available>=0&&trial>=0&&paidHours>=0&&exits>=0,"negative labour choice");
            long retained=feedback?Math.Max(0,paidHours-Math.Min(paidHours,exits)):0;
            // A finite local trial is a willingness, not an already funded job.
            // After receiving pay, a secure region may recruit another trial;
            // insecurity permits renewal of the known paid work, not expansion.
            long starters=!feedback||paidHours==0||secure?trial:0;
            return (long)BigInteger.Min(available,(BigInteger)retained+starters);
        }

        // Precautionary self-provision is a synthetic choice, not a claim that
        // this particular worker group received less than its ration.
        private static void PlanFood(MonthInput input,DomainPlan environment,string rid,
            Account residents,RegionSettlement settled,Record old,Record next)
        {
            if(!input.Options.Parameters.TryGetValue("earned_livelihood",out var policy)||policy.N("enabled")!=1)return;
            string buyer=WageGroupCustody.HolderId(rid);
            Need(input.Accounts.TryGetValue(buyer,out var purse),"missing true wage holder");
            var custody=WageGroupCustody.ReadHolding(rid,input.Month,residents,purse);
            string wageBasis=custody.PayBasis;
            long wageMonth=custody.PayMonth, sincePay=custody.ExitsSincePay, members=custody.PresentPaidWorkers;
            long riskMonth=old==null?0:old.N("food_risk_month"),riskShortfall=old==null?0:old.N("food_risk_shortfall");
            Need(riskMonth>=0&&riskMonth<input.Month&&riskShortfall>=0,"invalid previous local risk memory");
            if(input.State.Rows.TryGetValue("region/"+rid,out var priorLocal))
            {
                long observed=priorLocal.N("last_month"),shortfall=priorLocal.N("hunger_shortfall");
                Need(observed>=0&&observed<input.Month&&shortfall>=0,"local food risk is not prior observed nature");
                if(observed>riskMonth&&shortfall>0){riskMonth=observed;riskShortfall=shortfall;}
            }
            if(riskMonth<input.Month-3){riskMonth=0;riskShortfall=0;}
            next.Numbers["food_risk_month"]=riskMonth;next.Numbers["food_risk_shortfall"]=riskShortfall;
            string riskRef=riskMonth>0?"region_environment_settled/"+rid+"/"+riskMonth.ToString(CultureInfo.InvariantCulture):"";
            string inbox=WageGroupCustody.FoodInbox(input,rid,buyer);
            var offers=input.Observations(inbox,"worker_food_offer")
                .Where(o=>WageGroupCustody.FoodQuote(o,rid,buyer,inbox,input.Month))
                .OrderBy(o=>o.Values.N("unit_price")).ThenByDescending(o=>o.SourceMonth).ThenBy(o=>o.Id,StringComparer.Ordinal).ToList();
            var quote=offers.FirstOrDefault();
            string reason="limited_next_period_reserve";
            if(policy.N("grain_purchase_enabled",1)!=1)reason="purchase_disabled";
            else if(members==0)reason="no_verified_present_paid_group";
            else if(settled.Need==0||residents.People==0)reason="no_original_resident_food_need";
            else if(purse.Grain>0)reason="own_reserve_already_sufficient";
            else if(riskMonth==0||riskShortfall==0)reason="no_recent_known_local_risk";
            else if(quote==null)reason="no_received_legal_local_offer";
            else if(custody.SpendableSilver<quote.Values.N("unit_price"))reason="own_cash_below_quoted_price";
            long bid=reason=="limited_next_period_reserve"?1:0;
            if(bid>0)
            {
                var request=new Fact{Topic="worker_food_bid",Subject=rid,Basis="worker-food-bid/"+rid+"/"+input.Month.ToString(CultureInfo.InvariantCulture)};
                request.Text["buyer"]=buyer;request.Text["worker_group"]=Group;
                request.Text["purpose"]="synthetic_precautionary_reserve_not_claimed_group_hunger";
                request.Numbers["as_of"]=input.Month;request.Numbers["grain"]=bid;
                request.Numbers["max_unit_price"]=quote.Values.N("unit_price");request.Numbers["risk_month"]=riskMonth;
                request.Numbers["wage_month"]=wageMonth;request.Refs.Add(wageBasis);request.Refs.Add(quote.Id);request.Refs.Add(riskRef);environment.Facts.Add(request);
            }
            // Consumption uses only the holder's opening stock. World substitutes
            // it into this same original resident consumption; this is no new eater.
            long use=members>0&&settled.Need>0?Math.Min(1,Math.Min(purse.Grain,settled.Consumed)):0;
            if(use>0)
            {
                var request=new Fact{Topic="worker_food_use",Subject=rid,Basis="worker-food-use/"+rid+"/"+input.Month.ToString(CultureInfo.InvariantCulture)};
                request.Text["buyer"]=buyer;request.Text["worker_group"]=Group;
                request.Numbers["as_of"]=input.Month;request.Numbers["grain"]=use;environment.Facts.Add(request);
            }
            var audit=new Fact{Topic="worker_food_choice",Subject=rid,Basis="worker-food-choice/"+rid+"/"+input.Month.ToString(CultureInfo.InvariantCulture)};
            audit.Text["buyer"]=buyer;audit.Text["worker_group"]=Group;audit.Text["choice"]=reason;
            audit.Text["numeric_basis"]="synthetic_one_unit_precaution_within_existing_residents";
            audit.Text["risk_scope"]="local_shortfall_is_not_identified_group_hunger";
            audit.Text["wage_basis"]=wageBasis;audit.Numbers["wage_month"]=wageMonth;
            audit.Numbers["all_resident_exits_since_work"]=sincePay;
            audit.Numbers["as_of"]=input.Month;audit.Numbers["present_paid_workers_lower_bound"]=members;
            audit.Numbers["present_paid_workers_upper_bound"]=custody.PresentPaidWorkersUpperBound;
            audit.Numbers["prior_work_evidence_through_month"]=custody.PriorWorkThroughMonth;
            audit.Text["presence_evidence"]=custody.PayBasis.Length==0?"no_settled_pay"
                :custody.PresenceUncertain?"exits_unattributed":"resolved_bounds";
            audit.Numbers["own_opening_silver"]=purse.Silver;audit.Numbers["own_opening_grain"]=purse.Grain;
            audit.Numbers["risk_month"]=riskMonth;audit.Numbers["risk_shortfall"]=riskShortfall;
            audit.Numbers["received_quote"]=quote==null?0:1;audit.Numbers["requested_grain"]=bid;
            audit.Numbers["requested_old_stock_use"]=use;audit.Numbers["original_resident_need"]=settled.Need;
            audit.Numbers["original_resident_consumed"]=settled.Consumed;
            if(wageBasis.Length>0)audit.Refs.Add(wageBasis);if(quote!=null)audit.Refs.Add(quote.Id);if(riskRef.Length>0)audit.Refs.Add(riskRef);
            environment.Facts.Add(audit);
        }

        public static void Plan(MonthInput input,DomainPlan environment)
        {
            Need(input!=null&&environment!=null,"missing monthly snapshot");
            if(!input.Options.Parameters.TryGetValue("private_employment",out var options)||options.N("enabled")!=1)return;
            long trial=options.N("trial_workers",1);
            Need(trial>=0,"negative synthetic trial limit");
            bool feedback=options.N("wage_feedback_enabled",1)==1;
            var receipts=input.PreviousFacts.TryGetValue("settlement",out var completed)?completed:new List<Fact>();
            foreach(var pair in environment.Regions)
            {
                string rid=pair.Key;
                Need(input.Opening.Regions.ContainsKey(rid)&&input.Accounts.ContainsKey(rid),"unknown local residents");
                var region=input.Opening.Regions[rid];var account=input.Accounts[rid];var settled=pair.Value;
                Need(account.People>=0&&account.MigrationOut>=0&&account.Deaths>=0&&settled.NonfarmWorkers>=0,
                    "invalid resident or allocated labour snapshot");
                string key=Prefix+rid;input.State.Rows.TryGetValue(key,out var old);
                if(input.Month>1)Need(old!=null&&old.N("month")==input.Month-1,"missing previous local work choice");
                else Need(input.Month==1&&old==null,"invalid first choice");
                long exits=0;
                if(old!=null)
                {
                    Need(account.MigrationOut>=old.N("migration_out")&&account.Deaths>=old.N("deaths"),"resident exit counters reversed");
                    exits=(long)BigInteger.Min(long.MaxValue,(BigInteger)account.MigrationOut-old.N("migration_out")+account.Deaths-old.N("deaths"));
                }
                var sources=new SortedDictionary<string,(Fact Receipt,long Out,long Deaths)>(StringComparer.Ordinal);
                foreach(var f in receipts.Where(f=>f.Topic=="private_wage_settled"&&f.Subject==rid))
                {
                    Need(f.N("as_of")==input.Month-1&&input.Month>1,"pay is not a completed prior period");
                    Need(!string.IsNullOrWhiteSpace(f.Basis)&&f.S("employer")==rid&&f.S("worker_group")==Group&&
                        f.S("recipient")=="wage:"+rid+":"+Group&&f.S("task")==Task,"pay belongs to another group, holder or task");
                    long rate=f.N("unit_wage",1);
                    Need(WageGroupCustody.Matches(f.N("worked_hours"),rate,f.N("paid_silver")) &&
                        f.N("output_units")==f.N("worked_hours") &&
                        (Game.ReadBaseline(input.Options)==Game.WorldBaseline ? f.N("unit_wage")>0 : rate==1),
                        "pay must cite the original spinning rate, work and output");
                    bool hasOut=f.Numbers.TryGetValue("resident_migration_out_at_pay",out long paidOut);
                    bool hasDeaths=f.Numbers.TryGetValue("resident_deaths_at_pay",out long paidDeaths);
                    Need(hasOut==hasDeaths,"incomplete exit counters on pay receipt");
                    // Older receipt inputs only prove the prior opening. Keep that conservative bound.
                    long openingOut=old.N("migration_out"),openingDeaths=old.N("deaths");
                    if(!hasOut){paidOut=openingOut;paidDeaths=openingDeaths;}
                    Need(paidOut>=openingOut&&paidOut<=account.MigrationOut&&
                        paidDeaths>=openingDeaths&&paidDeaths<=account.Deaths,"pay exit counters outside the completed period");
                    if(sources.TryGetValue(f.Basis,out var previous))
                        Need(previous.Receipt.N("worked_hours")==f.N("worked_hours")&&previous.Receipt.N("paid_silver")==f.N("paid_silver")&&
                            previous.Receipt.N("output_units")==f.N("output_units")&&previous.Out==paidOut&&previous.Deaths==paidDeaths,
                            "conflicting duplicate pay receipt");
                    else sources.Add(f.Basis,(f,paidOut,paidDeaths));
                }
                long paidHours=0,paidSilver=0;
                long earliestOut=account.MigrationOut,earliestDeaths=account.Deaths;
                foreach(var source in sources.Values)
                {
                    paidHours=checked(paidHours+source.Receipt.N("worked_hours"));
                    paidSilver=checked(paidSilver+source.Receipt.N("paid_silver"));
                    earliestOut=Math.Min(earliestOut,source.Out);
                    earliestDeaths=Math.Min(earliestDeaths,source.Deaths);
                }
                // One aggregate exit bound, rather than charging the same observed exits to every receipt.
                long exitsSincePay=(long)BigInteger.Min(long.MaxValue,
                    (BigInteger)account.MigrationOut-earliestOut+account.Deaths-earliestDeaths);
                if(paidHours>0)Need(old!=null&&paidHours<=old.N("available_workers")&&paidHours<=old.N("nonfarm_workers"),
                    "paid work exceeds the preceding real willing labour pool");
                long afterFood=checked(account.Grain+settled.Produced-(input.DailyHouseholdRations.ContainsKey(rid)?0:settled.Consumed));
                Need(afterFood>=0&&settled.Need>=0&&region.SaleReserveMonths>=1,"invalid actual household food reserve");
                var reserve=(BigInteger)settled.Need*region.SaleReserveMonths;
                bool foodSecure=afterFood>=reserve;
                bool housingKnown=input.Assets.TryGetValue(rid+"/housing",out var housing);
                if(housingKnown)Need(housing.Region==rid&&housing.Family=="housing"&&housing.CapacityUnit=="resident_place"&&housing.UsableCapacity>=0,
                    "housing is not actual local resident capacity");
                bool housingSecure=housingKnown&&housing.UsableCapacity>=account.People;
                long physical=Math.Min(settled.NonfarmWorkers,account.People);
                long willing=Choose(physical,trial,paidHours,exitsSincePay,foodSecure&&housingSecure,feedback);
                long remaining=paidHours-Math.Min(paidHours,exitsSincePay);
                long retained=feedback?Math.Min(willing,remaining):0;
                var next=new Record();next.Numbers["month"]=input.Month;next.Numbers["migration_out"]=account.MigrationOut;
                next.Numbers["deaths"]=account.Deaths;next.Numbers["nonfarm_workers"]=settled.NonfarmWorkers;
                next.Numbers["available_workers"]=willing;
                environment.State.Rows[key]=next;
                var fact=new Fact{Topic="private_wage_labor_available",Subject=rid,
                    Basis="wage-choice/"+rid+"/"+input.Month.ToString(CultureInfo.InvariantCulture)};
                fact.Text["worker_group"]=Group;fact.Text["task"]=Task;
                fact.Text["choice"]=retained>0?"renew_paid_work":willing>0?"limited_trial":"no_available_shift";
                fact.Text["numeric_basis"]="synthetic_local_choice";
                fact.Text["cohort_identity"]="aggregate_only_no_individual_exit_or_tenure_claim";
                fact.Numbers["as_of"]=input.Month;fact.Numbers["workers"]=willing;
                fact.Numbers["nonfarm_workers"]=settled.NonfarmWorkers;fact.Numbers["renewal_willing_lower_bound"]=retained;
                fact.Numbers["paid_workers_remaining_lower_bound"]=remaining;
                fact.Numbers["trial_workers"]=willing-retained;fact.Numbers["source_paid_month"]=paidHours>0?input.Month-1:0;
                fact.Numbers["source_worked_hours"]=paidHours;fact.Numbers["source_paid_silver"]=paidSilver;
                if(paidHours>0 && Game.ReadBaseline(input.Options)==Game.WorldBaseline)
                    foreach(var source in sources.Values)
                    {
                        string basis=source.Receipt.Basis;
                        fact.Numbers["prior_hours/"+basis]=source.Receipt.N("worked_hours");
                        fact.Numbers["prior_rate/"+basis]=source.Receipt.N("unit_wage");
                    }
                fact.Numbers["all_resident_exits"]=exits;fact.Numbers["all_resident_exits_since_pay"]=exitsSincePay;
                fact.Numbers["household_grain_after_consumption"]=afterFood;
                fact.Numbers["food_reserve_required"]=reserve>long.MaxValue?long.MaxValue:(long)reserve;
                fact.Numbers["food_secure"]=foodSecure?1:0;fact.Numbers["housing_known"]=housingKnown?1:0;
                fact.Numbers["housing_secure"]=housingSecure?1:0;fact.Numbers["feedback_enabled"]=feedback?1:0;
                fact.Refs.AddRange(sources.Keys);environment.Facts.Add(fact);
                PlanFood(input,environment,rid,account,settled,old,next);
            }
        }
    }
}
