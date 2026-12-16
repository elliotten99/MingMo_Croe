using System;
using System.Linq;
using System.Numerics;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool seasonalProvision;
        private const string HarvestPolicy = "v5/grain/horizon";

        private void OpenProvision()
        {
            seasonalProvision = true;
            if (!options.Parameters.TryGetValue(HarvestPolicy,out var p)) return;
            if (p==null || p.Text.Count!=0 || p.Refs.Count!=0 || p.Numbers.Count!=1 ||
                p.N("enabled",-1)<0 || p.N("enabled")>1)
                throw new ArgumentException("Seasonal planning expects a single zero or one flag.");
            seasonalProvision=p.N("enabled")==1;
        }

        // No future weather, yield or buyer balances. A local household knows
        // the crop calendar, its own mouths, the meal carry and local food. A
        // crop posted at the end of D cannot supply the meal at noon on D.
        private (long cut,long need,long covered) UntilHarvest(string id,long people,int referenceDay,
            long carry,long supply,bool mealAssigned)
        {
            var r=opening.Regions[id];
            int period=(referenceDay-1)/30+1;
            var now=SeasonalWindow.At(opening,period);
            int season=now.Season;
            int chosen=(season+r.HarvestMonths.Min(m=>(m-season+12)%12)-1)%12+1;
            long due=checked(30L*SeasonalWindow.First(opening,now.Year+(chosen<season ? 1 : 0),chosen));
            // Use the same annual window for the cohort, workshop and ledger.
            long remaining=due-referenceDay+(mealAssigned ? 0 : 1);
            BigInteger unit=checked(30L*r.People), daily=(BigInteger)people*r.NeedPerMonth;
            if(remaining<0 || carry<0 || carry>=unit || daily<0 || supply<0)
                throw new InvalidOperationException("Unbalanced regional meal forecast.");
            long demand=checked((long)((daily*remaining+carry)/unit));
            long covered=daily==0 ? remaining :
                checked((long)BigInteger.Min(remaining,(((BigInteger)supply+1)*unit-1-carry)/daily));
            return (due,demand,covered);
        }

        private void ProjectMealHorizon(int day,string id,long people,Record local,long carry)
        {
            if (!seasonalProvision) return;
            long supply=checked(local.N("grain_after_ration")+local.N("relief_after_ration")+local.N("garden_after_ration"));
            var estimate=UntilHarvest(id,people,day,carry,supply,true);
            var n=local.Numbers;
            n["harvest_cut"]=estimate.cut;
            n["harvest_meals"]=estimate.cut-day;
            n["meal_carry"]=carry;
            n["harvest_need"]=estimate.need;
            n["harvest_gap"]=Math.Max(0,n["harvest_need"]-supply);
            n["emergency_days"]=estimate.covered;
            // A new application after the next opportunity can wait a further
            // full period. Express intent early, without a right to any place.
            n["advance_warning"]=n["harvest_gap"]>0 && n["emergency_days"]<60-day%30 ? 1 : 0;
        }

        private void ProjectFoodMarket(MonthInput input,Account account,string id)
        {
            if (!seasonalProvision) return;
            var estimate=UntilHarvest(id,account.People,checked(input.Day+1),account.N(Remainder),account.Grain,false);
            account.Numbers[GrainMarket.Bridge]=estimate.need;
        }

        private void ReadProvisionTime(DomainState view)
        {
            if(!seasonalProvision || Day==0)return;
            var prior=LatestClose.Domains[DayFrame];
            foreach(var id in opening.Regions.Keys)
            {
                var local=prior.Rows["local/"+id];
                var info=view.Row("provision/"+id);
                info.Numbers["cut"]=Day;
                foreach(string k in new[]{"harvest_cut","harvest_meals","harvest_need","harvest_gap","emergency_days",
                            "advance_warning","house_future_pressure","meal_carry"})
                    info.Numbers[k]=local.N(k);
                info.Text["basis"]="closed_local_rations_and_crop_window";
                info.Text["yield"]="unknown";
            }
        }
    }
}
