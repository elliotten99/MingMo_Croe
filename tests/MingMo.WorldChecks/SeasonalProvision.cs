using MingMo.Core;
using MingMo.Core.Continuity;

internal static partial class WorldChecks
{
    private const string SeasonalPolicy="v5/grain/horizon";
    private static void SeasonalProvision()
    {
        var plain=new WorldOptions {StartYear=1627};
        plain.Parameters[SeasonalPolicy]=new Record{Numbers={["enabled"]=0}};
        var options=new WorldOptions {StartYear=1627};
        var daily=New(options);
        long initialGrain=daily.Conservation().N("grain");
        var fixedWorld=New(plain);
        var opening=Geography.Create(Game.PrepareNewOptions(options,Profile));
        int warnings=0,signals=0;
        for(int day=1;day<=70;day++)
        {
            daily.AdvanceTo(day);
            fixedWorld.AdvanceTo(day);
            var rows=daily.ReadWorldDay().Rows;
            foreach(var p in opening.Regions)
            {
                string id=p.Key;
                var profile=p.Value;
                var local=rows["local/"+id];
                var book=rows["granary/"+id];
                int due=profile.HarvestMonths.Min()*30;
                Check(local.N("harvest_cut")==due && local.N("harvest_meals")==due-day,
                    "no calendar-bound local forecast "+id);
                long before=local.N("opened_people");
                long f=(before*profile.NeedPerMonth*(due-day)+local.N("meal_carry"))/(30*profile.People);
                Check(local.N("harvest_need")==f && local.N("emergency_days")>=0,"forecast did not keep ration precision");
                if(day==1)
                {
                    long stock=local.N("grain_after_ration");
                    Check(local.N("harvest_gap")==Math.Max(0,f-stock) &&
                        book.N("routine_sale")==Math.Min(book.N("sale"),Math.Max(0,stock-f)) &&
                        book.N("sale")<=Math.Max(0,stock-book.N("reserve")),
                        "ordinary quote consumed its own future need");
                    if(local.N("harvest_gap")>0)warnings++;
                }
                if(day<30 && local.N("house_future_pressure")>0 &&
                    local.N("house_seek_move")>0 && local.N("opening_grain")>0)signals++;
            }
        }
        Check(warnings>0 && signals>0,"forecast never reached decisions before a real missed meal");
        Check(!fixedWorld.ReadWorldDay().Rows["local/suzhou"].Numbers.ContainsKey("harvest_cut"),
            "seasonal intervention leaked into control");
        var g=daily.Conservation();
        Check(g.N("grain")==initialGrain+g.N("produced")-g.N("consumed"),"a predicted crop was spent");
        var beforeClose=daily.ReadWorldTime().Rows["provision/suzhou"];
        Check(beforeClose.N("cut")==70 && beforeClose.N("harvest_cut")==150,"query is not on latest posted cut");
        beforeClose.Numbers.Clear();
        daily.AdvanceToSecond(70L*World.SecondsPerDay+12*3600+1);
        var recovered=Game.Restore(daily.Save());
        Check(recovered.StateHash()==daily.StateHash(),"forecast changed intraday restore");
        daily.AdvanceTo(180);recovered.AdvanceTo(180);
        Check(daily.StateHash()==recovered.StateHash(),"replay crossed harvest twice");
        var next=daily.ReadWorldDay().Rows["local/suzhou"];
        Check(next.N("harvest_cut")==300 && next.N("harvest_meals")==120,"no next-season window");
        var branches=CarryRequest(10000);
        branches.Parameters["building_assets"]=new Record{Numbers={["enabled"]=1}};
        var frozen=Game.PrepareNewOptions(branches,Profile);
        var alternative=Geography.Create(frozen);
        frozen.Parameters.Remove(CarryScenario);
        var original=Geography.Create(frozen);
        foreach(var id in original.Regions.Keys)
            foreach(var entry in original.Regions[id].Numbers.Where(v=>v.Key.StartsWith("asset/")))
                Check(alternative.Regions[id].N(entry.Key)==entry.Value,"extra grain created a building");
        var bad=new WorldOptions();
        bad.Parameters[SeasonalPolicy]=new Record{Numbers={["enabled"]=2}};
        Reject<ArgumentException>(()=>New(bad),"unspecified planning policy");
        Console.WriteLine($"PASS seasonal forecasts {warnings} opening gaps, {signals} advance signals, two-time grain custody");
    }
}
