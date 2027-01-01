using MingMo.Core;

internal static partial class WorldChecks
{
    private static void WorldTimeCoupling()
    {
        var w=New(new WorldOptions{StartYear=1627});
        var identity=w.Conservation();
        var households=w.State.Jurisdictions.Keys.Select(id=>"household/"+id).ToHashSet(StringComparer.Ordinal);
        bool observedDelivery=false,observedTrade=false,observedWater=false;
        foreach(int day in new[]{1,2,10,30,31,32,35,36,40,43,45,47,48,52,59,60,61})
        {
            w.AdvanceTo(day-1);
            long grain=w.Conservation().N("grain");
            long cloth=w.Conservation().N("cloth");
            var mother=w.ReadWorldDay().Rows["clock"].S("chain");
            var origin=(day-1)*DayLength;
            foreach(int t in new[]{1,25199,25200,32399,32400,43199,43200,75599,75600,86399})
            {
                w.AdvanceToSecond(origin+t);
                var view=w.ReadWorldTime();
                var a=w.Conservation();
                Check(a.N("silver")==identity.N("silver"),"intraday missing escrow at "+w.ElapsedSeconds);
                Check(a.N("cloth")==cloth,"intraday cloth in two places");
                Check((a.N("grain")==grain)==(t<43200),"daily food did not change at its event");
                Check(view.Rows["clock"].S("last_close")==mother,"published future actions");
                Check(households.Count>0 && households.SetEquals(view.Rows.Keys.Where(
                    x=>x.StartsWith("household/",StringComparison.Ordinal))),"regional time scope");
                Check(view.Rows.Keys.Count(x=>x.StartsWith("basin/"))>10,"missing catchment clocks");
                Check(view.Rows.Keys.Any(x=>x.StartsWith("authority/")),"missing institutional time");
                if(t>=43200)Check(view.Rows["posted/households/rations"].N("at")==origin+43200,
                      "untraceable consumption instant");
                if(day>1 && t<75600)observedWater|=view.Rows.Any(x=>x.Key.StartsWith("water/") &&
                    x.Value.N("remaining")==75600-t);
                observedTrade|=view.Rows.Any(x=>x.Key.StartsWith("route/trade/") && x.Value.N("remaining")>0);
                observedDelivery|=view.Rows.Any(x=>x.Key.StartsWith("route/trade/") && x.Value.N("elapsed")>=DayLength);
                if(day==31 && t==32400 || day==60 && t==86399)
                {
                    var restored=Game.Restore(w.Save());
                    Check(restored.StateHash()==w.StateHash() && restored.Save()==w.Save(),"world time replay");
                    w=restored;
                }
            }
            w.AdvanceTo(day);
        }
        var one=New(new WorldOptions{StartYear=1627});
        one.AdvanceTo(61);
        Check(one.StateHash()==w.StateHash(),"time queries changed history");
        Check(observedDelivery && observedTrade && observedWater,"no cross-system durations");
    }
}
