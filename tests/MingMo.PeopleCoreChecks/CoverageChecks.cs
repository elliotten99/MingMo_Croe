using MingMo.Core;

internal static class CoverageChecks
{
    private const string Region = "central_plains";

    internal static void Run()
    {
        var options = new WorldOptions { StartYear=1640, Seed=0 };
        options.Parameters[World.DailyHouseholdFoodOption]=new Record { Numbers={ ["enabled"]=1 } };
        var ordinary=Game.Open(options);
        ordinary.AdvanceTo(1);
        Reject(()=>ordinary.ChangeResidentCoverage("a","fake",1,0,true));

        options.Parameters[World.SyntheticResidentCoveragePrefix+"a"]=Anchor(0,"contact/a",null);
        options.Parameters[World.SyntheticResidentCoveragePrefix+"b"]=Anchor(1,"contact/b","fixture/unfinished-duty/b");
        options.Parameters[World.SyntheticResidentCoveragePrefix+"unseen"]=Anchor(2,null,null);
        var world=Game.Open(options);
        var opening=Geography.Create(options);
        var corridor=opening.Routes.Values.First(r=>r.Corridor.Length>0).Corridor;
        world.SuspendMigrationPassageForExperiment(corridor,1,"test-existing-experiment");
        Check(world.Save().StartsWith("MINGMO2.",StringComparison.Ordinal),"Existing admission format changed before conversion.");
        world.AdvanceTo(1);
        var original=world.Conservation();
        long residents=world.State.Accounts[Region].People;
        var first=world.ChangeResidentCoverage("a","convert/a",1,0,true);
        var afterFirst=world.Save();
        Check(afterFirst.StartsWith("MINGMO3.",StringComparison.Ordinal),"Coverage journal needs its own version.");
        Check(first.Refs.Contains("contact/a") && first.Refs.Contains("presence/0") &&
              first.Text["prior_person_history"]=="unknown","The change lost its stable source or manufactured earlier life.");
        var repeat=world.ChangeResidentCoverage("a","convert/a",1,0,true);
        Check(world.Save()==afterFirst && repeat.N("version")==1 && repeat.Basis==first.Basis,"Same operation posted twice.");
        Reject(()=>world.ChangeResidentCoverage("b","conflict/b",1,0,true));
        Reject(()=>world.ChangeResidentCoverage("a","convert/a",1,0,false));
        Reject(()=>world.ChangeResidentCoverage("a","same-day-merge/a",1,1,false));
        Reject(()=>world.ChangeResidentCoverage("unseen","without-contact",1,1,true));
        Check(world.Save()==afterFirst,"An unsuccessful operation changed the native state.");

        var second=world.ChangeResidentCoverage("b","convert/b",1,1,true);
        var open=world.ReadResidentCoverage("b");
        Check(second.Refs.Contains("fixture/unfinished-duty/b") && open.N("detailed")==2 &&
            open.N("group_remainder")==residents-2 && open.N("people")==residents,
            "The one resident pool and its identity/obligation lost exclusive coverage.");
        AssertConserved(original,world.Conservation());
        world.AdvanceTo(2);
        Reject(()=>world.ChangeResidentCoverage("b","blocked-duty/b",2,2,false));
        Reject(()=>world.ChangeResidentCoverage("a","late/a",1,2,false));
        var beforeMerge=world.Save();
        Check(Game.Restore(beforeMerge).Save()==beforeMerge,"Mixed old and new journal did not restore byte-for-byte.");
        var regionalMeal=world.ReadDailyHouseholdRation(Region);
        var personalMeals=new[]{"a","b"}.Select(world.ReadDetailedResidentRation).ToArray();
        Check(personalMeals.All(f=>f.Refs.Contains(regionalMeal.Basis) && f.N("consumed")<=f.N("need")) &&
              personalMeals.Sum(f=>f.N("need"))>0 &&
              personalMeals.Sum(f=>f.N("need"))<=regionalMeal.N("need") &&
              personalMeals.Sum(f=>f.N("consumed"))<=regionalMeal.N("consumed"),
              "Detailed residents did not participate in the single real daily ration.");
        var resumed=Game.Restore(world.Save());
        long used=resumed.Conservation().N("consumed");
        Check(world.Save()==resumed.Save() && resumed.ChangeResidentCoverage("a","convert/a",1,0,true).N("version")==1 &&
            resumed.Conservation().N("consumed")==used && resumed.Save()==world.Save(),
            "Prior-operation recovery debited food or changed the old receipt.");

        world.AdvanceTo(31);
        resumed.AdvanceTo(29);
        resumed=Game.Restore(resumed.Save());
        resumed.AdvanceTo(31);
        var closed=world.State;
        Check(world.Save()==resumed.Save() && closed.Month==1 &&
              world.ReadResidentCoverage("b").Text["authority"]=="resident_detail" &&
              world.ReadResidentCoverage("b").Refs.Contains("fixture/unfinished-duty/b") &&
              closed.Batches[1].Regions.Count==opening.Regions.Count,
              "Unresolved personal obligations blocked another region or lost their coverage at the month boundary.");
        Reject(()=>world.ChangeResidentCoverage("b","blocked-at-m31",31,2,false));
        Reject(()=>world.ChangeResidentCoverage("unseen","no-new-census-attribution",31,2,true));
        var merge=world.ChangeResidentCoverage("a","merge/a",31,2,false);
        Check(merge.N("version")==3 && world.ReadResidentCoverage("a").Text["authority"]=="resident_group" &&
              world.ReadResidentCoverage("b").Text["authority"]=="resident_detail" &&
              world.Save()==Game.Restore(world.Save()).Save(),
              "The cross-month merge did not preserve the other person's identity and obligation.");
        CheckAnonymousMigration();
        Console.WriteLine("coverage v0→3; real shared ration and cross-month household obligations; anonymous departures retain the same physical count; identical native replay");
    }

