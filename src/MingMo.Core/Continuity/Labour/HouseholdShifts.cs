using System;

namespace MingMo.Core.Continuity
{
    // The daily census has already removed absent people, recovery holds,
    // care, teaching and kin obligations. Every later principal occupation
    // draws on this same remainder. Never infer free hands from elapsed
    // productive seconds: a stopped outdoor shift is still reserved.
    internal static class HouseholdShifts
    {
        private static long Slots(Record r,string key)
        {
            long n=r.N(key);
            if(n<0)throw new InvalidOperationException("Negative household shift: "+key);
            return n;
        }

        internal static long Public(Record r) => checked(Slots(r,"canal_today")+
            Slots(r,"public_today")+Slots(r,"service_today"));

        // Journey workers were already excluded at census. Only today's
        // newly assigned initiative shifts draw from the remaining budget.
        internal static long Private(Record r) => checked(Slots(r,"diet_workers")+Slots(r,"initiative_workers")+
            Slots(r,"tender_workers")+Slots(r,"moving_today")+Slots(r,"warning_today")+Slots(r,"carrier_workers"));

        internal static long Left(Record r)
        {
            long free=checked(Slots(r,"house_work_cap")-Public(r)-Private(r)-
                Slots(r,"prod_prep")-Slots(r,"prod_farm")-Slots(r,"prod_industry")-Slots(r,"garden_workers"));
            if(free<0)throw new InvalidOperationException("Simultaneous household shifts");
            return free;
        }
    }
}
