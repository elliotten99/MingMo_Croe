using System;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // The source has twelve *windows* per solar year, not dated planting events.
    // The operational ledger is in equal 30-day periods. Assign each period to
    // the solar year of its middle instant; use the surplus winter interval,
    // when present, to stretch the dormant window, never to add another crop.
    // Civil reviews and exact elapsed-time contracts are independent of this
    // projection. Indexing never resets the day, a reservation or a balance.
    public readonly struct SeasonalWindow
    {
        public int Year { get; }
        public int Season { get; }
        public int Position { get; }
        public int Length { get; }

        private SeasonalWindow(int year,int season,int position=0,int length=1)
        {
            Year=year;Season=season;Position=position;Length=length;
        }

        private static long NewYear(int year)
        {
            long y=year-1L;
            return y*365+y/4-y/100+y/400;
        }

        private static long Origin(int year,int month) =>
            NewYear(year)+new DateTime(year,month,1).DayOfYear-1;

        private static int FirstPeriod(long epoch,int year)
        {
            if(year<1)throw new ArgumentOutOfRangeException(nameof(year));
            // First p with epoch + (p-1)*30 + 15 >= January 1.
            long d=NewYear(year)-epoch+14;
            return checked(1+(int)(d>=0 ? d/30 : (d-29)/30));
        }

        public static int First(Opening opening,int year,int season)
        {
            if(season<1 || season>12)throw new ArgumentOutOfRangeException(nameof(season));
            return checked(FirstPeriod(Origin(opening.StartYear,opening.StartMonth),year)+season-1);
        }

        // Both trading and field plans count through the closing meal. The
        // following crop may be in another year, across an extended winter.
        internal (int season,int due,int next) Crops(Opening opening, RegionSpec region)
        {
            int season = Season;
            int first = (season + region.HarvestMonths.Min(m => (m-season+12)%12) - 1)%12 + 1;
            int year = Year + (first < season ? 1 : 0);
            int next = (first + region.HarvestMonths.Min(m => (m-first+11)%12+1) - 1)%12 + 1;
            return (first, First(opening,year,first), First(opening,year+(next<=first ? 1 : 0),next));
        }

        public static int Last(Opening opening,int year,int season) =>
            season==12 ? checked(First(opening,year+1,1)-1) : First(opening,year,season);

        internal static SeasonalWindow Resolve(int startYear,int startMonth,int period,bool annual)
        {
            if(period<1)throw new ArgumentOutOfRangeException(nameof(period));
            if(!annual)
            {
                int offset=checked(startMonth+period-2);
                return new SeasonalWindow(checked(startYear+offset/12),offset%12+1);
            }
            long epoch=Origin(startYear,startMonth);
            long mid=epoch+30L*(period-1)+15;
            // Estimate using the 400-year Gregorian period and correct at century boundaries.
            int year=checked((int)(1+mid*400/146097));
            while(NewYear(year)>mid)year--;
            while(NewYear(year+1)<=mid)year++;
            int first=FirstPeriod(epoch,year);
            int index=period-first+1;
            return index<12 ? new SeasonalWindow(year,index) :
                new SeasonalWindow(year,12,index-12,FirstPeriod(epoch,year+1)-first-11);
        }

        public static SeasonalWindow At(Opening o,int period) => Resolve(o.StartYear,o.StartMonth,period,true);

        // Split a finite input exactly once, including its integer remainder.
        public long Share(long quantity)
        {
            if(quantity<0 || Length<1)throw new ArgumentOutOfRangeException(nameof(quantity));
            return Length==1 ? quantity : Position==0 ? quantity/2 : quantity-quantity/2;
        }

        internal static bool Enabled(MonthInput input) =>
            input.Options!=null && Game.ReadBaseline(input.Options)==Game.WorldBaseline;

        internal static long ThroughYear(MonthInput input,long lastYear) =>
            Enabled(input) ? Last(input.Opening,checked((int)lastYear),12) :
            checked(input.Month+12-input.MonthOfYear+12*(lastYear-input.Year));

        internal Record Reading(int period)
        {
            var result=new Record();
            result.Text["basis"]="synthetic_solar_windows/1";
            result.Text["precision"]="period";
            result.Numbers["year"]=Year;
            result.Numbers["season"]=Season;
            result.Numbers["period"]=period;
            result.Numbers["part"]=Position+1;
            result.Numbers["parts"]=Length;
            result.Numbers["start"]=30L*(period-1)*World.SecondsPerDay;
            result.Numbers["close"]=30L*period*World.SecondsPerDay;
            return result;
        }
    }
}
