using MingMo.Core;

internal static class DayCheckpointChecks
{
    internal static void Run()
    {
        var o=new WorldOptions { StartYear=1640,Seed=0 };
        o.Parameters[World.DailyHouseholdFoodOption]=new Record { Numbers={ ["enabled"]=1 } };
        Check(Game.Open(o).Save().StartsWith("MINGMO1.",StringComparison.Ordinal),"Legacy saves require their original codec.");
        o.Parameters[World.DailyPhaseCheckpointOption]=new Record { Numbers={ ["enabled"]=1 } };
        var opening=Geography.Create(o);
        string region=opening.Regions.Keys.First();
        string corridor=opening.Routes.Values.First(r=>r.Corridor.Length>0).Corridor;
        int plans=0;
        bool preventPlan=false;
        DomainPlan Environment(MonthInput input)
        {
            if (preventPlan) throw new InvalidOperationException("Unexpected rules replay during restore");
            plans++;
            return EnvironmentRules.Plan(input);
        }
        var rules=new[] {
            new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan) { ImplementationId=SourceIdentity.Sha256 },
            new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan) { ImplementationId=SourceIdentity.Sha256 },
            new DomainRule("environment","environment/1",EnvironmentRules.Initial,Environment) { ImplementationId="pm-checkpoint-probe/1" },
            new DomainRule("history","history/1",History.Initial,History.Plan) { ImplementationId=SourceIdentity.Sha256 },
            new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan) { ImplementationId=SourceIdentity.Sha256 },
            new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan) { ImplementationId=SourceIdentity.Sha256 },
            new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan) { ImplementationId=SourceIdentity.Sha256 }
        };
        var w=new World(opening,o,rules);
        long original=w.Conservation().N("consumed");
        string openingToken=w.DayPhaseToken();
        var start=w.Save();
        var branch=World.Load(start,opening,o,rules);
        branch.SuspendMigrationPassageForExperiment(corridor,1,"separate branch");
        var first=w.CommitDayPhase(1,"P1",openingToken);
        Check(w.Day==0 && w.OpenDayPhase==1 && w.Conservation().N("consumed")==original &&
            w.ReadOpenDayRation(region).N("day")==1,"P1 either failed to reserve or already debited the closed accounts");
        string pending=w.Save();
        Check(pending.StartsWith("MINGMODAY2.",StringComparison.Ordinal) &&
            w.CommitDayPhase(1,"P1",openingToken).ResultToken==first.ResultToken && w.Save()==pending,
            "The same prepared day was committed twice");
        Reject(()=>w.SuspendMigrationPassageForExperiment(corridor,1,"concurrent"));
        Reject(()=>w.CommitDayPhase(1,"P2",openingToken));
        Reject(()=>branch.CommitDayPhase(1,"P1",openingToken));
        Check(w.Save()==pending,"Bad phase or conflicting writer changed the prepared state");
        var after=World.Load(pending,opening,o,rules);
        after.CommitDayPhase(1,"P2",first.ResultToken);
        w.CommitDayPhase(1,"P2",first.ResultToken);
        Check(w.ReadDailyHouseholdRation(region).N("day")==1 && w.Conservation().N("consumed")>original &&
              w.Save()==after.Save(),"The resumed daily effect was not identical");
        var closed=w.Save();
        w.CommitDayPhase(1,"P2",first.ResultToken);
        Check(w.Save()==closed,"Replayed second effect double-debited");

        w.AdvanceTo(29);
        var beforeMonth=w.Save();
        Reject(()=>w.CommitDayPhase(30,"P1",w.DayPhaseToken()));
        Check(w.Save()==beforeMonth && plans==0,"Month-end request changed the older monthly transaction.");
        w.AdvanceTo(31);
        Check(plans==1 && w.State.Month==1 && w.State.Batches.Count==1,
              "The original entire month cutoff was not applied exactly once");
        var exact=w.Save();
        preventPlan=true;
        var resumed=World.Load(exact,opening,o,rules);
        Check(exact==resumed.Save() && plans==1,"Materialized checkpoint does not restore the same closed day directly");
        var p1=resumed.CommitDayPhase(32,"P1",resumed.DayPhaseToken());
        var second=World.Load(resumed.Save(),opening,o,rules);
        second.CommitDayPhase(32,"P2",p1.ResultToken);
        resumed.CommitDayPhase(32,"P2",p1.ResultToken);
        Check(second.Save()==resumed.Save() && plans==1,"Open decision checkpoint replayed an old planning callback");
        try
        {
            var bad=exact.Substring(0,exact.Length-1)+(exact.EndsWith("0",StringComparison.Ordinal)?"1":"0");
            World.Load(bad,opening,o,rules);
            throw new ArgumentException("Accepted malformed checkpoint");
        }
        catch(System.IO.InvalidDataException) { }
        Console.WriteLine("D31 closed and D32 P1 restored without replay; one monthly plan; good retry and rejected stale/other-branch/corrupt input");
    }

    private static void Reject(Action operation)
    {
        try { operation(); }
        catch(InvalidOperationException) { return; }
        throw new InvalidOperationException("An invalid phase request succeeded.");
    }

    private static void Check(bool allowed,string message)
    {
        if(!allowed)throw new InvalidOperationException(message);
    }
}
