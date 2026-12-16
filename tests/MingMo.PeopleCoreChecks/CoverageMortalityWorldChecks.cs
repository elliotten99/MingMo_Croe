using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MingMo.Core;

internal static class CoverageMortalityWorldChecks
{
    private const string Region="central_plains";

    internal static void Run()
    {
        // Representation is the only fork input. These are explicitly synthetic
        // low-population and mortality exposures using the actual World rules.
        foreach(var (rate,loss) in new[]{(10000,3),(3334,1)})
        {
            var options=new WorldOptions { Seed=0,StartYear=1640,HistoryEnabled=false };
            options.Parameters[World.DailyHouseholdFoodOption]=new Record { Numbers={ ["enabled"]=1 } };
            for(int index=0;index<2;index++)
            {
                var row=new Record {
                    Text={ ["source"]="synthetic_opening",["region"]=Region,["household"]="test/household/"+index,
                        ["presence"]="test/presence/"+index,["contact"]="test/contact/"+index },
                    Numbers={ ["slot"]=index,["clear_obligations"]=index==0?1:0 }
                };
                options.Parameters[World.SyntheticResidentCoveragePrefix+"fixture"+index]=row;
            }
            options.Parameters[World.SyntheticResidentCoveragePrefix+"fixture1"].Text["obligation"]="existing-unresolved-obligation";
            var opening=Geography.Create(options);
            opening.NaturePolicy.Numbers["birth_rate_bp"]=0;
            opening.NaturePolicy.Numbers["base_death_rate_bp"]=rate;
            opening.NaturePolicy.Numbers["hunger_death_rate_bp"]=0;
            opening.Regions[Region].People=3;
            opening.Regions[Region].NeedPerMonth=3;
            opening.Regions[Region].Grain=120;

            var rules=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.NonPublic|BindingFlags.Static)!
                .Invoke(null,null)!;
            var simple=new World(opening,options,rules);
            simple.AdvanceTo(1);
            var common=simple.Save();
            var represented=World.Load(common,opening,options,rules);
            represented.ChangeResidentCoverage("fixture0","exposure/coverage/a",1,0,true);
            represented.ChangeResidentCoverage("fixture1","exposure/coverage/b",1,1,true);

            simple.AdvanceTo(60);
            represented.AdvanceTo(60);
            var a=simple.State;var b=represented.State;
            var month=a.Batches[1].Regions[Region];
            Check(month.Deaths==loss && b.Batches[1].Regions[Region].Deaths==loss,
                "Changing the representation changed physical deaths.");
            var later=a.Batches[2].Regions[Region];
            var other=b.Batches[2].Regions[Region];
            Check(a.Accounts[Region].People==b.Accounts[Region].People &&
                later.AbleWorkers==other.AbleWorkers && later.Produced==other.Produced &&
                a.Accounts[Region].Consumed==b.Accounts[Region].Consumed,
                "Changing the representation changed next-period labor, food or physical residents.");
            string expected=loss==3?"death_by_exhaustive_census":"residence_unresolved";
            foreach(var person in new[]{"fixture0","fixture1"})
                Check(represented.ReadResidentCoverage(person).S("authority")==expected &&
                    represented.ReadDetailedResidentRation(person)==null,"An uncertain or ended identity retained an assured local share.");
            Check(represented.ReadResidentCoverage("fixture1").Refs.Contains("existing-unresolved-obligation") &&
                World.Load(represented.Save(),opening,options,rules).Save()==represented.Save(),
                "Physical closure discarded an identity's obligation or broke native replay.");
            Console.WriteLine($"Same World P1 deaths {month.Deaths}/{b.Batches[1].Regions[Region].Deaths}; M2 workers {later.AbleWorkers}/{other.AbleWorkers}; grain {later.Produced}/{other.Produced}; identity={expected}");
            CheckAfterSafeMerge(common,opening,options,rules,loss,expected);
        }
    }

    private static void CheckAfterSafeMerge(string common,Opening opening,WorldOptions options,
        IEnumerable<DomainRule> rules,int loss,string expected)
    {
        const string resident="fixture0", unused="fixture1";
        var detail=World.Load(common,opening,options,rules);
        detail.ChangeResidentCoverage(resident,"known-before-merge",1,0,true);
        detail.AdvanceTo(2);
        var merged=World.Load(detail.Save(),opening,options,rules);
        merged.ChangeResidentCoverage(resident,"representation-only-merge",2,1,false);
        Check(merged.ReadResidentCoverage(resident).N("detailed")==0,"The alternate branch did not safely merge.");
        merged=World.Load(merged.Save(),opening,options,rules);
        foreach(var world in new[]{detail,merged})world.AdvanceTo(31);
        Check(detail.State.Batches[1].Regions[Region].Deaths==loss && merged.State.Batches[1].Regions[Region].Deaths==loss &&
            detail.ReadResidentCoverage(resident).S("authority")==expected &&
            merged.ReadResidentCoverage(resident).S("authority")==expected,
            "The previously tracked resident lost its physical identity outcome after safe merge.");
        foreach(var world in new[]{detail,merged})
        {
            var history=world.State.Batches[1];
            Check(history.Facts.TryGetValue("resident_coverage_outcomes",out var outcomes) &&
                outcomes.Count==1 && outcomes[0].Subject==resident &&
                outcomes[0].S("outcome")==expected && outcomes.All(f=>f.Subject!=unused),
                "The cutoff did not follow precisely the previously tracked resident.");
            var source=outcomes!.Single();
            Check(source.S("mortality_scope")=="region" && source.N("pre_death_count")==3 &&
                source.N("actual_death_count")==loss && source.Refs.Contains("known-before-merge") &&
                source.Refs.Contains("test/presence/0") &&
                world.ReadResidentCoverage(resident).Refs.Contains(source.Basis),
                "The identity result lacks the shared physical and prior custody evidence.");
            Check(World.Load(world.Save(),opening,options,rules).Save()==world.Save(),
                "The completion did not replay from the same original operations.");
        }
        Console.WriteLine($"Kept detail / safe merge: same tracked resident cutoff proof, deaths {loss}/{loss}, identity={expected}.");
    }

    private static void Check(bool valid,string reason)
    {
        if(!valid)throw new InvalidOperationException(reason);
    }
}
