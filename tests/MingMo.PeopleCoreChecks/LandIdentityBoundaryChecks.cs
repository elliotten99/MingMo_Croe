using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MingMo.Core;

internal static class LandIdentityBoundaryChecks
{
    private const string Region="central_plains";
    private const string Resident="test-resident-without-title";
    private const string PrivateHousehold="nonpublic-fixture-household";
    private const string PrivateObligation="nonpublic-fixture-obligation";

    internal static void Run()
    {
        var options=new WorldOptions { Seed=0,StartYear=1644,HistoryEnabled=false };
        options.Parameters[World.DailyHouseholdFoodOption]=new Record { Numbers={ ["enabled"]=1 } };
        options.Parameters[World.SyntheticResidentCoveragePrefix+Resident]=new Record {
            Text={ ["source"]="synthetic_opening",["region"]=Region,["household"]=PrivateHousehold,
                ["presence"]="fixture-presence",["contact"]="fixture-contact",["obligation"]=PrivateObligation },
            Numbers={ ["slot"]=0 }
        };
        var opening=Geography.Create(options);
        // Explicit synthetic fatal exposure of an existing resident. This does
        // not assign a private account, a land title, an heir or filing rights.
        opening.NaturePolicy.Numbers["birth_rate_bp"]=0;
        opening.NaturePolicy.Numbers["base_death_rate_bp"]=10000;
        opening.NaturePolicy.Numbers["hunger_death_rate_bp"]=0;
        opening.Regions[Region].People=3;
        opening.Regions[Region].NeedPerMonth=3;
        opening.Regions[Region].Grain=120;
        var calls=new HashSet<string>(StringComparer.Ordinal);
        var original=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)!
            .Invoke(null,null)!;
        var rules=original.Select(rule=>new DomainRule(rule.Id,rule.Version,rule.Initial,input=>
        {
            if(input.Month==2)
            {
                calls.Add(rule.Id);
                VerifyView(input,rule.Id);
            }
            return rule.Plan(input);
        }) { ImplementationId="privacy-fixture/"+rule.Id,
            PublishesPopulationReceipts=rule.Id=="environment" }).ToArray();
        var world=new World(opening,options,rules);
        world.AdvanceTo(1);
        world.ChangeResidentCoverage(Resident,"fixture-materialize",1,0,true);
        world.AdvanceTo(30);
        var custody=world.ReadResidentCoverage(Resident);
        Check(custody.S("authority")=="death_by_exhaustive_census" && custody.S("household")==PrivateHousehold &&
            custody.Refs.Contains(PrivateObligation),"The underlying developer/legal audit evidence was deleted.");
        var reopened=World.Load(world.Save(),opening,options,rules);
        Check(reopened.ReadResidentCoverage(Resident).Refs.SequenceEqual(custody.Refs),"The private audit references did not survive load.");
        foreach(string address in new[]{"person:"+Resident,"group:"+Resident,"private:"+Resident})
        {
            bool rejected=false;
            try { reopened.View(address); }
            catch(ArgumentException) { rejected=true; }
            Check(rejected,"A lookalike selector acquired private knowledge.");
        }
        reopened.AdvanceTo(60);
        Check(calls.Contains("land") && calls.Contains("economy") && calls.Contains("environment") && calls.Contains("public"),
            "The real planners did not consume the constrained second-month views.");
        var native=reopened.State;
        var parcel=native.Domains["land"].Rows["parcel/"+Region+"/holding"];
        Check(parcel.S("title_owner")=="private:"+Region+":land_title" && parcel.N("right_version")==1 &&
            !native.SignalPools.Values.Any(o=>o.Topic=="inheritance_petition" && o.Values.S("parcel_id")==parcel.S("parcel_id")),
            "A different resident's confirmed death affected the actual title or inheritance procedure.");
        Console.WriteLine("Actual private custody and obligations replay internally; land, public, market and nature see no resident identity or kinship. Public mortality 3 and original title v1 persist.");
    }

    private static void VerifyView(MonthInput input,string domain)
    {
        Check(!input.Options.Parameters.Keys.Any(k=>k.StartsWith(World.SyntheticResidentCoveragePrefix,StringComparison.Ordinal)) &&
            !input.Options.Parameters.ContainsKey(World.LiveResidentCoverageOption),
            domain+" received private resident or family configuration.");
        Check(input.Accounts.Values.All(a=>a.Text.Keys.Concat(a.Numbers.Keys).All(k=>
            !k.StartsWith("resident_coverage_",StringComparison.Ordinal) &&
            !k.StartsWith("resident_player_start_",StringComparison.Ordinal))),domain+" received a private resident fact from a shared account.");
        Check(input.PreviousFacts.Values.SelectMany(f=>f).All(f=>f.Subject!=Resident &&
            !f.Refs.Contains(PrivateObligation) && !f.Refs.Contains(PrivateHousehold)) &&
            input.Known.Values.All(n=>n.Recipient!="person:"+Resident),domain+" received an unauthorized identity reference.");
        if(domain=="land")
        {
            Check(input.Accounts[Region].Deaths==3 && input.Opening.PrivateHolders.ContainsKey("private:"+Region+":land_title"),
                "The authorized land projection lost aggregate mortality or the existing holder.");
        }
    }

    private static void Check(bool condition,string evidence)
    {
        if(!condition)throw new InvalidOperationException(evidence);
    }
}
