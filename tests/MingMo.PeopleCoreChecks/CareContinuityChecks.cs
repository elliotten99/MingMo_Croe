using MingMo.Core;
using Axis=MingMo.Core.People.Nature.PopulationAxis;

internal static class CareContinuityChecks
{
    private const string Region="liaodong", Home="house";
    private const string Root="resident_coverage_household_care/1/";
    private static int checks;
    private static readonly List<string> failures=new();

    private static void Check(bool pass,string message)
    {
        ++checks;
        if(!pass)failures.Add(message);
    }

    private static void Local()
    {
        // Same service and medication, different overlap with the observed survivors.
        var prior=PopulationPressure.Initial(100);
        prior.Numbers["month"]=3;
        prior.Numbers["frailty_bp"]=2500;
        prior.Numbers["nutrition_debt_bp"]=3000;
        prior.Numbers["recovery_months"]=1;
        var food=new Record{Numbers={["consumed"]=10,["need"]=10,["production"]=10}};
        var social=new Record{Numbers={["care_completed"]=2,["medicine_used"]=1,["care_waiting"]=2}};
        Record Step(int moved,int dead=0,int incoming=0,long publicCare=0)
        {
            var remaining=new Account{People=100-moved-dead+incoming,MigrationOut=moved,Deaths=dead,MigrationIn=incoming};
            return PopulationPressure.Advance(Region,4,prior,remaining,food,social,
                new Record{Numbers={["care_units"]=publicCare}}).Audit;
        }
        var full=Step(0);
        var half=Step(50);
        var exchanged=Step(50,incoming:50);
        var lost=Step(0,dead:1);
        var vacant=Step(100);
        Check(full.N("frailty_recovered_bp")==300 && full.N("nutrition_recovered_bp")==800,"unchanged coverage rate");
        Check(half.N("frailty_recovered_bp")==0 && half.N("nutrition_recovered_bp")==500,
            "half left, unverified services amplified to "+half.N("frailty_recovered_bp"));
        Check(half.N("local_care_lower",-1)==0 && half.N("local_care_upper")==2 &&
            half.N("medicated_care_lower",-1)==0 && half.N("medicated_care_upper")==1,"unknown care intersection");
        Check(lost.N("local_care_lower")==1 && lost.N("medicated_care_lower",-1)==0 &&
            lost.N("frailty_recovered_bp")==101,"death reduces evidence before dividing");
        Check(exchanged.N("frailty_recovered_bp")==0 && exchanged.N("local_care_lower",-1)==0,"incoming is not prior care");
        Check(vacant.N("local_care_upper",-1)==0 && vacant.N("medicated_care_upper",-1)==0 &&
            vacant.N("frailty_recovered_bp")==0,"empty district retains no benefits");
        Check(Step(100,incoming:100).N("local_care_upper",-1)==0,"arrivals cannot inherit care");
        Check(full.N("supported_care_patients")==2 && full.N("recovering")==2,"medicated patient duplicated");
        Check(Step(0,publicCare:2).N("frailty_recovered_bp")==300,"overlapping service counted twice");
        Check(social.N("care_completed")==2 && social.N("medicine_used")==1 && prior.N("observed_people")==100,
            "prior ledger mutated");
        Console.WriteLine($"local before={full.N("frailty_recovered_bp")} half={half.N("frailty_recovered_bp")} one_death={lost.N("frailty_recovered_bp")}");
    }

