using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using MingMo.Core;

internal static class ControlledResidentCoverageChecks
{
    internal static void Run(string ordinaryCheckpoint,bool grouped=false)
    {
        var options=new WorldOptions { StartYear=1644,Seed=0,HistoryEnabled=false };
        options.Parameters[World.DailyHouseholdFoodOption]=new Record { Numbers={ ["enabled"]=1 } };
        options.Parameters[World.DailyPhaseCheckpointOption]=new Record { Numbers={ ["enabled"]=1 } };
        if(grouped)options.Parameters["qualification_transport"]=new Record { Numbers={ ["enabled"]=1 } };
        var ordinary=ordinaryCheckpoint==null?Game.Open(options):Game.Restore(File.ReadAllText(ordinaryCheckpoint));
        ordinary.AdvanceTo(270);
        var old=ordinary.State;
        var arrival=old.Batches[9].SettledFlows.Select(id=>old.FlowPools[id]).Single(IsTarget);
        Check(ordinary.ReadResidentArrivalOrigin(arrival.Id)!=null && ordinary.ReadControlledResidentStart()==null &&
            old.Accounts["sichuan"].N("resident_coverage_detailed")==0,"A normal anonymous migrant acquired a player seat or detail.");
        var untouched=ordinary.Save();
        Reject(()=>ordinary.ChangePlayerResidentCoverage("ordinary/no-seat",270,0,true));
        Check(ordinary.Save()==untouched,"A request on an ordinary opening changed the state.");

        options.Parameters[World.LiveResidentCoverageOption]=new Record {
            Numbers={ ["enabled"]=1,["settled_month"]=9 },
            Text={ ["origin"]="southwest",["destination"]="sichuan",["purpose"]="hosted_migration",
                ["scope"]="representation_proof_only" }
        };
        var fixture=Game.Open(options);
        fixture.AdvanceTo(269);
        Reject(()=>fixture.ChangePlayerResidentCoverage("before-arrival",269,0,true));
        fixture.AdvanceTo(270);
        var bound=fixture.ReadControlledResidentStart();
        Check(bound!=null && fixture.State.FlowPools.TryGetValue(bound.Refs.Single(),out var pool) &&
            IsTarget(pool) && bound.Basis==fixture.ReadResidentArrivalOrigin(pool.Id).Basis &&
            bound.S("scope")=="representation_proof_only", "The player seat lacks its actual, unique native migration receipt.");
        string person=bound.Subject;
        string parentGroup=bound.S("parent_group");
        if(grouped)
        {
            var from=fixture.State.FlowPools[bound.Refs.Single()];
            Check(parentGroup.Length>0 && from.PeopleGroups.Count==1 && from.PeopleGroups[parentGroup]==1 &&
                fixture.ReadResidentArrivalOrigin(from.Id).S("reported_group")==parentGroup &&
                fixture.State.Accounts["sichuan"].N("skill_in/"+parentGroup)>0,
                "The active coverage seed did not come from the one exact arrived group.");
        }
        long people=fixture.State.Accounts["sichuan"].People;
        Check(fixture.ReadResidentCoverage(person).N("detailed")==0,"A bare open seat split the population.");
        string pending=fixture.Save();
        var alternate=grouped?Game.Restore(pending):null;
        Reject(()=>fixture.ChangeResidentCoverage(person,"forged-person",270,0,true));
        Reject(()=>fixture.ChangePlayerResidentCoverage("wrong-version",270,1,true));
        Check(fixture.Save()==pending,"An unauthorized or stale request left a partial update.");

        var receipt=fixture.ChangePlayerResidentCoverage("self/first",270,0,true);
        var applied=fixture.ReadResidentCoverage(person);
        Check(receipt.N("version")==1 && applied.N("people")==people && applied.N("detailed")==1 &&
            applied.N("group_remainder")==people-1 && applied.S("name")=="unknown" &&
            applied.S("household")=="unknown" && applied.S("activity")=="unknown",
            "Coverage did not preserve the same total and exact source with identity uncertainties.");
        string committed=fixture.Save();
        Check(Game.Restore(committed).Save()==committed,"Checkpoint did not retain the detailed participant and operation.");
        Check(fixture.ChangePlayerResidentCoverage("self/first",270,0,true).Basis==receipt.Basis &&
            fixture.Save()==committed,"Replaying the same operation granted another share.");
        Reject(()=>fixture.ChangePlayerResidentCoverage("self/first",270,0,false));
        Reject(()=>fixture.ChangePlayerResidentCoverage("duplicate-source",270,1,true));

        var open=fixture.CommitDayPhase(271,"P1",fixture.DayPhaseToken());
        var staged=fixture.Save();
        Reject(()=>fixture.ChangePlayerResidentCoverage("before-P2",270,1,false));
        Check(fixture.Save()==staged,"Denying mutation in a pending P1 modified that checkpoint.");
        var resumed=Game.Restore(staged);
        resumed.CommitDayPhase(271,"P2",open.ResultToken);
        Check(resumed.ReadDetailedResidentRation(person)?.N("day")==271,"Detailed representation did not participate in the same global ration.");
        resumed.AdvanceTo(301);
        fixture.AdvanceTo(301);
        Check(resumed.Save()==fixture.Save() && resumed.State.Batches.Count==10 &&
            resumed.State.Batches[10].Regions["jianghuai"].Need>0,
            "The other region stopped or replay changed the next monthly boundary.");
        var beforeRelease=resumed.ReadResidentCoverage(person);
        if(grouped)
        {
            var snapshot=resumed.State;
            var cutoff=snapshot.Batches[10];
            long gross=cutoff.Regions["sichuan"].ResidentGroups[parentGroup];
            long anonymousDepartures=cutoff.PostedFlows.Select(id=>snapshot.FlowPools[id])
                .Where(f=>f.Kind=="migration" && f.Origin=="sichuan")
                .Sum(f=>f.PeopleGroups.TryGetValue(parentGroup,out var n)?n:0);
            Check(beforeRelease.S("parent_group")==parentGroup && anonymousDepartures<=gross,
                "The physical departure totals exceeded their actual closed parent group.");
            Console.WriteLine($"M10 original {parentGroup} census={gross}, detailed={beforeRelease.N("detailed")}, anonymous departures={anonymousDepartures}; identity={beforeRelease.S("authority")}.");
            CheckAllocationBoundary(Game.Restore(committed),parentGroup);
            CheckAllocationBoundary(resumed,parentGroup);
            alternate.AdvanceTo(301);
            var unrepresented=alternate.State;
            Check(MovementShape(unrepresented).SequenceEqual(MovementShape(snapshot)) &&
                unrepresented.Accounts["sichuan"].People==snapshot.Accounts["sichuan"].People &&
                unrepresented.Accounts["sichuan"].Deaths==snapshot.Accounts["sichuan"].Deaths,
                "Changing representation changed actual movement groups, grain, people or silver.");
        }
        if(beforeRelease.S("authority")=="resident_detail")
        {
            Check(resumed.ChangePlayerResidentCoverage("self/release",301,1,false).N("version")==2 &&
                resumed.ReadResidentCoverage(person).N("group_remainder")==beforeRelease.N("people"),
                "Explicit release did not return the same represented share to its existing group.");
            Reject(()=>resumed.ChangePlayerResidentCoverage("cannot-claim-twice",301,2,true));
            Console.WriteLine("D301 release returned the existing verified share.");
        }
        else
        {
            Check(grouped && beforeRelease.S("authority")=="residence_unresolved" &&
                beforeRelease.N("detailed")==0 && resumed.ReadDetailedResidentRation(person)==null,
                "An unresolved real loss invented a death or retained an assured local share.");
            Reject(()=>resumed.ChangePlayerResidentCoverage("not-a-confirmed-resident",301,beforeRelease.N("version"),false));
            Console.WriteLine("D301 custody unresolved; attempted local release rejected.");
        }
        Check(Game.Restore(resumed.Save()).Save()==resumed.Save(),"Representation and its actual outcomes could not be restored.");
        if(grouped)
            Check(resumed.ReadResidentCoverage(person).S("parent_group")==parentGroup,
                "The event or release erased its source or fabricated a new qualification.");
        Console.WriteLine("Actual D270 southwest→Sichuan solo arrival. Unassigned ordinary/missing permission rejected. Controlled D270 split, D271 P1/P2 and M10 continuation conserved.");
    }

