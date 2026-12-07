using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    // Independent public-World acceptance. The oracle owns no simulation rule:
    // each expectation is a custody equation or a join of actual earlier records.
    public static class RegionalWorldChecks
    {
        static void Check(bool ok,string why) { if(!ok)throw new InvalidOperationException("RegionalWorldChecks: "+why); }
        static void Same(long a,long b,string why) { Check(a==b,why+" actual="+a+", expected="+b); }
        static WorldOptions Ordinary(long seed=0) => new WorldOptions { Seed=seed,StartYear=1640,Shock=false,HistoryEnabled=false };
        static WorldOptions Cut(string domain,string key,long seed=0)
        { var o=Ordinary(seed);o.Parameters[domain]=new Record();o.Parameters[domain].Numbers[key]=0;return o; }
        static long Goods(IDictionary<string,long> stock,string key) => stock.TryGetValue(key,out var n)?n:0;
        static bool Escrow(string kind) => kind=="trade"||kind=="fiber_trade";
        static long[] Assets(Account a) => new[]{a.Grain,a.Silver,a.People,a.Fiber,a.BastFiber,a.Yarn,a.Cloth};
        static long[] Assets(FlowPool p) => new[]{p.Grain,p.Silver,p.People,p.Fiber,0L,0L,0L};
        static long[] Identity(WorldState s)
        {
            var n=new long[7];
            checked {
                foreach(var a in s.Accounts.Values) {
                    n[0]+=a.Grain-a.Produced+a.Consumed;n[1]+=a.Silver;n[2]+=a.People-a.Births+a.Deaths;
                    n[3]+=a.Fiber-a.FiberProduced+a.FiberUsed;n[4]+=a.BastFiber-a.BastFiberProduced+a.BastFiberUsed;
                    n[5]+=a.Yarn-a.YarnProduced+a.YarnUsed;n[6]+=a.Cloth-a.ClothProduced+a.ClothUsed;
                }
                foreach(var p in s.FlowPools.Values.Where(p=>p.Status=="in_transit")) {
                    var q=Assets(p);for(int i=0;i<n.Length;i++)n[i]+=q[i];
                }
            }
            return n;
        }
        static void Conserved(WorldState s,long[] initial,string where)
        {
            Check(Identity(s).SequenceEqual(initial),where+" seven independent physical identities");
            foreach(var a in s.Accounts.Values) {
                Check(Assets(a).All(v=>v>=0),where+" negative holder "+a.Id);
                Check(a.WorkingCapital>=0&&a.WorkingCapital<=a.Silver,where+" working capital is held cash subset");
            }
            foreach(var a in s.Accounts.Values)Same(a.ProvisionConsumed,s.Batches.Values.Sum(b=>b.Provisions.Where(p=>p.Region==a.Id).Sum(p=>p.Grain)),where+" military grain is actual consumption, not an extra stock");
            Same(s.Accounts.Values.Sum(a=>a.MigrationOut-a.MigrationIn),s.FlowPools.Values.Where(p=>p.Status=="in_transit").Sum(p=>p.People),where+" residents and moving population are disjoint");
            if(s.Month>0)foreach(var a in s.Accounts.Values) {
                var first=s.Batches[1].OpeningBalances[a.Id];
                foreach(string key in first.SectorStock.Keys.Union(a.SectorStock.Keys)) {
                    long produced=s.Batches.Values.Where(b=>b.Industry.ContainsKey(a.Id)).Sum(b=>Goods(b.Industry[a.Id].SectorProduced,key));
                    long used=s.Batches.Values.Where(b=>b.Industry.ContainsKey(a.Id)).Sum(b=>Goods(b.Industry[a.Id].SectorUsed,key));
                    Same(Goods(a.SectorStock,key),Goods(first.SectorStock,key)+produced-used,where+" actual local industry stock "+a.Id+"/"+key);
                }
                long food=s.Batches.Values.Where(b=>b.Industry.ContainsKey(a.Id)).Sum(b=>b.Industry[a.Id].FoodDelivered);
                Same(a.IndustryFoodProduced,first.IndustryFoodProduced+food,where+" real industrial food output is included once");
                long issued=s.Batches.Values.SelectMany(b=>b.Facts.Values).SelectMany(fs=>fs).Where(f=>f.Topic=="regional_supplies_delivered"&&f.Subject==a.Id).Sum(f=>f.N("medicine"));
                long consumed=s.Batches.Values.Where(b=>b.Regions.ContainsKey(a.Id)).Sum(b=>b.Regions[a.Id].MedicineUsed);
                Same(a.CareMedicine,first.CareMedicine+issued-consumed,where+" local care medicine custody");
                Same(a.MedicineConsumed,first.MedicineConsumed+consumed,where+" actually consumed medicine");
            }
            foreach(var c in s.Credits.Values) {
                Check(c.Repaid>=0&&c.InRepayment>=0&&c.Repaid+c.InRepayment<=c.Principal,where+" one shared debt ceiling");
                Same(c.Principal,s.FlowPools.Values.Where(p=>p.Kind=="loan"&&p.Basis==c.Id&&p.Status=="settled").Sum(p=>p.Silver),where+" only received loan creates principal");
                Same(c.Repaid,s.FlowPools.Values.Where(p=>(p.Kind=="repayment"||p.Kind=="court_collection")&&p.Basis==c.Id&&p.Status=="settled").Sum(p=>p.Silver),where+" cleared repayments");
                Same(c.InRepayment,s.FlowPools.Values.Where(p=>(p.Kind=="repayment"||p.Kind=="court_collection")&&p.Basis==c.Id&&p.Status=="in_transit").Sum(p=>p.Silver),where+" debt reserved once");
                if(c.Purpose=="working_capital")Same(c.WorkingBalance+c.WorkingSpent+c.WorkingReleased,c.Principal,where+" restricted cash is not new money");
            }
        }
        static IEnumerable<Tuple<int,Fact>> Facts(WorldState s,string topic)
        { foreach(var b in s.Batches)foreach(var fs in b.Value.Facts.Values)foreach(var f in fs)if(f.Topic==topic)yield return Tuple.Create(b.Key,f); }
        static SortedDictionary<string,long[]> Flows(WorldState s,Func<FlowPool,bool> choose)
        {
            var rows=new SortedDictionary<string,long[]>(StringComparer.Ordinal);
            foreach(var p in s.FlowPools.Values.Where(choose)) {
                string key=p.Kind+"|"+p.Origin+"|"+p.Destination+"|"+p.StartMonth;
                if(!rows.TryGetValue(key,out var a))rows[key]=a=new long[7];
                var q=Assets(p);for(int i=0;i<a.Length;i++)a[i]+=q[i];
            }
            return rows;
        }
        static bool Different(SortedDictionary<string,long[]> a,SortedDictionary<string,long[]> b) =>
            a.Keys.Union(b.Keys).Any(k=>!(a.TryGetValue(k,out var x)?x:new long[7]).SequenceEqual(b.TryGetValue(k,out var y)?y:new long[7]));
        static void Water(WorldState s,string where)
        {
            var e=s.Domains["environment"];
            var t=e.Rows["water_totals"];
            long held=e.Rows.Where(p=>p.Key.StartsWith("basin/",StringComparison.Ordinal)).Sum(p=>p.Value.N("water"))
                +e.Rows.Where(p=>p.Key.StartsWith("region/",StringComparison.Ordinal)).Sum(p=>p.Value.N("soil_water")+p.Value.N("frozen_water"))
                +e.Rows.Where(p=>p.Key.StartsWith("flow/",StringComparison.Ordinal)).Sum(p=>p.Value.N("amount"));
            Same(t.N("initial_water")+t.N("recharge"),held+t.N("evaporation")+t.N("pressure_loss")+t.N("crop_use")+t.N("processing_use")+t.N("spill"),where+" actual water incl. distinct wet processing");
            var w=e.Rows["water/"+s.Month];
            Same(w.N("opening_water")+w.N("recharge"),w.N("closing_water")+w.N("evaporation")+w.N("pressure_loss")+w.N("crop_use")+w.N("processing_use")+w.N("spill"),where+" monthly water");
            foreach(var p in e.Rows.Where(p=>p.Key.StartsWith("water_basin/"+s.Month+"/",StringComparison.Ordinal))) {
                var r=p.Value;
                Same(r.N("opening_water")+r.N("incoming")+r.N("recharge"),r.N("closing_water")+r.N("pressure_loss")+r.N("evaporation")+r.N("irrigation")+r.N("processing_use")+r.N("outflow")+r.N("spill"),where+" basin "+p.Key);
            }
            foreach(var p in e.Rows.Where(p=>p.Key.StartsWith("water_soil/"+s.Month+"/",StringComparison.Ordinal))) {
                var r=p.Value;Same(r.N("opening_soil")+r.N("opening_frozen")+r.N("irrigation"),r.N("closing_soil")+r.N("closing_frozen")+r.N("evaporation")+r.N("pressure_loss")+r.N("crop_use")+r.N("runoff"),where+" soil "+p.Key);
            }
        }
        static void FrozenAndHandover(WorldState before,WorldState after)
        {
            int m=after.Month;var b=after.Batches[m];
            Same(b.CutoffExclusive,30*m,"one exclusive cutoff");
            Check(b.PreviousBatch==(m==1?"opening":before.Batches[m-1].Id),"one global predecessor");
            var expected=before.Accounts.ToDictionary(p=>p.Key,p=>Assets(p.Value));
            Check(b.OpeningBalances.Keys.SequenceEqual(before.Accounts.Keys),"all independent purses are in the cutoff");
            foreach(var p in b.OpeningBalances)Check(Assets(p.Value).SequenceEqual(Assets(before.Accounts[p.Key])),"same-cutoff receipt cannot be a frozen input "+p.Key);
            foreach(var p in b.Regions) {expected[p.Key][0]+=p.Value.Produced-p.Value.Consumed;expected[p.Key][2]+=p.Value.Births-p.Value.Deaths;}
            foreach(var p in b.Industry) {
                var q=p.Value;var start=b.OpeningBalances[p.Key];var land=b.Land[p.Key];
                expected[p.Key][0]+=q.FoodDelivered;expected[p.Key][3]+=q.FiberProduced-q.FiberUsed;expected[p.Key][4]+=q.BastFiberProduced-q.BastFiberUsed;
                expected[p.Key][5]+=q.YarnProduced-q.YarnUsed;expected[p.Key][6]+=q.ClothProduced-q.ClothUsed;
                Check(q.FiberUsed<=start.Fiber&&q.BastFiberUsed<=start.BastFiber&&q.YarnUsed<=start.Yarn&&q.ClothUsed<=start.Cloth,"only opening raw/yarn/cloth can be used");
                Same(q.YarnProduced,q.FiberUsed+q.BastFiberUsed,"two real inputs enter one common yarn");Same(q.ClothProduced,q.YarnUsed,"one real old yarn makes one cloth");
                long labour=(q.FiberProduced+2)/3+(q.BastFiberProduced+1)/2+q.YarnProduced+q.BastFiberUsed+q.ClothProduced;
                Check(q.SectorWorkers>=q.SectorProduced.Values.Sum()&&q.WorkersUsed>=labour+q.SectorWorkers&&q.WorkersUsed<=b.Regions[p.Key].NonfarmWorkers,"cotton/bast compete for one allocated worker pool");
                var water=after.Domains["environment"].Rows["region/"+p.Key];
                Check(q.BastFiberUsed<=water.N("bast_processing_water"),"bast consumes separately withdrawn wet-processing water");
                Check(q.BastFiberProduced<=2*Math.Min(land.N("bast_land_units"),water.N("bast_established_units")),"only actually established, operated local bast area can harvest");
            }
            foreach(var p in b.Land) {
                var l=p.Value;Same(l.N("grain_land_units")+l.N("fiber_land_units")+l.N("bast_land_units")+l.N("fallow_land_units"),l.N("land_units"),"four disjoint land uses "+p.Key);
                Check(l.N("fiber_land_units")+l.N("bast_land_units")<=l.N("case_operating_units")&&l.N("operating_units")<=l.N("land_units"),"cash crops stay within actual operating right");
            }
            foreach(var p in b.Provisions) {
                expected[p.Region][0]-=p.Grain;expected[p.Region][1]+=p.Silver;expected[p.Treasury][1]-=p.Silver;
                Check(p.Grain>0&&p.Silver>0,"provision records actual shared supplies");
            }
            foreach(var id in b.SettledFlows) {
                var p=after.FlowPools[id];Check(p.StartMonth<m&&p.DueMonth<=m&&p.SettledMonth==m,"handover follows real prior custody");
                var q=Assets(p);for(int i=0;i<q.Length;i++)if(i!=1||!Escrow(p.Kind))expected[p.Destination][i]+=q[i];
            }
            foreach(var id in b.PostedFlows) {
                var p=after.FlowPools[id];Same(p.StartMonth,m,"current actual departure");Check(p.DueMonth>m,"no instant remote arrival");
                if(p.Kind=="payment")continue;
                var q=Assets(p);for(int i=0;i<q.Length;i++)expected[i==1&&Escrow(p.Kind)?p.Destination:p.Origin][i]-=q[i];
            }
            foreach(var p in before.Accounts) {
                var a=after.Accounts[p.Key];var unit=b.Industry.TryGetValue(p.Key,out var industry)?industry:new IndustrySettlement();
                foreach(string key in p.Value.SectorStock.Keys.Union(a.SectorStock.Keys).Union(unit.SectorProduced.Keys).Union(unit.SectorUsed.Keys)) {
                    Same(Goods(a.SectorStock,key),Goods(p.Value.SectorStock,key)+Goods(unit.SectorProduced,key)-Goods(unit.SectorUsed,key),"same actual sector stock "+p.Key+"/"+key);
                    Check(Goods(unit.SectorUsed,key)<=Goods(p.Value.SectorStock,key),"sector cannot use same-batch output "+p.Key+"/"+key);
                }
                Check(unit.FoodInputs.Keys.All(k=>k=="fish"||k=="livestock")&&unit.FoodInputs.Values.All(v=>v>=0),"only real food stock is converted to grain");
                Same(unit.FoodInputs.Values.Sum(),unit.FoodDelivered,"food conversion is one-to-one, not another food source");
                foreach(var food in unit.FoodInputs)Check(food.Value<=Goods(unit.SectorUsed,food.Key),"food conversion really debits its opening stock");
                long delivered=0;
                foreach(var fs in b.Facts.Values)foreach(var f in fs)if(f.Topic=="regional_supplies_delivered"&&f.Subject==p.Key) {
                    delivered+=f.N("medicine");
                    Check(f.N("medicine")<=Goods(unit.SectorUsed,"medicine")&&f.N("tools")<=Goods(unit.SectorUsed,"iron_tools"),"public supplies leave actual producer stores");
                    Check(f.N("building_material")+Goods(unit.SectorProduced,"iron_tools")<=Goods(unit.SectorUsed,"timber"),"building and smithing cannot spend the same timber");
                }
                long used=b.Regions.TryGetValue(p.Key,out var region)?region.MedicineUsed:0;
                Check(used<=p.Value.CareMedicine,"care cannot use medicine issued at this cutoff");
                Same(a.CareMedicine,p.Value.CareMedicine+delivered-used,"medicine stays in real local care custody");
                Same(a.MedicineConsumed,p.Value.MedicineConsumed+used,"actual care medicine consumption");
                Same(a.IndustryFoodProduced,p.Value.IndustryFoodProduced+unit.FoodDelivered,"industrial food is part of real grain output");
            }
            foreach(var p in expected)Check(Assets(after.Accounts[p.Key]).SequenceEqual(p.Value),"all physical movements reconcile holder "+p.Key+" month "+m+" actual="+string.Join(",",Assets(after.Accounts[p.Key]))+" expected="+string.Join(",",p.Value));
            foreach(var id in b.ReachedStatistics) {
                var o=after.SignalPools[id];Same(o.ReceivedMonth,m,"statistic really received this batch");
                Check(o.SourceMonth<m&&o.DueMonth<=m,"same-cutoff fact cannot become same-cutoff knowledge");
            }
            foreach(var k in after.Known.Values)Check(k.ReceivedMonth<=m&&k.SourceMonth<k.ReceivedMonth,"known is already received, never global current fact");
        }
        public static int Main() {try{Run();return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
        public static void Run()
        {
            var cases=new Action[]{NationalPhysicalLedgersRunWithoutPlayerModelOrDetails,EveryFrozenBatchSharesLandWorkersWaterAndActualCustody,
                OrdinaryCompletedSupportChangesAnotherAuthorityAndLaterRealTaxes,StrategicSuppliesUseRealResourcesAndOnlyThenReachLocalControl,PaidServiceTermsUseRealWorkersAndResumeTheSameObligation,IndependentDiplomacyChangesActualProvisionOrControlAfterItsOwnReply,LocalBastIsARealAlternativeRatherThanAnExtraProduct,
                FiniteHistoricalWindowHasLocalAndLaterRemoteResourceConsequences,PublicRecoveryNeedsRealPriorWorkBeforeLaterHealthAndLivelihood,RealPortHoldersTradeWithTheirOwnCashAndCargo,RegionalEvidenceIsScopedAndNeverActorOmniscience,CrossYearInTransitReplaysTheSameOfficialWorld,
                EarlierFormalSourceIsRejectedRatherThanReinterpreted};
            string filter=System.Environment.GetEnvironmentVariable("MINGMO_REGIONAL_CHECK_FILTER");
            var chosen=string.IsNullOrWhiteSpace(filter)?cases:cases.Where(t=>filter.Split(',').Any(f=>t.Method.Name.IndexOf(f,StringComparison.Ordinal)>=0)).ToArray();
            Check(chosen.Length>0,"empty selection");Console.WriteLine("RegionalWorldChecks selected "+chosen.Length+"/"+cases.Length);
            var failures=new List<Exception>();foreach(var test in chosen)try{test();Console.WriteLine("PASS regional/"+test.Method.Name);}catch(Exception e){failures.Add(new InvalidOperationException(test.Method.Name,e));Console.WriteLine("FAIL regional/"+test.Method.Name+": "+e.Message);}
            if(failures.Count>0)throw new AggregateException("Independent national trajectory checks failed",failures);
        }
        static void NationalPhysicalLedgersRunWithoutPlayerModelOrDetails()
        {
            var final=new List<long[]>();
            foreach(long seed in new long[]{0,7,29}) {
                var o=Ordinary(seed);Check(!o.Details,"default aggregate gate");var opening=Geography.Create(o);var world=Game.Open(o);var initial=Identity(world.State);
                Check(opening.Regions.Count>=15&&opening.Polities.Count>=4,"national scope is larger than the old local scenario");
                for(int m=1;m<=36;m++) {world.AdvanceTo(m*30);var s=world.State;Conserved(s,initial,"seed "+seed+" M"+m);Water(s,"seed "+seed+" M"+m);}
                var end=world.State;Check(end.Accounts.Count(p=>p.Value.Produced>0&&p.Value.Consumed>0)>=opening.Regions.Count/2,"many real populations autonomously live and produce");
                Check(end.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Status=="settled"&&p.People>0).Select(p=>p.Origin).Distinct().Count()>=2,"several populations actually migrate");
                Check(end.FlowPools.Values.Where(p=>p.Kind=="tax"&&p.Status=="settled"&&p.Silver>0).Select(p=>p.Destination).Distinct().Count()>=2,"separate governments really receive limited public cash");
                Check(!end.FlowPools.Values.Any(p=>p.Kind=="bast_trade")&&!end.SignalPools.Values.Any(s=>new[]{"bast_offer","bast_received","bast_paid"}.Contains(s.Topic)),"local bast has no invented transport or market messages");
                final.Add(end.Accounts.Values.SelectMany(a=>new[]{a.People,a.Grain,a.Silver,a.Produced,a.Consumed}).ToArray());
            }
            Check(final.Skip(1).Any(v=>!v.SequenceEqual(final[0])),"seed changes actual demographic/resource trajectory, not just archive metadata");
        }
        static void EveryFrozenBatchSharesLandWorkersWaterAndActualCustody()
        {
            var w=Game.Open(Ordinary(7));for(int m=1;m<=36;m++){var before=w.State;w.AdvanceTo(m*30);FrozenAndHandover(before,w.State);}
        }
        static void OrdinaryCompletedSupportChangesAnotherAuthorityAndLaterRealTaxes()
        {
            var w=Game.Open(Ordinary());w.AdvanceTo(1080);var s=w.State;bool witness=false;
            foreach(var entry in Facts(s,"aggregate_collector_changed")) {
                int month=entry.Item1;var f=entry.Item2;string region=f.Subject,polity=f.S("polity");
                var backing=f.Refs.Where(s.FlowPools.ContainsKey).Select(id=>s.FlowPools[id]).Where(p=>p.Kind=="relief"&&p.Status=="settled"&&p.Silver>0&&p.Destination==region&&p.SettledMonth<month).ToList();
                if(!backing.Any(p=>p.Origin=="treasury:"+polity))continue;
                var tax=s.FlowPools.Values.Where(p=>p.Kind=="tax"&&p.Origin==region&&p.Destination=="treasury:"+polity&&p.Status=="settled"&&p.Silver>0&&p.StartMonth>month).ToList();
                var actual=Facts(s,"aggregate_administration_changed").FirstOrDefault(a=>a.Item2.Subject==region&&a.Item2.S("polity")==polity&&a.Item1>month&&tax.Any(p=>a.Item2.Refs.Contains(p.Id)&&p.SettledMonth<a.Item1));
                if(actual==null)continue;
                Check(s.Jurisdictions[region].LegalPolity==Geography.Create(Ordinary()).Regions[region].LegalPolity,"completed civil choice does not rewrite historical legal title");
                witness=true;Console.WriteLine("National ordinary authority: "+region+" M"+month+" -> "+polity+" actual tax and administration M"+actual.Item1);break;
            }
            Check(witness,"ordinary unshocked world needs completed support -> independent local choice -> real next tax -> known fiscal return -> actual administration");
        }
        static void StrategicSuppliesUseRealResourcesAndOnlyThenReachLocalControl()
        {
            var normal=Game.Open(Ordinary());var cut=Game.Open(Cut("strategic","provision_enabled"));
            var initial=Identity(normal.State);var cutInitial=Identity(cut.State);bool differentControl=false;
            for(int m=1;m<=24;m++) {
                normal.AdvanceTo(m*30);cut.AdvanceTo(m*30);var s=normal.State;var t=cut.State;
                Conserved(s,initial,"strategic M"+m);Conserved(t,cutInitial,"strategic cut M"+m);
                differentControl|=s.Jurisdictions.Any(p=>p.Value.Controller!=t.Jurisdictions[p.Key].Controller);
                foreach(var p in s.Batches[m].Provisions) {
                    Check(s.SignalPools.TryGetValue(p.Basis,out var basis)&&basis.Status=="received"&&basis.ReceivedMonth<m&&basis.Topic=="regional_return"&&basis.Source=="region:"+p.Region&&basis.Recipient=="polity:"+p.Polity,"military choice can use only its own previously received local supply return");
                    var notes=s.SignalPools.Values.Where(o=>o.Topic=="muster_ready"&&o.Values.Refs.Contains(p.Id)).ToList();
                    Check(notes.Any(o=>o.Recipient=="region:"+p.Target)&&notes.Any(o=>o.Recipient=="polity:"+p.Polity),"actual provision creates separate delayed local/cabinet readiness");
                    foreach(var o in notes)Check(o.SourceMonth==m&&o.DueMonth>m&&o.ReceivedMonth==0,"new readiness is not same-cutoff knowledge");
                }
            }
            var end=normal.State;var off=cut.State;
            Check(end.Batches.Values.Sum(b=>b.Provisions.Count)>0,"ordinary autonomous governments really purchase provisions");
            Same(off.Batches.Values.Sum(b=>b.Provisions.Count),0,"single provision cut stops real grain and military silver purchases");
            bool contest=false;
            foreach(var pair in Facts(end,"aggregate_contested_control")) {
                var f=pair.Item2;var backing=f.Refs.Where(end.SignalPools.ContainsKey).Select(id=>end.SignalPools[id]).Where(o=>o.Topic=="muster_ready"&&o.Recipient=="region:"+f.Subject&&o.Values.S("polity")==f.S("polity")&&o.Values.S("posture")=="press_claim").ToList();
                Check(backing.Count>0,"contested control has actual locally received challenger provision");
                foreach(var o in backing) {
                    Check(o.SourceMonth<o.ReceivedMonth&&o.ReceivedMonth<pair.Item1,"control waits beyond receipt cutoff");
                    Check(o.Values.Refs.Any(id=>end.Batches.Values.SelectMany(b=>b.Provisions).Any(p=>p.Id==id&&p.Target==f.Subject&&p.Polity==f.S("polity")&&p.Grain>0&&p.Silver>0)),"control evidence comes from a real paid supply settlement");
                }
                var serviceIds=new HashSet<string>(backing.Select(o=>o.Values.S("service_id")),StringComparer.Ordinal);
                var actualWork=f.Refs.Where(end.SignalPools.ContainsKey).Select(id=>end.SignalPools[id]).Where(o=>o.Topic=="service_performed"&&o.Recipient=="region:"+f.Subject&&o.Values.S("polity")==f.S("polity")&&serviceIds.Contains(o.Values.S("service_id"))).ToList();
                Check(actualWork.Any(o=>o.ReceivedMonth<pair.Item1&&end.ServiceAccounts.TryGetValue(o.Values.S("service_id"),out var service)&&service.ArrivedMonth>0&&service.ArrivedMonth<=o.SourceMonth&&end.Batches[o.SourceMonth].ServiceWorked.TryGetValue(service.Id,out var worked)&&worked==o.Values.N("units")&&worked>0),"actual control also needs its locally received real arrived-and-performed service, not just a prepaid readiness notice");
                contest=true;
            }
            Check(contest&&differentControl,"actual finite strategic provisioning changes at least one local controller against the single cut");
            Check(!Facts(off,"aggregate_contested_control").Any(),"no paid strategic readiness means no strategic control claim");
        }
        static void PaidServiceTermsUseRealWorkersAndResumeTheSameObligation()
        {
            var world=Game.Open(Ordinary());var opening=Geography.Create(Ordinary());var initial=Identity(world.State);string midway=null;int savedDay=0;bool actualTerm=false;
            for(int m=1;m<=36;m++) {
                var before=world.State;world.AdvanceTo(m*30);var s=world.State;Conserved(s,initial,"funded service M"+m);
                SharedCorridors(before,s,opening);
                var paid=s.Batches.Values.SelectMany(b=>b.Provisions).ToDictionary(p=>p.Id,StringComparer.Ordinal);
                Same(s.ServiceAccounts.Count,paid.Count,"each real paid service has exactly one obligation, without extra assets");
                foreach(var pair in s.ServiceAccounts) {
                    var service=pair.Value;Check(paid.TryGetValue(pair.Key,out var funding),"service obligation has real original salary/grain settlement");
                    Same(service.FundedGrain,funding.Grain,"salary grain is the actual consumed amount");Same(service.FundedSilver,funding.Silver,"salary silver was really transferred");
                    Same(service.ThroughMonth,service.FirstWorkMonth+funding.TermMonths-1,"bounded work term starts after actual access, not backdated to distant payment");
                    if(service.Region==service.Target) {
                        Check(service.TransitPool==""&&service.ArrivedMonth==service.StartMonth,"local paid service neither occupies a remote corridor nor invents a journey");
                    } else {
                        Check(s.FlowPools.TryGetValue(service.TransitPool,out var access)&&access.Kind=="service_access"&&access.Basis==service.Id&&access.Origin==service.Region&&access.Destination==service.Target,"remote service has exactly its actual access passage");
                        Check(access.Route.Count>0&&access.Load>0&&Assets(access).All(v=>v==0),"paid access uses finite real corridor room without duplicating grain, salary or population");
                        Check(service.FirstWorkMonth>=access.DueMonth&&access.DueMonth>access.StartMonth,"distant work cannot precede real travel due");
                        if(access.Status=="in_transit")Check(service.ArrivedMonth==0&&service.Worked==0&&service.ScheduledWork==0,"paid but still travelling is not arrived or performed work");
                        else Same(service.ArrivedMonth,access.SettledMonth,"service arrival is the same settled physical passage");
                    }
                    Same(service.RenewalDueMonth,funding.PledgeRenewal?service.ThroughMonth:0,"ordinary expiry is distinct from a promised renewal");
                    Same(service.ScheduledWork,service.Worked+service.Unstaffed,"requested shifts are fulfilled or genuinely unstaffed");
                    Check(service.ScheduledWork<=Math.Min(funding.Grain,funding.Silver),"funded service cannot multiply prepaid worker-months");
                    Same(service.Worked,s.Batches.Values.Where(b=>b.ServiceWorked.ContainsKey(pair.Key)).Sum(b=>b.ServiceWorked[pair.Key]),"performed work is the actual unique batch ledger");
                    foreach(var b in s.Batches.Values.Where(b=>b.ServiceWorked.ContainsKey(pair.Key)))Check(b.Month>=service.FirstWorkMonth&&b.Month>=service.ArrivedMonth&&service.ArrivedMonth>0&&b.Month<=service.ThroughMonth,"no work before funding or after term");
                    if(service.RenewedBy!="") {
                        Check(s.ServiceAccounts.TryGetValue(service.RenewedBy,out var next)&&next.RenewalOf==service.Id&&next.StartMonth==service.RenewalDueMonth&&next.Polity==service.Polity&&next.Region==service.Region&&next.Target==service.Target&&next.Posture==service.Posture,"renewal is a new actually paid continuation of this same obligation");
                    }
                    actualTerm|=funding.TermMonths>1&&service.Worked>0;
                }
                foreach(var region in s.Batches[m].Regions) {
                    Same(s.Batches[m].ServiceWorked.Where(p=>s.ServiceAccounts[p.Key].Region==region.Key).Sum(p=>p.Value),region.Value.ServiceWorkers,"real regional service workers are assigned once to funded obligations");
                    long work=region.Value.ServiceWorkers+region.Value.NonfarmWorkers+region.Value.AbleWorkers+region.Value.QualifiedServiceWorkers;
                    Check(work<=s.Batches[m].OpeningBalances[region.Key].People,"service, farming, industry and credentialed work share the same actual residents");
                }
                if(midway==null&&s.ServiceAccounts.Values.Any(t=>t.TransitPool!=""&&s.FlowPools[t.TransitPool].Status=="in_transit")) {midway=world.Save();savedDay=m*30;}
            }
            var end=world.State;Check(actualTerm&&midway!=null,"ordinary world has a genuine multi-period funded obligation and a real in-transit access archive");
            var restored=Game.Restore(midway);Same(restored.State.Day,savedDay,"archive keeps the actual in-term cutoff");restored.AdvanceTo(1080);
            Check(restored.StateHash()==world.StateHash(),"in-term restore resumes the same source version, work ledger and final full state");
            var replay=restored.State;Check(replay.ServiceAccounts.Keys.SequenceEqual(end.ServiceAccounts.Keys),"same original paid cases survive the archive");
            foreach(var p in end.ServiceAccounts) {
                var a=p.Value;var b=replay.ServiceAccounts[p.Key];
                Check(new[]{a.FundedGrain,a.FundedSilver,a.ScheduledWork,a.Worked,a.Unstaffed,a.UnrenewedUnits}.SequenceEqual(new[]{b.FundedGrain,b.FundedSilver,b.ScheduledWork,b.Worked,b.Unstaffed,b.UnrenewedUnits})&&a.Status==b.Status&&a.RenewedBy==b.RenewedBy&&a.RenewalOf==b.RenewalOf&&a.TransitPool==b.TransitPool&&a.FirstWorkMonth==b.FirstWorkMonth&&a.ArrivedMonth==b.ArrivedMonth,"archive resumes the actual same paid/worked/unmet obligation, not only its digest");
            }
            int firstRemote=end.ServiceAccounts.Values.Where(t=>t.Region!=t.Target).Min(t=>t.StartMonth);
            var blockedOptions=Ordinary();blockedOptions.BlockedRoutes.AddRange(opening.Routes.Keys);
            var blocked=Game.Open(blockedOptions);var blockedInitial=Identity(blocked.State);
            for(int m=1;m<=firstRemote;m++){var before=blocked.State;blocked.AdvanceTo(m*30);FrozenAndHandover(before,blocked.State);}
            var shut=blocked.State;Conserved(shut,blockedInitial,"all physical routes closed");
            Check(!shut.FlowPools.Values.Any(p=>p.Kind=="service_access")&&!shut.Batches.Values.SelectMany(b=>b.Provisions).Any(p=>p.Region!=p.Target),"no available path means no remote service passage or corresponding salary/grain debit");
            var notes=end.SignalPools.Values.Where(o=>o.Topic=="service_performed"||o.Topic=="service_suspended").ToList();
            Check(notes.Any(o=>o.Topic=="service_performed"),"work is reported only after real allocated attendance");
            foreach(var o in notes) {
                string id=o.Values.S("service_id");Check(end.ServiceAccounts.TryGetValue(id,out var service)&&o.Values.Refs.Contains(id),"service report refers to its original paid case");
                Check(o.SourceMonth<o.DueMonth&&(o.ReceivedMonth==0||o.ReceivedMonth>o.SourceMonth),"work/stoppage is learned only after the report arrives");
                if(o.Topic=="service_performed") {Check(service.ArrivedMonth>0&&o.SourceMonth>=service.ArrivedMonth,"reported work requires actual arrival");Same(o.Values.N("units"),end.Batches[o.SourceMonth].ServiceWorked[id],"reported work equals this same actual batch");}
                if(o.Values.S("reason")=="pledged_supply_not_received") {
                    Check(service.RenewalDueMonth>0&&o.SourceMonth==service.RenewalDueMonth&&service.UnrenewedUnits>0,"nonrenewal stoppage requires an actual previously promised, now due and missing supply");
                    Same(o.Values.N("units"),service.UnrenewedUnits,"stoppage amount is the same unmet renewal, not invented arrears");
                }
            }
        }
        static void SharedCorridors(WorldState before,WorldState after,Opening opening)
        {
            var used=new Dictionary<string,long>(StringComparer.Ordinal);
            void Debit(IEnumerable<string> route,long load) {
                foreach(string id in route) {
                    var edge=opening.Routes[id];string corridor=string.IsNullOrEmpty(edge.Corridor)?id:edge.Corridor;
                    used[corridor]=(used.TryGetValue(corridor,out var n)?n:0)+load;
                }
            }
            foreach(var p in before.FlowPools.Values.Where(p=>p.Status=="in_transit")) {
                Debit(p.Route,p.Load);if(Escrow(p.Kind))Debit(p.ReturnRoute,1);
            }
            foreach(string id in after.Batches[after.Month].PostedFlows) {
                var p=after.FlowPools[id];if(p.Kind=="payment")continue; // Already reserved by the actual outbound cargo.
                Debit(p.Route,p.Load);if(Escrow(p.Kind))Debit(p.ReturnRoute,1);
            }
            foreach(var p in opening.Routes) {
                string corridor=string.IsNullOrEmpty(p.Value.Corridor)?p.Key:p.Value.Corridor;
                long capacity=p.Value.Capacity+(before.CapacityBonus.TryGetValue(p.Key,out var bonus)?bonus:0);
                Check((used.TryGetValue(corridor,out var n)?n:0)<=capacity,"all directions, service access, cargo, people and return couriers compete for one actual corridor "+corridor+" M"+after.Month);
            }
        }
        static void IndependentDiplomacyChangesActualProvisionOrControlAfterItsOwnReply()
        {
            var normal=Game.Open(Ordinary());var disabled=Game.Open(Cut("diplomacy","negotiation_enabled"));
            var initial=Identity(normal.State);var other=Identity(disabled.State);bool actualDifference=false;
            for(int m=1;m<=36;m++) {
                normal.AdvanceTo(30*m);disabled.AdvanceTo(30*m);var s=normal.State;var t=disabled.State;
                Conserved(s,initial,"diplomacy M"+m);Conserved(t,other,"no negotiation M"+m);
                var a=s.Batches[m].Provisions.Select(p=>p.Polity+"|"+p.Region+"|"+p.Target+"|"+p.Posture+"|"+p.Grain+"|"+p.Silver).OrderBy(k=>k,StringComparer.Ordinal);
                var b=t.Batches[m].Provisions.Select(p=>p.Polity+"|"+p.Region+"|"+p.Target+"|"+p.Posture+"|"+p.Grain+"|"+p.Silver).OrderBy(k=>k,StringComparer.Ordinal);
                actualDifference|=!a.SequenceEqual(b)||s.Jurisdictions.Any(p=>p.Value.Controller!=t.Jurisdictions[p.Key].Controller);
            }
            var end=normal.State;var cut=disabled.State;var replies=end.SignalPools.Values.Where(o=>o.Topic=="diplomatic_reply").ToList();
            Check(replies.Count>0,"different governments actually answer each other");
            Check(!cut.SignalPools.Values.Any(o=>o.Topic=="diplomatic_offer"||o.Topic=="diplomatic_reply"),"single diplomatic cut does not create negotiations");
            foreach(var reply in replies) {
                Check(reply.Source.StartsWith("polity:",StringComparison.Ordinal)&&reply.Recipient.StartsWith("polity:",StringComparison.Ordinal)&&reply.Source!=reply.Recipient,"one polity cannot answer for its counterparty");
                Check(reply.Values.Refs.Count>0&&end.SignalPools.TryGetValue(reply.Values.Refs[0],out var offer)&&offer.Topic=="diplomatic_offer"&&offer.Recipient==reply.Source&&offer.Source==reply.Recipient&&offer.Status=="received"&&offer.ReceivedMonth<reply.SourceMonth,"reply requires the addressee's actually prior received offer");
                Check(reply.Values.S("decision")=="agree"||reply.Values.S("decision")=="decline","counterparty makes its own explicit choice");
            }
            var acknowledgements=Facts(end,"regional_compact_acknowledged").ToList();Check(acknowledgements.Count>0,"at least one original sender actually learns the counterparty agreed");
            foreach(var entry in acknowledgements) {
                var f=entry.Item2;Check(end.SignalPools.TryGetValue(f.Basis,out var reply)&&reply.Topic=="diplomatic_reply"&&reply.Recipient=="polity:"+f.Subject&&reply.Status=="received"&&reply.ReceivedMonth<entry.Item1&&reply.Values.S("decision")=="agree","compact knowledge needs the original sender's own prior agreement receipt");
                Same(f.N("until"),reply.Values.N("until"),"an agreement does not silently renew its expiry");
                foreach(var later in end.Batches.Where(p=>p.Key>=entry.Item1&&p.Key<=f.N("until")))foreach(var provision in later.Value.Provisions.Where(p=>p.Polity==f.Subject&&p.Posture=="press_claim")) {
                    var target=end.SignalPools.Values.Where(o=>o.Topic=="regional_return"&&o.Recipient=="polity:"+f.Subject&&o.Source=="region:"+provision.Target&&o.Status=="received"&&o.ReceivedMonth<later.Key&&o.SourceMonth<later.Key).OrderByDescending(o=>o.SourceMonth).FirstOrDefault();
                    Check(target==null||target.Values.S("controller")!=f.S("partner"),"a currently acknowledged truce restrains actual outward supply against that counterparty's known control");
                }
            }
            Check(actualDifference,"negotiation changes actual paid provisioning or local control against its single cut, not just a relation flag");
        }
        static void LocalBastIsARealAlternativeRatherThanAnExtraProduct()
        {
            var a=Game.Open(Ordinary());var b=Game.Open(Cut("nonfarm","bast_spinning_enabled"));var initial=Identity(a.State);var initialB=Identity(b.State);
            foreach(var p in a.State.Accounts)Check(Assets(p.Value).SequenceEqual(Assets(b.State.Accounts[p.Key])),"spinning cut does not erase or add opening physical stocks");
            for(int m=1;m<=36;m++){a.AdvanceTo(m*30);b.AdvanceTo(m*30);Conserved(a.State,initial,"bast normal");Conserved(b.State,initialB,"bast spinning cut");}
            Same(b.State.Accounts.Values.Sum(x=>x.BastFiberUsed),0,"single spinning cut never consumes existing or newly harvested bast");
            Check(a.State.Accounts.Values.Sum(x=>x.BastFiberUsed)>0,"ordinary world must actually spin locally stored bast with real water and labour");
            Check(a.State.Accounts.Values.Sum(x=>x.BastFiberProduced)>0,"normal input demand leads to actual local harvest");
            Same(b.State.Accounts.Values.Sum(x=>x.BastFiber),initialB[4]+b.State.Accounts.Values.Sum(x=>x.BastFiberProduced),"unspun initial and harvested bast stays in local physical custody; future planting may autonomously change");
            Check(a.State.Accounts.Any(p=>p.Value.FiberUsed!=b.State.Accounts[p.Key].FiberUsed||p.Value.YarnProduced!=b.State.Accounts[p.Key].YarnProduced||p.Value.ClothProduced!=b.State.Accounts[p.Key].ClothProduced),"substitution changes actual local textile inputs or products");
            Console.WriteLine("Bast cross-region cotton-purchase difference observed: "+Different(Flows(a.State,p=>p.Kind=="fiber_trade"&&p.Status=="settled"),Flows(b.State,p=>p.Kind=="fiber_trade"&&p.Status=="settled"))+"; this local substitution is not a claim of a distant effect");
        }
        static void FiniteHistoricalWindowHasLocalAndLaterRemoteResourceConsequences()
        {
            var off=Ordinary();off.Profile="jianghuai_shallow_storage";off.Shock=true;off.HistoryEnabled=true;
            off.Parameters["history_input/jianghuai.drought.v1"]=new Record();off.Parameters["history_input/jianghuai.drought.v1"].Numbers["enabled"]=0;
            var on=Ordinary();on.Profile=off.Profile;on.Shock=true;on.HistoryEnabled=true;
            var bufferOff=Ordinary();bufferOff.Shock=true;bufferOff.HistoryEnabled=true;bufferOff.Profile="jianghuai_limited_water";
            bufferOff.Parameters["history_input/jianghuai.drought.v1"]=new Record();bufferOff.Parameters["history_input/jianghuai.drought.v1"].Numbers["enabled"]=0;
            var bufferOn=Ordinary();bufferOn.Shock=true;bufferOn.HistoryEnabled=true;bufferOn.Profile=bufferOff.Profile;
            var protectedControl=Game.Open(bufferOff);var protectedPressure=Game.Open(bufferOn);protectedControl.AdvanceTo(390);protectedPressure.AdvanceTo(390);
            Same(protectedPressure.State.Accounts["jianghuai"].Produced,protectedControl.State.Accounts["jianghuai"].Produced,"release-only profile retains real water buffering");
            Check((protectedPressure.State.Domains["environment"].Rows["water_totals"].N("pressure_loss")>protectedControl.State.Domains["environment"].Rows["water_totals"].N("pressure_loss")||protectedPressure.State.Domains["environment"].Rows["water_totals"].N("recharge")<protectedControl.State.Domains["environment"].Rows["water_totals"].N("recharge")),"buffered harvest does not mean no finite water was lost");
            var a=Game.Open(off);var b=Game.Open(on);var ai=Identity(a.State);var bi=Identity(b.State);bool remote=false;int firstHarvestLoss=0;long afterWindow=-1,afterWindowRechargeGap=0;
            for(int m=1;m<=48;m++) {
                a.AdvanceTo(m*30);b.AdvanceTo(m*30);var x=a.State;var y=b.State;Conserved(x,ai,"history-off");Conserved(y,bi,"history-on");Water(y,"history M"+m);
                remote|=x.Accounts.Any(p=>p.Key!="jianghuai"&&!Assets(p.Value).SequenceEqual(Assets(y.Accounts[p.Key])));
                if(firstHarvestLoss==0&&y.Accounts["jianghuai"].Produced<x.Accounts["jianghuai"].Produced)firstHarvestLoss=m;
                if(m==36){afterWindow=y.Domains["environment"].Rows["water_totals"].N("pressure_loss");afterWindowRechargeGap=x.Domains["environment"].Rows["water_totals"].N("recharge")-y.Domains["environment"].Rows["water_totals"].N("recharge");}
                if(m>36){Same(y.Domains["environment"].Rows["water_totals"].N("pressure_loss"),afterWindow,"finite 1640-41 window does not become permanent old-water subtraction");Same(x.Domains["environment"].Rows["water_totals"].N("recharge")-y.Domains["environment"].Rows["water_totals"].N("recharge"),afterWindowRechargeGap,"normal new recharge resumes after the finite input window");}
            }
            Func<WorldState,string> otherInputs=s=>string.Join(";",s.Modifiers.Where(m=>m.Source!="chen2024.jianghuai_drought").OrderBy(m=>m.Key,StringComparer.Ordinal).Select(m=>m.Key+"|"+m.Target+"|"+m.Channel+"|"+m.Value+"|"+m.StartMonth+"|"+m.EndMonth));
            Check(otherInputs(a.State)==otherInputs(b.State),"single drought intervention keeps earthquake and every other historical input fixed");
            Check(!a.State.Modifiers.Any(m=>m.Source=="chen2024.jianghuai_drought")&&b.State.Modifiers.Any(m=>m.Source=="chen2024.jianghuai_drought"),"the selected input alone is cut at the authoritative physical source");
            Check(b.State.Domains["environment"].Rows["water_totals"].N("pressure_loss")>a.State.Domains["environment"].Rows["water_totals"].N("pressure_loss")||b.State.Domains["environment"].Rows["water_totals"].N("recharge")<a.State.Domains["environment"].Rows["water_totals"].N("recharge"),"exposure changes actual water stock or new physical recharge, without inventing loss from old storage");
            Console.WriteLine("Single drought: first actual harvest loss M"+firstHarvestLoss+", final normal/exposed production "+a.State.Accounts["jianghuai"].Produced+"/"+b.State.Accounts["jianghuai"].Produced+", remote actual account changed="+remote);
            Check(firstHarvestLoss>0,"finite exposure causes a real harvest loss at an actual cutoff; later recovery need not preserve a permanent ranking");
            Check(remote&&Different(Flows(a.State,p=>p.Status=="settled"),Flows(b.State,p=>p.Status=="settled")),"local input has later real distant custody/account consequences");
            Check(b.State.Batches.Where(p=>p.Key>36).Any(p=>p.Value.Regions["jianghuai"].Produced>0),"after finite window genuine growing and harvest continue");
        }
        static void PublicRecoveryNeedsRealPriorWorkBeforeLaterHealthAndLivelihood()
        {
            var on=Ordinary();
            var off=Cut("local_recovery","service_enabled");
            var normal=Game.Open(on);var disabled=Game.Open(off);var initial=Identity(normal.State);var otherInitial=Identity(disabled.State);
            var changed=new HashSet<string>(StringComparer.Ordinal);
            for(int m=1;m<=48;m++) {
                normal.AdvanceTo(m*30);disabled.AdvanceTo(m*30);var s=normal.State;var t=disabled.State;
                Conserved(s,initial,"recovery normal M"+m);Conserved(t,otherInitial,"recovery cut M"+m);
                foreach(var p in s.Batches[m].Regions) {
                    var a=s.Accounts[p.Key];var b=t.Accounts[p.Key];
                    if(a.People!=b.People||a.Grain!=b.Grain||a.Produced!=b.Produced||a.AbleWorkers!=b.AbleWorkers||a.MedicineConsumed!=b.MedicineConsumed)changed.Add(m+"/"+p.Key);
                }
                foreach(var f in s.Batches[m].Facts.Values.SelectMany(fs=>fs).Where(f=>f.Topic=="group_pressure")) {
                    Same(f.N("actual_people"),s.Batches[m].OpeningBalances[f.Subject].People,"pressure attributes refer to existing frozen residents");
                    Same(f.N("stable_people")+f.N("strained")+f.N("recovering")+f.N("infirm"),f.N("actual_people"),"health groups partition the same population rather than adding people");
                    Check(f.N("nutrition_debt_bp")>=0&&f.N("nutrition_debt_bp")<=10000,"nutrition debt is bounded persistent condition, not a second food account");
                }
                foreach(var p in s.Domains["public"].Rows.Where(p=>p.Key.StartsWith("recovery/",StringComparison.Ordinal))) {
                    var r=p.Value;Same(r.N("financed"),r.N("credits")+r.N("spent"),"actual recovery purchase credits");
                    Same(r.N("building_material_received"),r.N("building_material")+r.N("building_material_used"),"real building material custody");
                    Same(r.N("tools_received"),r.N("tools")+r.N("tools_used"),"real tool custody");
                }
            }
            var end=normal.State;var cut=disabled.State;var services=Facts(end,"local_recovery_completed").ToList();
            Check(services.Count>0,"ordinary institutions actually complete funded or mutual local recovery work");
            Check(!Facts(cut,"local_recovery_completed").Any(),"single service cut does not complete uncalled recovery work");
            bool causal=false;
            foreach(var entry in services) {
                int m=entry.Item1;var f=entry.Item2;string rid=f.Subject;
                Check(f.N("service_units")>0,"completion has actual units");Same(f.N("workers_used"),f.N("service_units"),"each recovery unit uses a real worker-month");Same(f.N("labor_month"),m-1,"only prior actually fulfilled public work can be consumed");
                var labour=Facts(end,"region_social_settled").SingleOrDefault(p=>p.Item1==m-1&&p.Item2.Subject==rid);
                Check(labour!=null&&labour.Item2.N("public_labor_used")>=f.N("workers_used"),"completion has sufficient real prior labour");
                if(f.S("service")=="reconstruction") {
                    Same(f.N("building_material_used"),f.N("service_units"),"repair uses one real material per unit");Same(f.N("tools_used"),f.N("service_units"),"repair uses real tools");
                } else Same(f.N("grant_sessions")+f.N("cloth_used"),f.N("service_units"),"care/reception consumes bought service or actual donated cloth");
                foreach(var o in end.SignalPools.Values.Where(o=>o.Topic=="local_recovery_return"&&o.Source=="region:"+rid&&o.SourceMonth==m)) {
                    Check(o.DueMonth>m&&(o.ReceivedMonth==0||o.ReceivedMonth>m),"recovery return is not current-cutoff remote knowledge");
                }
                var repaired=Facts(end,"group_pressure").FirstOrDefault(p=>p.Item1==m+1&&p.Item2.Subject==rid);
                var control=Facts(cut,"group_pressure").FirstOrDefault(p=>p.Item1==m+1&&p.Item2.Subject==rid);
                var social=Facts(end,"region_social_settled").FirstOrDefault(p=>p.Item1==m+1&&p.Item2.Subject==rid);
                var socialOff=Facts(cut,"region_social_settled").FirstOrDefault(p=>p.Item1==m+1&&p.Item2.Subject==rid);
                bool improvement=repaired!=null&&control!=null&&(repaired.Item2.N("livelihood_repaired")>control.Item2.N("livelihood_repaired")||repaired.Item2.N("nutrition_recovered_bp")>control.Item2.N("nutrition_recovered_bp")||repaired.Item2.N("frailty_recovered_bp")>control.Item2.N("frailty_recovered_bp"));
                improvement|=social!=null&&socialOff!=null&&(social.Item2.N("care_waiting")<socialOff.Item2.N("care_waiting")||social.Item2.N("external_care_completed")>socialOff.Item2.N("external_care_completed"));
                if(social!=null&&social.Item2.N("external_care_completed")>0)Check(social.Item2.N("external_care_completed")<=labour.Item2.N("care_waiting"),"external care reduces only the prior real waiting subset");
                if(improvement&&Enumerable.Range(m+1,Math.Max(0,48-m)).Any(n=>changed.Contains(n+"/"+rid)))causal=true;
            }
            Check(Facts(end,"group_pressure").Select(p=>p.Item2.Subject).Distinct().Count()>=Geography.Create(on).Regions.Count/2,"persistent pressure tracks many real regional populations");
            Check(causal,"actual paid/material work must lower an existing next-period health or livelihood burden and change a later real local resource/labour outcome against the single cut");
        }
        static void RealPortHoldersTradeWithTheirOwnCashAndCargo()
        {
            var options=Ordinary();var opening=Geography.Create(options);var merchants=opening.PrivateHolders.Values.Where(h=>h.Role=="port_merchants").Select(h=>h.Id).ToList();
            Check(merchants.Count>=2,"several independent port enterprises have real opening balances");
            var normal=Game.Open(options);var disabled=Game.Open(Cut("economy","port_markets_enabled"));
            var initial=Identity(normal.State);var offInitial=Identity(disabled.State);
            foreach(var id in merchants)Same(normal.State.Accounts[id].Silver,disabled.State.Accounts[id].Silver,"switching enterprise offers does not confiscate their opening cash");
            normal.AdvanceTo(1440);disabled.AdvanceTo(1440);var s=normal.State;var t=disabled.State;
            Conserved(s,initial,"ports normal");Conserved(t,offInitial,"ports off");
            var cargo=s.FlowPools.Values.Where(p=>p.Kind=="trade"&&p.Status=="settled"&&p.Grain>0&&p.Silver>0&&(merchants.Contains(p.Origin)||merchants.Contains(p.Destination))).ToList();
            Check(cargo.Any(p=>p.Purpose=="port_procurement")&&cargo.Any(p=>p.Purpose=="port_resale"),"a real enterprise both receives cargo it purchased and sells its own actual stores");
            Check(!t.FlowPools.Values.Any(p=>p.Kind=="trade"&&(merchants.Contains(p.Origin)||merchants.Contains(p.Destination))),"single enterprise offer cut stops their actual trading, not unrelated regional exchange");
            foreach(var p in cargo)Check(p.Authorization.Length>0&&s.SignalPools.TryGetValue(p.Authorization,out var quote)&&quote.Status=="received"&&quote.ReceivedMonth<p.StartMonth,"enterprise trade needs its own already received quotation");
            Check(s.FlowPools.Values.Any(p=>p.Kind=="payment"&&p.Status=="settled"&&merchants.Contains(p.Destination)&&p.Silver>0),"sold goods return spendable silver only after the real return journey");
            Check(opening.Regions.Keys.Any(r=>s.Accounts[r].Grain!=t.Accounts[r].Grain||s.Accounts[r].People!=t.Accounts[r].People||s.Accounts[r].Silver!=t.Accounts[r].Silver),"autonomous private port choices change another population's actual resource trajectory");
        }
        static void RegionalEvidenceIsScopedAndNeverActorOmniscience()
        {
            var o=Ordinary();var opening=Geography.Create(o);var w=Game.Open(o);int bindings=0;
            foreach(string region in opening.Regions.Keys)foreach(string domain in new[]{"fiber","fiscal","office"}) {
                var rows=OpeningEvidence.Query(opening,region,1640,domain);
                var binding=rows.Single(r=>r.S("kind")=="binding"&&r.S("domain")==domain);bindings++;
                Check(binding.S("numeric_historical_status")=="unknown"&&binding.S("numeric_classification")=="synthetic","scenario numbers must not become local historical observations");
                Check(binding.Refs.Count>0&&binding.Refs.All(id=>opening.Evidence.ContainsKey("source/"+id)),"each regional rule cites an actual catalogue source");
                if(domain=="fiber")Check(binding.S("raw_cotton_equivalent")=="false"&&binding.S("banana_recipe_equivalent")=="false"&&binding.S("historical_bast_yield_status")=="unknown","cotton, bast reference and banana fibre remain distinct uncertain evidence");
            }
            Same(bindings,3*opening.Regions.Count,"all regions receive explicit bounded research provenance");
            w.AdvanceTo(360);
            Check(!w.State.Known.Values.Any(n=>n.Topic=="opening_evidence"||n.Topic=="source_catalog"||n.Values.Text.Values.Contains("developer_research_not_actor_knowledge")),"developer source directory is not actor omniscience");
            foreach(string region in opening.Regions.Keys)Check(w.View("region:"+region).All(n=>n.Recipient=="region:"+region&&n.ReceivedMonth<=w.State.Month),"actor projection is own reached knowledge only");
        }
        static void CrossYearInTransitReplaysTheSameOfficialWorld()
        {
            foreach(long seed in new long[]{0,7}) {
                var whole=Game.Open(Ordinary(seed));whole.AdvanceTo(1080);var split=Game.Open(Ordinary(seed));
                foreach(int day in new[]{31,419,721,899,1080}) {
                    split.AdvanceTo(day);string save=split.Save();var restored=Game.Restore(save);
                    Check(restored.StateHash()==split.StateHash()&&Identity(restored.State).SequenceEqual(Identity(split.State)),"same-version archive preserves full custody at D"+day);
                    if(day==419)Check(split.State.FlowPools.Values.Any(p=>p.Status=="in_transit"&&p.Silver+p.Grain+p.Fiber+p.People>0),"save really occurs with outstanding physical custody");
                    split=restored;
                }
                Check(split.StateHash()==whole.StateHash(),"multiple cross-year restores equal uninterrupted public world seed "+seed);
                var final=whole.State;var replay=split.State;
                foreach(var p in final.Accounts) {
                    var a=p.Value;var b=replay.Accounts[p.Key];
                    Check(Assets(a).SequenceEqual(Assets(b))&&a.CareMedicine==b.CareMedicine&&a.MedicineConsumed==b.MedicineConsumed&&a.IndustryFoodProduced==b.IndustryFoodProduced,"replay equality includes real resources "+p.Key);
                    Check(a.SectorStock.Keys.SequenceEqual(b.SectorStock.Keys)&&a.SectorStock.All(k=>b.SectorStock[k.Key]==k.Value),"all actual sector stores survive cross-year replay "+p.Key);
                }
            }
        }
        static void EarlierFormalSourceIsRejectedRatherThanReinterpreted()
        {
            // Actual D419 output of the 92fb449 formal CLI, verified before editing these tests.
            const string old="MINGMO1.AQAAAA1taW5nbW8uY29yZS8xAAAAAAAAAABoBgAACHN0YW5kYXJkAAEAAAAAAAAAAAAAQDE2YmM1ZjNjMmI0MzJlNDllMjczNjRlYTUyYzY4MWFjNjljZWZiYTllMzMyMjFkMTY0ZDFiNjU5ZWEzMjFlN2ajAQAAAAAAAEBiZDZkMzA4OTdlMjNlNjMxNGQ4YmM4ZTA5MTNmOGM0NGI2MjRjYzUxMTRjN2JlNjZmMzU0MTliMzRjOGRlNGQ1.6678cc159a4a3efedba1e54f3a365daa7c7f39c5138b46f42bfce6ec325e2518";
            try{Game.Restore(old);}catch(InvalidDataException){return;}catch(InvalidOperationException){return;}catch(ArgumentException){return;}
            throw new InvalidOperationException("earlier formal source must be explicitly rejected, never silently acquire new crops or institutions");
        }
    }
}
