using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MingMo.Core;

namespace MingMo.Tests
{
    // All assets are synthetic regional capacity blocks, not a historical building census.
    public static class AssetExposureChecks
    {
        static void Check(bool x,string why){if(!x)throw new InvalidOperationException("AssetExposureChecks: "+why);}
        static void Same(long x,long y,string why){Check(x==y,why+": "+x+" != "+y);}
        static void Reject(Action a,string why){try{a();}catch(ArgumentException){return;}throw new Exception("Expected rejection: "+why);}
        static WorldOptions Options(bool enabled=true)
        {var o=new WorldOptions{HistoryEnabled=false};o.Parameters["building_assets"]=new Record();o.Parameters["building_assets"].Numbers["enabled"]=enabled?1:0;return o;}
        static Opening Opening()
        {
            var o=new Opening{Version="synthetic_asset_boundary/1",StartYear=1640};
            var r=new RegionSpec{Id="r",Polity="p",LegalPolity="p",Controller="p",Basin="b",People=100,Grain=100000,
                Silver=100,YieldPerMonth=200,NeedPerMonth=20,WaterNeed=20,SoilCapacity=20,OpeningSoilWater=0,
                GrowingMonths=Enumerable.Range(1,12).ToList(),HarvestMonths=Enumerable.Range(1,12).ToList(),YieldByMonthBp=Enumerable.Repeat(10000,12).ToList()};
            r.Numbers["irrigation_asset_units"]=20;r.Numbers["asset/housing/work_loss_bp"]=2500;o.Regions.Add("r",r);
            var b=new BasinSpec{OpeningWater=100,StorageCapacity=1000,ReleaseCapacity=20,RechargeByMonth=Enumerable.Repeat(20L,12).ToList()};b.Numbers["downstream_capacity"]=0;o.Basins.Add("b",b);
            o.Polities.Add("p",new PolitySpec{Id="p",Seat="r",TreasurySilver=100});
            foreach(var key in new[]{"max_hunger_labor_loss_bp","birth_rate_bp","base_death_rate_bp","hunger_death_rate_bp","weather_variation_bp"})o.NaturePolicy.Numbers[key]=0;
            AssetExposureRules.ConfigureProfiles(o);
            foreach(var family in new[]{"housing","granary","public_service","waterworks"})
            {
                string p="asset/"+family+"/";r.Numbers[p+"opening"]=family=="housing"?1000:family=="waterworks"?20:100;
                r.Numbers[p+"capacity_per_unit"]=1;r.Numbers[p+"damaged_capacity_bp"]=0;
                r.Text[p+"unit"]=family=="waterworks"?"synthetic_representative_section_unit":"synthetic_capacity_block";
                r.Text[p+"capacity_unit"]=family=="waterworks"?"water_units_per_period":family=="housing"?"resident_place":family=="granary"?"grain_unit":"service_slot";
                r.Text[p+"basis"]="synthetic_fixture_not_historical_counts";
            }
            r.Text["asset/waterworks/segment"]="r_declared_test_section";
            r.Numbers["asset/public_service/exposure_bp"]=0;return o;
        }
        static AssetStock Stock(string family,long sound=1000,long damaged=0)
        {return new AssetStock{Region="r",Family=family,Unit=family=="waterworks"?"synthetic_representative_section_unit":"synthetic_capacity_block",
            Segment=family=="waterworks"?"r_declared_test_section":"",CapacityUnit=family=="waterworks"?"water_units_per_period":family=="housing"?"resident_place":family=="granary"?"grain_unit":"service_slot",Opening=checked(sound+damaged),Sound=sound,Damaged=damaged,CapacityPerUnit=1};}
        static void Bounds(Fact f,AssetStock a)
        {Check(f.N("damage_units")>=0&&f.N("destroy_units")>=0&&f.N("damaged_destroy_units")>=0&&
            (BigInteger)f.N("damage_units")+f.N("destroy_units")<=a.Sound&&f.N("damaged_destroy_units")<=a.Damaged,"disjoint frozen stock bounds");}
        static Fact Calc(AssetStock a,RegionSpec r,long hazard=500,long seed=0,string key="synthetic/event")
        {return AssetExposureRules.Calculate(a,r,hazard,seed,key,"infrastructure_shock_bp","synthetic/source",2);}
        static void PureExposure()
        {
            var o=Opening();var r=o.Regions["r"];var a=Stock("housing",1000,100);var f=Calc(a,r);Bounds(f,a);
            Same(f.N("damage_units"),50,"first sound damage");Same(f.N("destroy_units"),0,"moderate exposure need not destroy sound stock");Same(f.N("damaged_destroy_units"),5,"old damage can progress separately");
            var severe=Calc(a,r,10000);Bounds(severe,a);Same(severe.N("damage_units"),600,"severe remaining damaged units");Same(severe.N("destroy_units"),400,"severe sound destruction");Same(severe.N("damaged_destroy_units"),100,"old damaged destruction");
            var g=Calc(Stock("granary"),r);Same(g.N("damage_units"),0,"granary strength/initial maintenance buffers moderate exposure");
            var unexposed=Calc(Stock("public_service"),r,10000);Same(unexposed.N("damage_units")+unexposed.N("destroy_units"),0,"zero actual exposure even under a severe source");
            r.Numbers["asset/housing/maintenance_bp"]=10000;var kept=Calc(a,r,10000);Same(kept.N("damage_units")+kept.N("destroy_units")+kept.N("damaged_destroy_units"),0,"explicit protective condition can buffer all loss");
            r.Numbers["asset/housing/maintenance_bp"]=0;
            var big=Stock("housing",long.MaxValue,0);Bounds(Calc(big,r,10000),big);
            var one=Stock("housing",1,0);bool zero=false,loss=false;
            for(int seed=0;seed<256;seed++){var x=Calc(one,r,500,seed);var y=Calc(one,r,500,seed);Same(x.N("damage_units"),y.N("damage_units"),"stable aggregate seed");zero|=x.N("damage_units")==0;loss|=x.N("damage_units")==1;}
            Check(zero&&loss,"regional seeded fractional allocation has real counterfactual variation");
            r.Numbers.Remove("asset/housing/exposure_bp");Reject(()=>Calc(a,r),"unmeasured exposure cannot become full exposure");
            Console.WriteLine("ASSET exposure: sound->damage50, sound->destroy0, damaged->destroy5; severe 600/400/100; different family buffers and zero exposure passed");
        }
        static MonthInput Input(Opening o,int month=1)
        {
            var i=new MonthInput{Opening=o,Options=Options(),Month=month,Day=month*30,Year=1640,MonthOfYear=month,State=EnvironmentRules.Initial(o)};
            i.Accounts.Add("r",new Account{Id="r",People=100,Grain=100000,Need=20});
            foreach(var family in new[]{"housing","granary","public_service","waterworks"})i.Assets.Add("r/"+family,Stock(family,family=="waterworks"?20:1000));
            return i;
        }
        static Fact Physical(DomainPlan p,string id="r")
        {return p.Facts.Single(f=>f.Topic=="region_environment_settled"&&f.Subject==id);}
        static void CapacityAndHousing()
        {
            var o=Opening();var zero=Input(o);zero.Modifiers.Add(new Modifier{Key="synthetic/zero",Source="synthetic/zero",Target="r",Channel="infrastructure_shock_bp",Value=0,StartMonth=1,EndMonth=1});
            Check(!EnvironmentRules.Plan(zero).Facts.Any(f=>f.Topic=="asset_exposure"),"zero impulse cannot create a damage receipt");
            var i=Input(o);i.Assets["r/waterworks"]=Stock("waterworks",10,10);
            var q=EnvironmentRules.Plan(i);Same(Physical(q).N("water_need"),20,"capacity never reduces required-water denominator");Same(Physical(q).N("water_used"),10,"only available classified section capacity reaches roots");
            i.Modifiers.Add(new Modifier{Key="test/500",Source="synthetic/quake",Target="r",Channel="infrastructure_shock_bp",Value=500,StartMonth=1,EndMonth=2});
            q=EnvironmentRules.Plan(i);Same(Physical(q).N("water_used"),10,"old generic quake cannot debit the same classified section twice");Same(Physical(q).N("infrastructure_damage"),0,"classified scope has no second generic damage stock");
            i.Options=Options(false);q=EnvironmentRules.Plan(i);Same(Physical(q).N("water_used"),19,"disabled feature keeps legacy generic water behavior");Same(Physical(q).N("infrastructure_damage"),1,"legacy damage remains its old unit");
            i=Input(o,2);i.Assets["r/housing"]=Stock("housing",50,50);i.Accounts["r"].People=80;i.Accounts["r"].MigrationOut=10;i.Accounts["r"].Deaths=10;
            var report=new Fact{Topic="regional_shelter_balance",Subject="r",Basis="actual_previous_local_shelter_fixture"};
            foreach(var p in new Dictionary<string,long>{{"as_of",1},{"unsheltered",60},{"cumulative_migration_out",0},{"cumulative_deaths",0}})report.Numbers[p.Key]=p.Value;
            i.PreviousFacts["economy"]=new List<Fact>{report};var pressure=AssetExposureRules.HousingPressure(i)["r"];
            Same(pressure.UnhousedStayers,30,"subtract real exits and cap by current housing gap");Same(AssetExposureRules.WorkLoss(pressure,50,80),4,"finite work friction from remaining actual workers");
            i.Assets["r/housing"]=Stock("housing",80,20);Same(AssetExposureRules.HousingPressure(i)["r"].UnhousedStayers,0,"real restored housing ends current gap");
            i.Assets["r/housing"]=Stock("housing",50,50);report.Numbers["unsheltered"]=0;Same(AssetExposureRules.HousingPressure(i)["r"].UnhousedStayers,0,"already hosted people not penalized as unsheltered");
            i.PreviousFacts.Clear();Check(!AssetExposureRules.HousingPressure(i)["r"].Assessed,"unknown prior shelter is not known harm or known safety");
            var wrongUnit=Input(o);wrongUnit.Assets["r/waterworks"].CapacityUnit="resident_place";
            Reject(()=>AssetExposureRules.WaterLimits(wrongUnit),"residential slots cannot be treated as water");
            wrongUnit=Input(o);wrongUnit.Assets["r/housing"].CapacityUnit="water_units_per_period";
            Reject(()=>AssetExposureRules.HousingPressure(wrongUnit),"water units cannot be treated as residential places");
            Console.WriteLine("ASSET capacity: need20/use10; no double legacy debit; shelter60 minus exits20/current gap30 -> remaining30 -> loss4 from worker pool50");
        }
        static void FloodAndLaborPool()
        {
            var o=Opening();var initial=Input(o);var previous=EnvironmentRules.Plan(initial);
            var i=Input(o,2);i.State=previous.State;i.Assets["r/housing"]=Stock("housing",50,50);
            var a=i.Accounts["r"];a.People=80;a.MigrationOut=10;a.Deaths=10;a.PublicLaborDue=10;a.ServiceLaborDue=5;
            var report=new Fact{Topic="regional_shelter_balance",Subject="r",Basis="local_previous_shelter"};
            foreach(var n in new Dictionary<string,long>{{"as_of",1},{"unsheltered",60},{"cumulative_migration_out",0},{"cumulative_deaths",0}})report.Numbers[n.Key]=n.Value;
            i.PreviousFacts["economy"]=new List<Fact>{report};var demand=new Fact{Topic="nonfarm_labor_requested",Subject="r"};demand.Numbers["workers"]=10;i.PreviousFacts["nonfarm"]=new List<Fact>{demand};
            var p=EnvironmentRules.Plan(i);var housing=p.Facts.Single(f=>f.Topic=="housing_labor_settled");var industry=p.Facts.Single(f=>f.Topic=="industrial_labor");
            Same(housing.N("workers_before"),65,"care/public obligations already left one real pool");Same(housing.N("workers_lost"),6,"post-obligation housing friction");
            Same(industry.N("workers"),10,"industrial work uses the remaining common pool");Same(industry.N("agricultural_workers"),49,"agriculture cannot reuse housing/public/industrial work");
            Same(49+10+6+10+5,80,"one adult labor pool identity");Same(a.People,80,"housing work does not create a population exit");
            o=Opening();o.Basins["b"].OpeningWater=0;o.Basins["b"].StorageCapacity=0;o.Basins["b"].ReleaseCapacity=0;
            var ordinary=EnvironmentRules.Plan(Input(o));Same(Physical(ordinary).N("flood_exposure_water"),0,"routine overflow is not a synthetic extra flood");
            Check(!ordinary.Facts.Any(f=>f.Topic=="asset_exposure"),"normal label cannot create asset damage");
            i=Input(o);i.Modifiers.Add(new Modifier{Key="synthetic/wet/1",Source="synthetic/extra_recharge",Target="b",Channel="recharge_gain_bp",Value=10000,StartMonth=1,EndMonth=1});
            var wet=EnvironmentRules.Plan(i);Same(Physical(wet).N("flood_exposure_water"),20,"only actual additional overflow underwrites flood exposure");
            Same(Physical(wet).N("flood_damage_created"),0,"classified waterworks does not create second generic flood loss");
            var fs=wet.Facts.Where(f=>f.Topic=="asset_exposure").ToList();Check(fs.Count==4&&fs.All(f=>f.Refs.Contains("region_environment_settled/r/1")),"each family cites its real local flood fact");
            Console.WriteLine("ASSET pools/flood: 80=49 agriculture+10 industry+6 housing+10 public+5 paid shift; ordinary flood0, actual extra flood20 with four bounded family intents");
        }
        static DomainPlan Hazard(MonthInput i)
        {
            var p=new DomainPlan();
            if(i.Month==1)p.Modifiers.Add(new Modifier{Key="synthetic/registered/first",Target="r",Channel="infrastructure_shock_bp",Value=500,StartMonth=2,EndMonth=3,Source="synthetic/first_event"});
            if(i.Month==4)p.Modifiers.Add(new Modifier{Key="synthetic/registered/new",Target="r",Channel="infrastructure_shock_bp",Value=10000,StartMonth=5,EndMonth=5,Source="synthetic/new_event"});
            return p;
        }
        static IEnumerable<DomainRule> Rules()
        {
            yield return new DomainRule("environment","asset_test/1",EnvironmentRules.Initial,EnvironmentRules.Plan){ImplementationId="asset_boundary_nature/1"};
            yield return new DomainRule("history","synthetic_input/1",o=>new DomainState(),Hazard){ImplementationId="synthetic_finite_physics_fixture/1"};
            yield return new DomainRule("economy","actual_economy/1",Economy.Initial,Economy.Plan){ImplementationId="actual_economy_boundary/1"};
            yield return new DomainRule("polities","actual_polities/1",Polities.Initial,Polities.Plan){ImplementationId="actual_polities_boundary/1"};
            yield return new DomainRule("public","actual_public/1",PublicWorks.Initial,PublicWorks.Plan){ImplementationId="actual_public_boundary/1"};
        }
        static void ActualWorldTiming()
        {
            var o=Opening();var options=Options();var w=new World(o,options,Rules());w.AdvanceTo(30);
            Same(w.State.Assets["r/housing"].Sound,1000,"normal period invents no loss");
            Check(w.State.Assets["r/housing"].Unit==o.Regions["r"].S("asset/housing/unit"),"synthetic unit cannot be relabeled as one historical building");
            w.AdvanceTo(60);Same(w.State.Assets["r/housing"].Sound,1000,"new intent does not edit same-period real stock");
            var resume=World.Load(w.Save(),o,options,Rules());
            w.AdvanceTo(90);resume.AdvanceTo(90);Check(w.StateHash()==resume.StateHash(),"same queued exposure survives actual World save/load");
            Same(w.State.Assets["r/housing"].Sound,950,"first intent applied by sole World writer next period");Same(w.State.Assets["r/housing"].Damaged,50,"real damage stock is separate");
            Same(w.State.Assets["r/waterworks"].UsableCapacity,19,"classified section's next-period capacity");
            Same(w.State.Batches[3].Facts["environment"].Single(f=>f.Topic=="region_environment_settled").N("water_used"),19,"physical capacity feeds the same World after closure");
            w.AdvanceTo(120);Same(w.State.Assets["r/housing"].Damaged,50,"same multi-period event cannot debit twice");
            w.AdvanceTo(180);Same(w.State.Assets["r/housing"].Sound,0,"new severe event uses remaining sound stock");
            Same(w.State.Assets["r/housing"].Damaged,570,"new damage from sound not destroyed a second time in same frozen event");Same(w.State.Assets["r/housing"].Destroyed,430,"both destruction routes are recorded without cloning stock");
            Same(w.State.Assets["r/public_service"].Sound,100,"same-region unexposed family stays usable");
            Same(w.State.Accounts["r"].People,100,"asset destruction cannot invent deaths or departures");
            Console.WriteLine("ASSET World: M2 intent -> M3 Sound950/Damaged50, water19; repeat no debit; new event -> M6 Sound0/Damaged570/Destroyed430; queued save/load equal");
        }
        internal static void DeclaredZeroWaterworksStillCapsSupply()
        {
            (Fact Settlement, Fact Capacity) Observe(long? stock)
            {
                var opening=Opening();
                var declarations=opening.Regions["r"].Numbers;
                if(stock.HasValue)declarations["asset/waterworks/opening"]=stock.Value;
                else declarations.Remove("asset/waterworks/opening");
                var world=new World(opening,Options(),Rules());world.AdvanceTo(30);
                var facts=world.State.Batches[1].Facts["environment"];
                return (facts.Single(f=>f.Topic=="region_environment_settled"),
                    facts.SingleOrDefault(f=>f.Topic=="classified_water_capacity"));
            }
            var missing=Observe(null);var zero=Observe(0);var one=Observe(1);
            Same(missing.Settlement.N("water_used"),20,"undeclared waterworks keep legacy allocation");
            Check(missing.Capacity==null,"undeclared waterworks did not publish a classified measure");
            Same(one.Capacity?.N("capacity") ?? -1,1,"positive declaration has measured waterworks capacity");
            Same(one.Settlement.N("water_used"),1,"declared one-unit capacity caps water");
            Same(zero.Settlement.N("water_need"),20,"a cap changes supply, not demand");
            Same(zero.Settlement.N("water_used"),0,"declared zero waterworks caps supply");
            Same(zero.Capacity?.N("capacity") ?? -1,0,"zero declaration has measured waterworks capacity");
        }

        public static void Run(){PureExposure();CapacityAndHousing();FloodAndLaborPool();ActualWorldTiming();DeclaredZeroWaterworksStillCapsSupply();Console.WriteLine("AssetExposureChecks: 5 groups passed");}
    }
}
