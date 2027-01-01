using MingMo.Core;

internal static partial class WorldChecks
{
    private const string CarryScenario="v5/opening/carry";
    private static WorldOptions CarryRequest(int factor,int year=1627)
    {
        var options=new WorldOptions{StartYear=year};
        options.Parameters.Add(CarryScenario,new Record{Numbers={["yield_bp"]=factor},Text={["basis"]="synthetic_prior_cycle"}});
        return options;
    }
    private static void OpeningReserves()
    {
        long unaltered=New(new WorldOptions{StartYear=1627}).Conservation().N("grain");
        Check(unaltered==Geography.Create(new WorldOptions{StartYear=1627}).Regions.Values.Sum(r=>r.Grain),"unrequested change of opening inventory");
        foreach(var year in new[]{1627,1644})
        foreach(int rate in new[]{0,7000,8500,10000})
        {
            var options=CarryRequest(rate,year);
            var w=New(options);
            var actual=w.ReadWorldTime().Rows;
            var profile=Geography.Create(new WorldOptions{StartYear=year});
            long initial=0;
            foreach(var item in profile.Regions)
            {
                var r=item.Value;
                Check(actual.TryGetValue("opening_balance/"+item.Key,out var basis),"missing opening provenance");
                long harvest=0,consumed=0,stock=r.Grain;
                for(int i=0;i<12;i++)
                {
                    int month=(i+profile.StartMonth-1)%12+1;
                    long used=Math.Min(stock,r.NeedPerMonth);
                    long produced=r.HarvestMonths.Contains(month)?r.YieldPerMonth*r.YieldByMonthBp[month-1]*rate/100000000L:0;
                    stock+=produced-used;
                    consumed+=used;
                    harvest+=produced;
                }
                Check(basis.N("start")==r.Grain && basis.N("harvest")==harvest &&
                    basis.N("used")==consumed && basis.N("end")==stock && basis.N("periods")==12 &&
                    basis.N("unmet")+consumed==12*r.NeedPerMonth && actual["region/"+item.Key].N("grain")==stock,
                    "carry not sourced from the previous growing periods");
                initial+=stock;
            }
            Check(initial==w.Conservation().N("grain") && w.Conservation().N("produced")==0 &&
                w.Conservation().N("consumed")==0,"pre-opening events entered current growth");
            Console.WriteLine($"start {year} prior_yield_bp={rate} opening={initial}");
            if(rate==8500 && year==1627)
            {
                w.AdvanceToSecond(17*DayLength+12003);
                var replay=Game.Restore(w.Save());
                replay.AdvanceTo(31);w.AdvanceTo(31);
                Check(replay.StateHash()==w.StateHash(),"recomputed opening twice");
            }
        }
        Reject<ArgumentException>(()=>New(CarryRequest(-1)),"negative assumed crop");
        Reject<ArgumentException>(()=>New(CarryRequest(10001)),"unbounded prior harvest");
        Reject<ArgumentException>(()=>Game.OpenNew(CarryRequest(9000),Game.EmploymentBaseline),"opening crossed baseline");
    }
}
