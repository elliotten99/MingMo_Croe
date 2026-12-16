using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    // Boundary checks use explicit domain inputs; actual cash execution is tested
    // separately through the shared World, never simulated as a second writer.
    public static class LandChecks
    {
        private static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException("LandChecks: "+why);}
        private static void Same(long a,long b,string why){Check(a==b,why+": "+a+" != "+b);}
        private static Opening Opening()
        {
            var o=new Opening{StartYear=1640,StartMonth=1};
            o.Regions.Add("nanjing",new RegionSpec{Id="nanjing",People=100,Grain=1000,Silver=80,Basin="river",YieldPerMonth=100,NeedPerMonth=20,WaterNeed=10,SoilCapacity=10,OpeningSoilWater=10,GrowingMonths=Enumerable.Range(2,8).ToList(),HarvestMonths=new List<int>{6,9},YieldByMonthBp=Enumerable.Repeat(10000,12).ToList()});
            o.Regions["nanjing"].Numbers["fiber_land_units"]=8;
            var b=new BasinSpec{Id="river",OpeningWater=100,StorageCapacity=200,ReleaseCapacity=20,RechargeByMonth=Enumerable.Repeat(20L,12).ToList()};b.Numbers["downstream_capacity"]=0;o.Basins.Add("river",b);
            o.NaturePolicy.Numbers["max_hunger_labor_loss_bp"]=4000;o.NaturePolicy.Numbers["birth_rate_bp"]=0;o.NaturePolicy.Numbers["base_death_rate_bp"]=0;o.NaturePolicy.Numbers["hunger_death_rate_bp"]=0;o.NaturePolicy.Numbers["weather_variation_bp"]=0;
            LandTenure.ConfigureOpening(o);return o;
        }
        private static SortedDictionary<string,Account> Accounts(Opening o)
        {
            var a=new SortedDictionary<string,Account>(StringComparer.Ordinal);foreach(var r in o.Regions)a.Add(r.Key,new Account{Id=r.Key,Location=r.Key,People=r.Value.People,Grain=r.Value.Grain,Silver=r.Value.Silver,Need=r.Value.NeedPerMonth,AbleWorkers=r.Value.People});
            foreach(var p in o.PrivateHolders)a.Add(p.Key,new Account{Id=p.Key,Location=p.Value.Region,Silver=p.Value.OpeningSilver});return a;
        }
        private static MonthInput Input(Opening o,DomainState state,SortedDictionary<string,Account> accounts,int month)
        {
            int off=o.StartMonth+month-2;var i=new MonthInput{Opening=o,State=state,Accounts=accounts,Month=month,Day=month*30,Year=o.StartYear+off/12,MonthOfYear=off%12+1};
            foreach(string id in o.Regions.Keys)i.Jurisdictions.Add(id,new Jurisdiction{Region=id,Controller="ming",Collector="ming",LegalPolity="ming"});return i;
        }
        private static void Industry(MonthInput input,long workers)
        {var f=new Fact{Topic="nonfarm_labor_requested",Subject="nanjing"};f.Numbers["workers"]=workers;input.PreviousFacts["nonfarm"]=new List<Fact>{f};}
        private static void Harvest(MonthInput input,int month)
        {var f=new Fact{Topic="region_environment_settled",Subject="nanjing"};f.Numbers["month"]=month;f.Numbers["harvest"]=1;f.Numbers["production"]=0;input.PreviousFacts["environment"]=new List<Fact>{f};}
        private static Record Clone(Record a)
        {var b=new Record();foreach(var n in a.Numbers)b.Numbers.Add(n.Key,n.Value);foreach(var s in a.Text)b.Text.Add(s.Key,s.Value);b.Refs.AddRange(a.Refs);return b;}
        private static Observation Petition(DomainPlan first)
        {var values=Clone(first.Signals.Single(s=>s.Topic=="inheritance_petition").Values);return new Observation{Id="delivered-petition",Source="region:nanjing",Recipient="region:nanjing",Topic="inheritance_petition",Status="received",SourceMonth=1,ReceivedMonth=2,Values=values};}
        private static Observation Warrant(Observation petition,int received=3)
        {var v=Clone(petition.Values);v.Text["jurisdiction"]="ming";v.Numbers["decided_month"]=2;v.Numbers["limit"]=v.N("area");v.Refs.Add(petition.Id);return new Observation{Id="delivered-warrant",Source="region:nanjing",Recipient="region:nanjing",Topic="inheritance_warrant",Status="received",SourceMonth=2,ReceivedMonth=received,Values=v};}
        private static void Known(MonthInput input,params Observation[] observations){foreach(var o in observations)input.Known.Add(o.Id,o);}
        private static void Scope()
        {
            var o=Opening();var a=Accounts(o);var state=LandTenure.Initial(o);var p=LandTenure.Plan(Input(o,state,a,1));
            Same(p.Land["nanjing"].N("land_units"),100,"Regional area");Same(p.Land["nanjing"].N("case_land_units"),12,"Case is only an explicit synthetic holding");Same(p.Land["nanjing"].N("unaffected_land_units"),88,"Other families retain independent self-operated land");
            Check(o.Regions["nanjing"].S("land_locality")=="徽州府休宁县材料样区","Local source scope");Check(o.Regions["nanjing"].S("land_numeric_basis").StartsWith("synthetic",StringComparison.Ordinal),"No invented historical area/rate");
            a["nanjing"].People-=7;a["nanjing"].MigrationOut+=7;var q=LandTenure.Plan(Input(o,p.State,a,2));Check(q.State.Rows["parcel/nanjing/holding"].S("title_owner")==p.State.Rows["parcel/nanjing/holding"].S("title_owner"),"Migration cannot carry title");Same(q.Land["nanjing"].N("land_units"),100,"Land does not travel with residents");
        }
        private static void SeasonalArea()
        {
            var o=Opening();var a=Accounts(o);var state=LandTenure.Initial(o);
            for(int m=1;m<=14;m++)
            {
                var i=Input(o,state,a,m);Industry(i,20);if(m>=3){var flag=new Record();flag.Numbers["fiber_enabled"]=0;i.Options.Parameters["land"]=flag;}
                var p=LandTenure.Plan(i);state=p.State;var r=p.Land["nanjing"];
                Same(r.N("grain_land_units")+r.N("fiber_land_units")+r.N("fallow_land_units"),100,"No double sowing");
                if(m==2||m==3||m==10)Same(r.N("fiber_land_units"),8,"Season committed before a later option change");
                if(m==11){Same(r.N("fiber_land_units"),0,"Cotton season ended");Same(r.N("grain_land_units"),92,"Harvested cotton land cannot retroactively grow grain in the same crop");}
                if(m==14)Same(r.N("fiber_land_units"),0,"Next season obeys the new decision");
            }
        }
        private static MonthInput WithSyntheticRegionalDeath(MonthInput input)
        {
            var fixture=new Record();
            fixture.Numbers[LandTenure.SyntheticRegionalDeathInheritance]=1;
            input.Options.Parameters["land"]=fixture;
            return input;
        }
        private static void PendingAndConfirmed()
        {
            var o=Opening();o.Regions["nanjing"].Numbers["operating_term_months"]=2;var a=Accounts(o);a["nanjing"].People-=2;a["nanjing"].Deaths=2;
            var first=LandTenure.Plan(WithSyntheticRegionalDeath(Input(o,LandTenure.Initial(o),a,1)));var petition=Petition(first);var warrant=Warrant(petition);
            Same(petition.Values.N("area"),12,"Court receives the same bounded holding, not the whole region");
            var i2=Input(o,first.State,a,2);Known(i2,petition);var second=LandTenure.Plan(i2);
            var normal=Input(o,second.State,a,3);Known(normal,petition,warrant);var applied=LandTenure.Plan(normal);
            Check(applied.State.Rows["parcel/nanjing/holding"].S("title_owner")=="private:nanjing:land_heir","Only an actually delivered valid warrant changes title");Same(applied.Land["nanjing"].N("operating_units"),100,"Confirmed holding can renew its lease");
            var cut=Input(o,second.State,a,3);Known(cut,petition,warrant);var option=new Record();option.Numbers["inheritance_confirm_enabled"]=0;cut.Options.Parameters["land"]=option;var pending=LandTenure.Plan(cut);
            Check(pending.State.Rows["parcel/nanjing/holding"].S("title_owner")=="private:nanjing:land_title","Pending inheritance is not ownership");Same(pending.Land["nanjing"].N("operating_units"),94,"Only half of the 12-unit case is provisional");Same(pending.Land["nanjing"].N("unaffected_land_units"),88,"Other families unaffected");
            var again=Input(o,applied.State,a,4);Known(again,petition,warrant);var repeated=LandTenure.Plan(again);Same(repeated.State.Rows["parcel/nanjing/holding"].N("right_version"),2,"Duplicate receipt does not transfer twice");
            var wrong=Warrant(petition);wrong.Values.Numbers["area"]=100;var bad=Input(o,second.State,a,3);Known(bad,petition,wrong);var refused=LandTenure.Plan(bad);Same(refused.State.Rows["parcel/nanjing/holding"].N("right_version"),1,"Cannot execute a larger claim than the registered holding");
        }
        private static void RentsStayWithTheOriginalRight()
        {
            var o=Opening();o.Regions["nanjing"].HarvestMonths=Enumerable.Range(1,12).ToList();var a=Accounts(o);a["nanjing"].Deaths=2;a["nanjing"].People-=2;
            var first=LandTenure.Plan(WithSyntheticRegionalDeath(Input(o,LandTenure.Initial(o),a,1)));var petition=Petition(first);var warrant=Warrant(petition);
            var i2=Input(o,first.State,a,2);Known(i2,petition);Harvest(i2,1);var second=LandTenure.Plan(i2);
            Same(second.State.Rows.Count(p=>p.Key.StartsWith("rent/",StringComparison.Ordinal)),2,"Two actual contractual rent tiers");
            foreach(var r in second.State.Rows.Where(p=>p.Key.StartsWith("rent/",StringComparison.Ordinal)).Select(p=>p.Value)){Check(r.S("payer")!=r.S("payee"),"Self payment cannot prove rent");Same(r.N("paid"),0,"Proposal is not payment");}
            var i3=Input(o,second.State,a,3);Known(i3,petition,warrant);Harvest(i3,2);var third=LandTenure.Plan(i3);
            Check(third.State.Rows["rent/nanjing/holding/harvest/2/tier2"].S("payee")=="private:nanjing:land_title","Inheritance does not transfer already-earned rent to the heir");
            var i4=Input(o,third.State,a,4);Harvest(i4,3);var fourth=LandTenure.Plan(i4);Check(fourth.State.Rows["rent/nanjing/holding/harvest/3/tier2"].S("payee")=="private:nanjing:land_heir","Future rent follows the actually confirmed right");
        }
        private static void OperatingTransfer()
        {
            var o=Opening();o.Regions["nanjing"].Numbers["operating_term_months"]=2;var a=Accounts(o);
            var first=LandTenure.Plan(Input(o,LandTenure.Initial(o),a,1));
            var i2=Input(o,first.State,a,2);Harvest(i2,1);var second=LandTenure.Plan(i2);
            string debt="nanjing/holding/harvest/1/tier2",old="private:nanjing:land_head",next="private:nanjing:land_head_next";
            a[old].Silver=0;var actual=new RentAccount{Id=debt,Region="nanjing",Payer=old,Payee="private:nanjing:land_title",Assessed=2,Paid=0,DueMonth=2};
            var i3=Input(o,second.State,a,3);i3.RentClaims.Add(debt,actual);var transferred=LandTenure.Plan(i3);
            Check(transferred.State.Rows["parcel/nanjing/holding"].S("operating_holder")==next,"Expired unfunded operator can voluntarily decline renewal and a funded candidate accepts");
            Check(transferred.State.Rows["parcel/nanjing/holding"].S("title_owner")=="private:nanjing:land_title","Operating reassignment does not transfer title");
            Check(transferred.State.Rows["rent/"+debt].S("payer")==old,"The previous operator retains its actual old debt");
            var cut=Input(o,second.State,a,3);cut.RentClaims.Add(debt,actual);var flag=new Record();flag.Numbers["operating_transfers_enabled"]=0;cut.Options.Parameters["land"]=flag;
            Check(LandTenure.Plan(cut).State.Rows["parcel/nanjing/holding"].S("operating_holder")==old,"Disabling consensual transfers does not silently rewrite rights");
            var paid=Input(o,second.State,a,3);paid.RentClaims.Add(debt,new RentAccount{Id=debt,Region="nanjing",Payer=old,Payee=actual.Payee,Assessed=2,Paid=2,DueMonth=2});
            Check(LandTenure.Plan(paid).State.Rows["parcel/nanjing/holding"].S("operating_holder")==old,"A delayed receipt is not proof of actual default");
        }
        private static void WaterAndLabor()
        {
            var o=Opening();var a=Accounts(o);var ls=LandTenure.Initial(o);var wet=EnvironmentRules.Initial(o);var dry=EnvironmentRules.Initial(o);
            for(int m=1;m<=10;m++)
            {
                var li=Input(o,ls,a,m);Industry(li,10);var land=LandTenure.Plan(li);ls=land.State;
                var wi=Input(o,wet,a,m);wi.Land=land.Land;Industry(wi,10);var di=Input(o,dry,a,m);di.Land=land.Land;Industry(di,10);
                di.Modifiers.Add(new Modifier{Source="synthetic/spring_dry",Target="nanjing",Channel="water_loss_bp",Value=10000,StartMonth=4,EndMonth=5});
                var wp=EnvironmentRules.Plan(wi);var dp=EnvironmentRules.Plan(di);wet=wp.State;dry=dp.State;
                Same(wp.Regions["nanjing"].NonfarmWorkers,10,"Only requested industry receives real worker-months");Same(wp.Regions["nanjing"].AbleWorkers,li.MonthOfYear>=2&&li.MonthOfYear<=10?89:90,"Industry and active field preparation reduce the same work pool once");
                var f=dp.Facts.Single(x=>x.Topic=="region_environment_settled");Same(f.N("grain_period_water_used")+f.N("fiber_period_water_used"),f.N("water_used"),"Grain and fiber cannot both reuse irrigation");
                if(m==10){Same(wet.Rows["region/nanjing"].N("fiber_water_percent"),100,"Fully watered cotton crop");Check(dry.Rows["region/nanjing"].N("fiber_water_percent")<100,"Earlier drought survives the September grain harvest until cotton harvest");}
            }
        }
        public static void Run()
        {Scope();SeasonalArea();PendingAndConfirmed();RentsStayWithTheOriginalRight();OperatingTransfer();WaterAndLabor();Console.WriteLine("LandChecks: 6 groups passed");}
    }
}
