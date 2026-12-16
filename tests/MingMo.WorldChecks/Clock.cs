using MingMo.Core;

internal static partial class WorldChecks
{
    private const long DayLength=86400;
    private static void SharedClock()
    {
        const int at=8*3600+11*60+7;
        var config=WithDebt(1,7,true);
        foreach(var row in config.Parameters.Values)row.Numbers["start_second"]=at;
        var w=New(config);
        long balance=w.Conservation().N("silver"), wallet=w.State.Accounts["suzhou"].Silver;
        Check(w.ElapsedSeconds==0,"clock opening");
        w.AdvanceToSecond(at-1);
        string before=w.StateHash();
        Check(w.State.Accounts["suzhou"].Silver==wallet && w.ElapsedSeconds==at-1 && w.Day==0 && w.OpenDayPhase==1,
            "early dispatch or sealed day");
        var view=w.ReadWorldTime();
        Check(view.Rows["clock"].N("now")==at-1 && !view.Rows.ContainsKey("journey/"+DueRow),"future dispatch leaked");
        view.Rows["clock"].Numbers["now"]=123;
        Check(before==w.StateHash() && w.ReadWorldTime().Rows["clock"].N("now")==at-1,"reading intervened");
        w.AdvanceToSecond(at);
        Check(w.State.Accounts["suzhou"].Silver==wallet-7 && w.Conservation().N("silver")==balance,"dispatch not posted at its own time");
        Check(w.ReadWorldTime().Rows["journey/"+DueRow].N("elapsed")==0,"instantaneous travel");
        w.AdvanceToSecond(at+1234);
        var halfway=Game.Restore(w.Save());
        Check(halfway.ElapsedSeconds==at+1234 && halfway.StateHash()==w.StateHash(),"cursor lost at sub-day save");
        Check(halfway.ReadWorldTime().Rows["journey/"+DueRow].N("elapsed")==1234,"duration not measured");
        string actual=halfway.StateHash();
        halfway.AdvanceToSecond(at+1234);
        Check(actual==halfway.StateHash(),"zero time had effects");
        Reject<ArgumentOutOfRangeException>(()=>halfway.AdvanceToSecond(at+1233),"reversed second");
        Reject<ArgumentOutOfRangeException>(()=>halfway.AdvanceTo(0),"rewind by a day");
        halfway.AdvanceToSecond(2*DayLength+at-1);
        var leg=halfway.ReadWorldTime().Rows["journey/"+DueRow];
        Check(leg.N("remaining")==1 && leg.N("elapsed")==2*DayLength-1,"wrong remaining time");
        halfway.AdvanceToSecond(2*DayLength+at);
        Check(halfway.ReadWorldTime().Rows["journey/"+DueRow].S("state")=="delivered","missed physical handover");
        Check(halfway.Conservation().N("silver")==balance,"delivered twice");
        halfway.AdvanceToSecond(29*DayLength+82123);
        var late=Game.Restore(halfway.Save());
        Check(late.Day==29 && late.OpenDayPhase==30 && late.ElapsedSeconds==halfway.ElapsedSeconds,
              "monthly decision applied during the last day");
        var closed=late.ReadWorldDay();
        Check(closed.Rows["clock"].N("day")==29,"mixed projected and closed day");
        late.AdvanceToSecond(30*DayLength);
        w.AdvanceTo(30);
        var uninterrupted=New(config);
        uninterrupted.AdvanceTo(30);
        Check(late.StateHash()==w.StateHash() && w.StateHash()==uninterrupted.StateHash(),"pause changed the real world");
        var bad=WithDebt();bad.Parameters.Values.Single().Numbers["start_second"]=86400;
        Reject<ArgumentException>(()=>New(bad),"outside physical day");
        Reject<InvalidOperationException>(()=>Game.OpenNew(new WorldOptions()).AdvanceToSecond(1),"old scenario got new clock");

        var closedRoad=WithDebt(29,1);
        closedRoad.Parameters["corridor_closure/songjiang:suzhou"]=new Record {Numbers={["first_month"]=2,["last_month"]=2}};
        var frozen=New(closedRoad);
        frozen.AdvanceToSecond(30*DayLength);
        long paused=frozen.ReadWorldTime().Rows["journey/"+DueRow].N("elapsed");
        frozen.AdvanceToSecond(54*DayLength+73001);
        var active=frozen.ReadWorldTime().Rows["journey/"+DueRow];
        Check(active.S("state")=="stopped" && active.N("elapsed")==paused,"moving through closed road");
        var replay=Game.Restore(frozen.Save());
        replay.AdvanceToSecond(60*DayLength+1);
        Check(replay.ReadWorldTime().Rows["journey/"+DueRow].N("elapsed")==paused+1,"lost partial journey");
        replay.AdvanceTo(61);
        Check(replay.ReadWorldDay().Rows[DueRow].N("paid_day")==61,"missed resumed delivery");
    }
}
