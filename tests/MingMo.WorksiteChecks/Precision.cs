using MingMo.Core;

internal static partial class Program
{
    static void Precision()
    {
        const int shift = 8 * 3600, month = 30 * shift;
        var allocate = Clock<AllocateField>("Allocate");
        // A maintenance shift and preparation have already left only 29
        // field days. Neither that work nor a partial weather day is zero.
        long Cut(long seconds, long workers, long? prior = null, long shop = 0)
        {
            var window = new Record { Text = { ["prod_stage"]="harvest" }, Numbers = {
                ["prod_days"]=30, ["prod_area"]=310, ["prod_net_days"]=38+30*shop,
                ["prod_industry_days"]=30*shop, ["prod_requested"]=shop,
                ["prod_farm_days"]=seconds/shift, ["prod_farm_remainder"]=seconds%shift } };
            if (prior.HasValue)
            {
                window.Numbers["prod_cycle_limit"]=prior.Value/month;
                window.Numbers["prod_cycle_seconds"]=prior.Value;
            }
            var facts = new List<EnvironmentFact>();
            long granted=allocate(window,workers,shop,310,"field",180,6,facts,out _);
            Check(granted==shop,"farm displaced the settled shop");
            return facts.Single().Values.GetValueOrDefault("cycle_seconds",-1L);
        }
        Check(Cut(29*shift,1)==29*shift,"29 actual field days were rounded to no work");
        Check(Cut(month+7,1)==month && Cut(month-1,2,shop:1)==month-1 &&
            Cut(shift,1,shop:1)==0 && Cut(shift,0)==0 && Cut(0,1)==0,
            "a partial shift bypassed housing, workshop or actual labor");
        Check(Cut(month,1,0)==0 && Cut(month,1,shift-1)==shift-1 &&
            Cut(shift-2,1,shift-1)==shift-2,"the weakest stage did not travel in seconds");

        var plot = new Sample(5);
        plot.Local.Grain=0;
        plot.Row.Text["prod_stage"]="growing";
        plot.Row.Numbers["prod_cycle_area"]=plot.Spec.N("land_units");
        plot.Row.Numbers["prod_cycle_limit"]=0;
        plot.Row.Numbers["prod_cycle_seconds"]=shift-1;
        var day=plot.Step(10,lost:2);
        Check(day.N("prod_farm")==1 && day.N("prod_stage_left_seconds")==shift-1,
            "a partial previous stage was discarded");
        Check(plot.Step(10).N("prod_stage_left_seconds")==1 && plot.Step(10).N("prod_farm")==0,
            "weather seconds or the exhausted ceiling were ignored");
        for(int d=4;d<=30;d++)plot.Step(10);
        Check(!plot.Step(10).Numbers.ContainsKey("prod_cycle_seconds"),"prior time leaked into a new crop");
        var sparse=new Sample(5);
        sparse.Local.Grain=sparse.Local.Fiber=0;
        long area=sparse.Spec.N("land_units"), planted=area*2/3;
        sparse.Row.Text["prod_stage"]="growing";
        sparse.Row.Numbers["prod_cycle_area"]=planted;
        sparse.Row.Numbers["prod_cycle_limit"]=0;
        sparse.Row.Numbers["prod_cycle_seconds"]=shift;
        sparse.Row.Numbers["prod_cycle_intensity"]=0;
        sparse.Row.Numbers["prod_cycle_intensity_seconds"]=shift;
        var wet=sparse.Step(10,lost:shift/2,standing:planted);
        Check(wet.N("prod_farm")==1 && wet.N("prod_farm_remainder")==shift/2 &&
            wet.N("prod_intensity_seconds")==shift/2*area/planted,
            "a sparse stand shed fractional work before the weather interruption");
        Console.WriteLine("PASS exact field seconds, earlier limits, weather, competing claims and renewal");
    }
}
