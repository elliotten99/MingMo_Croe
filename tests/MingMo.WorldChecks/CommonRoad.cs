using MingMo.Core;

internal static partial class WorldChecks
{
    private static void CommonCorridor()
    {
        var options=new WorldOptions{StartYear=1627};
        var initial=New(options);
        initial.AdvanceTo(31);
        var opening=Geography.Create(Game.PrepareNewOptions(options,Profile));
        const string prefix="trade/post/";
        var item=initial.ReadWorldDay().Rows.First(p=>p.Key.StartsWith(prefix) && p.Value.N("remaining")>=2);
        var road=opening.Routes[item.Value.S("edge")];
        long start=DayLength*31,delay=11973;
        long from=start+2712;
        options.Parameters["v5/closure/grounded"]=PauseRoad(road.Corridor,from,from+delay);
        var world=New(options);
        world.AdvanceToSecond(from+50);
        var held=world.ReadWorldTime().Rows["route/"+item.Key];
        Check(held.N("elapsed")==2712 && held.N("stopped")==50 && held.S("state")=="stopped","trade ignored same physical closure");
        var resume=Game.Restore(world.Save());
        long finish=start+road.TravelDays*DayLength+delay;
        resume.AdvanceToSecond(finish-1);
        Check(resume.ReadWorldTime().Rows["route/"+item.Key].N("remaining")==1,"physical arrival does not match duration");
        resume.AdvanceToSecond(finish);
        var arrived=resume.ReadWorldTime().Rows["route/"+item.Key];
        Check(arrived.N("remaining")==0 && arrived.N("delivered_at")==finish,"wrong arrival");
        resume.AdvanceTo(32+road.TravelDays);
        var done=resume.ReadWorldDay().Rows[item.Key];
        Check(done.N("heard_day")==32+road.TravelDays && done.N("leg_stopped_seconds")==delay,"incorrect receipt day");
        world.AdvanceTo(32+road.TravelDays);
        Check(world.StateHash()==resume.StateHash(),"intermediate reads changed trajectory");
    }
}
