using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;
using static MingMo.Core.Continuity.GardenClock;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private readonly SortedSet<string> gardenSites=new SortedSet<string>(StringComparer.Ordinal);

        private void OpenGarden(DomainState frame)
        {
            gardenSites.UnionWith(GardenClock.Sites(options,opening));
            if(gardenSites.Count==0)return;
            if(!soilEnabled || !seasonalProvision)
                throw new ArgumentException("A short crop needs the local field, soil and meal horizon.");
            foreach(string id in gardenSites)frame.Rows.Add(Plot(id),GardenClock.Opening());
        }

        // Only an actual household shortfall after ordinary meals can use
        // this store. It never enters the merchant, tax or wage-grain pool.
        private long PrepareGardenMeal(Account holder,RationPosting meal,long gap)
        {
            if(!gardenSites.Contains(holder.Id))return 0;
            long stock=holder.N(Stock), served=Math.Min(stock,gap);
            if(served<0)throw new InvalidOperationException("Negative garden ration");
            meal.Quantities[Stock]=stock-served;
            meal.Quantities[Meal]=served;
            meal.Quantities[Eaten]=checked(holder.N(Eaten)+served);
            meal.Quantities["garden_meal_lot"]=served==0?0:holder.N(Lot);
            return served;
        }

        private static long DescribeGardenMeal(Account holder,Fact fact)
        {
            if(!holder.Numbers.ContainsKey(Meal))return 0;
            long served=holder.N(Meal);
            fact.Numbers["garden_grain"]=served;
            if(served>0)fact.Refs.Add(Key("garden",holder.Id,Number(holder.N("garden_meal_lot"))));
            return served;
        }

        private void PlanGarden(int day,string id,WorldState closed,DomainState plan,RationPosting meal)
        {
            var p=WorldSave.Copy(closed.Domains[DayFrame].Rows[Plot(id)]);
            plan.Rows.Add(Plot(id),p);
            var holder=closed.Accounts[id];
            long committed=Orders(plan).Where(o=>o.S("seller")==id && o.N("dispatched_day")==day)
                .Sum(o=>o.N("held_grain"));
            long tagged=0;
            foreach(string bucket in new[]{"restricted","unverified","business"})
                tagged=checked(tagged+holder.N(StockBook+"grain/"+bucket+"/units"));
            var local=plan.Rows["local/"+id];
            // No borrowed, earmarked or commercial grain. Excluding even
            // tagged stock just eaten makes this a conservative lower bound.
            long food=Math.Max(local.N("need"),committed>0?plan.Rows[Pantry+id].N("reserve"):0);
            p.Numbers["seed_protected"]=food;
            p.Numbers["seed_free"]=Math.Max(0,checked(meal.Grain-committed-tagged-food));
            p.Numbers["seed_after_meal"]=meal.Grain;
            p.Numbers["seed_excluded"]=checked(committed+tagged);
            p.Numbers["stock"]=meal.Quantities[Stock];
            p.Numbers["eaten_today"]=meal.Quantities[Meal];
        }

        private void ScheduleGarden(DomainState plan,Action<int,int,string,Action> at)
        {
            foreach(string id in gardenSites)
            {
                long use=plan.Rows[Plot(id)].N("seed_today");
                if(use==0)continue;
                // A separate loss of edible grain when seed is soaked. A failed
                // sowing cannot refund this material or post it as a meal.
                at(HouseholdMeal,4,"garden/soak/"+id,()=>
                {
                    var a=state.Accounts[id];
                    if(a.Grain<use || use<0 || use>plan.Rows[Plot(id)].N("seed_free"))
                        throw new InvalidOperationException("Missing seed grain");
                    a.Grain-=use;
                    Add(a,Seed,use);
                });
            }
        }

        private static void GardenCustody(Record totals,Account a)
        {
            // Like provisions, seed is a separately identified physical use.
            // Household intake and nutrition never include this line.
            Add(totals,"grain",a.N(Stock));
            Add(totals,"consumed",a.N(Seed));
            foreach(string key in new[]{Stock,Seed,Harvest,Eaten})Add(totals,key,a.N(key));
        }

        private void CloseGarden(int day,DomainState frame)
        {
            if(gardenSites.Count==0)return;
            var facts=day%30==0?new List<Fact>():null;
            foreach(string id in gardenSites)CloseGardenSite(day,frame,id,facts);
            if(facts!=null)state.Batches[day/30].Facts.Add("garden",facts);
        }

        private void CloseGardenSite(int day,DomainState frame,string id,List<Fact> facts)
        {
            var p=frame.Rows[Plot(id)];
            var local=frame.Rows["local/"+id];
            var holder=state.Accounts[id];
            long gross=p.N("harvest_today");
            if(gross>0)
            {
                if(day!=p.N("last_day") || day%30!=0 || holder.N(Stock)!=0 || gross>p.N("potential"))
                    throw new InvalidOperationException("Unexpected short harvest");
                holder.Numbers[Stock]=gross;
                holder.Numbers[Lot]=day;
                Add(holder,Harvest,gross);
                holder.Produced=checked(holder.Produced+gross);
            }
            var n=p.Numbers;
            n["stock"]=holder.N(Stock);
            n["seed_total"]=holder.N(Seed);
            n["harvest_total"]=holder.N(Harvest);
            n["eaten_total"]=holder.N(Eaten);
            if(p.S("state")=="stored" && n["stock"]==0)p.Text["state"]="eaten";
            if(day%30!=0)return;
            var batch=state.Batches[day/30];
            var water=batch.Facts["environment"].Single(f=>f.Subject==id && f.Topic=="region_environment_settled");
            var grain=batch.Facts["environment"].Single(f=>f.Subject==id && f.Topic=="field_work");
            var land=batch.Land[id];
            long Sum(string key)=>checked(water.N("grain_period_water_"+key)+water.N("fiber_period_water_"+key)+
                water.N("bast_period_water_"+key)+p.N("month_"+key));
            if(Sum("need")!=water.N("water_need") || Sum("used")!=water.N("water_used") ||
                p.N("area")>land.N("unaffected_land_units") || p.N("area")>land.N("grain_land_units") ||
                grain.N("cycle_area")+p.N("area")>land.N("grain_land_units") ||
                p.N("month_used")>p.N("month_need") ||
                p.N("month_work")>p.N("month_held")*WorkLength)
                throw new InvalidOperationException("Household short crop double counted an input");
            var fact=new Fact{Topic="household_short_crop",Subject=id,Basis=Key("garden",id,Number(day))};
            foreach(var item in n)fact.Numbers.Add(item.Key,item.Value);
            foreach(var item in p.Text)fact.Text.Add(item.Key,item.Value);
            fact.Numbers["grain_right"]=land.N("grain_land_units");
            fact.Numbers["main_area"]=local.N("prod_area");
            fact.Numbers["main_cycle_area"]=grain.N("cycle_area");
            fact.Numbers["main_harvest"]=batch.Regions[id].Produced;
            fact.Refs.Add(batch.Id);
            facts.Add(fact);
        }

        private void ValidateGarden(DomainState frame)
        {
            foreach(string id in gardenSites)ValidateGardenSite(frame,id);
        }

        private void ValidateGardenSite(DomainState frame,string id)
        {
            var a=state.Accounts[id];
            if(!frame.Rows.TryGetValue(Plot(id),out var p) || p.N("day")!=state.Day ||
                p.N("stock")!=a.N(Stock) || p.N("harvest_total")!=a.N(Harvest) ||
                p.N("eaten_total")!=a.N(Eaten) || p.N("seed_total")!=a.N(Seed) ||
                p.N("stock")<0 || p.N("seed_total")<0 || p.N("eaten_total")<0 ||
                checked(p.N("stock")+p.N("eaten_total"))!=p.N("harvest_total") ||
                p.N("area")<0 || p.N("occupied")>p.N("area") ||
                p.N("month_need")<p.N("month_used") || p.N("water_need")<p.N("water_used") ||
                p.N("used_today")>frame.Rows["local/"+id].N("water_used") ||
                p.N("area")>state.Domains["land"].Rows["area/"+id].N("unaffected_land_units") ||
                p.N("area")>0 && (p.N("seed_lot")<=0 || p.N("seed_lot")>p.N("seed_total") ||
                    p.N("seed_lot")>p.N("free_at_sowing") || p.N("basis_day")+1!=p.N("sowing_day") ||
                    p.N("free_at_sowing")!=p.N("after_meal_at_sowing")-p.N("excluded_at_sowing")-p.N("held_meal_at_sowing") ||
                    p.N("crew_at_sowing")<p.N("planned_crew") || p.N("prior_water_use")<=0 ||
                    p.N("main_cut")<=p.N("last_day") || p.N("last_day")-p.N("sowing_day")+1!=p.N("duration")))
                throw new InvalidDataException("Unreconciled household short crop at "+id);
        }

        // Partial work is observable. The next water reading, crop outcome
        // and next meal remain private until their own physical cutoffs.
        private void ReadGardenTime(DomainState view)
        {
            foreach(string id in gardenSites)ReadGardenSite(view,id);
        }

        private void ReadGardenSite(DomainState view,string id)
        {
            var old=LatestClose.Domains[DayFrame].Rows[Plot(id)];
            var line=WorldSave.Copy(old);
            view.Rows.Add(Plot(id),line);
            var a=state.Accounts[id];
            line.Numbers["stock"]=a.N(Stock);
            line.Numbers["seed_total"]=a.N(Seed);
            line.Numbers["eaten_total"]=a.N(Eaten);
            if(secondInDay<Morning)return;
            var p=reservedDay.Rows[Plot(id)];
            var n=line.Numbers;
            n["day"]=Day+1;
            foreach(string key in new[]{"area","occupied","workers","decision_day","sowing_day","last_day","main_cut",
                "prior_yield","forecast_gap","potential","planned_crew","available_area","reference_area","soil_bp"})
                n[key]=p.N(key);
            bool first=p.N("sowing_day")==Day+1;
            if(first)
                foreach(string key in new[]{"prepare_seconds","sow_seconds","tend_seconds","reap_seconds",
                    "lot_harvest","lot_work_bp","lot_water_bp","seed_lot"})n[key]=0;
            line.Text["stage"]=p.S("stage");
            line.Text["state"]=p.N("occupied")>0?"working":p.S("state");
            long workers=p.N("workers");
            long loss=FarmLost(id,Day+1,secondInDay);
            long worked=workers*(ProductiveSeconds(secondInDay)-loss);
            n["worked_today"]=worked;
            n["stopped_today"]=workers*loss;
            n["work_seconds"]=(first?0:old.N("work_seconds"))+worked;
            n["lost_seconds"]=(first?0:old.N("lost_seconds"))+workers*loss;
            n["missed_seconds"]=(first?0:old.N("missed_seconds"));
            if(p.N("occupied")>0)
            {
                n["missed_seconds"]+=(p.N("planned_crew")-workers)*ProductiveSeconds(secondInDay);
                Add(line,p.S("stage")+"_seconds",worked);
            }
            n["need_today"]=secondInDay>=FieldClose?p.N("need_today"):0;
            n["used_today"]=secondInDay>=FieldClose?p.N("used_today"):0;
            n["eaten_today"]=secondInDay>=HouseholdMeal?a.N(Meal):0;
            n["seed_today"]=secondInDay>=HouseholdMeal?p.N("seed_today"):0;
            foreach(string key in new[]{"seed_free","seed_after_meal","seed_excluded","seed_protected"})
                if(secondInDay>=HouseholdMeal)n[key]=p.N(key);
                else n.Remove(key);
            if(first)
                foreach(string key in new[]{"basis_day","prior_water_use","crew_at_sowing","opening_at_sowing",
                    "after_meal_at_sowing","excluded_at_sowing","held_meal_at_sowing","free_at_sowing","seed_lot"})
                    if(secondInDay>=HouseholdMeal)n[key]=p.N(key);
                    else n.Remove(key);
            n["harvest_today"]=0;
            n["water_need"]=(first?0:old.N("water_need"))+n["need_today"];
            n["water_used"]=(first?0:old.N("water_used"))+n["used_today"];
            long Month(string key)=>Day%30==0?0:old.N(key);
            n["month_need"]=Month("month_need")+n["need_today"];
            n["month_used"]=Month("month_used")+n["used_today"];
            n["month_work"]=Month("month_work")+worked;
            n["month_held"]=Month("month_held")+workers;
            n["month_seed"]=Month("month_seed")+n["seed_today"];
            n["month_meals"]=Month("month_meals")+n["eaten_today"];
            n["month_harvest"]=Month("month_harvest");
            n["field_need"]=Month("field_need")+(p.N("occupied")>0 && secondInDay>=FieldClose ?
                reservedDay.Rows["local/"+id].N("water_need"):0);
            var budget=view.Rows["labour/"+id];
            budget.Numbers["garden_workers"]=workers;
            budget.Numbers["garden_seconds"]=worked;
            Add(budget,"weather_idle_seconds",workers*loss);
            if(budget.N("unused")<0)throw new InvalidOperationException("Simultaneous household shifts");
        }
    }
}
