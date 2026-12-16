using System;
using System.Globalization;

namespace MingMo.Core.Continuity
{
    // Research inputs recur through Geography.Create on both new and restored
    // worlds. They modify finite physical inputs only, never the harvest.
    internal static class HuaiExperiment
    {
        public const string Scenario="panel/huai_v1";

        internal static void Configure(Opening o,WorldOptions options)
        {
            if(!options.Parameters.TryGetValue(Scenario,out var p)) return;
            if(Game.ReadBaseline(options)!=Game.WorldBaseline || !options.HistoryEnabled || !options.Shock ||
               o.StartYear!=1627 || o.Profile!="standard" || p==null || p.Numbers.Count!=2 ||
               p.Text.Count!=0 || p.Refs.Count!=0 ||
               !p.Numbers.TryGetValue("through_year",out long through) || through<1627 || through>1628 ||
               !p.Numbers.TryGetValue("stored",out long extra) || extra<0)
                throw new ArgumentException("Unknown synthetic Huai pressure window");
            var basin=o.Basins["huai_lower"];
            if(extra>basin.StorageCapacity-basin.OpeningWater)
                throw new ArgumentException("Additional water exceeds Huai reservoir space");
            basin.OpeningWater+=extra;
            o.Metadata.Numbers["synthetic_huai_initial_extra"]=extra;
            o.Metadata.Text["synthetic_huai_scope"]="Controlled 1627/28 basin and soil stress test. No historical magnitudes inferred.";
            for(int year=1627;year<=through;year++)
            {
                string y=year.ToString(CultureInfo.InvariantCulture);
                o.HistoryTemplates.Add("panel/"+y+"/dry",History.SyntheticPressure("jianghuai","huai_lower",
                    "recharge_loss_bp","panel/dry/"+y,year,2,year,12,8500));
                o.HistoryTemplates.Add("panel/"+y+"/ice",History.SyntheticPressure("jianghuai","jianghuai",
                    "freeze_water_bp","panel/ice/"+y,year,2,year,12,1800));
            }
        }
    }
}
