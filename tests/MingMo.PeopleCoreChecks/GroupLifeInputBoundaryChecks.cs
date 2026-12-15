using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class GroupLifeInputBoundaryChecks
{
    private static IEnumerable<DomainRule> Fixture(Func<MonthInput,DomainPlan> environment,bool declaresPopulation)
    {
        var original=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)!
            .Invoke(null,null)!;
        return original.Select(rule=>rule.Id!="environment"?rule:
            new DomainRule(rule.Id,rule.Version,rule.Initial,environment) { ImplementationId="qa-life-input-boundary/1",PublishesPopulationReceipts=declaresPopulation });
    }

    internal static void Run()
    {
        var options=new WorldOptions { StartYear=1644,Seed=0,HistoryEnabled=false };
        var opening=Geography.Create(options);
        var production=Game.Open(options);
        production.AdvanceTo(60);
        if(production.State.Batches[2].Facts["environment"].Count(f=>f.Topic=="region_environment_settled")!=opening.Regions.Count)
            throw new InvalidOperationException("The normal game did not publish full committed population receipts.");

        foreach(string mode in new[]{"absent","declared-absent","complete","partial","wrong"})
        {
            bool evaluated=false;
            var w = new World(opening,options,Fixture(input=>
            {
                if(input.Month==2)
                {
                    evaluated=true;
                    bool offered=input.PreviousFacts.TryGetValue(CommittedGroupLife.EnvironmentInput,out var rows);
                    if(offered!=(mode=="complete") || offered && rows.Count!=opening.Regions.Count)
                        throw new InvalidOperationException("Partial or synthetic population provenance reached the environment.");
                }
                var result=EnvironmentRules.Plan(input);
                if(input.Month!=1 || mode=="complete")return result;
                var receipts=result.Facts.Where(f=>f.Topic=="region_environment_settled").ToArray();
                if(mode=="wrong")receipts[0].Numbers["deaths"]=checked(receipts[0].N("deaths")+1);
                else foreach(var receipt in mode is "absent" or "declared-absent"?receipts:receipts.Take(1))
                {
                    receipt.Numbers.Remove("births");
                    receipt.Numbers.Remove("deaths");
                }
                return result;
            },mode=="declared-absent"));
            w.AdvanceTo(59);
            string before=w.Save();
            try { w.AdvanceTo(60); }
            catch(ArgumentException e) when(e.Message.Contains("environment receipt",StringComparison.Ordinal))
            {
                if(mode is not ("wrong" or "partial" or "declared-absent") || evaluated || w.Save()!=before)throw;
                continue;
            }
            if(mode is not ("absent" or "complete") || !evaluated || w.Day!=60)
                throw new InvalidOperationException("Missing or malformed life inputs were not gated at the committed boundary.");
        }
        Console.WriteLine("Legacy omission preserved; full production receipts delivered; declared omission, partial and false population receipts failed atomically.");
    }
}
