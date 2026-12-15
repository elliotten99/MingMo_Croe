using System;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // Alternative opening reconstruction, not an inflow at day one. Use
    // the supplied inventory one cycle earlier instead of adding it twice.
    // Past crop performance is a stated input, never fitted to future needs.
    internal static class PriorGrain
    {
        internal const string Option="v5/opening/carry";
        private const string Prefix="prior_grain/";
        private const string Basis="synthetic_prior_cycle";

        internal static void Configure(Opening opening,WorldOptions options)
        {
            if(!options.Parameters.TryGetValue(Option,out var source))return;
            if(Game.ReadBaseline(options)!=Game.WorldBaseline || source==null ||
                source.Text.Count!=1 || source.Numbers.Count!=1 || source.Refs.Count!=0 ||
                source.S("basis")!=Basis || source.N("yield_bp",-1)<0 || source.N("yield_bp")>10000)
                throw new ArgumentException("Specify a V5 prior-cycle basis and a yield share in [0,10000].");
            long rate=source.N("yield_bp");
            opening.Metadata.Text["grain_basis"]=Basis;
            foreach(var r in opening.Regions.Values)
            {
                long start=r.Grain,stock=start,used=0,harvest=0;
                for(int i=0;i<12;i++)
                {
                    int month=(opening.StartMonth-1+i)%12+1;
                    long eaten=Math.Min(stock,r.NeedPerMonth);
                    long collected=r.HarvestMonths.Contains(month)?
                        checked((long)((BigInteger)r.YieldPerMonth*r.YieldByMonthBp[month-1]*rate/100000000)):0;
                    checked
                    {
                        used+=eaten;
                        harvest+=collected;
                        stock=stock-eaten+collected;
                    }
                    r.Numbers[Prefix+"balance/"+(i+1).ToString(System.Globalization.CultureInfo.InvariantCulture)]=stock;
                }
                if((BigInteger)start+harvest-used!=stock)
                    throw new InvalidOperationException("Unbalanced opening at "+r.Id);
                r.Numbers[Prefix+"periods"]=12;
                r.Numbers[Prefix+"start"]=start;
                r.Numbers[Prefix+"harvest"]=harvest;
                r.Numbers[Prefix+"used"]=used;
                r.Numbers[Prefix+"unmet"]=checked(12*r.NeedPerMonth-used);
                r.Numbers[Prefix+"end"]=stock;
                r.Numbers[Prefix+"yield_bp"]=rate;
                r.Grain=stock;
            }
        }

        internal static void Read(Opening opening,DomainState view)
        {
            if(opening.Metadata.S("grain_basis")!=Basis)return;
            foreach(var p in opening.Regions)
            {
                var row=view.Row("opening_balance/"+p.Key);
                row.Text["basis"]=Basis;
                foreach(var number in p.Value.Numbers.Where(q=>q.Key.StartsWith(Prefix,StringComparison.Ordinal)))
                    row.Numbers.Add(number.Key.Substring(Prefix.Length),number.Value);
            }
        }
    }
}
