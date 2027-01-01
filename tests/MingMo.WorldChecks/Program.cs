using MingMo.Core;

internal static partial class WorldChecks
{
    private const string Profile="daily-world-v5";
    private static World New(WorldOptions options=null) => Game.OpenNew(options??new WorldOptions(),Profile);
    private static void Check(bool pass,string message)
    {
        if(!pass) throw new InvalidOperationException(message);
    }
    private static void Reject<T>(Action action,string label) where T:Exception
    {
        try {action();}
        catch(T) {return;}
        throw new Exception("Expected rejection: "+label);
    }

    private static void Main(string[] args)
    {
        var tests=new Dictionary<string,Action> {
            ["day"]=DailyClock,
            ["standing"]=Standing,
            ["seasonal-provision"]=SeasonalProvision,
            ["opening-reserves"]=OpeningReserves,
            ["reviews"]=CivilReviews,
            ["pace"]=Playback,
            ["work-time"]=WorkTime,
            ["all-roads"]=CommonCorridor,
            ["interruption"]=Interruption,
            ["world-time"]=WorldTimeCoupling,
            ["time"]=SharedClock,
            ["debt"]=Obligation,
            ["households"]=Families,
            ["pressure"]=PlannedPressure,
            ["water"]=NaturalDay,
            ["legacy"]=PriorOrder,
            ["recovery"]=MonthlyRecovery,
        };
        foreach(var key in args.Length==0 ? tests.Keys.ToArray() : args)
        {
            tests[key]();
            Console.WriteLine("PASS world "+key);
        }
    }

    private static void DailyClock()
    {
        var options=new WorldOptions();
        var w=New(options);
        Check(!options.Parameters.Any(),"New-game options leaked into caller");
        var initial=w.State;
        var opening=Geography.Create(Game.PrepareNewOptions(options,Profile));
        var regions=opening.Regions.Keys;
        int localReviews=0,monthlyReviews=0,lastXun=0,lastCalendarMonth=0;
        Check(regions.Count>0 && regions.ToHashSet(StringComparer.Ordinal).SetEquals(initial.Jurisdictions.Keys),
              "opening jurisdictions");
        Check(!Game.OpenNew(options).State.Domains.ContainsKey("day_frame"),"unrequested daily world");
        for(int d=1;d<=31;d++)
        {
            w.AdvanceTo(d);
            var state=w.State;
            var journal=state.Domains["day_frame"];
            Check(state.Day==d && state.Month==d/30 && state.Batches.Count==d/30,"period mismatch");
            var c=journal.Rows["clock"];
            var civil=MingMo.Core.Continuity.HistoricalCalendar.Read(opening,(d-1)*DayLength).Lunar;
            if(civil.XunEndSeconds==d*DayLength){localReviews++;lastXun=d;}
            if(civil.MonthEndSeconds==d*DayLength){monthlyReviews++;lastCalendarMonth=d;}
            Check(c.N("day")==d && c.N("local_reviews")==localReviews &&
                  c.N("general_reviews")==monthlyReviews && c.N("business_month")==d/30,"missed review");
            foreach(string rid in regions)
            {
                var row=journal.Rows["local/"+rid];
                var food=w.ReadDailyHouseholdRation(rid);
                Check(row.N("day")==d && row.N("need")==food.N("need") && row.N("eaten")==food.N("consumed"),"wrong day or ration");
                Check(row.N("opened_people")==initial.Accounts[rid].People,"rewrote prior population");
                Check(row.N("closed_people")==state.Accounts[rid].People,"uncommitted population");
                Check(row.N("closing_grain")==state.Accounts[rid].Grain,"uncommitted receipt");
                Check(row.N("review_day")==lastXun,"missing local choice");
                Check(row.N("general_day")==lastCalendarMonth,"missing general review");
            }
            initial=state;
        }
        var off=new WorldOptions();
        off.Parameters[World.DailyPhaseCheckpointOption]=new Record {Numbers={["enabled"]=0}};
        Reject<ArgumentException>(()=>New(off),"silent downgrade to monthly-only");
    }

    private static void MonthlyRecovery()
    {
        var w=New();
        w.AdvanceTo(29);
        var source=w.State;
        string start=w.DayPhaseToken();
        var p1=w.CommitDayPhase(30,"P1",start);
        Check(w.Day==29 && w.OpenDayPhase==30 && w.State.Month==0,"P1 must not publish month");
        Check(w.CommitDayPhase(30,"P1",start).ResultToken==p1.ResultToken,"P1 retry changed reserve");
        string x=source.Jurisdictions.Keys.First();
        Check(source.Accounts[x].Grain==w.State.Accounts[x].Grain && w.ReadOpenDayRation(x).N("day")==30,"reserve spent");
        Reject<InvalidOperationException>(()=>w.CommitDayPhase(30,"P2",start),"stale receipt");
        Reject<InvalidOperationException>(()=>w.CommitDayPhase(30,"P1","alien"),"P1 conflict");
        string pending=w.Save();
        var restored=Game.Restore(pending);
        Check(restored.OpenDayPhase==30 && restored.StateHash()==w.StateHash(),"lost pending month");
        string next=restored.CommitDayPhase(30,"P2",p1.ResultToken).ResultToken;
        var paid=Game.Restore(restored.Save());
        string committed=paid.StateHash();
        Check(paid.CommitDayPhase(30,"P2",p1.ResultToken).ResultToken==next && paid.StateHash()==committed,"P2 retry double posted");
        var fast=New();
        fast.AdvanceTo(45);
        w.AdvanceTo(45);
        paid.AdvanceTo(45);
        Check(fast.StateHash()==w.StateHash() && paid.StateHash()==w.StateHash(),"cross-month replay mismatch");
        Reject<InvalidDataException>(()=>Game.Restore(pending[..^15]),"truncated");
        var old=new WorldOptions();
        old.Parameters[World.DailyPhaseCheckpointOption]=new Record {Numbers={["enabled"]=1}};
        var legacy=Game.OpenNew(old,Game.EmploymentBaseline);
        legacy.AdvanceTo(29);
        Reject<InvalidOperationException>(()=>legacy.CommitDayPhase(30,"P1",legacy.DayPhaseToken()),"v3 cutoff changed");
    }
}
