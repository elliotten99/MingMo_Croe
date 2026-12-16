using MingMo.Core;

internal static partial class WorldChecks
{
    private static void Families()
    {
        var w=New();
        w.AdvanceTo(31);
        foreach(var item in w.State.Domains[World.DayFrame].Rows.Where(x=>x.Key.StartsWith("local/")))
        {
            var r=item.Value;
            Check(r.N("house_social_day")==30 && r.N("house_choice_day")>=1 &&
                  r.N("house_choice_day")<=31 && r.N("house_work_cap")>=0 && r.S("house_choice").Length>0,
                  "Missing decision or stale social report "+item.Key);
        }
    }

    private static WorldOptions Pressure(long stored=0,long through=1628)
    {
        var probe=new WorldOptions {StartYear=1627,Shock=true};
        probe.Parameters["panel/huai_v1"]=new Record {Numbers={["stored"]=stored,["through_year"]=through}};
        return probe;
    }

    private static void PlannedPressure()
    {
        var origin=new WorldOptions {StartYear=1627,Shock=true};
        var regular=Geography.Create(Game.PrepareNewOptions(origin,Profile));
        var buffered=Geography.Create(Game.PrepareNewOptions(Pressure(81),Profile));
        Check(buffered.Basins["huai_lower"].OpeningWater==regular.Basins["huai_lower"].OpeningWater+81,"buffer not accounted");
        Check(buffered.HistoryTemplates.Count==regular.HistoryTemplates.Count+4 &&
              buffered.HistoryTemplates["panel/1628/ice"].S("evidence_class")=="synthetic","unidentified artificial scenario");
        Reject<ArgumentException>(()=>New(Pressure(82)),"storage overflow");
        Reject<ArgumentException>(()=>New(Pressure(0,1644)),"unknown pressure window");
        Reject<ArgumentException>(()=>Game.OpenNew(Pressure(),Game.EmploymentBaseline),"pressure on legacy mode");
        var stressed=New(Pressure());
        var direct=New(origin);
        direct.AdvanceTo(100);
        stressed.AdvanceTo(60);
        var copy=Game.Restore(stressed.Save());
        stressed.AdvanceTo(100);
        copy.AdvanceTo(100);
        Check(copy.StateHash()==stressed.StateHash(),"lost source of external pressure");
        long Recharge(World x) => x.State.Domains["environment"].Rows["daily_basin/huai_lower"].N("recharge");
        Check(Recharge(stressed)<Recharge(direct),"finite shock must change ten-day recharge "+Recharge(stressed)+" vs "+Recharge(direct));
    }
}
