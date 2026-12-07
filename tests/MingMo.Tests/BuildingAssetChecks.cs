using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using MingMo.Core;

namespace MingMo.Tests
{
    // Independent asset custody/authority tests. No production state is edited and no damage rule is reproduced here.
    public static class BuildingAssetChecks
    {
        static readonly JsonSerializerOptions Json=new JsonSerializerOptions{IncludeFields=true};
        static string output="";static readonly List<object> receipts=new List<object>();
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static string Encode(object v)=>JsonSerializer.Serialize(v,Json);
        static object Get(object o,string k)=>o.GetType().GetField(k)?.GetValue(o)??o.GetType().GetProperty(k)?.GetValue(o);
        static long N(object o,string k)=>Convert.ToInt64(Get(o,k));
        static void Set(object o,string k,object v)=>o.GetType().GetField(k).SetValue(o,v);
        static SortedDictionary<string,object> Assets(WorldState s)
        {
            var f=typeof(WorldState).GetField("Assets");if(f==null)throw new NotSupportedException("No public classified asset interface at this source");
            var d=new SortedDictionary<string,object>(StringComparer.Ordinal);
            foreach(var x in (IEnumerable)f.GetValue(s))d.Add((string)Get(x,"Key"),Get(x,"Value"));return d;
        }
        static WorldOptions Options(bool hazard=false)
        {
            var o=new WorldOptions{Seed=0,StartYear=1640,Shock=hazard,HistoryEnabled=hazard,Profile=hazard?"jianghuai_shallow_storage":"standard"};
            o.Parameters["building_assets"]=new Record();o.Parameters["building_assets"].Numbers["enabled"]=1;return o;
        }
        static void Export(string name,object data){if(output!="")File.WriteAllText(Path.Combine(output,name),Encode(data)+"\n");}
        static void Reject(Action a,string why)
        { try{a();}catch(ArgumentException){return;}catch(InvalidOperationException){return;}catch(System.IO.InvalidDataException){return;}throw new InvalidOperationException("Expected rejection: "+why); }
        static void Identity(WorldState s)
        {
            foreach(var p in Assets(s)) {
                var a=p.Value;foreach(string k in new[]{"Opening","Sound","Damaged","Destroyed","Repairing","Rebuilding","NewBuilding","NewCompleted","RepairsCompleted","RebuildsCompleted"})Check(N(a,k)>=0,"negative stock "+p.Key+"/"+k);
                Same(N(a,"Sound")+N(a,"Damaged")+N(a,"Destroyed")+N(a,"Repairing")+N(a,"Rebuilding"),N(a,"Opening")+N(a,"NewCompleted"),"five disjoint custody classes "+p.Key);
                Same(N(a,"UnderConstruction"),N(a,"Repairing")+N(a,"Rebuilding")+N(a,"NewBuilding"),"three project subsets "+p.Key);
                long available=checked(N(a,"Sound")*N(a,"CapacityPerUnit")+(long)((System.Numerics.BigInteger)N(a,"Damaged")*N(a,"CapacityPerUnit")*N(a,"DamagedCapacityBp")/10000));
                Same(N(a,"UsableCapacity"),available,"destroyed and all works-in-progress cannot provide capacity "+p.Key);
                Check((string)Get(a,"Unit")!=""&&(string)Get(a,"CapacityUnit")!="","quantity and service capacity have separate declared units");
            }
            Same(s.Accounts.Values.Sum(a=>a.MigrationOut-a.MigrationIn),s.FlowPools.Values.Where(f=>f.Status=="in_transit").Sum(f=>f.People),"no extra displaced/moving population");
        }
        static void Same(long a,long b,string why)=>Check(a==b,why+" actual="+a+" expected="+b);
        static void CapacityDoesNotCountDestroyedOrWorkInProgress()
        {
            var type=typeof(World).Assembly.GetType("MingMo.Core.AssetStock");if(type==null)throw new NotSupportedException("AssetStock not present");
            var a=Activator.CreateInstance(type);
            foreach(var p in new Dictionary<string,long>{{"Opening",12},{"Sound",2},{"Damaged",3},{"Destroyed",4},{"Repairing",1},{"Rebuilding",2},{"NewBuilding",5},{"CapacityPerUnit",7},{"DamagedCapacityBp",3000}})Set(a,p.Key,p.Value);
            Same(N(a,"UsableCapacity"),20,"two sound service units plus partial damaged service, no duplicate work/destruction");
            Same(N(a,"UnderConstruction"),8,"new-build queues are not already usable or existing stock");
        }
        static void OpeningUnknownAndInvalidAreNotZero()
        {
            var o=Options();var opening=Geography.Create(o);var r=opening.Regions.Values.First(x=>x.Numbers.ContainsKey("asset/housing/opening"));
            long original=r.N("asset/housing/opening");
            r.Numbers["asset/housing/opening"]=-1;Reject(()=>new World(opening,o,MacroScaleProbe.FormalRules()),"negative physical opening");
            r.Numbers["asset/housing/opening"]=original;string unit=r.S("asset/housing/unit");r.Text.Remove("asset/housing/unit");
            Reject(()=>new World(opening,o,MacroScaleProbe.FormalRules()),"declared quantity with no unit");r.Text["asset/housing/unit"]=unit;
            r.Numbers.Remove("asset/housing/opening");var w=new World(opening,o,MacroScaleProbe.FormalRules());
            Check(!Assets(w.State).ContainsKey(r.Id+"/housing"),"unmeasured opening silently became a measured zero");
        }
        static void OrdinaryAssetsHaveNoInventedHazardLoss()
        {
            var w=Game.Open(Options());w.AdvanceTo(180);var s=w.State;Identity(s);
            Check(s.Batches.Values.All(b=>b.Facts["environment"].All(f=>f.Topic!="asset_exposure"||f.N("damage_units")+f.N("destroy_units")+f.N("damaged_destroy_units")==0)),"ordinary unexposed world invented asset damage");
            Check(Assets(s).Values.All(a=>N(a,"Damaged")==0&&N(a,"Destroyed")==0),"ordinary unexposed stock lost sound units");
            Export("ordinary-assets.json",new{rules=SourceIdentity.Sha256,month=s.Month,stocks=Assets(s)});
        }
        static IEnumerable<DomainRule> WithEnvironment(Func<MonthInput,DomainPlan> handler,string variant)
        {
            foreach(var r in MacroScaleProbe.FormalRules())yield return r.Id!="environment"?r:
                new DomainRule(r.Id,r.Version,r.Initial,handler){ImplementationId=SourceIdentity.Sha256+"/qa-adversarial/"+variant};
        }
        static Fact Clone(Fact f)
        {var n=new Fact{Topic=f.Topic,Subject=f.Subject,Basis=f.Basis};foreach(var p in f.Numbers)n.Numbers[p.Key]=p.Value;foreach(var p in f.Text)n.Text[p.Key]=p.Value;n.Refs.AddRange(f.Refs);return n;}
        static void ForgedExposureRollsBackTheWholeBatch()
        {
            var o=Options();var op=Geography.Create(o);string rid=op.Regions.Values.First(r=>r.N("asset/housing/opening")>0).Id;
            DomainPlan Bad(MonthInput i) {
                var p=EnvironmentRules.Plan(i);var f=new Fact{Topic="asset_exposure",Subject=rid,Basis="qa/fake/housing"};
                f.Text["family"]="housing";f.Text["channel"]="infrastructure_shock_bp";f.Text["source"]="qa/no-effective-local-source";
                f.Numbers["as_of"]=i.Month;f.Numbers["exposure_bp"]=10000;f.Numbers["destroy_units"]=1;f.Refs.Add("qa/nonexistent-modifier");p.Facts.Add(f);return p;
            }
            var w=new World(op,o,WithEnvironment(Bad,"forgery"));var before=w.StateHash();Reject(()=>w.AdvanceTo(30),"unfunded unsupported physical exposure");Check(w.StateHash()==before,"invalid evidence partially committed a batch");
        }
        static void DuplicatePhysicalExposureDoesNotDoubleDebit()
        {
            int source=-1;bool copied=false;var o=Options(true);var op=Geography.Create(o);
            DomainPlan Duplicate(MonthInput i) {
                var p=EnvironmentRules.Plan(i);var f=p.Facts.FirstOrDefault(x=>x.Topic=="asset_exposure"&&x.N("damage_units")+x.N("destroy_units")+x.N("damaged_destroy_units")>0);
                if(!copied&&f!=null){source=i.Month;copied=true;p.Facts.Add(Clone(f));}return p;
            }
            var fault=new World(op,o,WithEnvironment(Duplicate,"duplicate"));var real=Game.Open(o);bool rejected=false;
            for(int m=1;m<=36&&!copied;m++) {
                string before=fault.StateHash();
                try{fault.AdvanceTo(m*30);}catch(InvalidOperationException){Check(copied&&fault.StateHash()==before,"duplicate failure was not atomic");rejected=true;break;}
            }
            Check(copied,"no actual physical exposure found; duplicate test has no positive prerequisite");
            if(!rejected) {
                fault.AdvanceTo((source+1)*30);real.AdvanceTo((source+1)*30);Identity(fault.State);Identity(real.State);
                Check(Encode(Assets(fault.State))==Encode(Assets(real.State)),"same local source/family duplicated sound loss or capacity loss");
            }
            Export("duplicate-exposure.json",new{source_month=source,explicit_duplicate_rejected_atomically=rejected,at_most_once_physical_application=true});
        }
        static void HomelessDoesNotTeleportOrEraseGrain()
        {
            var o=Options();var op=Geography.Create(o);foreach(string route in op.Routes.Keys)o.BlockedRoutes.Add(route);
            foreach(var r in op.Regions.Values)r.Numbers["asset/housing/opening"]=0;
            var w=new World(op,o,MacroScaleProbe.FormalRules());var initial=w.State.Accounts.ToDictionary(x=>x.Key,x=>x.Value.People);
            w.AdvanceTo(90);var s=w.State;Identity(s);
            Check(!s.FlowPools.Values.Any(f=>f.People>0),"closed physical routes still transported displaced people");
            foreach(var a in s.Accounts.Values)Same(a.People,initial[a.Id]+a.Births-a.Deaths,"no migration without departure/arrival "+a.Id);
            var shelter=s.Batches.Values.SelectMany(b=>b.Facts["economy"].Where(f=>f.Topic=="regional_shelter_balance").Select(f=>Tuple.Create(b,f))).ToArray();
            Check(shelter.Length>0&&shelter.Any(x=>x.Item2.N("other_shortfall")>0),"zero opening housing did not exercise ordinary housing shortage");
            Check(shelter.All(x=>x.Item2.N("displaced")==0),"absence of opening houses became a fictitious disaster loss");
            foreach(var x in shelter) {
                var f=x.Item2;var b=x.Item1;long people=b.OpeningBalances[f.Subject].People+b.Regions[f.Subject].Births-b.Regions[f.Subject].Deaths;
                Same(f.N("people"),people,"post-natural/pre-flow shelter denominator");
                Same(f.N("ordinary_housed")+f.N("kin_hosted")+f.N("service_hosted")+f.N("unsheltered")+f.N("other_shortfall"),people,"shelter categories are existing resident subsets");
            }
            // A distinct, real historical exposure exercises actual displacement, not the initial shortage above.
            var lossOptions=Options(true);var lossOpening=Geography.Create(lossOptions);
            foreach(string route in lossOpening.Routes.Keys)lossOptions.BlockedRoutes.Add(route);
            var loss=Game.Open(lossOptions);var oldPeople=loss.State.Accounts.ToDictionary(p=>p.Key,p=>p.Value.People);
            loss.AdvanceTo(810);var damaged=loss.State;Identity(damaged);
            Check(damaged.Batches.Values.Any(b=>b.Facts.TryGetValue("assets",out var rows)&&rows.Any(f=>f.Topic=="asset_exposure_settled"&&f.S("family")=="housing"&&f.N("damage_units")+f.N("destroy_units")+f.N("damaged_destroy_units")>0)),"real housing-loss prerequisite did not occur");
            var displaced=damaged.Batches.Values.SelectMany(b=>b.Facts["economy"].Where(f=>f.Topic=="regional_shelter_balance"&&f.N("displaced")>0)).ToArray();
            Check(displaced.Length>0&&displaced.Any(f=>f.N("unsheltered")>0),"actual housing loss did not exercise unresolved displaced residents");
            Check(!damaged.FlowPools.Values.Any(f=>f.People>0),"displacement crossed a closed route");
            foreach(var a in damaged.Accounts.Values)Same(a.People,oldPeople[a.Id]+a.Births-a.Deaths,"actual displaced people remained resident without physical transport");
            Export("displacement-closed-routes.json",new{ordinary_zero_opening_shortage=shelter.Select(x=>x.Item2),actual_displaced=displaced,physically_departed=0});
            var low=Options();var ampleOpening=Geography.Create(low);var emptyOpening=Geography.Create(low);
            foreach(var r in emptyOpening.Regions.Values)r.Numbers["asset/granary/opening"]=0;
            var ample=new World(ampleOpening,low,MacroScaleProbe.FormalRules());var empty=new World(emptyOpening,low,MacroScaleProbe.FormalRules());
            foreach(var p in ample.State.Accounts)Same(empty.State.Accounts[p.Key].Grain,p.Value.Grain,"a zero granary cannot delete opening grain");
        }
        public static void RunQuick()
        {CapacityDoesNotCountDestroyedOrWorkInProgress();OpeningUnknownAndInvalidAreNotZero();ForgedExposureRollsBackTheWholeBatch();}
        public static void Run()
        {RunQuick();OrdinaryAssetsHaveNoInventedHazardLoss();DuplicatePhysicalExposureDoesNotDoubleDebit();HomelessDoesNotTeleportOrEraseGrain();}
        public static int Main(string[] args)
        {
            bool quick=args.Contains("--quick");for(int i=0;i<args.Length;i++)if(args[i]=="--out"){output=args[++i];Directory.CreateDirectory(output);}
            int failed=0;var tests=new Action[]{CapacityDoesNotCountDestroyedOrWorkInProgress,OpeningUnknownAndInvalidAreNotZero,ForgedExposureRollsBackTheWholeBatch,OrdinaryAssetsHaveNoInventedHazardLoss,DuplicatePhysicalExposureDoesNotDoubleDebit,HomelessDoesNotTeleportOrEraseGrain};
            foreach(var test in quick?tests.Take(3):tests)try{test();receipts.Add(new{name=test.Method.Name,status="passed"});Console.WriteLine("PASS "+test.Method.Name);}catch(Exception e){failed++;receipts.Add(new{name=test.Method.Name,status="failed",reason=e.ToString()});Console.WriteLine("FAIL "+test.Method.Name+": "+e.Message);}
            Export("checks.json",new{rules=SourceIdentity.Sha256,failed,checks=receipts});return failed==0?0:1;
        }
    }
}
