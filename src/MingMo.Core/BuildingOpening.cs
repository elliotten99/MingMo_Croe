using System;
using System.Collections.Generic;

namespace MingMo.Core
{
    // This optional scenario supplies region-level stocks. Counts and service capacities
    // have different units and neither is a census of late-Ming buildings.
    internal static class BuildingOpening
    {
        internal const string Source="synthetic_regional_buildings_v1";
        internal static readonly string[] Families={"housing","granary","public_service","waterworks"};
        private static long RoundUp(long quantity,long capacity) =>
            quantity/capacity+(quantity%capacity==0?0:1);

        internal static void Configure(Opening opening,WorldOptions options)
        {
            if(!options.Parameters.TryGetValue("building_assets",out var setting) || setting.N("enabled")!=1)return;
            opening.Metadata.Text["building_opening"]="regional-buildings/1";
            foreach(var r in opening.Regions.Values)
            {
                ConfigureFamily(r,"housing",RoundUp(r.People,4),4,"building","resident_place");
                ConfigureFamily(r,"granary",RoundUp(Math.Max(r.Grain,r.NeedPerMonth*3),32),32,"building","grain_unit");
                ConfigureFamily(r,"public_service",RoundUp(r.N("qualified_service_slots"),2),2,"building","service_slot");
                ConfigureFamily(r,"waterworks",r.N("irrigation_asset_units"),1,"segment","water_units_per_period");
                r.Text["asset/waterworks/segment"]="synthetic-reach/"+r.Basin+"/"+r.Id;
                // A named regional reach contains aggregate segments, never individual facilities.
                r.Numbers["asset/housing/work_loss_bp"]=2500;
            }
            AssetExposureRules.ConfigureProfiles(opening);
        }

        private static void ConfigureFamily(RegionSpec r,string family,long units,long capacity,string countUnit,string serviceUnit)
        {
            string key="asset/"+family+"/";
            r.Numbers[key+"opening"]=units;
            r.Numbers[key+"capacity_per_unit"]=capacity;
            r.Numbers[key+"damaged_capacity_bp"]=5000;
            r.Text[key+"basis"]="binding/"+r.Id+"/asset/"+family;
            r.Text[key+"unit"]=countUnit;
            r.Text[key+"capacity_unit"]=serviceUnit;
        }

        internal static void AddEvidence(Opening opening,SortedDictionary<string,Record> catalog)
        {
            if(opening.Metadata.S("building_opening")!="regional-buildings/1")return;
            var source=new Record();
            source.Text["id"]=Source;
            source.Text["kind"]="source";
            source.Text["title"]="第一关地区建筑持有与服务容量合成开局 v1";
            source.Text["material_kind"]="synthetic_procedure";
            source.Text["classification"]="synthetic";
            source.Text["locator"]="BuildingOpening.Configure and ConfigureFamily, regional-buildings/1";
            source.Text["material_place"]="19个合成地区开局";
            source.Text["material_time"]="仅适用于所选开局年";
            source.Text["supports"]="地区分类型数量及容量的实验输入";
            source.Text["limits"]="实际地点建筑构成、栋数、占住、库容、受灾比例及劳力损耗均待考";
            source.Text["numeric_historical_status"]="unknown";
            catalog.Add("source/"+Source,source);
            foreach(var r in opening.Regions.Values)
            foreach(var family in Families)
            {
                string key="asset/"+family+"/";
                var record=new Record();
                record.Text["id"]=r.S(key+"basis");
                record.Text["kind"]="binding";
                record.Text["domain"]="asset/"+family;
                record.Text["region"]=r.Id;
                record.Text["evidence_class"]="model_parameter";
                record.Text["numeric_historical_status"]="unknown";
                record.Text["classification"]="synthetic_aggregate_opening";
                record.Text["region_scope"]=r.Id;
                record.Text["time_scope"]="selected opening only";
                record.Text["locator"]="BuildingOpening.Configure/"+family;
                record.Text["unit"]=r.S(key+"unit");
                record.Text["capacity_unit"]=r.S(key+"capacity_unit");
                record.Text["quality_level"]="synthetic_unfitted";
                record.Text["segment_group"]=r.S(key+"segment");
                record.Numbers["model_year_first"]=opening.StartYear;
                record.Numbers["model_year_last"]=opening.StartYear;
                record.Numbers["opening"]=r.N(key+"opening");
                record.Numbers["capacity_per_unit"]=r.N(key+"capacity_per_unit");
                record.Numbers["damaged_capacity_bp"]=r.N(key+"damaged_capacity_bp");
                foreach(var field in r.Numbers)
                    if(field.Key.StartsWith(key,StringComparison.Ordinal))
                        record.Numbers[field.Key.Substring(key.Length)]=field.Value;
                record.Refs.Add(Source);
                catalog.Add(record.S("id"),record);
            }
        }
    }
}
