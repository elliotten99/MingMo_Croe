using System;
using System.IO;
using System.Numerics;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string Kitchen="kitchen/";
        private bool HouseholdDeliberation => atlas!=null && seasonalProvision &&
            !options.Parameters.ContainsKey(RationPacing) &&
            (!options.Parameters.TryGetValue("v5/autonomy",out var mode) || mode.N("enabled",1)!=0);

        // Compare two local opportunities, not the monthly migration queue.
        // This is an optimistic bound under today's mouths and care load.
        // No future production, deliveries or private meals are assumed.
        private long PantryCapacity(string home,Account a,int day,long cut,long after,long ceiling)
        {
            // The last meal precedes posting and DrawStaple cannot defer it.
            long days=cut-1-after;
            if(days<=0)return 0;
            var region=opening.Regions[home];
            BigInteger daily=(BigInteger)a.People*region.NeedPerMonth;
            BigInteger scale=30L*region.People;
            if(daily<=scale)return 0; // every meal needs at most one indivisible unit
            BigInteger Meals(long end)=>(daily*(end-day)+a.N(Remainder))/scale;
            var portions=Meals(cut-1)-Meals(after);
            // Eating normally until the next decision clears the pacing fraction.
            long fraction=after==day && a.N("pace_until")==cut ? a.N("pace_carry") : 0;
            return checked((long)BigInteger.Min(portions-days,(portions*ceiling+fraction)/10000));
        }

        // A review is a new choice over the common portion only. The prior
        // decision cannot take effect retrospectively on the last meal.
        private void CloseHouseholdReviews(int day,WorldState closed,DomainState frame)
        {
            if(!HouseholdDeliberation)return;
            var window=reviews.Local(day);
            var prior=closed.Domains[DayFrame];
            foreach(string home in opening.Regions.Keys)
            {
                string key=Kitchen+home;
                var local=frame.Rows["local/"+home];
                if(prior.Rows.TryGetValue(key,out var previous))
                {
                    if(previous.N("starts")>day || previous.N("through")<day)
                        throw new InvalidDataException("Stale household review");
                    var person=frame.Rows[previous.S("seat")];
                    var receipt=EnvironmentRules.CloneRecord(previous);
                    if(local.N("need")>0)
                    {
                        Add(person,"observed_meals",1);
                        Add(receipt,"meals",1);
                        if(local.N("eaten")==0)Add(receipt,"empty_days",1);
                        Add(receipt,"missed",local.N("need")-local.N("eaten"));
                        Add(receipt,"deferred",local.N("paced_grain"));
                        Add(person,"deferred_units",local.N("paced_grain"));
                    }
                    if(window.Last!=day)
                    {
                        frame.Rows.Add(key,receipt);
                        continue;
                    }
                    // Experience concerns the observed outcome. No inference
                    // that a meal was eaten because of the previous decision.
                    person.Numbers["last_short"]=receipt.N("missed");
                    person.Numbers["last_deferred"]=receipt.N("deferred");
                    person.Numbers["last_empty_days"]=receipt.N("empty_days");
                    person.Numbers["last_review_closed"]=day;
                }
                if(window.Last!=day)continue;
                var account=state.Accounts[home];
                long available=checked(account.Grain+account.N(AidStock)+account.N(GardenClock.Stock));
                if(account.People==0 || available==0 || HouseholdClock.LightHere(local)==0 ||
                    account.N(AidStock)>0 || account.N(GardenClock.Stock)>0)continue;
                var horizon=UntilHarvest(home,account.People,day,account.N(Remainder),available,true);
                long gap=horizon.need-available;
                if(gap<=0 || horizon.cut<=day)continue;
                long recovery=local.N("house_care_gap")>0?250:500;
                long ceiling=10000*recovery/(1000+recovery);
                long wait=PantryCapacity(home,account,day,horizon.cut,window.Next,ceiling);
                long now=PantryCapacity(home,account,day,horizon.cut,day,ceiling);
                // Even indivisible meals may replace a staple with food already cured.
                long cured=frame.Rows[Diet+home].N("salted");
                if(gap<=wait || (now==0 && cured==0))continue;
                var keeper=Participant(frame,home,"keeper",1,day);
                var actor=Outlook(keeper,local,day,0);
                long windows=RoundUp(gap,Math.Max(1,local.N("review_requirement")));
                long strain=Math.Min(4,local.N("house_debt_milli")/1000);
                long priorLoss=keeper.N("last_short")>keeper.N("last_deferred")?1:0;
                var eat=OptionFor("eat","ordinary_meal",home,home,2+strain+priorLoss,0,1,duty:1);
                var stretch=OptionFor("stretch","spread_store",home,home,2+Math.Min(3,windows),1);
                var decision=LocalChoice.Select(actor,day,home,"protect_meals",new[]{eat,stretch});
                decision.Text["seat"]=keeper.S("seat");
                decision.Text["source"]="review/"+home;
                var n=decision.Numbers;
                n["known_day"]=day;
                n["starts"]=day+1;
                n["through"]=window.Next;
                n["crop_cut"]=horizon.cut;
                n["available"]=available;
                n["gap"]=gap;
                n["wait_capacity"]=wait;
                n["current_capacity"]=now;
                n["strain"]=strain;
                n["prior_short"]=priorLoss;
                n["risk"]=actor.N("risk");
                n["care"]=actor.N("care");
                // The nutrition model uses 1000 for a missed day, 500 for
                // ordinary recovery and 250 under unmet care. Respect this
                // break-even ceiling and still keep one unit at each meal.
                n["limit_bp"]=decision.S("choice")=="stretch"?ceiling:0;
                Add(keeper,"reviews",1);
                frame.Rows.Add(key,decision);
            }
        }

        private long HouseholdCeiling(string home,int day)
        {
            if(!HouseholdDeliberation)return deferLimit;
            if(!state.Domains[DayFrame].Rows.TryGetValue(Kitchen+home,out var policy) ||
               policy.N("starts")>day || policy.N("through")<day || day>=policy.N("crop_cut"))return 0;
            return policy.N("limit_bp");
        }
    }
}
