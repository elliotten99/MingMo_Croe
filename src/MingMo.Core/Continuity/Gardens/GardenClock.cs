using System;
using System.Collections.Generic;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // A switchable trial of a quicker cereal on a small part of an existing
    // grain area. No new land, named historical variety or opening seed stock.
    internal static class GardenClock
    {
        private const string Option="v5/garden";
        internal static string Plot(string id) => "garden/"+id;
        internal const string Stock="garden_stock", Meal="garden_meal", Lot="garden_lot_day",
            Seed="garden_seed_used", Harvest="garden_produced", Eaten="garden_eaten";
        private const int Period=ProductionClock.Period, Length=2*Period, Sow=5, Reap=10;
        private const int Share=20, SeedArea=6, CrewArea=4, Full=10000;
        private static readonly int Shift=World.ProductiveSeconds(World.SecondsPerDay);

        internal static Record Opening() => new Record
        {
            Text={["basis"]="synthetic-short-cereal/1",["seed_basis"]="ordinary_untagged_grain",
                ["parcel"]="unaffected_grain",["state"]="idle",["stage"]="none"},
            Numbers={["area_divisor"]=Share,["area_per_seed"]=SeedArea,["area_per_worker"]=CrewArea,
                ["duration"]=Length,["prepare_days"]=1,["sow_days"]=Sow-1,["reap_days"]=Reap,["day"]=0}
        };

        // Explicit trial permission only. A regional choice overrides the
        // world choice regardless of input order. Neither supplies any seed.
        internal static IEnumerable<string> Sites(WorldOptions options,Opening opening)
        {
            bool Enabled(string key,bool fallback)
            {
                if(!options.Parameters.TryGetValue(key,out var choice))return fallback;
                if(choice==null || choice.Text.Count!=0 || choice.Refs.Count!=0 || choice.Numbers.Count!=1 ||
                    choice.N("enabled",-1)<0 || choice.N("enabled")>1)
                    throw new ArgumentException("Expected "+key+" with enabled = 0 or 1.");
                return choice.N("enabled")==1;
            }

            const string prefix=Option+"/";
            foreach(string key in options.Parameters.Keys)
                if(key.StartsWith(prefix,StringComparison.Ordinal) && !opening.Regions.ContainsKey(key.Substring(prefix.Length)))
                    throw new ArgumentException("Unknown short crop region in "+key);
            bool all=Enabled(Option,false);
            foreach(string id in opening.Regions.Keys)
                if(Enabled(prefix+id,all))yield return id;
        }

        private static long Ceiling(long units,long per)=>units/per+(units%per==0?0:1);
        private static long Ratio(long actual,long target)=>
            target==0?0:(long)BigInteger.Min(Full,(BigInteger)actual*Full/target);

        // Use the same yield and soil scale as the main field, allowing at most
        // two of its reference growing periods. No fractional grain is posted.
        private static long Potential(RegionSpec cfg,long area,long soil)
        {
            var numerator=(BigInteger)cfg.YieldPerMonth*area*Length;
            var denominator=(BigInteger)cfg.N("land_units")*Math.Max(Length,cfg.CropCycleMonths*Period);
            return checked((long)(SoilClock.ApplyYield(numerator,soil)/denominator));
        }

        private static string Choose(int day,RegionSpec cfg,Opening opening,WorldState closed,Record local,Record plot,
            long cereal,long available)
        {
            string id=cfg.Id;
            var land=closed.Domains["land"].Rows["area/"+id];
            long gap=local.N("harvest_gap");
            plot.Numbers["decision_day"]=day;
            plot.Numbers["forecast_gap"]=gap;
            var previous=closed.Domains[World.DayFrame].Rows["local/"+id];
            plot.Numbers["prior_yield"]=previous.N("prod_last_yield");
            if(day%Period!=1 || local.N("harvest_cut")<=day+Length-1)return "too_late";
            // No start in an unknown opening crop. Require evidence of local
            // uptake in the previous growing window and a full season ahead.
            for(int i=0;i<Length/Period;i++)
            {
                int month=SeasonalWindow.At(opening,closed.Month+1+i).Season;
                if(!cfg.GrowingMonths.Contains(month) || cfg.HarvestMonths.Contains(month))return "outside_window";
            }
            if(gap==0 || plot.N("stock")>0)return "covered";
            if(available==0)return "no_crew";
            if(plot.N("seed_free")==0)return "no_seed";
            if(previous.N("prod_water_used")==0 || previous.N("frozen_water")>0)return "no_prior_water";
            var soil=closed.Domains[World.DayFrame].Rows[SoilClock.Row+id];
            long limit=Math.Min(cereal,land.N("unaffected_land_units")/Share);
            long area=Math.Min(limit,Math.Min(available*CrewArea,Math.Min(limit,plot.N("seed_free"))*SeedArea));
            if(area<=0)return "no_plot";
            // Size to the expected shortage when less land suffices. Retain
            // the main field if no whole food surplus is possible.
            while(area>1 && Potential(cfg,area-1,soil.N("yield_bp"))-Ceiling(area-1,SeedArea)>=gap)area--;
            long seed=Ceiling(area,SeedArea);
            long estimate=Potential(cfg,area,soil.N("yield_bp"));
            if(estimate<=seed)return "no_surplus";
            var n=plot.Numbers;
            n["area"]=area;
            n["reference_area"]=cfg.N("land_units");
            n["available_area"]=limit;
            n["sowing_day"]=day;
            n["last_day"]=day+Length-1;
            n["main_cut"]=local.N("harvest_cut");
            n["soil_bp"]=soil.N("yield_bp");
            n["planned_crew"]=Ceiling(area,CrewArea);
            n["potential"]=estimate;
            // Preserve the basis for this particular lot. Today's free grain
            // and available labour change on every following day.
            n["basis_day"]=closed.Day;
            n["prior_water_use"]=previous.N("prod_water_used");
            n["crew_at_sowing"]=available;
            n["opening_at_sowing"]=closed.Accounts[id].Grain;
            n["after_meal_at_sowing"]=plot.N("seed_after_meal");
            n["excluded_at_sowing"]=plot.N("seed_excluded");
            n["held_meal_at_sowing"]=plot.N("seed_protected");
            n["free_at_sowing"]=plot.N("seed_free");
            n["seed_today"]=seed;
            n["seed_lot"]=seed;
            foreach(string name in new[]{"prepare_seconds","sow_seconds","tend_seconds","reap_seconds","water_need","water_used",
                "work_seconds","lost_seconds","missed_seconds","lot_harvest","lot_work_bp","lot_water_bp"})
                n[name]=0;
            return "working";
        }

        // The proposal knows only the closed history, the day's finite
        // reservations, and the established local calendar. It cannot read
        // the pending day's actual weather, irrigation or output.
        internal static void Reserve(int day,RegionSpec cfg,Opening opening,WorldState closed,Record local,Record plot,
            ref long cereal,ref long available)
        {
            var n=plot.Numbers;
            n["day"]=day;
            n["seed_today"]=n["harvest_today"]=n["worked_today"]=n["stopped_today"]=0;
            n["need_today"]=n["used_today"]=n["workers"]=0;
            if(day%Period==1)
            {
                n["month_need"]=n["month_used"]=n["month_work"]=n["month_held"]=0;
                n["month_seed"]=n["month_harvest"]=n["month_meals"]=n["field_need"]=0;
            }
            if(day>plot.N("main_cut"))
            {
                n["area"]=0;
                plot.Text["state"]=day%Period==1?Choose(day,cfg,opening,closed,local,plot,cereal,available):plot.S("state");
            }
            long area=plot.N("area");
            if(area>cereal)throw new InvalidOperationException("Short cereal lost its land authority.");
            cereal-=area;
            n["occupied"]=0;
            plot.Text["stage"]=area==0?"none":"rest";
            if(area>0 && day<=plot.N("last_day"))
            {
                int age=checked((int)(day-plot.N("sowing_day"))+1);
                plot.Text["stage"]=age==1?"prepare":age<=Sow?"sow":age<=Length-Reap?"tend":"reap";
                n["occupied"]=area;
                n["workers"]=Math.Min(available,plot.N("planned_crew"));
                available-=n["workers"];
            }
            local.Numbers["garden_workers"]=n["workers"];
            local.Numbers["garden_taken"]=area;
            local.Numbers["garden_live"]=n["occupied"];
        }

        // Split only today's actual uptake. A missed watering opportunity is
        // lost. Dry days cannot borrow a later month's rain. Integer units are
        // assigned at the midpoint of each plot share of the field's demand.
        internal static void Finish(int day,RegionSpec cfg,Record plot,Record work)
        {
            checked
            {
                var n=plot.Numbers;
                n["month_seed"]+=plot.N("seed_today");
                n["month_meals"]+=plot.N("eaten_today");
                if(plot.N("occupied")==0)return;
                long crew=plot.N("workers"), lost=work.N("weather_farm_lost");
                long earned=crew*(Shift-lost);
                n["worked_today"]=earned;
                n["stopped_today"]=crew*lost;
                n["month_held"]+=crew;
                n["month_work"]+=earned;
                n["work_seconds"]+=earned;
                n["lost_seconds"]+=crew*lost;
                n["missed_seconds"]+=(plot.N("planned_crew")-crew)*Shift;
                n[plot.S("stage")+"_seconds"]+=earned;
                n["field_need"]+=work.N("water_need");
                long land=plot.N("reference_area");
                long due=(n["field_need"]*plot.N("area")+land/2)/land;
                long need=work.N("garden_need_today",due-n["month_need"]);
                long actual=work.N("garden_used_today",Math.Min(need,work.N("water_used")));
                if(need<0 || need>work.N("water_need"))throw new InvalidOperationException("Invalid plot uptake");
                n["need_today"]=need;
                n["used_today"]=actual;
                n["month_need"]+=need;
                n["month_used"]+=actual;
                n["water_need"]+=need;
                n["water_used"]+=actual;
                if(day!=plot.N("last_day"))return;
                long shift=plot.N("planned_crew")*Shift;
                long sow=Math.Min(Ratio(n["prepare_seconds"],shift),Ratio(n["sow_seconds"],shift*(Sow-1)));
                long tend=Ratio(n["tend_seconds"],shift*(Length-Sow-Reap));
                long reap=Ratio(n["reap_seconds"],shift*Reap);
                long labour=n["lot_work_bp"]=Math.Min(sow,Math.Min(tend,reap));
                long water=n["lot_water_bp"]=Ratio(n["water_used"],n["water_need"]);
                long potential=Potential(cfg,n["area"],n["soil_bp"]);
                long crop=(long)((BigInteger)potential*labour*water/(Full*Full));
                n["harvest_today"]=n["lot_harvest"]=crop;
                n["month_harvest"]+=crop;
                plot.Text["state"]=crop>0?"stored":water==0?"dry":sow==0?"missed_sowing":
                    tend==0?"untended":reap==0?"missed_reaping":"below_unit";
            }
        }

        internal static long Resting(WorldState closed,string id)
        {
            if(!closed.Domains.TryGetValue(World.DayFrame,out var frame) ||
                !frame.Rows.TryGetValue(Plot(id),out var p))return 0;
            return closed.Day>=p.N("last_day") && closed.Day<p.N("main_cut")?p.N("area"):0;
        }

        internal static void Project(Record plot,Record field)
        {
            field.Numbers["garden_taken"]=plot.N("area");
            field.Numbers["garden_need"]=plot.N("month_need");
            field.Numbers["garden_used"]=plot.N("month_used");
            field.Numbers["garden_held_days"]=plot.N("month_held");
        }
    }
}
