using System;

namespace MingMo.Core
{
    // The same physical ceilings are used by the shop planner and by final clearing.
    public sealed class IndustryCapacity
    {
        public const int FiberPerWorker=3;
        public long HarvestCeiling {get;private set;}
        public long RawCapacity {get;private set;}
        public long Frames {get;private set;}
        public int HarvestMonth {get;private set;}
        public long HarvestLabor(long units)
        {
            if(units<0)throw new ArgumentOutOfRangeException(nameof(units));
            return units/FiberPerWorker+(units%FiberPerWorker==0?0:1);
        }

        public static IndustryCapacity For(MonthInput input,string regionId)
        {
            var r=input.Opening.Regions[regionId];
            input.Land.TryGetValue(regionId,out var land);
            long plots=land?.N("fiber_land_units")??0;
            long frames=r.N("textile_frames");
            int harvest=checked((int)(land?.N("fiber_harvest_month")??0));
            long raw=checked(FiberPerWorker*plots);
            if(input.Options.Parameters.TryGetValue("nonfarm/raw/"+regionId,out var limit))
                raw=Math.Min(raw,limit.N("harvest_capacity",raw));
            input.Environment.Rows.TryGetValue("region/"+regionId,out var row);
            long water=row?.N("fiber_water_percent")??0;
            if(raw<0||frames<0||water<0||water>100||harvest<0||harvest>12)
                throw new InvalidOperationException("Invalid workshop or harvest capacity");
            return new IndustryCapacity{Frames=frames,HarvestMonth=harvest,RawCapacity=raw,
                HarvestCeiling=harvest==input.MonthOfYear?checked(raw*water)/100:0};
        }
    }
}
