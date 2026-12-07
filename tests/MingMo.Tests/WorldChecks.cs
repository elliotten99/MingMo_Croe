using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    // Integration acceptance uses the official content and actual C# World.
    // Expected custody/balances below are calculated independently from the
    // public accounts and aggregate pools, never by replaying another engine.
    public static class WorldChecks
    {
        private static void Check(bool condition, string message)
        { if (!condition) throw new InvalidOperationException("WorldChecks: " + message); }

        private static void Same(long actual, long expected, string message)
        { Check(actual == expected, message + ": actual=" + actual + ", expected=" + expected); }

        private static WorldOptions Normal(long seed=0)
        { return new WorldOptions { Seed=seed, StartYear=1640, Shock=false, HistoryEnabled=false }; }

        private static long[] Totals(WorldState state)
        {
            var result = new long[3];
            checked
            {
                foreach (var account in state.Accounts.Values)
                {
                    result[0] += account.Grain - account.Produced + account.Consumed;
                    result[1] += account.Silver;
                    result[2] += account.People - account.Births + account.Deaths;
                }
                foreach (var pool in state.FlowPools.Values.Where(p=>p.Status=="in_transit"))
                { result[0] += pool.Grain; result[1] += pool.Silver; result[2] += pool.People; }
            }
            return result;
        }

        private static void SameTotals(WorldState state, long[] opening, string context)
        {
            foreach(var account in state.Accounts.Values)
                Check(account.Grain>=0 && account.Silver>=0 && account.People>=0,"holders cannot borrow unowned physical assets");
            var actual=Totals(state);
            for (int i=0; i<3; i++) Same(actual[i],opening[i],context+" asset "+i);
            var moving=state.FlowPools.Values.Where(p=>p.Status=="in_transit").Sum(p=>p.People);
            Same(state.Accounts.Values.Sum(a=>a.MigrationOut-a.MigrationIn),moving,
                 context+" migration counts are subsets of resident population, not extra people");
        }

        private static IEnumerable<Tuple<Batch,Fact>> Facts(WorldState state,string topic)
        {
            foreach(var batch in state.Batches.Values)
                foreach(var domain in batch.Facts.Values)
                    foreach(var fact in domain)
                        if(fact.Topic==topic) yield return Tuple.Create(batch,fact);
        }

        private static void Reject(Action operation,string context)
        {
            try { operation(); }
            catch(ArgumentException) { return; }
            catch(InvalidOperationException) { return; }
            catch(FormatException) { return; }
            catch(NotSupportedException) { return; }
            catch(System.IO.InvalidDataException) { return; }
            throw new InvalidOperationException("WorldChecks: expected rejection: "+context);
        }

        public static void Run()
        {
            var failures=new List<Exception>();
            var checks=new Action[]{OfficialMacroWorldRunsWithoutDetails,
                EveryHolderFollowsTheFrozenBatchAndActualPoolHandover,
                CompletedSupportChangesAnotherOfficeAndItsNextActualTaxFlow,
                UnfundedPoliticsCannotChangeCollectorOrController,
                OnePhysicalWaterExposureChangesOtherRegions,
                OneActuallyPendingPaymentStatisticChangesTheNextActualMarketChoice,
                ReadingDetachedStateAndKnowledgeDoesNotIntervene,
                InTransitAndCrossYearSavesResumeTheSameWorld,
                OrdinarySeedsAffectActualRegionsNotOnlyTheSaveHeader,
                AnOngoingWorldIsNotOverwrittenByThe1644Opening,
                UnsupportedDetailsAndArchivesAreRejected};
            var filter=System.Environment.GetEnvironmentVariable("MINGMO_WORLD_CHECK_FILTER");
            var selected=string.IsNullOrWhiteSpace(filter)?checks:checks.Where(c=>filter.Split(',').Any(f=>c.Method.Name.IndexOf(f,StringComparison.Ordinal)>=0)).ToArray();
            Check(selected.Length>0,"test filter selected no checks");
            Console.WriteLine("WorldChecks selected "+selected.Length+"/"+checks.Length);
            foreach(var check in selected)
            {
                try { check();Console.WriteLine("PASS world/"+check.Method.Name); }
                catch(Exception error)
                { failures.Add(new InvalidOperationException(check.Method.Name,error));Console.WriteLine("FAIL world/"+check.Method.Name+": "+error.Message); }
            }
            if(failures.Count>0) throw new AggregateException("Independent World checks failed",failures);
        }

        private static void OfficialMacroWorldRunsWithoutDetails()
        {
            foreach(long seed in new long[]{0,1,29})
            {
                var options=Normal(seed);
                Check(!options.Details,"macro default must not enable unimplemented details");
                var opening=Geography.Create(options);
                var world=Game.Open(options);
                var total=Totals(world.State);
                Check(opening.Regions.Count>7,"official world must extend beyond the old seven-node fixture");
                Check(opening.Polities.Count>=3,"independent public treasuries must coexist");
                foreach(int day in new int[]{10,20,29})
                {
                    world.AdvanceTo(day);
                    Same(world.State.Month,0,"no invented monthly settlement before cutoff");
                    Same(world.State.Batches.Count,0,"no early global batch");
                    SameTotals(world.State,total,"pre-cutoff");
                }
                for(int month=1;month<=24;month++)
                {
                    world.AdvanceTo(month*30);
                    var state=world.State;
                    Same(state.Day,month*30,"single world day");
                    Same(state.Month,month,"one global month");
                    SameTotals(state,total,"seed "+seed+" month "+month);
                    var waterState=state.Domains["environment"];
                    var heldWater=waterState.Rows.Where(p=>p.Key.StartsWith("basin/",StringComparison.Ordinal)).Sum(p=>p.Value.N("water"))
                                 +waterState.Rows.Where(p=>p.Key.StartsWith("region/",StringComparison.Ordinal)).Sum(p=>p.Value.N("soil_water")+p.Value.N("frozen_water"))
                                 +waterState.Rows.Where(p=>p.Key.StartsWith("flow/",StringComparison.Ordinal)).Sum(p=>p.Value.N("amount"));
                    var water=waterState.Rows["water_totals"];
                    Same(water.N("initial_water")+water.N("recharge"),heldWater+water.N("evaporation")+water.N("pressure_loss")+water.N("crop_use")+water.N("processing_use")+water.N("spill"),"actual basin, soil and travelling water");
                    var batch=state.Batches[month];
                    Check(batch.Regions.Keys.SequenceEqual(opening.Regions.Keys),"one frozen cutoff covers every official region once");
                    foreach(var observation in state.Known.Values)
                    {
                        Check(observation.ReceivedMonth<=month,"future knowledge cannot be visible");
                        Check(observation.SourceMonth<=observation.ReceivedMonth,"observation predates receipt");
                        if(observation.SourceMonth>0)
                            Check(observation.ReceivedMonth>observation.SourceMonth,"runtime remote statistics require real lag");
                    }
                    foreach(var pool in state.FlowPools.Values)
                    {
                        Check(pool.DueMonth>pool.StartMonth,"no same-batch teleportation");
                        Check(pool.Grain>=0 && pool.Silver>=0 && pool.People>=0,"physical pools are nonnegative");
                    }
                }
                Check(world.State.Accounts.Values.Count(a=>a.Produced>0 && a.Consumed>0)>=3,"many regions must actually produce and consume");
                Check(world.State.FlowPools.Values.Any(p=>p.Kind=="trade" && p.Status=="settled"),"autonomous trade must complete");
                Check(world.State.FlowPools.Values.Any(p=>p.Kind=="tax" && p.Status=="settled"),"real public revenue must reach a treasury");
            }
        }

        private static void EveryHolderFollowsTheFrozenBatchAndActualPoolHandover()
        {
            var world=Game.Open(Normal(7));
            string previous="opening";
            for(int month=1;month<=24;month++)
            {
                var before=world.State;
                var expected=before.Accounts.ToDictionary(pair=>pair.Key,pair=>new long[]{pair.Value.Grain,pair.Value.Silver,pair.Value.People});
                world.AdvanceTo(month*30);
                var state=world.State;
                var batch=state.Batches[month];
                Same(batch.CutoffExclusive,month*30,"exclusive global input cutoff");
                Check(batch.PreviousBatch==previous,"batch chain has a single predecessor");
                Check(batch.InputHash.Length==64,"frozen input fingerprint");
                Check(batch.OpeningBalances.Keys.SequenceEqual(before.Accounts.Keys),"global opening covers every holder");
                foreach(var row in batch.OpeningBalances)
                {
                    Same(row.Value.Grain,before.Accounts[row.Key].Grain,"opening grain excludes current-cutoff receipts");
                    Same(row.Value.Silver,before.Accounts[row.Key].Silver,"opening silver excludes current-cutoff receipts");
                    Same(row.Value.People,before.Accounts[row.Key].People,"opening people excludes current-cutoff arrivals");
                }
                foreach(var row in batch.Regions)
                {
                    expected[row.Key][0]+=row.Value.Produced-row.Value.Consumed;
                    expected[row.Key][2]+=row.Value.Births-row.Value.Deaths;
                }
                foreach(var p in batch.Industry)expected[p.Key][0]+=p.Value.FoodDelivered;
                foreach(var p in batch.Provisions)
                {expected[p.Region][0]-=p.Grain;expected[p.Region][1]+=p.Silver;expected[p.Treasury][1]-=p.Silver;}
                foreach(var id in batch.SettledFlows)
                {
                    var flow=state.FlowPools[id];
                    Check(flow.BatchId!=batch.Id,"a batch cannot read its own new outbound flow as a receipt");
                    Same(flow.SettledMonth,month,"receipt settles in this period");
                    expected[flow.Destination][0]+=flow.Grain;
                    expected[flow.Destination][2]+=flow.People;
                    if(flow.Kind!="trade" && flow.Kind!="fiber_trade") expected[flow.Destination][1]+=flow.Silver;
                }
                foreach(var id in batch.PostedFlows)
                {
                    var flow=state.FlowPools[id];
                    if(flow.Kind=="payment") continue; // Existing escrow moves to a return pool; no second buyer debit.
                    expected[flow.Origin][0]-=flow.Grain;
                    expected[flow.Origin][2]-=flow.People;
                    expected[flow.Kind=="trade" || flow.Kind=="fiber_trade"?flow.Destination:flow.Origin][1]-=flow.Silver;
                }
                foreach(var row in expected)
                {
                    Same(state.Accounts[row.Key].Grain,row.Value[0],"actual grain holder "+row.Key+" month "+month);
                    Same(state.Accounts[row.Key].Silver,row.Value[1],"actual silver holder "+row.Key+" month "+month);
                    Same(state.Accounts[row.Key].People,row.Value[2],"actual people holder "+row.Key+" month "+month);
                }
                previous=batch.Id;
            }
        }

        private static void CompletedSupportChangesAnotherOfficeAndItsNextActualTaxFlow()
        {
            var world=Game.Open(Normal());
            world.AdvanceTo(720);
            var state=world.State;
            var changes=Facts(state,"aggregate_collector_changed").ToList();
            var completed=Facts(state,"aggregate_administration_changed").ToList();
            var chains=(from first in changes from later in completed
                        where first.Item2.Subject==later.Item2.Subject && first.Item2.Basis==later.Item2.Basis
                        select Tuple.Create(first,later)).ToList();
            Check(chains.Count>0,"normal unpressured autonomy needs a completed cross-office change, not aggregate fluctuation");
            bool witnessed=false;
            foreach(var chain in chains.OrderBy(c=>c.Item2.Item1.Month))
            {
                var choice=chain.Item1.Item2;
                var completedFact=chain.Item2.Item2;
                var polity=choice.S("polity");
                if(choice.S("former")==polity) continue;
                var support=choice.Refs.Where(state.FlowPools.ContainsKey).Select(id=>state.FlowPools[id])
                                  .Where(p=>p.Kind=="relief" && p.Status=="settled" && p.Origin=="treasury:"+polity && p.Destination==choice.Subject).ToList();
                var taxes=completedFact.Refs.Where(state.FlowPools.ContainsKey).Select(id=>state.FlowPools[id])
                                  .Where(p=>p.Kind=="tax" && p.Status=="settled" && p.Origin==choice.Subject && p.Destination=="treasury:"+polity).ToList();
                if(support.Sum(p=>p.Silver)<=0 || !taxes.Any(t=>t.Silver>0 && t.StartMonth>=choice.N("effective_month"))
                   || chain.Item2.Item1.Month<=chain.Item1.Item1.Month) continue;
                var displaced=Facts(state,"aggregate_cabinet_plan").Where(x=>x.Item2.Subject==choice.S("former")
                    && x.Item1.Month>=chain.Item1.Item1.Month && x.Item2.S("displaced/"+choice.Subject)=="local_changed_collector"
                    && x.Item2.S("stance")=="change_partners");
                foreach(var plan in displaced)
                    foreach(var grant in plan.Item2.Numbers.Where(n=>n.Key.StartsWith("grant/",StringComparison.Ordinal)
                                                          && n.Key!="grant/"+choice.Subject && n.Value>0))
                    {
                        string replacement=grant.Key.Substring(6);
                        if(state.FlowPools.Values.Any(p=>p.Kind=="relief" && p.Status=="settled" && p.Silver>0
                            && p.Origin=="treasury:"+choice.S("former") && p.Destination==replacement
                            && p.StartMonth>=plan.Item1.Month && p.StartMonth<=plan.Item1.Month+1))
                            witnessed=true;
                    }
            }
            Check(witnessed,"no single district/former partner/replacement chain completes real support, changed tax authority, new received tax and a genuinely paid replacement allocation");
        }

        private static void UnfundedPoliticsCannotChangeCollectorOrController()
        {
            // Relief and strategically purchased service are independent real
            // sources of local support. A no-funding control must close both.
            void Advance(World w,string branch) {
                for(int month=1;month<=24;month++)try {w.AdvanceTo(month*30);}
                    catch(Exception e){throw new InvalidOperationException(branch+" failed advancing to M"+month+" from D"+w.State.Day,e);}
            }
            var options=Normal();options.Relief=false;
            options.Parameters["strategic"]=new Record();options.Parameters["strategic"].Numbers["provision_enabled"]=0;
            var world=Game.Open(options);var original=world.State.Jurisdictions;var total=Totals(world.State);
            Advance(world,"both political funding channels closed");var state=world.State;
            Check(state.Known.Values.Any(o=>o.Topic=="regional_return"),"counterfactual still receives actual regional statistics");
            Check(!state.FlowPools.Values.Any(p=>p.Kind=="relief"&&p.Silver>0),"relief cut prevents real relief debit");
            Same(state.Batches.Values.Sum(b=>b.Provisions.Count),0,"strategic cut also stops real military salary and grain purchases");
            foreach(var row in state.Jurisdictions) {
                Check(row.Value.Collector==original[row.Key].Collector,"no political funds: no changed tax collector");
                Check(row.Value.Controller==original[row.Key].Controller,"no political funds: no claimed actual administration");
            }
            SameTotals(state,total,"both political funding channels closed");

            var independent=Normal();independent.Relief=false;var funded=Game.Open(independent);var initial=Totals(funded.State);
            Advance(funded,"no relief but genuinely paid strategic service");var positive=funded.State;
            Check(!positive.FlowPools.Values.Any(p=>p.Kind=="relief"&&p.Silver>0),"strategic positive counterpart still has no relief");
            Check(positive.Batches.Values.SelectMany(b=>b.Provisions).Any(p=>p.Grain>0&&p.Silver>0),"the other legitimate channel uses actual grain and salary");
            bool witnessed=false;
            foreach(var change in Facts(positive,"aggregate_contested_control")) {
                var f=change.Item2;
                var backing=f.Refs.Where(positive.SignalPools.ContainsKey).Select(id=>positive.SignalPools[id]).Where(o=>o.Topic=="muster_ready"&&o.Recipient=="region:"+f.Subject&&o.Values.S("polity")==f.S("polity")&&o.ReceivedMonth<change.Item1.Month).ToList();
                var serviceIds=new HashSet<string>(backing.Select(o=>o.Values.S("service_id")),StringComparer.Ordinal);
                var work=f.Refs.Where(positive.SignalPools.ContainsKey).Select(id=>positive.SignalPools[id]).Where(o=>o.Topic=="service_performed"&&o.Recipient=="region:"+f.Subject&&serviceIds.Contains(o.Values.S("service_id"))&&o.ReceivedMonth<change.Item1.Month&&o.Values.N("units")>0);
                if(backing.Any(o=>o.Values.Refs.Any(id=>positive.Batches.Values.SelectMany(b=>b.Provisions).Any(p=>p.Id==id&&p.Grain>0&&p.Silver>0)))&&work.Any(o=>positive.ServiceAccounts[o.Values.S("service_id")].ArrivedMonth>0))witnessed=true;
            }
            Check(witnessed,"closing relief alone leaves a genuinely funded and locally known strategic route to changed control");
            SameTotals(positive,initial,"legitimate independently funded strategic channel");
        }

        private static Dictionary<string,long[]> SettledFlows(WorldState state)
        {
            var result=new Dictionary<string,long[]>(StringComparer.Ordinal);
            foreach(var pool in state.FlowPools.Values.Where(p=>p.Status=="settled"))
            {
                // IDs include the batch fingerprint and cannot be compared
                // across counterfactual openings as if they were semantic keys.
                string key=pool.Kind+"|"+pool.Origin+"|"+pool.Destination+"|"+pool.StartMonth;
                if(!result.TryGetValue(key,out var assets))result.Add(key,assets=new long[3]);
                assets[0]+=pool.Grain;assets[1]+=pool.Silver;assets[2]+=pool.People;
            }
            return result;
        }

        private static void OnePhysicalWaterExposureChangesOtherRegions()
        {
            var baselineOptions=new WorldOptions { Seed=0, StartYear=1640, Profile="jianghuai_shallow_storage", Shock=true };
            baselineOptions.Parameters["history_input/jianghuai.drought.v1"]=new Record();
            baselineOptions.Parameters["history_input/jianghuai.drought.v1"].Numbers["enabled"]=0;
            var exposureOptions=new WorldOptions { Seed=0, StartYear=1640, Profile="jianghuai_shallow_storage", Shock=true };
            var bufferOff=new WorldOptions { Seed=0,StartYear=1640,Profile="jianghuai_limited_water",Shock=true };
            bufferOff.Parameters["history_input/jianghuai.drought.v1"]=new Record();bufferOff.Parameters["history_input/jianghuai.drought.v1"].Numbers["enabled"]=0;
            var bufferOn=new WorldOptions { Seed=0,StartYear=1640,Profile="jianghuai_limited_water",Shock=true };
            var protectedControl=Game.Open(bufferOff);var protectedPressure=Game.Open(bufferOn);protectedControl.AdvanceTo(390);protectedPressure.AdvanceTo(390);
            Same(protectedPressure.State.Accounts["jianghuai"].Produced,protectedControl.State.Accounts["jianghuai"].Produced,"release-only limit retains real soil/storage production buffering");
            Check((protectedPressure.State.Domains["environment"].Rows["water_totals"].N("pressure_loss")>protectedControl.State.Domains["environment"].Rows["water_totals"].N("pressure_loss")||protectedPressure.State.Domains["environment"].Rows["water_totals"].N("recharge")<protectedControl.State.Domains["environment"].Rows["water_totals"].N("recharge")),"buffering is not absence of a real physical exposure");
            var baseline=Game.Open(baselineOptions); var exposed=Game.Open(exposureOptions);
            var a=Totals(baseline.State); var b=Totals(exposed.State);
            bool remoteBalance=false,actualHarvestLoss=false;
            var affected=new HashSet<string>(StringComparer.Ordinal);
            for(int month=1;month<=48;month++)
            {
                baseline.AdvanceTo(month*30); exposed.AdvanceTo(month*30);
                var normalState=baseline.State; var exposedState=exposed.State;
                SameTotals(normalState,a,"normal water"); SameTotals(exposedState,b,"exposed water");
                actualHarvestLoss|=exposedState.Accounts["jianghuai"].Produced<normalState.Accounts["jianghuai"].Produced;
                remoteBalance |= normalState.Accounts.Any(p=>p.Key!="jianghuai" &&
                    (p.Value.Grain!=exposedState.Accounts[p.Key].Grain || p.Value.Silver!=exposedState.Accounts[p.Key].Silver
                     || p.Value.People!=exposedState.Accounts[p.Key].People));
                var normalFlows=SettledFlows(normalState); var pressureFlows=SettledFlows(exposedState);
                foreach(var key in normalFlows.Keys.Union(pressureFlows.Keys))
                {
                    var x=normalFlows.TryGetValue(key,out var x1)?x1:new long[3];
                    var y=pressureFlows.TryGetValue(key,out var y1)?y1:new long[3];
                    if(x.SequenceEqual(y))continue;
                    var parts=key.Split('|');
                    if(parts[1]!="jianghuai")affected.Add(parts[1]);
                    if(parts[2]!="jianghuai")affected.Add(parts[2]);
                }
                if(month==13)
                {
                    Check(exposedState.Accounts["jianghuai"].Produced<normalState.Accounts["jianghuai"].Produced,"finite water loss has already reduced real harvest by the first comparison window");
                    Console.WriteLine("World water: release-only soil/storage buffering is retained; separate shallow storage produces a real harvest loss");
                }
            }
            Func<WorldState,string> otherInputs=s=>string.Join(";",s.Modifiers.Where(m=>m.Source!="chen2024.jianghuai_drought").OrderBy(m=>m.Key,StringComparer.Ordinal).Select(m=>m.Key+"|"+m.Target+"|"+m.Channel+"|"+m.Value+"|"+m.StartMonth+"|"+m.EndMonth));
            Check(otherInputs(exposed.State)==otherInputs(baseline.State),"single Jianghuai source control must retain the same other historical inputs");
            Check(!baseline.State.Modifiers.Any(m=>m.Source=="chen2024.jianghuai_drought")&&exposed.State.Modifiers.Any(m=>m.Source=="chen2024.jianghuai_drought"),"only the selected drought source is actually enabled/disabled");
            Check(actualHarvestLoss,"finite actual water shortage must reduce an actual harvest, while later recovery may close or reverse the cumulative gap");
            Check(affected.Count>=2,"source exposure changes real settled trade/fiscal/population flows for several other holders; observed "+string.Join(",",affected));
            Check(remoteBalance,"physical exposure must reach another actual grain/silver/people balance at some cutoff, not only the final source harvest");
        }

        private static void OneActuallyPendingPaymentStatisticChangesTheNextActualMarketChoice()
        {
            const string seller="sichuan",buyer="xian";
            var normal=Game.Open(Normal());normal.AdvanceTo(240);
            var state=normal.State;
            var samples=state.SignalPools.Values.Where(o=>o.Status=="pending" && o.Topic=="trade_paid"
                && o.Recipient=="region:"+seller && o.Values.S("destination")==buyer).ToList();
            Check(samples.Count>0,"the counterfactual needs an actual pending payment observation from a completed market relationship");
            var sample=samples.OrderBy(o=>o.Id,StringComparer.Ordinal).First();
            Same(sample.SourceMonth,8,"actual returned-payment source period of this frozen national witness");
            var paid=sample.Values.Refs.Where(state.FlowPools.ContainsKey).Select(id=>state.FlowPools[id])
                           .Where(p=>p.Kind=="payment" && p.Status=="settled").ToList();
            Check(paid.Count>0 && paid.Sum(p=>p.Silver)>0,"knowledge intervention follows real returned money");
            var interrupted=Game.Restore(normal.Save());
            var holdings=state.Accounts.ToDictionary(p=>p.Key,p=>new[]{p.Value.Grain,p.Value.Silver,p.Value.People});
            var beforeHash=interrupted.StateHash();
            var physical=Totals(interrupted.State);
            interrupted.WithholdStatistic(sample.Id,"hold-one-market-statistic");
            SameTotals(interrupted.State,physical,"holding information cannot undo physical payment");
            foreach(var p in holdings)Check(new[]{interrupted.State.Accounts[p.Key].Grain,interrupted.State.Accounts[p.Key].Silver,interrupted.State.Accounts[p.Key].People}.SequenceEqual(p.Value),"holding a report cannot move any existing real holder balance "+p.Key);
            Check(interrupted.StateHash()!=beforeHash,"recorded intervention is a genuine stored input");
            var recorded=interrupted.StateHash();
            interrupted.WithholdStatistic(sample.Id,"hold-one-market-statistic");
            Check(interrupted.StateHash()==recorded,"same intervention key is idempotent");
            Reject(()=>interrupted.WithholdStatistic("not-a-real-statistic","no-invented-observation"),"guessed statistic");
            Check(interrupted.StateHash()==recorded,"failed intervention is atomic");
            interrupted=Game.Restore(interrupted.Save());
            int receiveDay=sample.DueMonth*30;
            normal.AdvanceTo(receiveDay);interrupted.AdvanceTo(receiveDay);
            Check(normal.State.Known.Values.Any(o=>o.Id==sample.Id),"original statistic actually reaches its recipient");
            Check(!interrupted.State.Known.Values.Any(o=>o.Id==sample.Id),"withheld statistic is not substituted by global facts");
            var sameBatch=normal.State.Batches[sample.DueMonth];
            Check(sameBatch.InputHash==interrupted.State.Batches[sample.DueMonth].InputHash,"a statistic first arriving at cutoff cannot change this batch frozen input");
            Check(!sameBatch.Facts["economy"].Any(f=>f.Topic=="aggregate_market_choice" && f.Subject==buyer
                && f.S("partner")==seller && f.S("payment_batch")==sample.BatchId),"receipt at cutoff cannot rewrite the already frozen batch");
            // In the national economy the received M8 Sichuan/Xian payment
            // changes a later quote, then actual M12 procurement. The original
            // returned silver and same-cutoff exclusion remain independently checked.
            normal.AdvanceTo(360);interrupted.AdvanceTo(360);
            Check(Facts(normal.State,"aggregate_market_choice").Any(f=>f.Item2.Subject==buyer
                && f.Item2.S("partner")==seller && f.Item2.S("payment_batch")==sample.BatchId),"later actual partner choice uses the completed payment knowledge");
            Func<WorldState,string> purchases=s=>string.Join(";",s.FlowPools.Values.Where(p=>p.Kind=="trade"
                && p.Destination==buyer && p.StartMonth>sample.DueMonth)
                .GroupBy(p=>p.StartMonth+"|"+p.Origin).OrderBy(g=>g.Key,StringComparer.Ordinal)
                .Select(g=>g.Key+":"+g.Sum(p=>p.Grain)+":"+g.Sum(p=>p.Silver)));
            Check(purchases(normal.State)!=purchases(interrupted.State),"one removed knowledge mediator changes an actual later debited market transaction");
            foreach(var pool in paid)
            {
                Same(interrupted.State.FlowPools[pool.Id].Silver,pool.Silver,"original actual payment remains received");
                Check(interrupted.State.FlowPools[pool.Id].Status=="settled","information cut cannot unpay the seller");
            }
            Check(Game.Restore(interrupted.Save()).StateHash()==interrupted.StateHash(),"intervention and its causal consequences survive a real reload");
        }

        private static void ReadingDetachedStateAndKnowledgeDoesNotIntervene()
        {
            var observed=Game.Open(Normal(1)); var untouched=Game.Open(Normal(1));
            observed.AdvanceTo(120); untouched.AdvanceTo(120);
            var hash=observed.StateHash();
            var detached=observed.State;
            detached.Accounts["jianghuai"].Silver+=100000;
            detached.FlowPools.Clear(); detached.Known.Clear();
            var view=observed.View("polity:ming");
            Check(view.Count>0,"knowledge detachment test actually needs a received observation");
            view[0].Values.Numbers.Clear(); view.Clear();
            Check(observed.StateHash()==hash,"state and view are detached projections");
            observed.AdvanceTo(390); untouched.AdvanceTo(390);
            Check(observed.StateHash()==untouched.StateHash(),"observation does not settle an extra batch");
        }

        private static void InTransitAndCrossYearSavesResumeTheSameWorld()
        {
            var whole=Game.Open(Normal(2)); whole.AdvanceTo(750);
            var resumed=Game.Open(Normal(2)); var total=Totals(resumed.State); bool moving=false;
            foreach(int day in new int[]{29,30,31,61,359,360,361,390,721,750})
            {
                resumed.AdvanceTo(day);
                moving |= resumed.State.FlowPools.Values.Any(p=>p.Status=="in_transit");
                SameTotals(resumed.State,total,"saved physical custody");
                var save=resumed.Save(); var hash=resumed.StateHash();
                resumed=Game.Restore(save);
                Check(resumed.StateHash()==hash,"save/load preserves current facts and unfulfilled flows");
                resumed.AdvanceTo(day);
                Check(resumed.StateHash()==hash,"repeating a deadline cannot duplicate payment or population");
            }
            Check(moving,"the archive path really crosses physical in-transit custody");
            Check(resumed.StateHash()==whole.StateHash(),"cross-year segmentation and reload equal whole advancement");
        }

        private static void OrdinarySeedsAffectActualRegionsNotOnlyTheSaveHeader()
        {
            var projections=new HashSet<string>(StringComparer.Ordinal);
            foreach(long seed in new long[]{0,1,29})
            {
                var world=Game.Open(Normal(seed)); world.AdvanceTo(720);
                projections.Add(string.Join(";",world.State.Accounts.Select(p=>p.Key+":"+p.Value.People+":"+p.Value.Grain+":"+p.Value.Produced)));
            }
            Check(projections.Count>1,"ordinary seeds need reproducible actual regional differences");
        }

        private static void AnOngoingWorldIsNotOverwrittenByThe1644Opening()
        {
            var options=Normal(); options.HistoryEnabled=true; options.Relief=false;
            var ongoing=Game.Open(options);
            var oldController=ongoing.State.Jurisdictions["shuntian"].Controller;
            ongoing.AdvanceTo(1799); ongoing=Game.Restore(ongoing.Save()); ongoing.AdvanceTo(1800);
            Check(ongoing.State.Jurisdictions["shuntian"].Controller==oldController,"a date must not force historical political replacement");
            Same(ongoing.State.Batches[60].Year,1644,"ongoing calendar year");
            Same(ongoing.State.Batches[60].MonthOfYear,12,"ongoing calendar month");
            var fresh=Game.Open(new WorldOptions {Seed=0,StartYear=1644,Shock=false,Relief=false});
            Check(fresh.State.Jurisdictions["shuntian"].Controller!=oldController,"late 1644 new opening is a separate historical baseline");
            fresh.AdvanceTo(30); Same(fresh.State.Batches[1].MonthOfYear,12,"late opening begins in December");
        }

        private static void UnsupportedDetailsAndArchivesAreRejected()
        {
            Reject(()=>Game.Open(new WorldOptions { Details=true }),"unimplemented detail mode must not masquerade as connected");
            var world=Game.Open(Normal()); world.AdvanceTo(91);
            var save=world.Save(); var hash=world.StateHash();
            Reject(()=>Game.Restore(save.Substring(0,save.Length-1)),"truncated official archive");
            Reject(()=>Game.Restore("{\"schema\":4,\"day\":0}"),"legacy format requires explicit recognition, not silent conversion");
            Check(world.StateHash()==hash,"rejected restore does not change the current world");
        }
    }
}
