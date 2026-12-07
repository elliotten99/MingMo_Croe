using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class EnvironmentChecks
    {
        private static void Check(bool ok,string why) { if (!ok) throw new InvalidOperationException("EnvironmentChecks: "+why); }
        private static void Same(long a,long b,string why) { Check(a == b,why+": "+a+" != "+b); }
        private static void Reject(Action action,string why) { try { action(); } catch (ArgumentException) { return; } throw new InvalidOperationException("Expected rejection: "+why); }
        private static Opening Fixture(int people=100)
        {
            var o = new Opening { StartYear=1640, StartMonth=1 };
            foreach (string id in new[] {"exposed","control"})
                o.Regions.Add(id,new RegionSpec { Id=id,People=people,Grain=300,Basin="lower",YieldPerMonth=100,NeedPerMonth=20,
                    WaterNeed=10,SoilCapacity=10,OpeningSoilWater=10,SoilEvaporationBp=0,
                    YieldByMonthBp=Enumerable.Repeat(10000,12).ToList(),GrowingMonths=Enumerable.Range(1,12).ToList(),HarvestMonths=Enumerable.Range(1,12).ToList() });
            var basin = new BasinSpec { OpeningWater=100,StorageCapacity=200,RechargeByMonth=Enumerable.Repeat(20L,12).ToList(),ReleaseCapacity=20 };
            basin.Numbers["downstream_capacity"]=0; o.Basins.Add("lower",basin);
            o.NaturePolicy.Numbers["max_hunger_labor_loss_bp"]=4000;
            o.NaturePolicy.Numbers["birth_rate_bp"]=0; o.NaturePolicy.Numbers["base_death_rate_bp"]=0;
            o.NaturePolicy.Numbers["hunger_death_rate_bp"]=0; o.NaturePolicy.Numbers["weather_variation_bp"]=0;
            return o;
        }
        private static SortedDictionary<string,Account> Accounts(Opening o)
        { return new SortedDictionary<string,Account>(o.Regions.ToDictionary(p=>p.Key,p=>new Account {People=p.Value.People,Grain=p.Value.Grain,Silver=17}),StringComparer.Ordinal); }
        private static Modifier Drought(int value=7500,int start=1,int end=12,string source="synthetic/drought")
        { return new Modifier {Target="exposed",Channel="water_loss_bp",Value=value,StartMonth=start,EndMonth=end,Source=source}; }
        private static DomainPlan Step(Opening o,DomainState state,SortedDictionary<string,Account> accounts,int month,params Modifier[] mods)
        {
            int offset=o.StartMonth+month-2;
            return EnvironmentRules.Plan(new MonthInput {Opening=o,State=state,Accounts=accounts,Modifiers=mods.ToList(),Month=month,Day=month*30,Year=o.StartYear+offset/12,MonthOfYear=offset%12+1});
        }
        private static void Commit(SortedDictionary<string,Account> accounts,DomainPlan plan)
        {
            foreach (var p in plan.Regions) { var a=accounts[p.Key]; var r=p.Value; a.People+=r.Births-r.Deaths;a.Grain+=r.Produced-r.Consumed;a.Births+=r.Births;a.Deaths+=r.Deaths; }
        }
        private static DomainState Copy(DomainState source)
        {
            var copy=new DomainState(); foreach (var p in source.Rows) { var r=new Record();foreach(var n in p.Value.Numbers) r.Numbers.Add(n.Key,n.Value);foreach(var t in p.Value.Text)r.Text.Add(t.Key,t.Value);r.Refs.AddRange(p.Value.Refs);copy.Rows.Add(p.Key,r); }return copy;
        }
        private static string Dump(DomainState data)
        { return string.Join("|",data.Rows.Select(p=>p.Key+":"+string.Join(",",p.Value.Numbers.Select(n=>n.Key+"="+n.Value.ToString(CultureInfo.InvariantCulture)))+":"+string.Join(",",p.Value.Text.Select(t=>t.Key+"="+t.Value)))); }
        private static void Water(DomainState state)
        {
            foreach(var p in state.Rows.Where(p=>p.Key.StartsWith("water/",StringComparison.Ordinal)))
            { var r=p.Value; Same(r.N("opening_water")+r.N("recharge"),r.N("closing_water")+r.N("evaporation")+r.N("pressure_loss")+r.N("crop_use")+r.N("spill"),"Global water"); }
            foreach(var p in state.Rows.Where(p=>p.Key.StartsWith("water_basin/",StringComparison.Ordinal)))
            { var r=p.Value; Same(r.N("opening_water")+r.N("incoming")+r.N("recharge"),r.N("closing_water")+r.N("evaporation")+r.N("pressure_loss")+r.N("irrigation")+r.N("outflow")+r.N("spill"),"Basin water"); }
            foreach(var p in state.Rows.Where(p=>p.Key.StartsWith("water_soil/",StringComparison.Ordinal)))
            { var r=p.Value; Same(r.N("opening_soil")+r.N("irrigation"),r.N("closing_soil")+r.N("evaporation")+r.N("pressure_loss")+r.N("crop_use"),"Soil water"); }
        }
        public static void Run()
        {
            PurePhysicalExposure(); DelayedRealRiver(); HarvestMemory(); DemographyAndResume(); SocialDuration(); LocalPriorities(); PopulationFlowsAndPublicWork(); InvalidState(); QualifiedService(); SharedExitBudget(); AgeMaturation();
            Console.WriteLine("EnvironmentChecks: 11 groups passed");
        }
        private static void PurePhysicalExposure()
        {
            var o=Fixture();var a=Accounts(o);var state=EnvironmentRules.Initial(o);string before=Dump(state);
            var normal=Step(o,state,a,1);var buffer=Step(o,state,a,1,Drought(2500));var dry=Step(o,state,a,1,Drought());
            Same(normal.Regions["exposed"].Produced,100,"Potential harvest");Same(buffer.Regions["exposed"].Produced,100,"Real stored water buffers pressure");
            Same(buffer.State.Rows["water/1"].N("pressure_loss"),5,"Actual water destroyed once");Same(dry.Regions["exposed"].Produced,50,"Actual exposure reduces crop");
            Same(dry.Regions["control"].Produced,normal.Regions["control"].Produced,"Unexposed region unchanged");Check(before==Dump(state),"Input state mutated");Same(a["exposed"].Grain,300,"Input account mutated");
            Check(Dump(dry.State)==Dump(Step(o,state,a,1,Drought(),Drought()).State),"Duplicate physical source applied twice");
            Reject(()=>Step(o,state,a,1,Drought(),Drought(9000)),"Conflicting source");Water(dry.State);
        }
        private static void DelayedRealRiver()
        {
            var o=Fixture();o.Regions.Remove("control");o.Regions["exposed"].OpeningSoilWater=0;o.Basins["lower"].OpeningWater=0;o.Basins["lower"].RechargeByMonth=Enumerable.Repeat(0L,12).ToList();
            var upper=new BasinSpec {OpeningWater=20,StorageCapacity=20,Downstream="lower",RechargeByMonth=Enumerable.Repeat(0L,12).ToList()};upper.Numbers["downstream_capacity"]=10;o.Basins.Add("upper",upper);
            var a=Accounts(o);var first=Step(o,EnvironmentRules.Initial(o),a,1);Same(first.Regions["exposed"].Produced,0,"Future river water unavailable");Same(first.State.Rows["flow/upper/1"].N("amount"),10,"Real departure");Commit(a,first);
            var second=Step(o,Copy(first.State),a,2);Same(second.Regions["exposed"].Produced,100,"Arrived river water usable");Same(second.State.Rows["water_basin/2/lower"].N("incoming"),10,"Actual inflow ledger");Water(second.State);
        }
        private static void HarvestMemory()
        {
            var o=Fixture();o.Regions.Remove("control");o.Regions["exposed"].HarvestMonths=new List<int>{6,10};var a=Accounts(o);var state=EnvironmentRules.Initial(o);long june=0,october=0;
            for(int m=1;m<=11;m++) {var p=Step(o,state,a,m,Drought(10000,5,5),Drought(10000,7,9,"synthetic/second"));Commit(a,p);state=p.State;if(m==6)june=p.Regions["exposed"].Produced;if(m==10)october=p.Regions["exposed"].Produced;}
            Same(june,83,"Observed spring exposure");Same(october,25,"July drought retained through October");Same(state.Rows["region/exposed"].N("crop_started_month"),11,"New crop begins after actual harvest");Water(state);
        }
        private static void DemographyAndResume()
        {
            var o=Fixture();o.StartYear=1644;o.StartMonth=12;o.NaturePolicy.Numbers["birth_rate_bp"]=19;o.NaturePolicy.Numbers["base_death_rate_bp"]=11;
            var a=Accounts(o);var b=Accounts(o);var s=EnvironmentRules.Initial(o);var t=EnvironmentRules.Initial(o);
            for(int m=1;m<=24;m++) {var p=Step(o,s,a,m);var q=Step(o,Copy(t),b,m);Commit(a,p);Commit(b,q);s=p.State;t=q.State;}
            Check(Dump(s)==Dump(t),"Detached state roundtrip diverged");Check(a["exposed"].Births>0 && a["exposed"].Deaths>0,"Small demographic rates lost without remainder");Same(a["exposed"].People,100+a["exposed"].Births-a["exposed"].Deaths,"Real population identity");Reject(()=>Step(o,s,a,24),"Duplicate month");Water(s);
        }
        private static void Social(RegionSpec r,long dep=0,long careNeed=0,long care=0,long training=4,long duration=3,long qualified=2500,string priority="care_first")
        {
            r.Numbers["dependent_share_bp"]=dep;r.Numbers["care_need_bp"]=careNeed;r.Numbers["care_slots"]=care;r.Numbers["care_labor_per_slot"]=1;
            r.Numbers["training_slots"]=training;r.Numbers["training_months"]=duration;r.Numbers["students_per_teacher"]=4;r.Numbers["initial_qualified_bp"]=qualified;r.Numbers["qualified_yield_bonus_bp"]=0;r.Text["custom_priority"]=priority;
        }
        private static void SocialDuration()
        {
            var o=Fixture(20);o.Regions.Remove("control");Social(o.Regions["exposed"]);var a=Accounts(o);var state=EnvironmentRules.Initial(o);
            for(int m=1;m<=4;m++) {var p=Step(o,state,a,m);Commit(a,p);state=p.State;var audit=state.Rows["social_ledger/exposed/"+m];Same(audit.N("teachers"),1,"A real teacher is occupied");if(m<4)Same(state.Rows["social/exposed"].N("qualified"),5,"No early qualification");if(m==3)Same(audit.N("training_completed"),4,"Three actual training periods");}
            Same(state.Rows["social/exposed"].N("qualified"),9,"Qualification usable next month");
            var none=Fixture(20);none.Regions.Remove("control");Social(none.Regions["exposed"],qualified:0);var blocked=Step(none,EnvironmentRules.Initial(none),Accounts(none),1);Same(blocked.State.Rows["social_ledger/exposed/1"].N("students"),0,"No qualified teacher cannot run training");
        }
        private static void LocalPriorities()
        {
            var o=Fixture(10);o.Regions.Remove("control");Social(o.Regions["exposed"],careNeed:5000,care:4,qualified:2000);
            var care=Step(o,EnvironmentRules.Initial(o),Accounts(o),1).State.Rows["social_ledger/exposed/1"];
            o.Regions["exposed"].Text["custom_priority"]="training_first";var training=Step(o,EnvironmentRules.Initial(o),Accounts(o),1).State.Rows["social_ledger/exposed/1"];
            Same(care.N("care_completed"),4,"Care priority uses real slots");Same(care.N("students"),0,"Same workers cannot both train and care");Same(training.N("students"),4,"Training priority uses real learners");Same(training.N("care_completed"),0,"No spare worker-months for care");
        }
        private static void PopulationFlowsAndPublicWork()
        {
            var o=Fixture(20);o.Regions.Remove("control");Social(o.Regions["exposed"],training:0,qualified:5000);var a=Accounts(o);var first=Step(o,EnvironmentRules.Initial(o),a,1);Commit(a,first);
            a["exposed"].People-=5;a["exposed"].MigrationOut+=5;var second=Step(o,first.State,a,2);Commit(a,second);Same(second.State.Rows["social/exposed"].N("qualified"),7,"Real exit withdraws qualification subset");
            a["exposed"].People+=5;a["exposed"].MigrationIn+=5;var third=Step(o,second.State,a,3);Commit(a,third);Same(third.State.Rows["social/exposed"].N("qualified"),7,"Unknown incoming credentials not invented");
            a["exposed"].People+=2;a["exposed"].Births+=2;var fourth=Step(o,third.State,a,4);Same(fourth.State.Rows["social/exposed"].N("dependents"),2,"Newborns do not become productive workers");a["exposed"].People++;Reject(()=>Step(o,fourth.State,a,5),"Unreferenced population creation");
            o=Fixture(20);o.Regions.Remove("control");Social(o.Regions["exposed"],dep:2500,training:0,qualified:0);a=Accounts(o);a["exposed"].PublicLaborDue=3;var work=Step(o,EnvironmentRules.Initial(o),a,1);
            Same(work.Regions["exposed"].AbleWorkers,12,"Fifteen adults less three public worker-months exactly once");Same(work.Regions["exposed"].Produced,80,"Actual public work displaces production");Same(work.State.Rows["social_ledger/exposed/1"].N("public_labor_used"),3,"Public work audit");
        }
        private static void QualifiedService()
        {
            var o=Fixture(20);o.Regions.Remove("control");Social(o.Regions["exposed"],training:0,qualified:5000);
            var baseline=Step(o,EnvironmentRules.Initial(o),Accounts(o),1);
            o.Regions["exposed"].Numbers["qualified_service_slots"]=4;
            var staffed=Step(o,EnvironmentRules.Initial(o),Accounts(o),1);
            Same(staffed.Regions["exposed"].QualifiedWorkers,10,"Real local qualification subset");
            Same(staffed.Regions["exposed"].QualifiedServiceWorkers,4,"Only actual roster can execute administration");
            Same(staffed.Regions["exposed"].AbleWorkers,16,"Office workers cannot also produce crops");
            Same(staffed.Regions["exposed"].Produced,80,"Office service displaces actual production");
            Same(baseline.Regions["exposed"].Produced,100,"No implicit office labour");
            o.Regions["exposed"].Numbers["qualified_service_slots"]=100;
            var capped=Step(o,EnvironmentRules.Initial(o),Accounts(o),1);
            Same(capped.Regions["exposed"].QualifiedServiceWorkers,10,"Cannot staff more qualified people than present");
        }
        private static void SharedExitBudget()
        {
            var o=Fixture();o.Regions.Remove("control");Social(o.Regions["exposed"],dep:2000,training:4,duration:5,qualified:1250);
            o.Regions["exposed"].Numbers["students_per_teacher"]=1;
            var a=Accounts(o);var first=Step(o,EnvironmentRules.Initial(o),a,1);Commit(a,first);
            a["exposed"].PublicLaborDue=72;
            var second=Step(o,first.State,a,2);Commit(a,second);
            Same(second.State.Rows["social_ledger/exposed/2"].N("students"),1,"Actual limited service splits a training cohort");
            Same(second.State.Rows.Count(p=>p.Key.StartsWith("social_training/exposed/",StringComparison.Ordinal)),2,"Two real unresolved training cohorts");
            a["exposed"].PublicLaborDue=0;a["exposed"].People--;a["exposed"].MigrationOut++;
            var third=Step(o,Copy(second.State),a,3);var audit=third.State.Rows["social_ledger/exposed/3"];
            Same(audit.N("population_exits"),1,"One real person left");Check(audit.N("identity_withdrawals")<=1,"One exit cannot erase four mutually exclusive identities");
            Same(third.State.Rows["social/exposed"].N("qualified"),10,"Largest remainder first withdraws an unclassified adult");
            Same(third.State.Rows["social/exposed"].N("dependents"),20,"A different subset was actually selected");
            Same(third.State.Rows.Where(p=>p.Key.StartsWith("social_training/exposed/",StringComparison.Ordinal)).Sum(p=>p.Value.N("count")),4,"Training identities not rounded away");
        }
        private static void AgeMaturation()
        {
            var o=Fixture();o.Regions.Remove("control");Social(o.Regions["exposed"],dep:2500,training:0,qualified:0);
            o.Regions["exposed"].Numbers["maturity_months"]=12;
            var a=Accounts(o);var state=EnvironmentRules.Initial(o);long matured=0;
            for(int m=1;m<=12;m++) {var p=Step(o,Copy(state),a,m);Commit(a,p);state=p.State;matured+=state.Rows["social_ledger/exposed/"+m].N("matured");}
            Same(matured,25,"Initial synthetic ages mature exactly the initial dependent subset");Same(state.Rows["social/exposed"].N("dependents"),0,"Initial dependents not permanently locked");Same(a["exposed"].People,100,"Maturity does not create residents");
            a["exposed"].People+=3;a["exposed"].Births+=3;
            for(int m=13;m<=23;m++) {var p=Step(o,Copy(state),a,m);Commit(a,p);state=p.State;Same(state.Rows["social/exposed"].N("dependents"),3,"Real newborn cohort waits its full maturity period");}
            var mature=Step(o,state,a,24);Commit(a,mature);state=mature.State;
            Same(state.Rows["social_ledger/exposed/24"].N("matured"),3,"Real birth cohort transfers into adult work at its due month");Same(a["exposed"].People,103,"Same resident total after maturation");Same(state.Rows["social/exposed"].N("qualified"),0,"Adulthood alone grants no credential");
            a["exposed"].People+=8;a["exposed"].MigrationIn+=8;
            var arrivals=Step(o,state,a,25);Check(arrivals.State.Rows.Any(p=>p.Key.StartsWith("social_age/exposed/",StringComparison.Ordinal)&&p.Value.S("age_basis")=="unknown_arrival_conservative_wait"),"Unknown incoming ages retain explicit conservative assumption");
        }
        private static void InvalidState()
        {
            var o=Fixture();var a=Accounts(o);var s=EnvironmentRules.Initial(o);s.Rows["basin/lower"].Numbers["water"]=-1;Reject(()=>Step(o,s,a,1),"Negative physical water");
            s=EnvironmentRules.Initial(o);s.Rows["region/exposed"].Numbers.Remove("water_need");Reject(()=>Step(o,s,a,1),"Missing observation is unknown, not zero");
            o.Basins["exposed"]=new BasinSpec {StorageCapacity=1,RechargeByMonth=Enumerable.Repeat(0L,12).ToList()};o.Basins["exposed"].Numbers["downstream_capacity"]=0;
            Reject(()=>Step(o,EnvironmentRules.Initial(o),Accounts(o),1,Drought()),"Ambiguous region/basin target");
        }
    }
}