    private static World Fixture(bool revoked=false)
    {
        var o=new WorldOptions{StartYear=1640,Seed=0};
        o.Parameters[World.DailyPhaseCheckpointOption]=new Record{Numbers={["enabled"]=1}};
        // These controlled people already occupy synthetic resident slots.
        o.Parameters["qualification_transport"]=new Record{Numbers={["enabled"]=0}};
        int slot=0;
        foreach(string who in new[]{"carer","dependent"})
            o.Parameters[World.SyntheticResidentCoveragePrefix+who]=new Record {
                Text={["source"]="synthetic_opening",["region"]=Region,["household"]=Home,
                    ["presence"]="presence/"+who,["contact"]="contact/"+who},
                Numbers={["slot"]=slot++,["clear_obligations"]=1}};
        const string source="synthetic_household_care_v1",grant="controlled_household_care_agreement_v1/A";
        o.Parameters[grant]=new Record {
            Text={["source"]=source,["region"]=Region,["household"]=Home,["caregiver"]="carer",
                ["dependent"]="dependent",["signer"]="signer"},
            Numbers={["authorized_day"]=1,["through_day"]=70,["service_month"]=1,["worker_months"]=1,
                ["revoked_day"]=revoked?31:0}};
        o.Parameters["controlled_household_care_witness_v1/A"]=new Record{
            Text={["source"]=source,["region"]=Region,["household"]=Home,["caregiver"]="carer",
                ["dependent"]="dependent",["witness"]="observer",["event"]="event/A",["agreement"]=grant},
            Numbers={["reported_day"]=31,["service_day"]=30,["worker_months"]=1}};
        foreach(int day in new[]{31,32,33,61})
            o.Parameters["controlled_household_care_claim_v1/c"+day]=new Record {
                Text={["source"]=source,["actor"]="carer",["case"]="A"},Numbers={["day"]=day}};
        var w=Game.OpenNew(o,Game.EmploymentBaseline);
        w.AdvanceTo(1);
        w.ChangeResidentCoverage("carer","original/carer",1,0,true);
        w.ChangeResidentCoverage("dependent","original/dependent",1,1,true);
        return w;
    }
    private static void Household()
    {
        var ordinary=Fixture();
        ordinary.AdvanceTo(29);
        var early=Game.Restore(ordinary.Save());
        early.ChangeResidentCoverage("carer","early",29,2,false);
        early.AdvanceTo(32);
        Check(early.State.Accounts[Region].S(Root+"claim/c32")=="unverified_custody","merge before service");
        ordinary.AdvanceTo(31);
        var first=ordinary.ReadRegionPopulation(Region,1);
        var other=Game.Restore(ordinary.Save());
        other.ChangeResidentCoverage("carer","merge/carer",31,2,false);
        other.ChangeResidentCoverage("dependent","merge/dependent",31,3,false);
        Check(other.State.Accounts[Region].S(Root+"claim/c31")=="awaiting_independent_completion",
            "received evidence used prematurely");
        var p1=other.CommitDayPhase(32,"P1",other.DayPhaseToken());
        var resumed=Game.Restore(other.Save());
        Check(resumed.State.Accounts[Region].N(Root+"worker_months")==0,"P1 spent work");
        var p2=resumed.CommitDayPhase(32,"P2",p1.ResultToken);
        Check(resumed.CommitDayPhase(32,"P2",p1.ResultToken).ResultToken==p2.ResultToken,"claim retry");
        ordinary.AdvanceTo(33);
        resumed.AdvanceTo(33);
        other.AdvanceTo(33);
        var a=resumed.State.Accounts[Region];
        Check(ordinary.State.Accounts[Region].S(Root+"claim/c32")=="fulfilled","detail control");
        Check(a.S(Root+"claim/c32")=="fulfilled" && a.S(Root+"claim/c33")=="already_fulfilled" &&
            a.N(Root+"worker_months")==1,"merged filing lost: "+a.S(Root+"claim/c32"));
        foreach(string person in new[]{"carer","dependent"})
        {
            string prefix=Root+"accepted/A/"+person;
            Check(a.S(prefix+"/custody")=="original/"+person && a.S(prefix+"/merge")=="merge/"+person,"source trace "+person);
        }
        Check(other.StateHash()==resumed.StateHash() && ordinary.Conservation().Numbers.SequenceEqual(resumed.Conservation().Numbers),
            "restore or physical ledger differs");
        Check(a.N("resident_coverage_detailed")==0 && a.People==ordinary.State.Accounts[Region].People,"claim minted details");
        other.AdvanceTo(61);
        var next=other.State;
        Check(next.Accounts[Region].S(Root+"claim/c61")=="already_fulfilled" &&
            next.Accounts[Region].N(Root+"worker_months")==1 &&
            next.Accounts[Region].N("resident_coverage_household_care/2/worker_months")==0,"claim rolled over");
        var prior=next.Batches[1].Facts["environment"].Single(f=>f.Topic=="region_social_settled" && f.Subject==Region);
        var pressure=next.Batches[2].Facts["environment"].Single(f=>f.Topic=="group_pressure" && f.Subject==Region);
        Check(prior.N("care_completed")>0 && pressure.N("local_care_lower")==prior.N("care_completed") &&
            pressure.N("local_care_upper")==prior.N("care_completed"),"local care audit missing from v3");
        var hash=other.StateHash();
        var historical=other.ReadRegionPopulation(Region,1);
        var frame=other.ReadRegionPopulation(Region,2);
        Check(first.Key==historical.Key && historical.Rows.Select(x=>(x.Axis,x.Label,x.Lower,x.Upper,x.Basis))
            .SequenceEqual(first.Rows.Select(x=>(x.Axis,x.Label,x.Lower,x.Upper,x.Basis))),"later claims rewrote first region frame");
        Check(frame.People==pressure.N("actual_people") && frame.Day==60 &&
            frame.Rows.All(x=>x.ObservedDay==60 && x.Basis.Contains(frame.Key)),"mixed regional population cut");
        Check(Enum.GetValues<Axis>().All(axis=>frame.Rows.Where(x=>x.Axis==axis).Sum(x=>x.Lower)==frame.People &&
            frame.Rows.Count(x=>x.Axis==axis && x.Label=="unknown")==1),"regional dimensions multiply people");
        Check(first.Joint((Axis.Livelihood,"care_workers")).Lower==prior.N("care_workers") &&
            first.Joint((Axis.Household,"dependent")).Lower==prior.N("dependents") &&
            first.Joint((Axis.Affiliation,"qualified")).Lower==prior.N("qualified")-prior.N("new_qualifications"),
            "social facts were not aligned to the same working population");
        Check(first.Joint((Axis.Property,"unknown")).Lower==first.People &&
            first.Joint((Axis.Knowledge,"firsthand_arrival")).Upper==0,"regional wealth or unobserved journeys assigned to residents");
        bool future=false;
        try {other.ReadRegionPopulation(Region,3);}
        catch(ArgumentOutOfRangeException) {future=true;}
        Check(future && hash==other.StateHash(),"regional read exposed an open month or changed the world");
        var revoked=Fixture(true);
        revoked.AdvanceTo(31);
        revoked.ChangeResidentCoverage("carer","merge/carer",31,2,false);
        revoked.AdvanceTo(32);
        Check(revoked.State.Accounts[Region].S(Root+"claim/c32")=="authority_unavailable","revoked authority reused");
        Console.WriteLine($"household original={ordinary.State.Accounts[Region].S(Root+"claim/c32")} merged={a.S(Root+"claim/c32")} used={a.N(Root+"worker_months")}");
    }

