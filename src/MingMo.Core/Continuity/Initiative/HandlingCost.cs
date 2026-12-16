using System;

namespace MingMo.Core.Continuity
{
    // Synthetic time-use assumptions, in active seconds. They describe
    // tasks, not a daily quota or a preference for a named origin.
    internal static class HandlingCost
    {
        private const int Minute=60;
        internal static bool Document(string kind)=>kind=="money" || kind=="payment" ||
            kind=="repair_payment" || kind=="court_collection" || kind=="loan" || kind=="repayment" ||
            kind=="rent" || kind=="tax" || kind=="investment" || kind=="repair_refund";

        internal static long Seconds(string kind)
        {
            // Check seals, find the payee and obtain a receipt. A person
            // transferring needs accompaniment. Cargo also needs handling.
            if(Document(kind))return 40*Minute;
            if(kind=="people" || kind=="migration")return 90*Minute;
            if(kind=="goods" || kind=="fiber_trade")return 3*60*Minute;
            return 4*60*Minute;
        }

        // Do not compound successes indefinitely. Practice reduces the
        // discretionary part of the work. Physical handling still takes time.
        internal static long Effective(Record worker,long seconds)
        {
            long learned=checked(worker.N("training")+worker.N("certified_shifts"));
            return checked(seconds+seconds*learned/(learned+8));
        }
    }
}
