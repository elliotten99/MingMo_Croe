using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    // District-scale food, materials and learned trades. World alone posts physical stocks.
    internal static class RegionalProduction
    {
        private static readonly string[] Raw={"fish","livestock","timber","ore","medicine","salt"};
        private static long Stock(Account a,string k) => a.SectorStock.TryGetValue(k,out var n)?n:0;
        private static long Units(IDictionary<string,long> row,string k) => row.TryGetValue(k,out var n)?n:0;

        internal static void Configure(Opening opening)
        {
            foreach(var r in opening.Regions.Values)
            {
                bool coast=new[]{"southeast","lingnan","songjiang","liaodong","joseon"}.Contains(r.Id);
                bool pasture=new[]{"steppe","later_jin","shaanxi_frontier","shanxi","southwest"}.Contains(r.Id);
                bool forest=new[]{"sichuan","southwest","middle_yangtze","lingnan","joseon","later_jin"}.Contains(r.Id);
                bool ore=new[]{"shanxi","southwest","north_china","middle_yangtze","liaodong"}.Contains(r.Id);
                r.Numbers["sector_enabled"]=1;
                r.Numbers["ecology/fish"]=coast?10:r.Basin=="taihu"||r.Basin=="middle_yangzi"?8:2;
                r.Numbers["ecology/livestock"]=pasture?12:2;
                r.Numbers["ecology/timber"]=forest?14:5;
                r.Numbers["ecology/ore"]=ore?25:3;
                r.Numbers["ecology/medicine"]=forest?10:4;
                r.Numbers["ecology/salt"]=coast||r.Id=="sichuan"?10:0;
                r.Numbers["local_iron_skill"]=ore || r.Id=="nanjing"?1:0;
                r.Numbers["medicine_care_slots"]=r.Id=="steppe"?0:r.People>220?2:1;
                foreach(var k in Raw) r.SectorStock[k]=k=="livestock"?(pasture?4:1):
                    k=="fish"?(coast?3:0):r.N("ecology/"+k)>=8?2:0;
                r.SectorStock["iron_tools"]=r.N("local_iron_skill");
            }
            opening.Metadata.Text["sector_quantities"]="Explicit synthetic resource access, opening stocks, labor and renewal rates; geographical classes do not constitute historical production statistics.";
        }

        internal static long Plan(MonthInput input,RegionSpec r,Account a,Record previous,Record local,
            DomainPlan plan,IndustrySettlement work,Record window=null,long? dailyOffer=null,Record extraction=null,
            List<string> reserve=null)
        {
            if(r.N("sector_enabled")==0)return 0;
            long labor=dailyOffer??a.NonfarmWorkers;
            long crew=window==null?Math.Min(labor,(labor+2)/3):Math.Min(labor,window.N("prod_sector_slots"));
            string address="region:"+r.Id;
            bool pressure=a.Grain<2*a.Need || a.Shortfall>0;
            long available=crew;
            var remaining=new Dictionary<string,long>(a.SectorStock,StringComparer.Ordinal);
            long Used(string k,long n)
            {
                long take=Math.Min(n,Units(remaining,k));
                remaining[k]=Units(remaining,k)-take;
                if(take>0)work.SectorUsed[k]=Units(work.SectorUsed,k)+take;
                return take;
            }

            // Released food is measured in common ration units. Preserve breeding stock.
            // Daily-world meals and preservation already draw on the real
            // stock. Neither a workshop preview nor its close may reissue it.
            bool daily=window!=null || dailyOffer.HasValue;
            if(!daily)foreach(var k in new[]{"fish","livestock"})
            {
                long need=pressure?Math.Max(0,2*a.Need-a.Grain-work.FoodDelivered):0;
                long cap=k=="fish"?Stock(a,k):Math.Max(0,Stock(a,k)-1);
                long eaten=Used(k,Math.Min(need,cap));
                if(eaten>0){work.FoodInputs[k]=eaten;work.FoodDelivered+=eaten;}
            }
            var delivered=new Fact{Topic="regional_supplies_delivered",Subject=r.Id,
                Basis="regional-industry/"+r.Id+"/"+input.Month.ToString(System.Globalization.CultureInfo.InvariantCulture)};
            if(a.PublicBacklog>0 || a.Shortfall>0 || a.CareMedicine<1)
                delivered.Numbers["medicine"]=Used("medicine",Math.Max(0,r.N("medicine_care_slots")-a.CareMedicine));
            if(a.PublicBacklog>0)
            {
                long kits=Math.Min(1,Math.Min(Units(remaining,"iron_tools"),Units(remaining,"timber")));
                delivered.Numbers["tools"]=Used("iron_tools",kits);
                delivered.Numbers["building_material"]=Used("timber",kits);
            }
            if(delivered.Numbers.Values.Sum()>0)plan.Facts.Add(delivered);

            long skill=previous.N("iron_skill",r.N("local_iron_skill"));
            long apprenticeship=previous.N("craft_practice");
            var lesson=input.Observations(address,"craft_report").Where(o=>
                o.Status=="received"&&o.ReceivedMonth<input.Month&&input.Month-o.SourceMonth<=5 &&
                o.Values.S("skill")=="ironworking"&&r.MarketContacts.Any(k=>o.Source=="region:"+k))
                .OrderByDescending(o=>o.SourceMonth).ThenBy(o=>o.Id,StringComparer.Ordinal).FirstOrDefault();
            if(skill==0&&lesson!=null&&available>0&&Units(remaining,"timber")>0&&ProductionClock.Limit(window,"practice",1)>0)
            {Used("timber",1);available--;apprenticeship++;if(apprenticeship>=2)skill=1;}
            local.Numbers["craft_practice"]=apprenticeship; local.Numbers["iron_skill"]=skill;

            // Candidates compete for the same crew. Persistent stocks and unmet uses affect priorities.
            var scores=new Dictionary<string,long>(StringComparer.Ordinal);
            var sourceWindow=extraction??window;
            bool timed=sourceWindow!=null && sourceWindow.Numbers.ContainsKey("extract/fish");
            long Limit(string k,long max)=>ProductionClock.Limit(window,k,
                timed && k!="iron_tools"?Math.Min(max,sourceWindow.N("extract/"+k)):max);
            foreach(string k in Raw)
            {
                long capacity=r.N("ecology/"+k);
                long source=timed?sourceWindow.N(dailyOffer.HasValue?"extract/"+k:"standing/"+k):
                    previous.N("standing/"+k,capacity);
                bool renewal=!timed && !dailyOffer.HasValue && input.MonthOfYear%3==0 && a.WaterPercent>=40;
                if(renewal&&k!="ore")source=Math.Min(capacity,source+1);
                local.Numbers["standing/"+k]=source;
                if(Limit(k,source)==0 || !timed && k=="livestock" && Stock(a,k)==0)continue;
                long preference=k=="fish"||k=="livestock"?(pressure?9:2):k=="medicine" && a.CareMedicine==0?7:
                    k=="timber" && a.PublicBacklog>0?6:k=="ore" && skill>0?5:k=="salt"?4:3;
                scores[k]=preference-2*Units(remaining,k);
            }
            // A new lesson cannot retroactively qualify this month's toolmaking.
            if(skill>0 && (!dailyOffer.HasValue || previous.N("iron_skill",r.N("local_iron_skill"))>0)
                && Units(remaining,"ore")>0 && Units(remaining,"timber")>0 && ProductionClock.Limit(window,"iron_tools",1)>0)
                scores["iron_tools"]=(a.PublicBacklog>0?10:5)-2*Units(remaining,"iron_tools");
            // Keep the remaining ranked food choices for a daily preview
            // only. A better feasible non-food bid ends this option.
            long spare=reserve!=null && dailyOffer.HasValue && timed && pressure
                ?Math.Min(labor-crew,sourceWindow.N("harvest_gap")):0;
            while((available>0 || spare>0) && scores.Count>0)
            {
                var pick=scores.OrderByDescending(k=>k.Value).ThenBy(k=>k.Key,StringComparer.Ordinal).First();
                if(pick.Value<=0)break;
                string k=pick.Key;
                if(available==0)
                {
                    if(k!="fish" && k!="livestock")break;
                    reserve.Add(k);
                    spare--;
                    scores[k]-=2;
                    if(--local.Numbers["standing/"+k]==0)scores.Remove(k);
                    continue;
                }
                if(k=="iron_tools"){Used("timber",1);Used("ore",1);}
                else local.Numbers["standing/"+k]--;
                work.SectorProduced[k]=Units(work.SectorProduced,k)+1;
                available--;scores[k]-=2;
                if(Limit(k,long.MaxValue)<=work.SectorProduced[k] ||
                    (k=="iron_tools"?(Units(remaining,"ore")==0 || Units(remaining,"timber")==0):
                    local.N("standing/"+k)==0))scores.Remove(k);
            }
            // Salted storage spares a perishable lot through the next period. Loss is a real stock debit.
            long storage=Units(remaining,"fish");
            if(!daily && storage>1){long salt=Used("salt",1);if(salt==0)Used("fish",1);}
            if(Units(work.SectorProduced,"iron_tools")>0)
                foreach(string dest in r.MarketContacts)
                {
                    var notice=new Signal{Sender=address,Recipient="region:"+dest,Topic="craft_report",Lag=1};
                    notice.Values.Text["skill"]="ironworking";notice.Values.Text["region"]=r.Id;
                    plan.Signals.Add(notice);
                }
            work.SectorWorkers=crew-available;
            return work.SectorWorkers;
        }
    }
}
