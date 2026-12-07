using System;
using System.Numerics;

namespace MingMo.Core
{
    // Physical rates in the synthetic opening. Both the workshop and the final
    // clearing use the same limits. No last-batch stock can be spun twice.
    public sealed class IndustryCapacity
    {
        public const int FiberPerWorker=3;
        public const int BastFiberPerWorker=2;
        public const int ExtraBastSpinningLabor=1;
        public long HarvestCeiling {get;private set;}
        public long RawCapacity {get;private set;}
        public int HarvestMonth {get;private set;}
        public long BastHarvestCeiling {get;private set;}
        public long BastRawCapacity {get;private set;}
        public long BastProcessingWater {get;private set;}
        public bool BastSpinningEnabled {get;private set;}
        public int BastHarvestMonth {get;private set;}
        public long Frames {get;private set;}

        public long HarvestLabor(long units){return HarvestLabor(units,FiberPerWorker);}
        public long BastHarvestLabor(long units){return HarvestLabor(units,BastFiberPerWorker);}
        private static long HarvestLabor(long units,int productivity)
        {
            if(units<0)throw new ArgumentOutOfRangeException(nameof(units));
            return units/productivity+(units%productivity==0?0:1);
        }

        public long RequiredLabor(IndustrySettlement work)
        {
            return checked(HarvestLabor(work.FiberProduced)+BastHarvestLabor(work.BastFiberProduced)+
                work.YarnProduced+ExtraBastSpinningLabor*work.BastFiberUsed+work.ClothProduced);
        }

        private static long AdjustedHarvest(long raw,long water,int harvestMonth,int monthOfYear)
        {
            if(raw<0||water<0||water>100||harvestMonth<0||harvestMonth>12)
                throw new InvalidOperationException("Invalid harvest capacity or seasonal water share");
            return harvestMonth==monthOfYear?(long)((BigInteger)raw*water/100):0;
        }

        public static IndustryCapacity For(MonthInput input,string regionId)
        {
            var region=input.Opening.Regions[regionId];
            input.Land.TryGetValue(regionId,out var land);
            input.Environment.Rows.TryGetValue("region/"+regionId,out var water);
            var result=new IndustryCapacity{
                Frames=region.N("textile_frames"),
                BastProcessingWater=water?.N("bast_processing_water")??0,
                HarvestMonth=checked((int)(land?.N("fiber_harvest_month")??0)),
                BastHarvestMonth=checked((int)(land?.N("bast_harvest_month")??0)),
                RawCapacity=checked(FiberPerWorker*(land?.N("fiber_land_units")??0)),
                BastRawCapacity=checked(BastFiberPerWorker*Math.Min(land?.N("bast_land_units")??0,
                    water?.N("bast_established_units")??0))};
            long enabled=input.Options.Parameters.TryGetValue("nonfarm",out var workshop)
                ?workshop.N("bast_spinning_enabled",1):1;
            if(enabled<0||enabled>1||result.Frames<0||result.BastProcessingWater<0)
                throw new InvalidOperationException("Invalid textile permission, frame capacity or processing-water allocation");
            result.BastSpinningEnabled=enabled==1;
            if(input.Options.Parameters.TryGetValue("nonfarm/raw/"+regionId,out var limit))
                result.RawCapacity=Math.Min(result.RawCapacity,limit.N("harvest_capacity",result.RawCapacity));
            result.HarvestCeiling=AdjustedHarvest(result.RawCapacity,water?.N("fiber_water_percent")??0,
                result.HarvestMonth,input.MonthOfYear);
            result.BastHarvestCeiling=AdjustedHarvest(result.BastRawCapacity,water?.N("bast_water_percent")??0,
                result.BastHarvestMonth,input.MonthOfYear);
            return result;
        }
    }
}