    private static void CheckAnonymousMigration()
    {
        var options=new WorldOptions { StartYear=1640, HistoryEnabled=false };
        options.Parameters[World.DailyHouseholdFoodOption]=new Record { Numbers={ ["enabled"]=1 } };
        options.Parameters[World.SyntheticResidentCoveragePrefix+"variant"]=Anchor(0,"contact/variant",null);
        var opening=new Opening { StartYear=1640 };
        opening.Polities["p"]=new PolitySpec { Id="p",Seat="receiver" };
        foreach(var name in new[]{Region,"receiver"})
            opening.Regions[name]=new RegionSpec { Id=name,Polity="p",LegalPolity="p",Controller="p",People=3,Grain=10,NeedPerMonth=30 };
        opening.Routes["movement"]=new RouteSpec { Id="movement",Origin=Region,Destination="receiver",Capacity=10,TravelDays=1 };
        DomainState Initial(Opening _) => new DomainState();
        DomainPlan None(MonthInput _) => new DomainPlan();
        DomainPlan Food(MonthInput input)
        {
            var plan=new DomainPlan();
            foreach(var ration in input.DailyHouseholdRations)
                plan.Regions.Add(ration.Key,new RegionSettlement { Need=ration.Value.Need,Consumed=ration.Value.Consumed });
            return plan;
        }
        DomainPlan Civil(MonthInput input)
        {
            var plan=new DomainPlan();
            foreach(var name in input.Opening.Regions.Keys)
                plan.Jurisdictions.Add(name,new Jurisdiction { Region=name,LegalPolity="p",Controller="p",Collector="p" });
            return plan;
        }
        DomainPlan Move(MonthInput input)
        {
            var plan=new DomainPlan();
            if(input.Month==1)
                plan.Flows.Add(new FlowProposal { Kind="migration",Origin=Region,Destination="receiver",People=3,
                    Route=new List<string> { "movement" }, Basis="synthetic authorized group departure" });
            return plan;
        }
        var rules=new[] { new DomainRule("environment","coverage-test/1",Initial,Food),
            new DomainRule("economy","coverage-test/1",Initial,Move),new DomainRule("polities","coverage-test/1",Initial,Civil),
            new DomainRule("history","coverage-test/1",Initial,None),new DomainRule("public","coverage-test/1",Initial,None) };
        var world=new World(opening,options,rules);
        world.AdvanceTo(1);
        var unrepresented=World.Load(world.Save(),opening,options,rules);
        world.ChangeResidentCoverage("variant","coverage/variant",1,0,true);
        world.AdvanceTo(30);
        unrepresented.AdvanceTo(30);
        var inTransit=world.State.FlowPools.Values.Single(f=>f.Kind=="migration");
        var otherTransit=unrepresented.State.FlowPools.Values.Single(f=>f.Kind=="migration");
        Check(inTransit.People==3 && inTransit.People==otherTransit.People && world.State.Accounts[Region].People==0 &&
            world.ReadResidentCoverage("variant").S("authority")=="no_longer_present",
            "Representation reduced actual departure or gave a named role to an anonymous ticket.");
        world.AdvanceTo(60);
        unrepresented.AdvanceTo(60);
        Check(world.State.FlowPools[inTransit.Id].SettledMonth==2 &&
            world.State.Accounts["receiver"].People==unrepresented.State.Accounts["receiver"].People &&
            world.State.Accounts["receiver"].People==6 && world.Conservation().N("people")==6,
            "The actual movement failed to transfer the shared physical custody exactly once.");
    }

    private static Record Anchor(long slot,string contact,string obligation)
    {
        var anchor=new Record();
        anchor.Text["source"]="synthetic_opening";
        anchor.Text["region"]=Region;
        anchor.Text["household"]="household/"+slot;
        anchor.Text["presence"]="presence/"+slot;
        if(contact!=null)anchor.Text["contact"]=contact;
        if(obligation!=null)anchor.Text["obligation"]=obligation;
        anchor.Numbers["slot"]=slot;
        anchor.Numbers["clear_obligations"]=obligation==null?1:0;
        return anchor;
    }

    private static void AssertConserved(Record before,Record after)
    {
        foreach(var quantity in new[]{"people","grain","silver","consumed"})
            Check(before.N(quantity)==after.N(quantity),"Representation changed "+quantity);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch(InvalidOperationException) { return; }
        throw new InvalidOperationException("An unsupported conversion was accepted.");
    }

    private static void Check(bool condition,string text)
    {
        if(!condition)throw new InvalidOperationException(text);
    }
}