    private static IEnumerable<string> MovementShape(WorldState state) =>
        state.Batches[10].PostedFlows.Select(id=>state.FlowPools[id]).Where(f=>f.Kind=="migration")
            .Select(f=>string.Join("|",f.Origin,f.Destination,f.Purpose,f.People,f.Grain,f.Silver,
                string.Join(",",f.PeopleGroups.Select(g=>g.Key+"="+g.Value)),
                string.Join(",",f.Route))).OrderBy(line=>line,StringComparer.Ordinal);

    private static void CheckAllocationBoundary(World world,string parentGroup)
    {
        // Saturate the same two slots with a detached fixture. The physical
        // allocation is invariant before and after the local representation release.
        string other=parentGroup=="qualified"?"qualification_unknown":"qualified";
        const string region="sichuan";
        var cut=new Batch { Month=11 };
        cut.Regions[region]=new RegionSettlement { ResidentGroups={ [parentGroup]=1,[other]=1 } };
        var allocate=typeof(World).GetMethod("RecordEmigrants",BindingFlags.NonPublic|BindingFlags.Instance)!;
        string stable=null;
        for(int decoration=0;decoration<8;decoration++)
        {
            var copy=world.State;
            var fixture=new Batch { Month=cut.Month,Regions=cut.Regions };
            var ordinary=new FlowPool { Kind="migration",Origin=region,Destination="southwest",
                Id="test-detached/batch-hash-"+decoration+"/ordinary",People=1, Purpose="hosted_migration",
                Basis="original-scoped-offer" };
            var supported=new FlowPool { Kind="migration",Origin=region,Destination="southwest",
                Id="test-detached/batch-hash-"+decoration+"/supported",People=1, Purpose="hosted_migration",
                Basis="original-scoped-offer", Authorization="distinct-support-grant" };
            foreach(var pool in new[]{ordinary,supported})
            {
                copy.FlowPools.Add(pool.Id,pool);
                fixture.PostedFlows.Add(pool.Id);
            }
            long previous=copy.Accounts[region].N("skill_out/"+parentGroup);
            allocate.Invoke(world,new object[]{copy,fixture});
            string pair=ordinary.PeopleGroups.Keys.Single()+"/"+supported.PeopleGroups.Keys.Single();
            stable=stable??pair;
            Check(pair==stable && ordinary.PeopleGroups.Values.Sum()+supported.PeopleGroups.Values.Sum()==2 &&
                copy.Accounts[region].N("skill_out/"+parentGroup)==previous+1,
                "Unrelated batch metadata changed the allocation between distinct actual authorities.");
        }
    }

    private static bool IsTarget(FlowPool pool) => pool.Kind=="migration" && pool.People==1 &&
        pool.Origin=="southwest" && pool.Destination=="sichuan" && pool.Purpose=="hosted_migration";

    private static void Reject(Action operation)
    {
        try { operation(); }
        catch(InvalidOperationException) { return; }
        throw new InvalidOperationException("The closed coverage gate accepted an unauthorized operation.");
    }

    private static void Check(bool valid,string reason)
    {
        if(!valid)throw new InvalidOperationException(reason);
    }
}
