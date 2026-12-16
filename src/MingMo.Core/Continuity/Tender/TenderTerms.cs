using System;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // Scenario declarations, never inferred from missing currency evidence.
    // "face" reallocates existing opening units at book value. "units" is a
    // physical coin count or gross weight. Bullion assays are per thousand.
    // Each authority quotes its own agreed silver per unit or fine weight.
    // One sealed lot is indivisible. The dealer retains the quoted fee and
    // any sub-unit residue as discount, with no fictitious change in cash.
    internal static class TenderTerms
    {
        internal const string Input="v5/tender/", Lot="tender/lot/", Counter="tender/counter/";

        internal static bool LotValid(Record r)
        {
            if (r==null || r.Refs.Count!=0 || r.Text.Count!=2 || r.N("face")<=0 ||
                r.N("units")<=0 || r.N("minimum")<=0) return false;
            if (r.S("medium")=="copper") return r.Numbers.Count==3;
            return r.S("medium")=="bullion" && r.Numbers.Count==4 &&
                r.N("units")<=long.MaxValue/1000 && r.N("fineness")>=1 && r.N("fineness")<=1000;
        }

        internal static bool CounterValid(Record r)
        {
            if (r==null || r.Refs.Count!=0 || r.Text.Count!=2 || r.N("from")<1 ||
                r.N("until")<r.N("from") || r.N("until")>int.MaxValue || r.N("fee",-1)<0 ||
                r.N("rate_num")<1 || r.N("rate_den")<1 || r.N("rate_den")>long.MaxValue/1000) return false;
            if (r.S("medium")=="copper") return r.Numbers.Count==5;
            return r.S("medium")=="bullion" && r.Numbers.Count==6 &&
                r.N("min_fineness")>=1 && r.N("min_fineness")<=1000;
        }

        internal static void Assay(Record lot,Record offer,int day,long available)
        {
            bool coin=lot.S("medium")=="copper";
            var n=lot.Numbers;
            n["assay_day"]=day;
            n["measured_units"]=lot.N("units");
            if (!coin) n["measured_fineness"]=lot.N("fineness");
            n["divisor"]=checked(offer.N("rate_den")*(coin?1:1000));
            var numerator=(BigInteger)lot.N("units")*offer.N("rate_num")*(coin?1:lot.N("fineness"));
            var gross=BigInteger.DivRem(numerator,n["divisor"],out var remainder);
            n["remainder"]=(long)remainder;
            n["quoted_fee"]=offer.N("fee");
            if (gross>long.MaxValue) { lot.Text["state"]="beyond_capacity"; return; }
            n["gross"]=(long)gross;
            n["net"]=Math.Max(0,n["gross"]-n["quoted_fee"]);
            lot.Text["state"]=!coin && lot.N("fineness")<offer.N("min_fineness") ? "rejected_assay" :
                n["net"]==0 ? "no_proceeds" : n["net"]>available ? "dealer_short" : "quoted";
        }
    }
}
