using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    // Pure natural-domain boundaries. Fixtures represent completed public-service
    // inputs; they do not certify procurement, consent, payment or actual staffing.
    // All quantities and water bottlenecks are synthetic. Historical templates stay unchanged.
    public static class EnvironmentRecoveryChecks
    {
        static void Check(bool ok,string why)
        { if(!ok)throw new InvalidOperationException("EnvironmentRecoveryChecks: "+why); }
        static long N(Record r,string key)
        { Check(r.Numbers.ContainsKey(key),"missing measured field "+key);return r.N(key); }
        static void Same(long actual,long expected,string why)
        { Check(actual==expected,why+": "+actual+" != "+expected); }
        static void Reject(Action action,string why)
        {
            try {action();}
            catch(ArgumentException){return;}
            catch(InvalidOperationException){return;}
            throw new Exception("Expected rejection: "+why);
        }
        static DomainState Copy(DomainState state)
        {
            var copy=new DomainState();
            foreach(var p in state.Rows)
            {
                var r=copy.Row(p.Key);
                foreach(var n in p.Value.Numbers)r.Numbers.Add(n.Key,n.Value);
                foreach(var t in p.Value.Text)r.Text.Add(t.Key,t.Value);
                r.Refs.AddRange(p.Value.Refs);
            }
            return copy;
        }
        static string Digest(DomainState state)
        {
            return string.Join("|",state.Rows.Select(p=>p.Key+":"+
                string.Join(",",p.Value.Numbers.Select(n=>n.Key+"="+n.Value.ToString(CultureInfo.InvariantCulture)))+":"+
                string.Join(",",p.Value.Text.Select(t=>t.Key+"="+t.Value))+":"+string.Join(",",p.Value.Refs)));
        }
        static Opening Fixture(string[] ids,long need=20,long openingSoil=0,long basinWater=40,long recharge=20,long release=20)
        {
            var o=new Opening{StartYear=1640,StartMonth=1};
            foreach(var id in ids)
            {
                var r=new RegionSpec{Id=id,People=100,Grain=100000,Basin="water_"+id,
                    YieldPerMonth=200,NeedPerMonth=20,WaterNeed=need,SoilCapacity=need,
                    OpeningSoilWater=openingSoil,SoilEvaporationBp=0,
                    GrowingMonths=Enumerable.Range(1,12).ToList(),HarvestMonths=Enumerable.Range(1,12).ToList(),
                    YieldByMonthBp=Enumerable.Repeat(10000,12).ToList()};
                r.Numbers["irrigation_asset_units"]=need;
                o.Regions.Add(id,r);
                var b=new BasinSpec{OpeningWater=basinWater,StorageCapacity=1000,ReleaseCapacity=release,
                    RechargeByMonth=Enumerable.Repeat(recharge,12).ToList()};
                b.Numbers["downstream_capacity"]=0;o.Basins.Add(r.Basin,b);
            }
            foreach(var key in new[]{"birth_rate_bp","base_death_rate_bp","hunger_death_rate_bp","weather_variation_bp"})
                o.NaturePolicy.Numbers[key]=0;
            o.NaturePolicy.Numbers["max_hunger_labor_loss_bp"]=0;
            return o;
        }
        static SortedDictionary<string,Account> Accounts(Opening o)
        {
            var a=new SortedDictionary<string,Account>(StringComparer.Ordinal);
            foreach(var r in o.Regions.Values)a.Add(r.Id,new Account{People=r.People,Grain=r.Grain,Need=r.NeedPerMonth});
            return a;
        }
        static SortedDictionary<string,Record> Land(Opening o)
        {
            var land=new SortedDictionary<string,Record>(StringComparer.Ordinal);
            foreach(var id in o.Regions.Keys)
            {
                var r=new Record();long cultivated=id=="buffer"?90:100;
                r.Numbers["land_units"]=100;r.Numbers["operating_units"]=100;
                r.Numbers["grain_land_units"]=cultivated;r.Numbers["grain_active_units"]=cultivated;
                r.Numbers["planted_share_bp"]=cultivated*100;r.Numbers["water_need_bp"]=cultivated*100;
                r.Numbers["land_labor_due"]=0;land.Add(id,r);
            }
            return land;
        }
        static DomainPlan Step(Opening o,DomainState state,SortedDictionary<string,Account> accounts,
            int month,IEnumerable<Modifier> modifiers=null,IEnumerable<Fact> publicFacts=null,
            SortedDictionary<string,Record> land=null)
        {
            var input=new MonthInput{Opening=o,State=state,Accounts=accounts,Month=month,Day=month*30,
                Year=1640+(month-1)/12,MonthOfYear=(month-1)%12+1};
            if(modifiers!=null)input.Modifiers.AddRange(modifiers);
            if(publicFacts!=null)input.PreviousFacts.Add("public",publicFacts.ToList());
            if(land!=null)input.Land=land;
            return EnvironmentRules.Plan(input);
        }
        static Fact Completed(string id,int month,long units=1,string topic="local_recovery_completed")
        {
            var f=new Fact{Topic=topic,Subject=id,Basis="synthetic/completed/"+id+"/"+month};
            f.Numbers["as_of"]=month;f.Numbers["reconstruction_units"]=units;
            f.Refs.Add("synthetic/provider-fixture-not-world-procurement");return f;
        }
        static Fact Environment(DomainPlan p,string id)
        { return p.Facts.Single(f=>f.Topic=="region_environment_settled"&&f.Subject==id); }
        static void Water(DomainState s)
        {
            foreach(var p in s.Rows.Where(p=>p.Key.StartsWith("water/",StringComparison.Ordinal)))
            {
                var r=p.Value;Same(N(r,"opening_water")+N(r,"recharge"),N(r,"closing_water")+N(r,"evaporation")+
                    N(r,"pressure_loss")+N(r,"crop_use")+N(r,"processing_use")+N(r,"spill"),"whole water including frozen custody");
            }
            foreach(var p in s.Rows.Where(p=>p.Key.StartsWith("water_basin/",StringComparison.Ordinal)))
            {
                var r=p.Value;Same(N(r,"opening_water")+N(r,"incoming")+N(r,"recharge"),N(r,"closing_water")+
                    N(r,"evaporation")+N(r,"pressure_loss")+N(r,"irrigation")+N(r,"processing_use")+
                    N(r,"outflow")+N(r,"spill"),"basin water");
            }
            foreach(var p in s.Rows.Where(p=>p.Key.StartsWith("water_soil/",StringComparison.Ordinal)))
            {
                var r=p.Value;Same(N(r,"opening_soil")+N(r,"opening_frozen")+N(r,"irrigation"),N(r,"closing_soil")+
                    N(r,"closing_frozen")+N(r,"evaporation")+N(r,"pressure_loss")+N(r,"crop_use")+N(r,"runoff"),"liquid/frozen soil water");
            }
        }
        static void RepairTimingAndCapacity()
        {
            var o=Fixture(new[]{"tight","buffer"});var a=Accounts(o);var land=Land(o);
            // Use the existing 500 bp synthetic effective exposure, never a
            // historical earthquake magnitude/intensity. Twenty synthetic assets lose one.
            var shocks=o.Regions.Keys.Select(id=>new Modifier{Source="synthetic/facility/"+id,Target=id,
                Channel="infrastructure_shock_bp",Value=500,StartMonth=1,EndMonth=1}).ToArray();
            var first=Step(o,EnvironmentRules.Initial(o),a,1,shocks,land:land);
            foreach(var id in o.Regions.Keys)Same(N(Environment(first,id),"infrastructure_damage"),1,"finite actual damage "+id);
            var second=Step(o,first.State,a,2,land:land);
            foreach(var id in o.Regions.Keys)Same(N(Environment(second,id),"infrastructure_repaired"),0,"completion not yet reported "+id);
            var prior=o.Regions.Keys.Select(id=>Completed(id,2)).ToArray();
            string before=Digest(second.State);
            var repair=Step(o,second.State,a,3,publicFacts:prior,land:land);
            var noRepair=Step(o,Copy(second.State),a,3,land:land);
            Same(a["tight"].People,100,"natural proposal cannot commit a population account");
            Same(a["tight"].Grain,100000,"natural proposal cannot commit a food account");
            Check(before==Digest(second.State),"branch planning mutated the common opening state");
            foreach(var id in o.Regions.Keys)
            {
                Same(N(Environment(repair,id),"infrastructure_repaired"),1,"prior completion applied next month "+id);
                Same(N(Environment(repair,id),"infrastructure_damage"),0,"only actual existing damage removed "+id);
                Same(N(Environment(noRepair,id),"infrastructure_damage"),1,"cut completion leaves real damage "+id);
            }
            Same(N(Environment(noRepair,"tight"),"water_used"),19,"damaged binding water capacity");
            Same(N(Environment(repair,"tight"),"water_used"),20,"repaired binding water capacity");
            Check(repair.Regions["tight"].Produced>noRepair.Regions["tight"].Produced,"binding water changes actual harvest");
            Same(N(Environment(noRepair,"buffer"),"water_used"),18,"buffered crop demand remains met");
            Same(N(Environment(repair,"buffer"),"water_used"),18,"repair cannot manufacture crop demand");
            Same(repair.Regions["buffer"].Produced,noRepair.Regions["buffer"].Produced,"nonbinding repair does not promise a yield gain");
            var localOnly=Step(o,Copy(second.State),a,3,publicFacts:new[]{Completed("tight",2)},land:land);
            Same(N(Environment(localOnly,"buffer"),"infrastructure_repaired"),0,"one region completion cannot repair another region");
            var scheduled=Step(o,Copy(second.State),a,3,publicFacts:new[]{Completed("tight",2,1,"recovery_work_scheduled")},land:land);
            Same(N(Environment(scheduled,"tight"),"infrastructure_repaired"),0,"scheduled work is not completed work");
            var stockOnly=Step(o,Copy(second.State),a,3,publicFacts:new[]{Completed("tight",2,1,"repair_material_delivered")},land:land);
            Same(N(Environment(stockOnly,"tight"),"infrastructure_repaired"),0,"material delivery is not completion");
            Reject(()=>Step(o,Copy(second.State),a,3,publicFacts:new[]{Completed("tight",3)},land:land),"same-month completion used early");
            Reject(()=>Step(o,Copy(second.State),a,3,publicFacts:new[]{Completed("tight",1)},land:land),"old completion replayed");
            Reject(()=>Step(o,Copy(second.State),a,3,publicFacts:new[]{Completed("tight",2),Completed("tight",2)},land:land),"duplicate regional completion");
            Reject(()=>Step(o,Copy(repair.State),a,4,publicFacts:prior,land:land),"same receipt used in a later batch");
            var next=Step(o,Copy(repair.State),a,4,land:land);
            Same(N(Environment(next,"tight"),"infrastructure_repaired"),0,"repair not repeated from natural memory");
            var bounded=Step(o,Copy(second.State),a,3,publicFacts:new[]{Completed("tight",2,5)},land:land);
            Same(N(Environment(bounded,"tight"),"infrastructure_repaired"),1,"oversized provider input cannot create new assets");
            foreach(var state in new[]{first.State,second.State,repair.State,noRepair.State,next.State,bounded.State})Water(state);
            Console.WriteLine("NAT repair: M2 completion -> M3 repair; tight water "+N(Environment(noRepair,"tight"),"water_used")+"/"+N(Environment(repair,"tight"),"water_used")+
                "; grain "+noRepair.Regions["tight"].Produced+"/"+repair.Regions["tight"].Produced+"; buffered grain "+noRepair.Regions["buffer"].Produced+"/"+repair.Regions["buffer"].Produced);
        }
        static void MultiRegionFreezeAndDetachedResume()
        {
            var o=Fixture(new[]{"long_cold","short_cold","control"},12,12,0,0,0);var a=Accounts(o);
            var cold=new[]{new Modifier{Source="synthetic/cold/long",Target="long_cold",Channel="freeze_water_bp",Value=10000,StartMonth=1,EndMonth=2},
                new Modifier{Source="synthetic/cold/short",Target="short_cold",Channel="freeze_water_bp",Value=5000,StartMonth=1,EndMonth=1}};
            var state=EnvironmentRules.Initial(o);var resumed=Copy(state);
            var use=o.Regions.Keys.ToDictionary(id=>id,id=>0L);
            for(int m=1;m<=12;m++)
            {
                var p=Step(o,state,a,m,cold);var q=Step(o,Copy(resumed),a,m,cold);
                Check(Digest(p.State)==Digest(q.State),"detached frozen/liquid state replay at month "+m);
                foreach(var id in o.Regions.Keys)use[id]+=N(Environment(p,id),"water_used");
                if(m==1)
                {
                    Same(N(Environment(p,"long_cold"),"frozen_water"),12,"long cold holds real soil water");
                    Same(N(Environment(p,"short_cold"),"frozen_water"),6,"partial cold has a different finite exposure");
                    Same(N(Environment(p,"control"),"frozen_water"),0,"unexposed region receives no ice");
                    Same(N(Environment(p,"long_cold"),"water_used"),0,"frozen inventory cannot feed roots");
                    Same(N(Environment(p,"short_cold"),"water_used"),6,"partial liquid water still supplies roots");
                }
                if(m==2)
                {
                    Same(N(Environment(p,"long_cold"),"thawed_this_month"),0,"active cold does not thaw early");
                    Same(N(Environment(p,"short_cold"),"thawed_this_month"),2,"short exposure ends and releases bounded water");
                }
                if(m==3)Same(N(Environment(p,"long_cold"),"thawed_this_month"),3,"long exposure thaws only after its window");
                Water(p.State);state=p.State;resumed=q.State;
            }
            foreach(var id in o.Regions.Keys)
            {
                Same(use[id],12,"frozen water is later used once, not created or lost "+id);
                Same(N(state.Rows["region/"+id],"frozen_water"),0,"finite cold inventory eventually exhausted "+id);
            }
            Console.WriteLine("NAT freeze: long/short/control cumulative root water 12/12/12; 12 detached monthly cutoffs equal");
        }
        static void RechargeWindowAndStockMemory()
        {
            var o=Fixture(new[]{"north","south","control"},0,0,100,12,0);var a=Accounts(o);
            var loss=new[]{new Modifier{Source="synthetic/rain/north",Target="water_north",Channel="recharge_loss_bp",Value=10000,StartMonth=1,EndMonth=2},
                new Modifier{Source="synthetic/rain/south",Target="water_south",Channel="recharge_loss_bp",Value=5000,StartMonth=1,EndMonth=2}};
            var stressed=EnvironmentRules.Initial(o);var ordinary=Copy(stressed);
            for(int m=1;m<=3;m++)
            {
                var p=Step(o,stressed,a,m,loss);var q=Step(o,ordinary,a,m);
                var n=p.State.Rows["water_basin/"+m+"/water_north"];
                var s=p.State.Rows["water_basin/"+m+"/water_south"];
                Same(N(n,"recharge"),m<=2?0:12,"north finite recharge risk");
                Same(N(s,"recharge"),m<=2?6:12,"south finite recharge risk");
                Same(N(p.State.Rows["water_basin/"+m+"/water_control"],"recharge"),12,"other basin not silently droughted");
                if(m==1)Same(N(n,"closing_water"),100,"rainfall risk preserves existing stock");
                Water(p.State);Water(q.State);stressed=p.State;ordinary=q.State;
            }
            Same(N(stressed.Rows["basin/water_north"],"water"),112,"baseline recharge resumes without free catch-up");
            Same(N(stressed.Rows["basin/water_south"],"water"),124,"partial deficit retains different stock memory");
            Same(N(ordinary.Rows["basin/water_north"],"water"),136,"uncut control retains its real water advantage");
            Console.WriteLine("NAT recharge: after finite window basin water north/south/control 112/124/136");
        }
        public static void Run()
        {
            RepairTimingAndCapacity();MultiRegionFreezeAndDetachedResume();RechargeWindowAndStockMemory();
            Console.WriteLine("EnvironmentRecoveryChecks: 3 synthetic physical groups passed");
        }
    }
}
