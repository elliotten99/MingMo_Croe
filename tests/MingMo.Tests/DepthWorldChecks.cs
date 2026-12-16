using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    // Public Game.Open is the only normal-world entry. Debt/rights are not cash
    // or goods; identities below are derived from actual holders and clearing pools.
    public static class DepthWorldChecks
    {
        private static void Check(bool value,string message)
        { if(!value)throw new InvalidOperationException("DepthWorldChecks: "+message); }
        private static void Same(long actual,long expected,string message)
        { Check(actual==expected,message+": actual="+actual+", expected="+expected); }
        private static WorldOptions Options(long seed=0)
        {return new WorldOptions{Seed=seed,StartYear=1640,Shock=false,HistoryEnabled=false};}
        private static WorldOptions Off(string domain,string key,long seed=0)
        {var o=Options(seed);o.Parameters[domain]=new Record();o.Parameters[domain].Numbers[key]=0;return o;}
        private static bool Escrow(string kind){return kind=="trade"||kind=="fiber_trade";}
        private static long[] Assets(Account a){return new[]{a.Grain,a.Silver,a.People,a.Fiber,a.Yarn,a.Cloth,a.BastFiber};}
        private static long[] Assets(FlowPool p){return new[]{p.Grain,p.Silver,p.People,p.Fiber,0L,0L,0L};}
        private static long[] PhysicalIdentity(WorldState state)
        {
            var n=new long[7];
            checked
            {
                foreach(var a in state.Accounts.Values)
                {
                    n[0]+=a.Grain-a.Produced+a.Consumed;n[1]+=a.Silver;n[2]+=a.People-a.Births+a.Deaths;
                    n[3]+=a.Fiber-a.FiberProduced+a.FiberUsed;
                    n[4]+=a.Yarn-a.YarnProduced+a.YarnUsed;
                    n[5]+=a.Cloth-a.ClothProduced+a.ClothUsed;
                    n[6]+=a.BastFiber-a.BastFiberProduced+a.BastFiberUsed;
                }
                foreach(var p in state.FlowPools.Values.Where(p=>p.Status=="in_transit"))
                {var a=Assets(p);for(int i=0;i<n.Length;i++)n[i]+=a[i];}
            }
            return n;
        }
        private static void Conserved(WorldState state,long[] opening,string context)
        {
            var actual=PhysicalIdentity(state);
            for(int i=0;i<7;i++)Same(actual[i],opening[i],context+" asset "+i);
            foreach(var account in state.Accounts.Values)
                Check(Assets(account).All(v=>v>=0),context+" negative physical holder "+account.Id);
            foreach(var c in state.Credits.Values)
            {
                Check(c.Principal>=0&&c.Repaid>=0&&c.InRepayment>=0&&c.Repaid+c.InRepayment<=c.Principal,"shared debt ceiling "+c.Id);
                Same(c.Principal,state.FlowPools.Values.Where(p=>p.Kind=="loan"&&p.Basis==c.Id&&p.Status=="settled").Sum(p=>p.Silver),"only real received loan creates principal "+c.Id);
                Same(c.Repaid,state.FlowPools.Values.Where(p=>(p.Kind=="repayment"||p.Kind=="court_collection")&&p.Basis==c.Id&&p.Status=="settled").Sum(p=>p.Silver),"actual voluntary/court repayment "+c.Id);
                Same(c.InRepayment,state.FlowPools.Values.Where(p=>(p.Kind=="repayment"||p.Kind=="court_collection")&&p.Basis==c.Id&&p.Status=="in_transit").Sum(p=>p.Silver),"same unpaid debt cannot be reserved twice "+c.Id);
            }
            foreach(var c in state.Credits.Values.Where(c=>c.Purpose=="working_capital"))
            {
                Same(c.WorkingBalance+c.WorkingSpent+c.WorkingReleased,c.Principal,"working cash is restricted principal, not a second asset "+c.Id);
                Same(c.WorkingSpent,state.FlowPools.Values.Where(p=>p.Kind=="fiber_trade"&&p.WorkingCapitalUses.ContainsKey(c.Id)).Sum(p=>p.WorkingCapitalUses[c.Id]),"earmarked principal is used by actual raw-material payments "+c.Id);
            }
            foreach(var account in state.Accounts.Values)
            {
                Check(account.WorkingCapital>=0&&account.WorkingCapital<=account.Silver,"working money is a subset of held cash");
                Same(account.WorkingCapital,state.Credits.Values.Where(c=>c.Borrower==account.Id&&c.Purpose=="working_capital").Sum(c=>c.WorkingBalance),"same working balance has one actual holder");
            }
            foreach(var pool in state.FlowPools.Values)
                Check(pool.WorkingCapitalUses.Values.Sum()<=pool.Silver && (pool.WorkingCapitalUses.Count==0||pool.Kind=="fiber_trade"),"restricted credit cannot pay another purpose");
            foreach(var rent in state.RentClaims.Values)
            {
                Check(rent.Paid>=0&&rent.InPayment>=0&&rent.Paid+rent.InPayment<=rent.Assessed,"rent cannot be paid beyond the same assessment "+rent.Id);
                Same(rent.Paid,state.FlowPools.Values.Where(p=>p.Kind=="rent"&&p.Basis==rent.Id&&p.Status=="settled").Sum(p=>p.Silver),"rent receipt is actual money "+rent.Id);
                Same(rent.InPayment,state.FlowPools.Values.Where(p=>p.Kind=="rent"&&p.Basis==rent.Id&&p.Status=="in_transit").Sum(p=>p.Silver),"rent waiting custody "+rent.Id);
            }
        }
        private static IEnumerable<Tuple<Batch,Fact>> Facts(WorldState state,string topic)
        {foreach(var b in state.Batches.Values)foreach(var domain in b.Facts.Values)foreach(var f in domain)if(f.Topic==topic)yield return Tuple.Create(b,f);}
        private static Dictionary<string,long[]> SemanticFlows(WorldState state,Func<FlowPool,bool> select)
        {
            var d=new Dictionary<string,long[]>(StringComparer.Ordinal);
            foreach(var p in state.FlowPools.Values.Where(select))
            {
                string key=p.Kind+"|"+p.Origin+"|"+p.Destination+"|"+p.StartMonth;
                if(!d.TryGetValue(key,out var a))d[key]=a=new long[7];
                var q=Assets(p);for(int i=0;i<a.Length;i++)a[i]+=q[i];
            }
            return d;
        }
        private static bool Different(Dictionary<string,long[]> a,Dictionary<string,long[]> b)
        {return a.Keys.Union(b.Keys).Any(k=>!(a.TryGetValue(k,out var x)?x:new long[7]).SequenceEqual(b.TryGetValue(k,out var y)?y:new long[7]));}
        private static void Rejected(Action action,string context)
        {try{action();}catch(InvalidDataException){return;}catch(ArgumentException){return;}catch(InvalidOperationException){return;}throw new InvalidOperationException("Expected explicit rejection: "+context);}

        public static int Main()
        {try{Run();return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}

        public static void Run()
        {
            var tests=new Action[]{OpeningPrivateCashAndLandArePartitions,
                MultiYearPhysicalCommoditiesAndLiabilitiesConserve,
                EveryHolderFollowsIndustryAndBothEscrowKinds,
                ZeroNewCreditChangesRealFinancingAndLaterMarketChoices,
                InterruptedHarvestRetainsOldFiberButChangesLaterActualInputs,
                ActualJudicialCollectionChangesLaterCrossRegionFinance,
                InheritanceNeedsPositiveAreaAndRealTwoSidedTitleChange,
                LoanBookLossesDoNotCreateOrDestroyCash,
                SameVersionArchivePreservesRealAssetsAndOutstandingObligations,
                OpeningEvidenceIsScopedResearchRatherThanActorKnowledge,
                PriorFormalVersionIsNotSilentlyReinterpreted};
            string filter=System.Environment.GetEnvironmentVariable("MINGMO_DEPTH_CHECK_FILTER");
            var selected=string.IsNullOrWhiteSpace(filter)?tests:tests.Where(t=>filter.Split(',').Any(f=>t.Method.Name.IndexOf(f,StringComparison.Ordinal)>=0)).ToArray();
            Check(selected.Length>0,"empty test selection");var failures=new List<Exception>();
            Console.WriteLine("DepthWorldChecks selected "+selected.Length+"/"+tests.Length);
            foreach(var test in selected)
            {
                try{test();Console.WriteLine("PASS depth/"+test.Method.Name);}
                catch(Exception e){failures.Add(new InvalidOperationException(test.Method.Name,e));Console.WriteLine("FAIL depth/"+test.Method.Name+": "+e.Message);}
            }
            if(failures.Count>0)throw new AggregateException("Independent depth checks failed",failures);
        }

        private static void OpeningPrivateCashAndLandArePartitions()
        {
            var options=Options();var opening=Geography.Create(options);var state=Game.Open(options).State;
            Same(state.Accounts.Values.Sum(a=>a.Silver),opening.Regions.Values.Sum(r=>r.Silver)+opening.Polities.Values.Sum(p=>p.TreasurySilver),"private accounts carve cash rather than mint it");
            Check(opening.PrivateHolders.Count>0,"real independent private holders must exist");
            foreach(var holder in opening.PrivateHolders.Values)Same(state.Accounts[holder.Id].Silver,holder.OpeningSilver,"opening private holder "+holder.Id);
            foreach(var region in opening.Regions.Values)
            {
                long privateShare=opening.PrivateHolders.Values.Where(p=>p.Region==region.Id).Sum(p=>p.OpeningSilver);
                Same(state.Accounts[region.Id].Silver,region.Silver-privateShare,"regional balance after disjoint private partition "+region.Id);
                var area=state.Domains["land"].Rows["area/"+region.Id];
                var parcel=state.Domains["land"].Rows["parcel/"+region.Id+"/holding"];
                Same(area.N("unaffected_land_units")+parcel.N("land_units"),area.N("land_units"),"same land cannot be counted as both original and tenanted area");
                Same(area.N("land_units"),region.N("land_units"),"opening land scope");
                Check(opening.PrivateHolders.ContainsKey(parcel.S("title_owner")),"title refers to an actual private holder");
            }
            foreach(var polity in opening.Polities.Values)Same(state.Accounts["treasury:"+polity.Id].Silver,polity.TreasurySilver,"private splitting cannot raid public opening cash");
        }

        private static void MultiYearPhysicalCommoditiesAndLiabilitiesConserve()
        {
            foreach(long seed in new long[]{0,7,29})
            {
                var world=Game.Open(Options(seed));var total=PhysicalIdentity(world.State);
                for(int month=1;month<=36;month++)
                {
                    world.AdvanceTo(month*30);var s=world.State;Conserved(s,total,"seed "+seed+" month "+month);
                    var batch=s.Batches[month];
                    foreach(var row in batch.Industry)
                    {
                        var w=row.Value;var start=batch.OpeningBalances[row.Key];
                        Check(w.FiberUsed<=start.Fiber&&w.BastFiberUsed<=start.BastFiber&&w.YarnUsed<=start.Yarn&&w.ClothUsed<=start.Cloth,"cannot re-use same-batch raw/yarn/cloth or incoming goods "+row.Key);
                        Same(w.YarnProduced,w.FiberUsed+w.BastFiberUsed,"cotton and bast enter the same yarn exactly once");
                        Same(w.ClothProduced,w.YarnUsed,"weaving consumes actual old yarn");
                        long minimum=(w.FiberProduced+2)/3+(w.BastFiberProduced+1)/2+w.YarnProduced+w.BastFiberUsed+w.ClothProduced;
                        Check(w.SectorWorkers>=w.SectorProduced.Values.Sum()&&w.WorkersUsed>=minimum+w.SectorWorkers&&w.WorkersUsed<=batch.Regions[row.Key].NonfarmWorkers,"industrial work consumes one actual shared frozen labour allocation");
                    }
                    foreach(var row in batch.Land)
                    {
                        var land=row.Value;
                        Same(land.N("grain_land_units")+land.N("fiber_land_units")+land.N("bast_land_units")+land.N("fallow_land_units"),land.N("land_units"),"grain, cotton, bast and idle land are disjoint");
                        Check(land.N("fiber_land_units")+land.N("bast_land_units")<=land.N("case_operating_units")&&land.N("operating_units")<=land.N("land_units"),"planted holdings stay in scope");
                    }
                }
                Check(world.State.Credits.Values.Any(c=>c.Principal>0),"normal world actually receives a loan");
                Check(world.State.FlowPools.Values.Any(p=>p.Kind=="fiber_trade"&&p.Status=="settled"&&p.Fiber>0),"normal raw-material shipment actually settles");
                Check(world.State.Accounts.Values.Sum(a=>a.ClothProduced)>0,"ordinary nonfarm production actually uses raw inputs");
            }
        }

        private static void EveryHolderFollowsIndustryAndBothEscrowKinds()
        {
            var world=Game.Open(Options());string previous="opening";
            for(int month=1;month<=36;month++)
            {
                var before=world.State;var expected=before.Accounts.ToDictionary(x=>x.Key,x=>Assets(x.Value));
                world.AdvanceTo(month*30);var s=world.State;var b=s.Batches[month];
                Check(b.PreviousBatch==previous,"single predecessor cutoff");Same(b.CutoffExclusive,month*30,"exclusive input cutoff");
                foreach(var r in b.OpeningBalances)Check(Assets(r.Value).SequenceEqual(Assets(before.Accounts[r.Key])),"frozen opening cannot include current receipt "+r.Key);
                foreach(var r in b.Regions){expected[r.Key][0]+=r.Value.Produced-r.Value.Consumed;expected[r.Key][2]+=r.Value.Births-r.Value.Deaths;}
                foreach(var r in b.Industry)
                {var q=r.Value;expected[r.Key][0]+=q.FoodDelivered;expected[r.Key][3]+=q.FiberProduced-q.FiberUsed;expected[r.Key][4]+=q.YarnProduced-q.YarnUsed;expected[r.Key][5]+=q.ClothProduced-q.ClothUsed;expected[r.Key][6]+=q.BastFiberProduced-q.BastFiberUsed;}
                foreach(var p in b.Provisions)
                {expected[p.Region][0]-=p.Grain;expected[p.Region][1]+=p.Silver;expected[p.Treasury][1]-=p.Silver;}
                foreach(var id in b.SettledFlows)
                {var p=s.FlowPools[id];var q=Assets(p);for(int i=0;i<q.Length;i++)if(i!=1||!Escrow(p.Kind))expected[p.Destination][i]+=q[i];}
                foreach(var id in b.PostedFlows)
                {var p=s.FlowPools[id];if(p.Kind=="payment")continue;var q=Assets(p);for(int i=0;i<q.Length;i++)expected[i==1&&Escrow(p.Kind)?p.Destination:p.Origin][i]-=q[i];}
                foreach(var r in expected)Check(Assets(s.Accounts[r.Key]).SequenceEqual(r.Value),"all actual assets reconcile for "+r.Key+" month "+month);
                previous=b.Id;
            }
        }

        private static void ZeroNewCreditChangesRealFinancingAndLaterMarketChoices()
        {
            var normal=Game.Open(Options());var zero=Game.Open(Off("economy","private_credit_enabled"));
            var a=PhysicalIdentity(normal.State);var b=PhysicalIdentity(zero.State);
            normal.AdvanceTo(1080);zero.AdvanceTo(1080);Conserved(normal.State,a,"normal credit");Conserved(zero.State,b,"zero credit");
            Check(normal.State.Credits.Values.Any(c=>c.Principal>0),"positive counterpart must receive actual borrowed money");
            Same(normal.State.Credits.Values.Where(c=>c.Purpose=="working_capital").Sum(c=>c.WorkingSpent),0,"ordinary opening does not claim unobserved earmarked cotton purchases");
            Check(normal.State.Credits.Values.Where(c=>c.Purpose=="working_capital").Sum(c=>c.WorkingReleased)>0,"unused normal working capital is actually released at expiry");
            Check(!zero.State.FlowPools.Values.Any(p=>p.Kind=="loan"&&p.Silver>0),"new-credit cut must stop real loan debits");
            Check(Different(SemanticFlows(normal.State,p=>p.Kind=="trade"&&p.Status=="settled"),SemanticFlows(zero.State,p=>p.Kind=="trade"&&p.Status=="settled")),"ordinary credit changes actual received grain purchases, not only quotes or state hashes");
        }

        private static void InterruptedHarvestRetainsOldFiberButChangesLaterActualInputs()
        {
            var normal=Game.Open(Options());var options=Options();options.Parameters["nonfarm/raw/jianghuai"]=new Record();options.Parameters["nonfarm/raw/jianghuai"].Numbers["harvest_capacity"]=0;
            var stopped=Game.Open(options);
            Check(Assets(normal.State.Accounts["jianghuai"]).SequenceEqual(Assets(stopped.State.Accounts["jianghuai"])),"stopping new harvest cannot erase opening raw material");
            var a=PhysicalIdentity(normal.State);var b=PhysicalIdentity(stopped.State);
            normal.AdvanceTo(1080);stopped.AdvanceTo(1080);Conserved(normal.State,a,"normal harvest");Conserved(stopped.State,b,"new harvest interrupted");
            Same(stopped.State.Accounts["jianghuai"].FiberProduced,0,"single source harvest ceiling");
            Check(normal.State.Accounts["jianghuai"].FiberProduced>0,"normal same source really harvests");
            Check(stopped.State.FlowPools.Values.Any(p=>p.Kind=="fiber_trade"&&p.Origin=="jianghuai"&&p.Status=="settled"&&p.Fiber>0),"old inventory can still complete a real shipment");
            Check(Different(SemanticFlows(normal.State,p=>p.Kind=="fiber_trade"&&p.Status=="settled"),SemanticFlows(stopped.State,p=>p.Kind=="fiber_trade"&&p.Status=="settled")),"raw interruption changes actual subsequent shipments");
        }

        private static void ActualJudicialCollectionChangesLaterCrossRegionFinance()
        {
            var normal=Game.Open(Options());var disabled=Game.Open(Off("justice","execution_enabled"));
            var a=PhysicalIdentity(normal.State);var b=PhysicalIdentity(disabled.State);
            normal.AdvanceTo(1440);disabled.AdvanceTo(1440);var at48=normal.State;var off48=disabled.State;
            Conserved(at48,a,"real judicial execution at original M48 cutoff");Conserved(off48,b,"execution disabled at original M48 cutoff");
            int originalCollections=0,originalMatches=0;bool originalFinance=false;
            foreach(var pool in at48.FlowPools.Values.Where(p=>p.Kind=="court_collection"&&p.Status=="settled"&&p.Silver>0&&p.Origin!=p.Destination))
            {
                originalCollections++;string key="case/"+pool.Basis;
                if(!at48.Domains["public"].Rows.TryGetValue(key,out var c)||!off48.Domains["public"].Rows.TryGetValue(key,out var other))continue;
                if(c.N("executed")<=0||other.N("decided_month")<=0||other.N("executed")!=0)continue;
                if(off48.FlowPools.Values.Any(p=>p.Kind=="court_collection"&&p.Basis==pool.Basis&&p.Silver>0))continue;
                originalMatches++;
                originalFinance|=Different(SemanticFlows(at48,p=>(p.Kind=="loan"||p.Kind=="fiber_trade")&&p.StartMonth>pool.SettledMonth&&(p.Origin==pool.Destination||p.Destination==pool.Destination)),
                                           SemanticFlows(off48,p=>(p.Kind=="loan"||p.Kind=="fiber_trade")&&p.StartMonth>pool.SettledMonth&&(p.Origin==pool.Destination||p.Destination==pool.Destination)));
            }
            Console.WriteLine("Judicial original M48: collections="+originalCollections+", matched decided/no-execution="+originalMatches+", later actual finance="+originalFinance);

            // The observed application arrives at M48. Its next exclusive
            // decision is M49, and actual money/principal arrives at M50.
            // Keep the original boundary as evidence; do not count that quote
            // or arriving application as a completed financial consequence.
            normal.AdvanceTo(1500);disabled.AdvanceTo(1500);var s=normal.State;var t=disabled.State;
            Conserved(s,a,"real judicial execution through actual next loan receipt");Conserved(t,b,"execution disabled through same M50 horizon");
            for(int month=1;month<=48;month++)
            {
                var n=s.Batches[month];var old=at48.Batches[month];var cut=t.Batches[month];var prior=off48.Batches[month];
                Check(n.Id==old.Id&&n.InputHash==old.InputHash&&n.PostedFlows.SequenceEqual(old.PostedFlows)&&n.SettledFlows.SequenceEqual(old.SettledFlows),"continuation cannot rewrite original normal cutoff "+month);
                Check(cut.Id==prior.Id&&cut.InputHash==prior.InputHash&&cut.PostedFlows.SequenceEqual(prior.PostedFlows)&&cut.SettledFlows.SequenceEqual(prior.SettledFlows),"continuation cannot rewrite original stop-execution cutoff "+month);
            }
            void CashAt(WorldState state,int month,string holder)
            {
                var batch=state.Batches[month];long expected=batch.OpeningBalances[holder].Silver;
                foreach(string id in batch.SettledFlows){var p=state.FlowPools[id];if(p.Destination==holder&&!Escrow(p.Kind))expected+=p.Silver;}
                foreach(string id in batch.PostedFlows){var p=state.FlowPools[id];if(p.Kind!="payment"&&(Escrow(p.Kind)?p.Destination:p.Origin)==holder)expected-=p.Silver;}
                foreach(var p in batch.Provisions){if(p.Region==holder)expected+=p.Silver;if(p.Treasury==holder)expected-=p.Silver;}
                long actual=month==state.Month?state.Accounts[holder].Silver:state.Batches[month+1].OpeningBalances[holder].Silver;
                Same(actual,expected,"real loan cash must reconcile this original holder "+holder+" M"+month);
            }
            bool witness=false,linkedActualLoan=false;int realCollections=0,matchedJudgments=0;
            foreach(var pool in s.FlowPools.Values.Where(p=>p.Kind=="court_collection"&&p.Status=="settled"&&p.Silver>0&&p.Origin!=p.Destination))
            {
                realCollections++;string key="case/"+pool.Basis;
                if(!s.Domains["public"].Rows.TryGetValue(key,out var c)||!t.Domains["public"].Rows.TryGetValue(key,out var other))continue;
                if(c.N("executed")<=0||other.N("decided_month")<=0||other.N("executed")!=0)continue;
                if(t.FlowPools.Values.Any(p=>p.Kind=="court_collection"&&p.Basis==pool.Basis&&p.Silver>0))continue;
                matchedJudgments++;
                var laterNormal=SemanticFlows(s,p=>(p.Kind=="loan"||p.Kind=="fiber_trade")&&p.StartMonth>pool.SettledMonth&&(p.Origin==pool.Destination||p.Destination==pool.Destination));
                var laterDisabled=SemanticFlows(t,p=>(p.Kind=="loan"||p.Kind=="fiber_trade")&&p.StartMonth>pool.SettledMonth&&(p.Origin==pool.Destination||p.Destination==pool.Destination));
                if(Different(laterNormal,laterDisabled))witness=true;
                foreach(var loan in s.FlowPools.Values.Where(p=>p.Kind=="loan"&&p.Status=="settled"&&p.Silver>0&&p.StartMonth>pool.SettledMonth&&p.Origin==pool.Destination&&p.Destination==pool.Origin))
                {
                    if(!s.Credits.TryGetValue(loan.Basis,out var credit)||!s.SignalPools.TryGetValue(credit.Request,out var request))continue;
                    if(t.FlowPools.Values.Any(p=>p.Kind=="loan"&&p.Origin==loan.Origin&&p.Destination==loan.Destination&&p.StartMonth==loan.StartMonth&&p.Silver>0))continue;
                    Check(request.Topic=="credit_request"&&request.Status=="received"&&request.Source=="region:"+pool.Origin&&request.Recipient=="region:"+pool.Destination&&request.ReceivedMonth<loan.StartMonth,"new actual lender decides only after this same borrower's request arrives");
                    var receipts=s.SignalPools.Values.Where(o=>o.Topic=="court_collection_settled"&&o.Status=="received"&&o.Recipient=="region:"+pool.Destination&&o.Values.Refs.Contains(pool.Id)&&o.ReceivedMonth<request.SourceMonth).ToList();
                    var terms=request.Values.Refs.Where(s.SignalPools.ContainsKey).Select(id=>s.SignalPools[id]).Where(o=>o.Topic=="credit_terms"&&o.Status=="received"&&o.Source=="region:"+pool.Destination&&o.Recipient=="region:"+pool.Origin&&o.Values.N("limit")>0&&o.ReceivedMonth<request.SourceMonth&&receipts.Any(r=>r.ReceivedMonth<o.SourceMonth)).ToList();
                    if(receipts.Count==0||terms.Count==0)continue;
                    Check(!t.SignalPools.ContainsKey(request.Id),"same decided-but-unexecuted negative has no substituted application");
                    Check(s.Credits[pool.Basis].Repaid==s.Credits[pool.Basis].Principal&&t.Credits[pool.Basis].Repaid<t.Credits[pool.Basis].Principal,"the same original debt is actually cleared only in the executed branch");
                    Check(s.Batches[loan.StartMonth].PostedFlows.Contains(loan.Id)&&s.Batches[loan.SettledMonth].SettledFlows.Contains(loan.Id),"new financing is actually debited and handed over, not just approved");
                    Same(credit.Principal,loan.Silver,"real new received loan creates exactly the actual principal");Same(credit.OpenedMonth,loan.SettledMonth,"new principal starts only on actual receipt");
                    CashAt(s,loan.StartMonth,loan.Origin);CashAt(s,loan.SettledMonth,loan.Destination);
                    CashAt(t,loan.StartMonth,loan.Origin);CashAt(t,loan.SettledMonth,loan.Destination);
                    Console.WriteLine("Judicial same-case refinance: "+pool.Basis+" received M"+pool.SettledMonth+" -> request received M"+request.ReceivedMonth+" -> actual loan M"+loan.StartMonth+"/"+loan.SettledMonth+" silver="+loan.Silver);
                    linkedActualLoan=true;
                }
            }
            Check(witness&&linkedActualLoan,"a decided claim needs actual cross-region collection, its same recipient's changed later financing, and a prior received repayment/terms/request chain ending in real new principal; collections="+realCollections+", matched="+matchedJudgments);
        }

        private static void InheritanceNeedsPositiveAreaAndRealTwoSidedTitleChange()
        {
            var options=Options();
            var syntheticSuccession=new Record();
            syntheticSuccession.Numbers[LandTenure.SyntheticRegionalDeathInheritance]=1;
            options.Parameters["land"]=syntheticSuccession;
            var withExecutionOff=Off("justice","execution_enabled");
            withExecutionOff.Parameters["land"]=syntheticSuccession;
            var original=Game.Open(options).State;
            var normal=Game.Open(options);var disabled=Game.Open(withExecutionOff);
            normal.AdvanceTo(1080);disabled.AdvanceTo(1080);
            var s=normal.State;var t=disabled.State;bool positive=false;
            foreach(var pair in Facts(s,"inheritance_executed"))
            {
                var f=pair.Item2;if(f.S("result")!="applied"||f.N("area")<=0)continue;
                string parcel="parcel/"+f.S("parcel_id");
                if(!original.Domains["land"].Rows.TryGetValue(parcel,out var prior)||!s.Domains["land"].Rows.TryGetValue(parcel,out var after)||!t.Domains["land"].Rows.TryGetValue(parcel,out var control))continue;
                Check(after.N("land_units")==prior.N("land_units")&&after.N("land_units")==control.N("land_units"),"transfer cannot mint or move parcel area");
                Check(f.N("area")==prior.N("land_units"),"warrant concerns exactly this original holding");
                if(after.S("title_owner")==prior.S("title_owner")||control.S("title_owner")!=prior.S("title_owner"))continue;
                Check(after.N("right_version")>prior.N("right_version"),"real title version advances");
                var rents=s.RentClaims.Values.Where(r=>r.Payee==after.S("title_owner")&&r.Paid>0).ToList();
                if(rents.Count==0)continue;
                Check(s.FlowPools.Values.Any(p=>p.Kind=="rent"&&p.Status=="settled"&&p.Silver>0&&p.Destination==after.S("title_owner")),"new title holder actually receives later paid rent");
                Check(!t.RentClaims.Values.Any(r=>r.Payee==after.S("title_owner")&&r.Paid>0),"unexecuted judgment cannot pay the proposed successor");
                positive=true;
            }
            Check(positive,"at least one original holding in the explicit synthetic succession fixture must really transfer positive area and later rent, with the same adjudicated-but-unexecuted negative case");
        }

        private static void LoanBookLossesDoNotCreateOrDestroyCash()
        {
            var world=Game.Open(Options());var total=PhysicalIdentity(world.State);world.AdvanceTo(1080);var s=world.State;Conserved(s,total,"credit losses and recoveries");
            var rows=s.Domains["economy"].Rows.Where(p=>p.Key.StartsWith("credit/account/",StringComparison.Ordinal)).Select(p=>p.Value).ToList();
            Check(rows.Any(r=>r.N("written_off_total")>0),"ordinary lending must expose a real recognized arrears loss");
            foreach(var r in rows)
            {
                Same(r.N("written_off_total"),r.N("written_off_balance")+r.N("recovered_after_writeoff"),"loss provision and later recovery are separate from physical money");
                Same(r.N("carrying_value"),r.N("principal")-r.N("repaid")-r.N("written_off_balance"),"lender's confirmed carrying amount");
            }
        }

        private static void SameVersionArchivePreservesRealAssetsAndOutstandingObligations()
        {
            var whole=Game.Open(Options(7));whole.AdvanceTo(1110);var partial=Game.Open(Options(7));bool pending=false;
            foreach(int day in new[]{419,721,1079,1110})
            {
                partial.AdvanceTo(day);var before=partial.State;
                pending|=before.FlowPools.Values.Any(p=>p.Status=="in_transit"&&(p.Fiber>0||p.Kind=="loan"||p.Kind=="repayment"||p.Kind=="rent"));
                var saved=partial.Save();partial=Game.Restore(saved);var after=partial.State;
                foreach(var holder in before.Accounts.Keys)Check(Assets(before.Accounts[holder]).SequenceEqual(Assets(after.Accounts[holder])),"actual holder resources survive reload");
                Check(before.Credits.Keys.SequenceEqual(after.Credits.Keys)&&before.RentClaims.Keys.SequenceEqual(after.RentClaims.Keys),"unsettled obligations are not erased");
                var hash=partial.StateHash();partial.AdvanceTo(day);Check(partial.StateHash()==hash,"same deadline cannot duplicate a payment");
            }
            Check(pending,"archive path must actually contain industrial/contract custody");
            foreach(var holder in whole.State.Accounts.Keys)Check(Assets(whole.State.Accounts[holder]).SequenceEqual(Assets(partial.State.Accounts[holder])),"cross-year restored actual resources match whole run");
            Check(partial.StateHash()==whole.StateHash(),"same-version full obligations and known state replay exactly");
        }

        private static void OpeningEvidenceIsScopedResearchRatherThanActorKnowledge()
        {
            var options=Options();options.StartYear=1644;
            var opening=Geography.Create(options);
            Check(opening.Evidence.Count>0&&!string.IsNullOrEmpty(opening.Metadata.S("opening_evidence_version")),"official opening must bind its versioned source directory");
            var rows=OpeningEvidence.Query(opening,"nanjing",1627,"tenure");
            Check(rows.Any(r=>r.S("kind")=="binding"),"source query actually covers the declared tenancy binding");
            foreach(var r in rows)
            {
                Same(r.N("query_year"),1627,"requested research year");
                if(r.S("kind")=="binding")
                {
                    Same(r.N("selected_opening_year"),1644,"selected opening is not the requested year's actual political state");
                    Check(r.S("query_audience")=="developer_research_not_actor_knowledge","source binding has a research audience");
                }
                foreach(var unknown in r.Text.Where(p=>p.Key.EndsWith("_status",StringComparison.Ordinal)&&p.Value=="unknown"))
                    Check(!r.Numbers.ContainsKey(unknown.Key.Substring(0,unknown.Key.Length-7)),"unknown historical quantities cannot be fabricated as zero");
            }
            rows[0].Numbers["query_year"]=-1;rows[0].Refs.Clear();
            Same(OpeningEvidence.Query(opening,"nanjing",1627,"tenure")[0].N("query_year"),1627,"query results are detached");
            Rejected(()=>OpeningEvidence.Query(opening,"not-a-region",1640),"unknown research region");
            Rejected(()=>OpeningEvidence.Query(opening,"nanjing",1645),"outside verified year window");
            var world=Game.Open(options);world.AdvanceTo(180);
            Check(!world.State.Known.Values.Any(o=>o.Values.S("query_audience")=="developer_research_not_actor_knowledge"
                ||o.Values.Text.ContainsKey("selected_opening_controller")),"actors cannot acquire the developer's historical directory by clock advance");
        }

        private static void PriorFormalVersionIsNotSilentlyReinterpreted()
        {
            // Generated by the real #10 baseline 9438479 official CLI, seed 0,
            // 1640, --no-history, day 0. No invented state or renamed schema.
            const string prior="MINGMO1.AQAAAA1taW5nbW8uY29yZS8xAAAAAAAAAABoBgAACHN0YW5kYXJkAAEAAAAAAAAAAAAAQGQxMzNkMTQ1OTczOTY0YjU0MDJhNGM2MGVhNDNjZThkMjY5YTc5MGVhZDEzOGM1ODU1ZjZkM2IyZmYyNzlkZDIAAAAAAAAAAEBlODUxOGJlOTQyYTkxYzQ3ZjY3OWUyNzIzM2JkMjUxYTU0ZjU5MjBiNjgxOTNlNWRiMzVjMzA3ODdkMDkwNDdi.d7223e2a25db6e9c87dbbba36532461bd9abbd9d7b2b48917b23cac1d712f576";
            Rejected(()=>Game.Restore(prior),"previous formal rules identity is a version boundary, not a migration path");
        }
    }
}
