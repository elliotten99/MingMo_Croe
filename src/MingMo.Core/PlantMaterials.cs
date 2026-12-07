using System;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace MingMo.Core
{
    // Pure regional crop choices. This module holds no inventory or population.
    // Names in historical texts do not identify a modern botanical species here.
    public static class PlantMaterials
    {
        public const int BastPerLand = 2; // Explicit synthetic cut yield, not a source estimate.
        private static void Need(bool ok,string why){if(!ok)throw new ArgumentException(why);}
        private static long Ratio(long n,long a,long b){Need(n>=0&&a>=0&&b>0,"Invalid plant ratio");return checked((long)((BigInteger)n*a/b));}
        public static void Configure(RegionSpec region,long landCapacity,int startMonth,int[] harvestMonths,string sourceRef,string locality)
        {
            Need(region!=null&&landCapacity>0&&landCapacity<=region.People,"Invalid limited bast scenario area");
            region.Numbers["bast_crop_enabled"]=1;region.Numbers["bast_crop_extrapolation"]=0;
            region.Numbers["bast_land_units"]=landCapacity;region.Numbers["bast_start_month"]=startMonth;
            region.Text["bast_harvest_months"]=string.Join(",",harvestMonths.Select(n=>n.ToString(CultureInfo.InvariantCulture)));
            region.Numbers["bast_water_need_bp"]=12500;region.Numbers["bast_establishment_labor_per_land"]=1;
            region.Numbers["bast_food_reserve_months"]=1;region.Numbers["bast_min_water_percent_to_plant"]=35;
            region.Text["bast_source_ref"]=sourceRef;region.Text["bast_locality"]=locality;
            region.Text["bast_process_basis"]="naifu_ramie_process";region.Text["bast_species"]="synthetic_ramie_reference";
            region.Text["bast_numeric_basis"]="synthetic";
            Validate(region);
        }
        public static bool Enabled(RegionSpec r){return r.N("bast_crop_enabled")==1;}
        public static int[] Harvests(RegionSpec r)
        {
            Need(r.Text.TryGetValue("bast_harvest_months",out var text),"Unknown bast harvest calendar");
            var months=text.Split(',').Select(s=>int.Parse(s,CultureInfo.InvariantCulture)).ToArray();
            Need(months.Length>0&&months.All(m=>m>=1&&m<=12)&&months.Distinct().Count()==months.Length&&months.SequenceEqual(months.OrderBy(m=>m)),"Invalid bast cut calendar");return months;
        }
        public static void Validate(RegionSpec r)
        {
            long enabled=r.N("bast_crop_enabled");Need(enabled==0||enabled==1,"Invalid bast scenario switch");if(enabled==0)return;
            foreach(string key in new[]{"bast_land_units","bast_start_month","bast_water_need_bp","bast_establishment_labor_per_land","bast_food_reserve_months","bast_min_water_percent_to_plant"})Need(r.Numbers.ContainsKey(key)&&r.N(key)>=0,"Missing explicit bast parameter: "+key);
            var cuts=Harvests(r);Need(r.N("bast_land_units")>0&&r.N("bast_start_month")>=1&&r.N("bast_start_month")<cuts[0]&&r.N("bast_water_need_bp")>0&&r.N("bast_water_need_bp")<=40000&&r.N("bast_establishment_labor_per_land")>0&&r.N("bast_min_water_percent_to_plant")<=100,"Invalid bast field inputs");
            bool local=r.Id=="southeast"&&r.S("bast_source_ref")=="minshu_fujian_bast_textiles"&&r.S("bast_locality")=="福建材料样区";
            Need(local||r.N("bast_crop_extrapolation")==1,"A local bast reference cannot enable other regions implicitly");
            Need(r.S("bast_process_basis")=="naifu_ramie_process"&&r.S("bast_numeric_basis")=="synthetic","Crop process and numerical assumptions must be explicit");
        }
        public static Record Choose(RegionSpec r,long operatingHolding,long cottonWanted,long bastInputRequested,Account local)
        {
            Validate(r);Need(operatingHolding>=0&&cottonWanted>=0&&bastInputRequested>=0&&local!=null,"Invalid local crop proposal");
            long bast=0;
            if(Enabled(r)&&bastInputRequested>0&&local.People>0&&local.Grain>=(BigInteger)local.Need*r.N("bast_food_reserve_months")&&local.WaterPercent>=r.N("bast_min_water_percent_to_plant"))
            {
                long wanted=bastInputRequested/BastPerLand+(bastInputRequested%BastPerLand==0?0:1);
                long affordable=local.AbleWorkers/r.N("bast_establishment_labor_per_land");
                bast=Math.Min(Math.Min(wanted,affordable),Math.Min(operatingHolding,r.N("bast_land_units")));
            }
            var choice=new Record();choice.Numbers["bast_land_units"]=bast;
            choice.Numbers["fiber_land_units"]=Math.Min(cottonWanted,operatingHolding-bast);
            choice.Numbers["bast_input_requested"]=bastInputRequested;return choice;
        }
        // A second cut uses the existing established stand, not another new plot.
        public static Record Calendar(RegionSpec r,int year,int month)
        {
            var result=new Record();if(!Enabled(r))return result;Validate(r);var cuts=Harvests(r);
            int index=Array.FindIndex(cuts,m=>m>=month);if(index<0)index=cuts.Length-1;
            int start=index==0?checked((int)r.N("bast_start_month")):cuts[index-1]+1;
            result.Numbers["bast_start_month"]=start;result.Numbers["bast_harvest_month"]=cuts[index];
            result.Numbers["bast_cycle"]=checked(year*100+index+1);result.Numbers["bast_first_start_month"]=r.N("bast_start_month");
            result.Numbers["bast_establishment_labor_per_land"]=r.N("bast_establishment_labor_per_land");
            result.Numbers["bast_water_need_bp"]=r.N("bast_water_need_bp");return result;
        }
        public static long WaterWeight(Record land)
        {
            long bast=land.N("bast_active_units"),bp=land.N("bast_water_need_bp");
            Need(bast>=0&&bp>=0,"Invalid bast water weight");return checked(bast*bp);
        }
        public static long ProcessingDemand(long requested,long openingBast)
        {Need(requested>=0&&openingBast>=0,"Invalid processing stock or request");return Math.Min(requested,openingBast);}
    }
}