    private static void PendingAdults()
    {
        const System.Reflection.BindingFlags internalStatic=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
        var record=typeof(World).Assembly.GetType("MingMo.Core.MigrationProgress")!.GetMethod("Record",internalStatic)!;
        var stage=typeof(PopulationSnapshot).GetField("ArrivalProgress",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
        Record Encode(object value) => (Record)typeof(EnvironmentRules).GetMethod("Scalars",internalStatic)!.Invoke(null,new[]{value})!;
        var profile=new SocietyProfile{CompositionEnabled=true};
        var cfg=new RegionEnvironmentDefinition{Society=profile,ReferencePeople=10};
        var src=new SocietyState{CompositionEnabled=1,CompositionClosedMonth=1,LastMonth=1,ObservedPeople=10,
            Dependents=2,Qualified=8,PendingAdults=4};
        var ages=new DependentCohort{Count=2,Id="children",DueMonth=8,AgeBasis="synthetic_uniform_opening"};
        src.DependentCohorts.Add(ages);
        var world=new WorldState();
        var env=new DomainState();
        env.Rows["social/from"]=Encode(src);
        env.Rows["social_age/from/children"]=Encode(ages);
        env.Rows["social_age/from/children"].Text["region"]="from";
        world.Domains["environment"]=env;
        var first=new Batch{Month=1,Id="batch1"};
        world.Batches[1]=first;
        foreach(string id in new[]{"child","adult"})
        {
            long n=id=="child"?2:4;
            var trip=new FlowPool{Id=id,Origin="from",Destination="to",StartMonth=1,BatchId=first.Id,People=n,Kind="migration"};
            trip.PeopleGroups[id=="child"?"qualification_unknown":"qualified"]=n;
            world.FlowPools[id]=trip;
            first.PostedFlows.Add(id);
        }
        record.Invoke(null,new object[]{world,first,true});
        var carried=first.Facts["migration_pending_adults"].Single();
        Check(carried.S("ticket")=="adult" && carried.N("adults")==4 && carried.N("pending_adults")==2,
            "attributed a child or discarded qualified adult progress");
        List<Record> Staged()=>env.Rows.Where(x=>x.Key.StartsWith("incoming_progress/")).Select(x=>x.Value).ToList();
        Check(Staged().Count==0,"formation credited before actual arrival");
        var outgoing=new PopulationSnapshot{People=4,MigrationOut=6,GroupOut={["other_qualified"]=4,["other_residents"]=2}};
        stage.SetValue(outgoing,new List<Record>());
        var left=SocietyRules.PlanMonth("from",2,cfg,src,outgoing,4).State;
        Check(left.PendingAdults==2 && left.Dependents==0 && left.ObservedPeople==4,"formation debit differs from adult ticket");
        var second=new Batch{Month=2,Id="batch2"};
        foreach(var flow in world.FlowPools.Values)
        {
            flow.Status="settled";
            flow.SettledMonth=2;
            second.SettledFlows.Add(flow.Id);
        }
        record.Invoke(null,new object[]{world,second,true});
        var incoming=new PopulationSnapshot{People=6,MigrationIn=6,GroupIn={["other_qualified"]=4,["other_residents"]=2}};
        stage.SetValue(incoming,Staged());
        var dest=new SocietyState{CompositionEnabled=1,LastMonth=2,CompositionClosedMonth=2};
        var arrived=SocietyRules.PlanMonth("to",3,cfg,dest,incoming,6).State;
        Check(left.PendingAdults+arrived.PendingAdults==src.PendingAdults && arrived.Dependents==2 && arrived.Qualified==4 &&
            arrived.HouseholdUnits==0,"migration created formation, kin or qualification rights");
        var formed=SocietyRules.PlanMonth("to",3,cfg,dest,incoming,6,formationAllowed:true);
        Check(formed.Audit.NewHouseholds==1 && formed.Audit.HouseholdFormationWorkers==2 &&
            formed.State.PendingAdults==0,"pending adult progress cannot be used with real labor");
    }

    public static void Run()
    {
        checks=0;
        failures.Clear();
        PendingAdults();
        Local();
        Household();
        if(failures.Count!=0)throw new InvalidOperationException(string.Join("; ",failures));
        Console.WriteLine($"PASS employment-care checks={checks} D30 service D31 merge D32 filing D33 repeat");
    }
}
