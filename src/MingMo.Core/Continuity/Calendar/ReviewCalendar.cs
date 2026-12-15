using System;
using System.Collections.Generic;

namespace MingMo.Core.Continuity
{
    // Review dates are civil dates. They never determine the age of a
    // contract or the units in an existing rolling thirty-day ledger.
    internal sealed class ReviewCalendar
    {
        private readonly List<long> local=new List<long>();
        private readonly List<long> general=new List<long>();
        private readonly long lastMonth;

        internal ReviewCalendar(Opening opening)
        {
            long day=0;
            while(true)
            {
                var date=HistoricalCalendar.Read(opening,day*World.SecondsPerDay);
                if(date.Lunar==null)break;
                long month=date.Lunar.MonthEndSeconds / World.SecondsPerDay;
                long next=date.Lunar.XunEndSeconds / World.SecondsPerDay;
                if(next<=day || month<next)throw new InvalidOperationException("Invalid civil calendar");
                // Finish the last evidenced month using the next known new moon.
                for(long end=next;end<month;end+=10)local.Add(end);
                local.Add(month);
                general.Add(month);
                day=month;
            }
            lastMonth=day;
        }

        internal readonly struct Window
        {
            internal readonly long Number,Last,Next;
            internal Window(long number,long last,long next)
            {Number=number;Last=last;Next=next;}
        }

        private Window Resolve(List<long> ends,long day,int fallback)
        {
            if(day<0)throw new ArgumentOutOfRangeException(nameof(day));
            if(day>=lastMonth)
            {
                long count=(day-lastMonth)/fallback;
                long last=lastMonth+count*fallback;
                return new Window(ends.Count+count,last,last+fallback);
            }
            int index=ends.BinarySearch(day);
            int n=index>=0?index+1:~index;
            return new Window(n,n==0?0:ends[n-1],ends[n]);
        }

        internal Window Local(long closedDay)=>Resolve(local,closedDay,10);
        internal Window General(long closedDay)=>Resolve(general,closedDay,30);
        internal string Basis(long closedDay)=>closedDay<lastMonth?"calendar/1":"synthetic-10-30";
    }
}
