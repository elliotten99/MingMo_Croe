using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class BuildingLivelihoodChecks
    {
        private static void Check(bool valid,string message)
        { if (!valid) throw new InvalidOperationException(message); }
        private static DomainState Initial(Opening _) => new DomainState();
        private static DomainPlan Idle(MonthInput _) => new DomainPlan();
        private static DomainPlan Cabinet(MonthInput i)
        {
            var p=new DomainPlan();
            foreach(string id in i.Opening.Regions.Keys)
            {
                p.Jurisdictions[id]=new Jurisdiction{Region=id,LegalPolity="p",Collector="p",Controller="p"};
                p.Policies.Add(new Policy{Kind="tax",Purpose="civil_levy",Region=id,Polity="p",Basis="fixture levy",
                    Limit=2,StartMonth=i.Month,EndMonth=i.Month});
            }
            return p;
        }
        private static void Damage(MonthInput i,DomainPlan p,string region,string family,long units)
        {
            string source="flood/"+i.Month+"/"+region;
            var fact=new Fact{Topic="asset_exposure",Subject=region,Basis=source+"/"+family};
            fact.Text["source"]="flood";fact.Text["channel"]="flood";fact.Text["family"]=family;
            fact.Numbers["as_of"]=i.Month;fact.Numbers["exposure_bp"]=5000;fact.Numbers["intensity_bp"]=5000;fact.Numbers["destroy_units"]=units;
            fact.Refs.Add("region_environment_settled/"+region+"/"+i.Month);p.Facts.Add(fact);
        }
        // Controlled local flood and nutrition inputs. The market, routing, physical
        // settlement, treasury and later resident consumption use the production authorities.
        private static DomainPlan Region(MonthInput i)
        {
            var p=new DomainPlan();var config=i.Options.Parameters["fixture"];
            foreach(var pair in i.Opening.Regions)
            {
                string id=pair.Key;var a=i.Accounts[id];long need=a.People;
                // Equal independent demographic input in all arms opens a small number of actual spaces at home.
                long deaths=id=="home" && i.Month>=10 && i.Month<=14?Math.Min(3,a.People):0;
                p.Regions[id]=new RegionSettlement{Need=need,Produced=need,Consumed=Math.Min(need,a.Grain+need),
                    AbleWorkers=Math.Max(0,a.People-2),QualifiedWorkers=2,QualifiedServiceWorkers=1,Deaths=deaths};
                bool houseloss=id=="home" && config.N("housing")==1 && i.Month==3;
                bool storeloss=id!="home" && config.N("warehouse")==1 && i.Month==3;
                if (!houseloss&&!storeloss)continue;
                var flood=new Fact{Topic="region_environment_settled",Subject=id};
                flood.Numbers["flood_exposure_water"]=10;p.Facts.Add(flood);
                if(houseloss)Damage(i,p,id,"housing",2);
                if(storeloss)Damage(i,p,id,"granary",10);
            }
            return p;
        }
        private static Opening OpeningFor(WorldOptions options)
        {
            var result=new Opening{StartYear=options.StartYear,Seed=options.Seed};
            result.Polities["p"]=new PolitySpec{Id="p",Seat="home",TreasurySilver=10};
            foreach(var id in new[]{"home","north","south"})
            {
                long n=id=="home"?50:30;
                var r=new RegionSpec{Id=id,Polity="p",Controller="p",LegalPolity="p",People=n,Grain=400,
                    NeedPerMonth=n,WaterNeed=20,Silver=55,MarketContacts=new List<string>(new[]{"home","north","south"}.Where(k=>k!=id))};
                foreach(string family in new[]{"housing","granary"})
                {
                    string k="asset/"+family+"/";r.Numbers[k+"opening"]=family=="housing"?5:10;
                    r.Numbers[k+"capacity_per_unit"]=family=="housing"?10:50;
                    r.Numbers[k+"damaged_capacity_bp"]=0;r.Numbers[k+"exposure_bp"]=5000;r.Text[k+"basis"]="synthetic/fixture";
                    r.Text[k+"unit"]="building";r.Text[k+"capacity_unit"]=family=="housing"?"people":"grain";
                }
                result.Regions[id]=r;
            }
            foreach(string host in new[]{"north","south"})
                foreach(var pair in new[]{("home",host),(host,"home")})
                {
                    var edge=new RouteSpec{Id=pair.Item1+">"+pair.Item2,Origin=pair.Item1,Destination=pair.Item2,
                        Capacity=8,TravelDays=35,Corridor=host};
                    result.Routes[edge.Id]=edge;
                }
            return result;
        }

        private static World Open(bool damage,bool close,bool storeDamage)
        {
            var o=new WorldOptions{StartYear=1640};o.Parameters["building_assets"]=new Record();
            o.Parameters["building_assets"].Numbers["enabled"]=1;
            var fixture=new Record();fixture.Numbers["housing"]=damage?1:0;fixture.Numbers["warehouse"]=storeDamage?1:0;
            o.Parameters["fixture"]=fixture;
            var econ=new Record();econ.Numbers["private_credit_enabled"]=0;econ.Numbers["trade_enabled"]=0;
            o.Parameters["economy"]=econ;
            if(close)o.BlockedRoutes.AddRange(new[]{"home>north","home>south"});
            return new World(OpeningFor(o),o,new[]{
                new DomainRule("environment","fixture",Initial,Region),new DomainRule("public","fixture",Initial,Idle),
                new DomainRule("polities","fixture",Initial,Cabinet),new DomainRule("history","fixture",Initial,Idle),
                new DomainRule("economy","economy",Economy.Initial,Economy.Plan)});
        }

        public static void Run()
        {
            var baseline=Open(false,false,false);baseline.AdvanceTo(24*30);
            var normal=Open(true,false,false);normal.AdvanceTo(24*30);var s=normal.State;
            var isolated=Open(true,true,false);isolated.AdvanceTo(24*30);var cut=isolated.State;
            var warehouse=Open(true,false,true);warehouse.AdvanceTo(24*30);var poor=warehouse.State;
            bool Moved(FlowPool p)=>p.Kind=="migration" && p.Purpose=="housing_displacement";
            Check(!baseline.State.FlowPools.Values.Any(Moved),"undamaged housing displaced a cohort");
            var outward=s.FlowPools.Values.Where(Moved).ToArray();
            Check(outward.Length>0 && outward.All(p=>p.Origin=="home"&&p.StartMonth>=4&&p.DueMonth>p.StartMonth&&(p.Status=="in_transit"||p.SettledMonth==p.DueMonth)),"no actual delayed outward people");
            Check(outward.Select(p=>p.Destination).Distinct().Count()==2,"two independently willing hosts were not used");
            Check(!cut.FlowPools.Values.Any(Moved) && !poor.FlowPools.Values.Any(Moved),"blocked transport or inaccessible host grain admitted a cohort");
            Check(s.FlowPools.Values.Any(p=>p.Kind=="migration"&&p.Purpose=="housing_return"&&p.Destination=="home"&&p.SettledMonth>p.StartMonth),
                "an arrived foreign cohort did not return after home published actual free places");
            var firstShelter=s.Batches[4].Facts["economy"].Single(f=>f.Topic=="regional_shelter_balance"&&f.Subject=="home");
            Check(firstShelter.N("displaced")==20&&firstShelter.N("kin_hosted")>0,"loss was not locally assessed after the prior flood");
            Check(cut.Batches[8].Facts["economy"].Any(f=>f.Subject=="home" && f.Topic=="regional_shelter_balance" &&
                f.N("housing_without_reachable_offer")>0 && f.N("kin_hosted")==0),"trapped residents were declared gone or lodged indefinitely");
            foreach(var b in s.Batches.Values)
                foreach(var f in b.Facts["economy"].Where(f=>f.Topic=="regional_shelter_balance"))
                    Check(f.N("people")==f.N("ordinary_housed")+f.N("kin_hosted")+f.N("service_hosted")+
                          f.N("unsheltered")+f.N("other_shortfall"),"shelter statuses duplicated residents");
            foreach(string host in new[]{"north","south"})
            {
                var f=poor.Batches[5].Facts["economy"].Single(x=>x.Subject==host&&x.Topic=="regional_shelter_balance");
                Check(f.N("granary_capacity")==0&&f.N("grain_held")==400&&f.N("grain_accessible")==0,
                    "destroyed storage destroyed the owner's physical grain");
            }
            foreach(var w in new[]{normal,isolated,warehouse,baseline})
            {
                var state=w.State;long dying=state.Accounts.Values.Sum(a=>a.Deaths);
                Check(w.Conservation().N("people")+dying==110,"residents lost or duplicated");
                Check(w.Conservation().N("grain")==1200 && w.Conservation().N("silver")==175,"capture or migration created grain/silver");
            }
            var first=outward.Where(p=>p.Status=="settled").OrderBy(p=>p.SettledMonth).First();
            var next=s.Batches[first.SettledMonth+1];var other=cut.Batches[first.SettledMonth+1];
            Check(next.OpeningBalances[first.Destination].People>other.OpeningBalances[first.Destination].People &&
                  next.Regions[first.Destination].Consumed>other.Regions[first.Destination].Consumed,
                  "actual arrival did not change host population and next ration consumption");
        }
    }
}
