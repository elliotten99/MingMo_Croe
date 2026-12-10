using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // A controlled experimental distribution of an existing qualified population.
    // Counts are specified for every active region and never add population or authority.
    internal static class PopulationOpening
    {
        const string Source = "synthetic_clerical_distribution_v1";
        const string Prefix = "initial_clerical/";

        internal static void Configure(Opening opening, WorldOptions options)
        {
            if(!options.Parameters.TryGetValue("population_composition",out var setting) || setting.N("enabled")!=1)return;
            if(setting.Numbers.TryGetValue("opening_year",out var year) && year!=opening.StartYear)
                throw new ArgumentException("Composition data belongs to another opening year.");
            foreach(var key in setting.Numbers.Keys.Where(k=>k.StartsWith(Prefix,StringComparison.Ordinal)))
                if(!opening.Regions.ContainsKey(key.Substring(Prefix.Length)))
                    throw new ArgumentException("Unknown region in occupational composition: "+key);
            foreach(var region in opening.Regions.Values)
            {
                if(!setting.Numbers.TryGetValue(Prefix+region.Id,out var count) || count<0)
                    throw new ArgumentException("Missing or negative explicit clerical group: "+region.Id);
                long dependent=checked(region.People*region.N("dependent_share_bp"))/10000;
                long qualified=checked((region.People-dependent)*region.N("initial_qualified_bp"))/10000;
                if(count>qualified)throw new ArgumentException("Clerical group exceeds existing qualified residents: "+region.Id);
                region.Numbers["initial_clerical_qualified"]=count;
            }
            opening.Metadata.Numbers["population_composition_enabled"]=1;
        }

        internal static void AddEvidence(Opening opening, SortedDictionary<string,Record> catalog)
        {
            if(opening.Metadata.N("population_composition_enabled")!=1)return;
            var source=new Record();
            source.Text["id"]=Source;source.Text["kind"]="source";source.Text["title"]="合成地区职业构成对照";
            source.Text["material_kind"]="synthetic_procedure";source.Text["classification"]="synthetic";
            source.Text["locator"]="PopulationOpening.Configure, synthetic-clerical-opening/1";
            source.Text["material_time"]="仅适用于所选开局";source.Text["material_place"]="输入列明的地区";
            source.Text["supports"]="合成开局的文书职业子集对照";
            source.Text["limits"]="当地实际文书人数、历史资格、代理权限均未校准";
            source.Text["numeric_historical_status"]="unknown";
            catalog.Add("source/"+Source,source);
            foreach(var region in opening.Regions.Values)
            {
                string id="composition/"+region.Id+"/initial_clerical";
                var row=new Record();row.Text["id"]=id;row.Text["kind"]="binding";row.Text["domain"]="occupation";
                row.Text["classification"]="synthetic_aggregate_opening";row.Text["evidence_class"]="model_parameter";
                row.Text["numeric_historical_status"]="unknown";row.Text["region"]=row.Text["region_scope"]=region.Id;
                row.Text["time_scope"]="selected opening only";row.Text["unit"]="qualified_residents";
                row.Text["locator"]="population_composition/"+Prefix+region.Id;row.Text["quality_level"]="synthetic_unfitted";
                row.Numbers["model_year_first"]=row.Numbers["model_year_last"]=opening.StartYear;
                row.Numbers["opening"]=region.N("initial_clerical_qualified");row.Refs.Add(Source);catalog.Add(id,row);
            }
        }
    }
}
