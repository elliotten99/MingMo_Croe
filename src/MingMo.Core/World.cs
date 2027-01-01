using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

namespace MingMo.Core
{
    public sealed partial class World
    {
        public const int FormatVersion=1;
        public const string EngineVersion="mingmo.core/1";
        private readonly Opening opening;
        private readonly WorldOptions options;
        private readonly SortedDictionary<string,DomainRule> rules=new SortedDictionary<string,DomainRule>(StringComparer.Ordinal);
        private readonly HashSet<string> blocked;
        private readonly string configHash;
        // Restore and phase receipts are build-specific. Business references
        // must remain stable across unrelated source changes. Retain the
        // four 1acc533f namespaces without accepting saves from that build.
        private readonly string behaviourKey;
        private const string LegacyReferenceNamespace =
            "9e0a036f4fe202e50ee8fb253b4b297ac421695cb4ef3f7e824324f38cc7b37e";
        private readonly Dictionary<string,string[]> corridorEdges=new Dictionary<string,string[]>(StringComparer.Ordinal);
        private readonly Dictionary<(string,string),int> administrativeTravel=new Dictionary<(string,string),int>();
        private WorldState state;

        public World(Opening opening, WorldOptions options, IEnumerable<DomainRule> rules)
        {
            if(opening==null || options==null || rules==null) throw new ArgumentNullException();
            if(options.Details) throw new NotSupportedException("A released detail allocation profile is required.");
            this.opening=WorldSave.Copy(opening); this.options=WorldSave.Copy(options);
            // Only the locked option selects this census. The three-group profile takes precedence.
            if(QualificationTransportEnabled)this.opening.Metadata.Numbers["qualification_transport_enabled"]=1;
            else this.opening.Metadata.Numbers.Remove("qualification_transport_enabled");
            if(opening.StartYear!=options.StartYear || opening.Seed!=options.Seed || opening.Profile!=options.Profile
               || opening.StartMonth<1 || opening.StartMonth>12 || opening.Regions.Count==0)
                throw new ArgumentException("Opening and selected configuration disagree");
            foreach(var rule in rules)
            {
                if(rule==null || string.IsNullOrEmpty(rule.Id) || string.IsNullOrEmpty(rule.Version) || rule.Plan==null || rule.Initial==null)
                    throw new ArgumentException("Each domain must name its version and callbacks");
                bool populationReceipts=rule.Id=="environment" &&
                    (rule.PublishesPopulationReceipts || rule.Plan==EnvironmentRules.Plan);
                this.rules.Add(rule.Id,new DomainRule(rule.Id,rule.Version,rule.Initial,rule.Plan) {
                    ImplementationId=rule.ImplementationId,PublishesPopulationReceipts=populationReceipts });

            }
            if(!new HashSet<string>(new[]{"environment","economy","polities","history","public"}).IsSubsetOf(this.rules.Keys) ||
                this.rules.Keys.Except(new[]{"environment","economy","polities","history","public","land","nonfarm"}).Any())
                throw new ArgumentException("The five registered aggregate authorities are required.");
            blocked=new HashSet<string>(options.BlockedRoutes,StringComparer.Ordinal);
            if(!blocked.IsSubsetOf(opening.Routes.Keys)) throw new ArgumentException("Unknown blocked directional route");
            this.options.BlockedRoutes=blocked.OrderBy(x=>x,StringComparer.Ordinal).ToList();
            var versions=new SortedDictionary<string,string>(StringComparer.Ordinal);
            var references=new SortedDictionary<string,string>(StringComparer.Ordinal);
            foreach(var pair in this.rules)
            {
                var rule=pair.Value;
                string release=rule.ImplementationId;
                if(string.IsNullOrEmpty(release))
                {
                    if(rule.Initial.Target!=null || rule.Plan.Target!=null)
                        throw new ArgumentException("Captured rule configurations require a stable explicit ImplementationId");
                    release=MethodIdentity(rule.Initial)+"/"+MethodIdentity(rule.Plan);
                }
                string VersionOf(string value) => rule.PublishesPopulationReceipts
                    ?WorldSave.Digest(rule.Version,value,"population-receipts")
                    :WorldSave.Digest(rule.Version,value);
                versions.Add(pair.Key,VersionOf(release));
                string reference=release==SourceIdentity.Sha256
                    ?(UsesWorldDay?"mingmo.world-day/5":LegacyReferenceNamespace):release;
                references.Add(pair.Key,VersionOf(reference));
            }
            foreach(var group in this.opening.Routes.GroupBy(e=>string.IsNullOrEmpty(e.Value.Corridor)?e.Key:e.Value.Corridor))
            {
                var keys=group.Select(e=>e.Key).ToArray();
                foreach(var key in keys)corridorEdges.Add(key,keys);
            }
            ReadCorridorWindows();
            // A checkpoint is a storage strategy. Keep the actual options in
            // the save header, but do not let this toggle reseed v3 receipts.
            var scenario=this.options;
            if(Game.IsEmploymentBaseline(scenario))
            {
                scenario=WorldSave.Copy(scenario);
                scenario.Parameters.Remove(DailyPhaseCheckpointOption);
            }
            configHash=WorldSave.Digest(EngineVersion,this.opening,scenario,versions);
            // Future research inputs belong to save identity, not to references made before exposure.
            if (scenario.Parameters.ContainsKey(Continuity.CompoundExperiment.Scenario))
            {
                Continuity.CompoundExperiment.Configure(this.opening,this.options);
                scenario=WorldSave.Copy(scenario);
                scenario.Parameters.Remove(Continuity.CompoundExperiment.Scenario);
            }
            if(this.options.Parameters.TryGetValue(WorkingHold,out workingHold))
            {
                heldClaim=CheckWorkingHold(workingHold,this.opening);
                scenario=WorldSave.Copy(scenario);
                scenario.Parameters.Remove(WorkingHold);
            }
            // Timed physical interruptions are part of saved configuration.
            // A future closure must not reseed any prior local decision.
            var hidden=scenario.Parameters.Keys.Where(k=>k==DistrictOption || k.StartsWith(Spatial.Atlas.Stop,StringComparison.Ordinal) ||
                k.StartsWith(ClosureAt,StringComparison.Ordinal)).ToArray();
            if(hidden.Length!=0)
            {
                scenario=WorldSave.Copy(scenario);
                foreach(var key in hidden)scenario.Parameters.Remove(key);
            }
            behaviourKey=WorldSave.Digest(EngineVersion,this.opening,scenario,references);
            state=new WorldState();
            foreach(var pair in opening.Regions)
            {
                var r=pair.Value;
                if(!opening.Polities.ContainsKey(r.Polity) || r.People<0 || r.Grain<0 || r.Silver<0 || r.Fiber<0 || r.BastFiber<0 || r.Yarn<0 || r.Cloth<0 || r.NeedPerMonth<0)
                    throw new ArgumentException("Invalid regional holder or opening balance");
                ValidateGoods(r.SectorStock);
                state.Accounts.Add(pair.Key,new Account{Id=pair.Key,Location=pair.Key,Polity=r.Polity,People=r.People,
                    SectorStock=Table(r.SectorStock),Grain=r.Grain,Silver=r.Silver,Fiber=r.Fiber,BastFiber=r.BastFiber,Yarn=r.Yarn,Cloth=r.Cloth,Need=r.NeedPerMonth,AbleWorkers=r.People});
                state.Jurisdictions.Add(pair.Key,new Jurisdiction{Region=pair.Key,LegalPolity=r.LegalPolity,
                    Controller=r.Controller,Collector=r.Controller,Basis="opening"});
            }
            if(this.options.Parameters.TryGetValue(DailyHouseholdFoodOption,out var food) &&
               (food==null || food.N("enabled")<0 || food.N("enabled")>1))
                throw new ArgumentException("Invalid daily household food option");
            if(UsesDailyHouseholdFood &&
                opening.Regions.Values.Any(region=>region.People<=0 || region.People>long.MaxValue/30))
                throw new ArgumentException("Daily household food has no valid reference population for an active region");
            if(EarnedLivelihood&&!PrivateWorkEnabled)throw new ArgumentException("Earned livelihood requires private employment");
            if(options.Parameters.TryGetValue("earned_livelihood",out var attribution) &&
                (attribution.N("production_attribution_enabled")<0||attribution.N("production_attribution_enabled")>1||
                 ProductionAttributionEnabled&&!EarnedLivelihood))
                throw new ArgumentException("Production attribution requires the earned livelihood accounting mode");
            if(this.options.Parameters.TryGetValue(DailyPhaseCheckpointOption,out var phase) &&
               (phase==null || phase.N("enabled")<0 || phase.N("enabled")>1 ||
                phase.N("enabled")==1 && !UsesDailyHouseholdFood))
                throw new ArgumentException("Daily phases require the existing daily household food clock");
            if(UsesWorldDay && !UsesDailyPhaseCheckpoint)
                throw new ArgumentException("The continuous world requires both daily phases");
            ValidateResidentCoverageAnchors();
            ValidateHouseholdCareFixture();
            OpenAssets();
            OpenPrivateHolders();
            OpenRepairEscrow();
            OpenWageHolders();
            foreach(var p in opening.Polities)
            {
                if(!opening.Regions.ContainsKey(p.Value.Seat) || p.Value.TreasurySilver<0)
                    throw new ArgumentException("Invalid treasury custody");
                string id="treasury:"+p.Key;
                state.Accounts.Add(id,new Account{Id=id,Location=p.Value.Seat,Polity=p.Key,Silver=p.Value.TreasurySilver});
            }
            foreach(var edge in opening.Routes)
                if(edge.Value.Capacity<0 || edge.Value.TravelDays<1 || !opening.Regions.ContainsKey(edge.Value.Origin)
                   || !opening.Regions.ContainsKey(edge.Value.Destination) || edge.Value.Origin==edge.Value.Destination)
                    throw new ArgumentException("Invalid physical route");
            foreach(var pair in this.rules)
                state.Domains.Add(pair.Key,WorldSave.Copy(pair.Value.Initial(WorldSave.Copy(this.opening))
                    ?? throw new InvalidOperationException("Domain failed to open")));
            if(UsesWorldDay)
            {
                RestoreApplicationRecords(state.Domains["economy"],null);
                OpenTravelCalendar();
                OpenServicePlaces();
                OpenWorldDay();
                ValidatePlaceCustody(state);
            }
            else if(options.Parameters.Keys.Any(key=>key.StartsWith("v5/",StringComparison.Ordinal)))
                throw new ArgumentException("World scenarios require daily-world-v5.");
        }

        private static string MethodIdentity(Delegate handler)
        {
            var method=handler.Method;
            return method.Module.ModuleVersionId.ToString("D")+"/"+method.DeclaringType.FullName+"/"+method.Name;
        }

        public WorldState State {get{return WorldSave.Copy(state);}}
        public int Day {get{return state.Day;}}
        public string SnapshotDigest {get{return StateHash();}}
        public string StateHash()=>StateDigest(configHash,dayProgress);
        private string StateDigest(string configuration,DayProgress progress)=>secondInDay!=0
            ? WorldSave.Digest(configuration,state,progress,secondInDay)
            : UsesDailyPhaseCheckpoint ? WorldSave.Digest(configuration,state,progress) : WorldSave.Digest(configuration,state);
        public string Save()=>UsesDailyPhaseCheckpoint?
            WorldSave.EncodeDayCheckpoint(options,configHash,CheckpointOpening(),dayProgress,null,StateHash()):
            WorldSave.Encode(options,configHash,state,StateHash());

        public static World Load(string saved,Opening opening,WorldOptions options,IEnumerable<DomainRule> rules)
        {
            return Load(WorldSave.Decode(saved),opening,options,rules);
        }

        internal static World Load(WorldSave.Header header,Opening opening,WorldOptions options,IEnumerable<DomainRule> rules)
        {
            var world=new World(opening,options,rules);
            if(header.Configuration!=world.configHash || WorldSave.Digest(header.Options)!=WorldSave.Digest(world.options))
                throw new InvalidDataException("Opening, options or domain versions differ");
            if(header.DayCheckpoint!=null)
            {
                world.RestoreClockDay(header.DayCheckpoint,header.ArrivalStatusChoices,world.configHash);
                if(world.StateHash()!=header.Result)throw new InvalidDataException("Materialized daily state disagrees with the saved digest");
                return world;
            }
            if(world.UsesDailyPhaseCheckpoint)throw new InvalidDataException("Daily phases require a materialized checkpoint");
            foreach(var change in header.Inputs)
            {
                if(change.Day<world.Day || change.Day>header.Day) throw new InvalidDataException("Noncausal intervention");
                world.AdvanceTo(change.Day);
                if(change is AdmissionExperiment experiment)world.ApplyAdmissionExperiment(experiment);
                else if(change is ResidentCoverageChange coverage)world.ApplyResidentCoverageChange(coverage);
                else world.WithholdStatistic(change.PoolId,change.Key);
            }
            world.AdvanceTo(header.Day);
            if(world.StateHash()!=header.Result) throw new InvalidDataException("Replay disagrees with saved state");
            return world;
        }

        public void WithholdStatistic(string poolId,string key)
        {
            RequireClosedDay();
            if(string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A stable intervention key is required");
            var previous=state.Interventions.Find(x=>x.Key==key);
            if(previous!=null)
            {
                if(previous.GetType()!=typeof(Intervention) || previous.PoolId!=poolId) throw new InvalidOperationException("Conflicting intervention key");
                return;
            }
            if(!state.SignalPools.TryGetValue(poolId,out var sample)||sample.Status!="pending")
                throw new InvalidOperationException("Only an actually pending aggregate measurement can be withheld");
            var updated=WorldSave.Copy(sample);updated.Status="withheld";
            if(UsesWorldDay)
            {
                // A quiet day may still share these tables with its opening.
                state.SignalPools=Table(state.SignalPools);
                state.Interventions=new List<Intervention>(state.Interventions);
            }
            state.SignalPools[poolId]=updated;
            state.Interventions.Add(new Intervention{Day=state.Day,Key=key,PoolId=poolId});
        }

        public List<Observation> View(string address)
        {
            AddressLocation(address);
            return state.Known.Values.Where(v=>v.Recipient==address && VisibleArrivalMail(address,v) && !IsControlledTitleMail(v) &&
                (!UsesWorldDay || PostCurrent(v,state.Day))).Select(v=>WorldSave.Copy(v)).ToList();
        }

        public List<Observation> Recall(string actor,int asOfMonth,string topic)
        {
            if(string.IsNullOrWhiteSpace(actor))throw new ArgumentException("A participant address is required",nameof(actor));
            AddressLocation(actor);
            int latest=UsesWorldDay && state.Day>0?BusinessMonthForDay(state.Day):state.Month;
            if(asOfMonth<0||asOfMonth>latest)throw new ArgumentOutOfRangeException(nameof(asOfMonth));
            return WorldSave.Copy(state.SignalPools.Values.Where(o=>o.Recipient==actor&&VisibleArrivalMail(actor,o)&&!IsControlledTitleMail(o)&&o.Status=="received"&&
                o.ReceivedMonth<=asOfMonth&&o.SourceMonth<=asOfMonth&&
                (o.ReceivedMonth<=state.Month || IsPost(o) && o.Values.N("post_received_day")<=state.Day)&&
                (string.IsNullOrEmpty(topic)||o.Topic==topic)).OrderBy(o=>o.ReceivedMonth)
                .ThenBy(o=>o.SourceMonth).ThenBy(o=>o.Id,StringComparer.Ordinal).ToList());
        }

        public Record Conservation()
        {
            var result=new Record();
            foreach(var account in state.Accounts.Values)
            {
                if(UsesWorldDay)ReliefCustody(result,account);
                if(gardenSites.Contains(account.Id))GardenCustody(result,account);
                if(sowingEnabled)SowingCustody(result,account);
                if(account.N("employment_locked_silver")>0)Add(result,"silver",account.N("employment_locked_silver"));
                Add(result,"grain",account.Grain);Add(result,"silver",account.Silver);Add(result,"people",account.People);
                Add(result,"fiber",account.Fiber);Add(result,"bast_fiber",account.BastFiber);Add(result,"yarn",account.Yarn);Add(result,"cloth",account.Cloth);
                Add(result,"bast_fiber_produced",account.BastFiberProduced);Add(result,"bast_fiber_used",account.BastFiberUsed);
                Add(result,"fiber_produced",account.FiberProduced);Add(result,"fiber_used",account.FiberUsed);
                Add(result,"yarn_produced",account.YarnProduced);Add(result,"yarn_used",account.YarnUsed);
                Add(result,"cloth_produced",account.ClothProduced);Add(result,"cloth_used",account.ClothUsed);
                Add(result,"industry_food_produced",account.IndustryFoodProduced);
                Add(result,"care_medicine",account.CareMedicine);Add(result,"medicine_consumed",account.MedicineConsumed);
                foreach(var stock in account.SectorStock)Add(result,"sector/"+stock.Key,stock.Value);
                Add(result,"provision_consumed",account.ProvisionConsumed);Add(result,"produced",account.Produced);Add(result,"consumed",account.Consumed);
                Add(result,"births",account.Births);Add(result,"deaths",account.Deaths);
            }
            foreach(var pool in state.FlowPools.Values.Where(x=>x.Status=="in_transit"))
            {Add(result,"fiber",pool.Fiber);Add(result,"grain",pool.Grain);Add(result,"silver",pool.Silver);Add(result,"people",pool.People);}
            RepairCustody(result);
            if(UsesWorldDay)DailyCustody(result);
            return result;
        }

        private static void Add(Record record,string key,long amount)
        {record.Numbers[key]=checked(record.N(key)+amount);}

        private string AddressLocation(string address)
        {
            var split=address==null?-1:address.IndexOf(':');
            if(split<1) throw new ArgumentException("Aggregate observers require a participant class");
            var kind=address.Substring(0,split);var id=address.Substring(split+1);
            if(kind=="region" && opening.Regions.ContainsKey(id)) return id;
            if((kind=="polity" || kind=="treasury") && opening.Polities.TryGetValue(id,out var p)) return p.Seat;
            if(kind=="group" && WorkerGroupLocation(id) is string region) return region;
            if(kind=="group" && TryScopedContactLocation(state,address,out var place))return place;
            if(kind=="group" && TryArrivalContactLocation(state,address,out var arrivalLocation))return arrivalLocation;
            throw new ArgumentException("Unknown observer "+address);
        }

        public void AdvanceTo(int day) => AdvanceDays(day,null);

        private void AdvanceDays(int day,List<Record> journal)
        {
            if(day<state.Day || day==state.Day && secondInDay!=0) throw new ArgumentOutOfRangeException(nameof(day));
            if(!UsesDailyHouseholdFood)
            {
                while((long)(state.Month+1)*30<=day) CommitMonth(state.Month+1);
                state.Day=day;
                return;
            }
            while(state.Day<day)
            {
                int next=state.Day+1;
                if(next%30==0 && !UsesWorldDay)
                {
                    try { CommitMonth(state.Month+1,next); }
                    catch
                    {
                        SelectCorridorAccess(state.Month);
                        throw;
                    }
                }
                else
                {
                    if(UsesDailyPhaseCheckpoint)
                    {
                        if(OpenDayPhase==0)CommitDayPhase(next,"P1",DayPhaseToken());
                        var windows=changes;
                        CommitDayPhase(next,"P2",DayPhaseToken());
                        if(journal!=null)journal.Add(JournalEntry(windows));
                    }
                    else
                    {
                        var correspondence=PrepareDailyArrivalStatusMail(next,state);
                        SettleDailyHouseholdFood(state.Accounts,next);
                        CommitDailyArrivalStatusMail(state,correspondence);
                        state.Day=next;
                    }
                }
            }
        }

        private static SortedDictionary<string,T> Table<T>(SortedDictionary<string,T> previous)
        {return new SortedDictionary<string,T>(previous,StringComparer.Ordinal);}

        private WorldState Draft()
        {
            // Past pools and batches are immutable records. Replace only those
            // maturing now. A failing rule cannot reach any committed container.
            return new WorldState{Day=state.Day,Month=state.Month,Accounts=WorldSave.Copy(state.Accounts),
                Assets=WorldSave.Copy(state.Assets),AssetProjects=WorldSave.Copy(state.AssetProjects),
                AssetExposures=Table(state.AssetExposures),AssetFundingUsed=Table(state.AssetFundingUsed),
                Interventions=new List<Intervention>(state.Interventions),ServiceAccounts=WorldSave.Copy(state.ServiceAccounts),FlowPools=Table(state.FlowPools),
                Credits=WorldSave.Copy(state.Credits),RentClaims=WorldSave.Copy(state.RentClaims),AwardDebits=Table(state.AwardDebits),AwardSettled=Table(state.AwardSettled),FiberOfferSold=Table(state.FiberOfferSold),
                SignalPools=Table(state.SignalPools),Known=Table(state.Known),Domains=Table(state.Domains),
                Jurisdictions=WorldSave.Copy(state.Jurisdictions),Batches=new SortedDictionary<int,Batch>(state.Batches),
                CapacityBonus=Table(state.CapacityBonus),AdminBonus=Table(state.AdminBonus),
                Policies=new List<Policy>(state.Policies),Modifiers=new List<Modifier>(state.Modifiers)};
        }

        private MonthInput Input(string domain,int month,WorldState draft,SortedDictionary<string,Account> accounts,
            SortedDictionary<string,Jurisdiction> jurisdictions,List<FlowPool> active,SortedDictionary<string,long> room,
            List<Policy> policies)
        {
            var seasonal=Continuity.SeasonalWindow.Resolve(opening.StartYear,opening.StartMonth,month,UsesWorldDay);
            var input=new MonthInput{Month=month,Day=checked(month*30),Year=seasonal.Year,
                MonthOfYear=seasonal.Season,Seed=options.Seed,Opening=WorldSave.Copy(opening),Options=WorldSave.Copy(options),
                State=WorldSave.Copy(state.Domains[domain])};
            if(domain=="public")
            {
                ClearDayOfficeQueueRows(input.State);
                RemoveArrivalWorkReads(input.State);
            }
            ProjectCorridorAccess(input.Options);
            Continuity.CompoundExperiment.Project(input,domain);
            if(domain!="polities")input.Jurisdictions=WorldSave.Copy(jurisdictions);
            if(domain!="polities") input.Accounts=WorldSave.Copy(accounts);
            if(domain=="nonfarm" || domain=="economy")ExcludeHeldWorking(draft,input.Accounts,input.Day);
            if(UsesEmployment)
                foreach(string id in input.Accounts.Keys.Where(k=>k.StartsWith("beneficiary/",StringComparison.Ordinal)).ToArray())
                    input.Accounts.Remove(id);
            RestrictCoverageProjection(input);
            if(UsesWorldDay && domain=="economy")ProjectGranaryOrders(input);
            if(UsesWorldDay)
                foreach(var key in input.Options.Parameters.Keys.Where(k=>(k.StartsWith("v5/",StringComparison.Ordinal) &&
                    (domain!="nonfarm" || !k.StartsWith(Continuity.TextileLedger.Prefix,StringComparison.Ordinal))) ||
                    k==Continuity.HuaiExperiment.Scenario).ToArray())
                    input.Options.Parameters.Remove(key);
            // Domain rules see the paired decision control, never private
            // resident profiles, future closures or unissued work orders.
            if((domain=="land" || domain=="economy" || domain=="public") &&
               atlas!=null && options.Parameters.TryGetValue("v5/autonomy",out var autonomy))
                input.Options.Parameters["v5/autonomy"]=WorldSave.Copy(autonomy);
            foreach(var key in input.Options.Parameters.Keys.Where(IsHouseholdCareOption).ToArray())
                input.Options.Parameters.Remove(key);
            foreach(var key in input.Options.Parameters.Keys.Where(
                MingMo.Core.People.LocalContact.ControlledTitleReview.IsPrivateOption).ToArray())
                input.Options.Parameters.Remove(key);
            if(PrivateWorkEnabled)
                foreach(var account in input.Accounts.Values)
                {
                    foreach(var key in account.Numbers.Keys.Where(k=>k.StartsWith(CottonIncome,StringComparison.Ordinal)||k.StartsWith(GeneralIncome,StringComparison.Ordinal)||k.StartsWith(StockBook,StringComparison.Ordinal)||k=="unrecovered_commercial_loss").ToArray())
                        account.Numbers.Remove(key);
                    if(ProductionAttributionEnabled)
                        foreach(var key in account.Text.Keys.Where(k=>k.StartsWith(StockBook,StringComparison.Ordinal)).ToArray())
                            account.Text.Remove(key);
                }
            if(AssetsEnabled && (domain=="public" || domain=="economy"))
                foreach(var rid in opening.Regions.Keys)
                    input.Accounts[rid].QualifiedServiceWorkers=OfficeCapacity(draft,rid,input.Accounts[rid].QualifiedServiceWorkers);
            if(CompositionEnabled && (domain=="public" || domain=="economy"))
                foreach(var rid in opening.Regions.Keys)
                    input.Accounts[rid].ClericalServiceWorkers=Math.Min(input.Accounts[rid].ClericalServiceWorkers,input.Accounts[rid].QualifiedServiceWorkers);
            if(UsesWorldDay && (domain=="public" || domain=="economy"))ExcludeDeskShifts(draft,input);
            if(domain=="history") input.Environment=WorldSave.Copy(state.Domains["environment"]);
            if(domain=="economy"||domain=="polities"||domain=="public") ReadCommittedContacts(input,domain);
            if(domain=="economy"||domain=="public") {input.RouteRoom=ServiceRoom(room);input.Pools=WorldSave.Copy(active);input.Policies=WorldSave.Copy(policies);}
            if(AssetsEnabled && (domain=="environment" || domain=="public" || domain=="economy"))
                input.Assets=WorldSave.Copy(draft.Assets);
            if(AssetsEnabled && domain=="environment")input.AssetExposures=Table(draft.AssetExposures);
            if(AssetsEnabled && domain=="environment" && state.Month>0)
                input.PreviousFacts["economy"]=WorldSave.Copy(state.Batches[state.Month].Facts["economy"]
                    .Where(f=>f.Topic=="regional_shelter_balance").ToList());
            DepthInput(input,domain,room,active);
            if(estateBindings.Count>0)ProjectEstate(input,domain);
            ShowRepairReceipts(input,domain);
            PreviousRegionalOutcomes(input,domain);
            if(domain=="public" && state.Month>0 &&
               options.Parameters.TryGetValue("regional_office",out var office) && office.N("role_decisions")==1)
            {
                var completed=state.Batches[state.Month];
                var cut=new Fact { Topic="world_cut",Basis=completed.Id };
                cut.Text["world_key"]=behaviourKey;
                cut.Numbers["day"]=completed.CutoffExclusive;
                cut.Numbers["version"]=completed.Month;
                input.PreviousFacts["world_cut"]=new List<Fact>{cut};
            }
            if(domain=="public")ProjectScopedDeliveryCuts(input);
            if(PrivateWorkEnabled && domain=="environment" && state.Month>0 &&
               state.Batches[state.Month].Facts.TryGetValue("settlement",out var settlement))
                input.PreviousFacts["settlement"]=WorldSave.Copy(settlement.Where(f=>
                    f.Topic=="private_wage_settled" ? !UsesDailyWagePayment || KnowsWageForRenewal(input,f)
                    : EarnedLivelihood && (f.Topic=="worker_food_purchased" || f.Topic=="worker_food_consumed")).ToList());
            if(domain=="environment")WorkerKnowledge(input);
            if(domain=="economy")ShowEarnings(draft,input,domain);
            if(domain=="environment") input.Modifiers=WorldSave.Copy(state.Modifiers.Where(v=>v.StartMonth<=month && month<=v.EndMonth).ToList());
            ProjectHouseholdMonth(domain,input,reservedDay);
            ProjectTreatmentMonth(domain,input,reservedDay);
            ProjectTeachingMonth(domain,input,reservedDay);
            ProjectVitalMonth(domain,input,reservedDay);
            ProjectKinMonth(domain,input,reservedDay);
            ProjectMutualMonth(domain,input,reservedDay);
            ProjectCarrierMonth(domain,input);
            ProjectProductionMonth(domain,input,reservedDay);
            if(UsesWorldDay)ProjectPostTerms(input,domain);
            ProjectCivilAgenda(input,domain);
            if(domain=="public" && atlas!=null)ProjectDistrictProfiles(input);
            return input;
        }

        private DomainPlan Plan(string name,MonthInput input)
        {
            var clerical=CompositionEnabled && (name=="public"||name=="economy")
                ? input.Accounts.ToDictionary(p=>p.Key,p=>p.Value.ClericalServiceWorkers,StringComparer.Ordinal) : null;
            var result=rules[name].Plan(input);
            if(result==null || result.State==null) throw new InvalidOperationException(name+" returned no authorized result");
            if(UsesWorldDay && name=="environment")AttachExposureEvidence(input.Day,result);
            // A plan is an unordered set of simultaneous business proposals. Its
            // writer's traversal order is neither a deadline nor an entitlement.
            result.Provisions=Ordered(result.Provisions,p=>Key(p.Polity,p.Region,p.Target,p.Posture,p.Basis));
            result.Flows=Ordered(result.Flows,p=>Key(p.Kind,p.Origin,p.Destination,p.Purpose,p.Basis,string.Join("|",p.Route)));
            result.Signals=Ordered(result.Signals,s=>Key(s.Sender,s.Recipient,s.Topic,s.Values.S("observation_key")));
            result.Policies=Ordered(result.Policies,p=>Key(p.Kind,p.Polity,p.Region,p.Purpose,p.Basis));
            result.Facts=Ordered(result.Facts,f=>Key(f.Topic,f.Subject,f.Basis));
            result.Modifiers=Ordered(result.Modifiers,m=>m.Key);
            CheckClericalUse(name,clerical,result);
            return result;
        }

        private static List<T> Ordered<T>(List<T> items,Func<T,string> key)
        {
            var sorted=new List<T>(items.Count);
            foreach(var group in items.GroupBy(key,StringComparer.Ordinal).OrderBy(g=>g.Key,StringComparer.Ordinal))
            {
                if(group.Count()==1)sorted.Add(group.First());
                else sorted.AddRange(group.OrderBy(item=>WorldSave.Digest(item),StringComparer.Ordinal));
            }
            return sorted;
        }

        private static void Post(Account a,RegionSettlement r,bool dailyRationPosted=false,bool dailyVitalsPosted=false)
        {
            if(dailyRationPosted && (r.Need!=a.N(MonthNeed) || r.Consumed!=a.N(MonthUsed)))
                throw new InvalidOperationException("Monthly assessment did not use the committed daily household ration");
            long unpostedRation=dailyRationPosted?0:r.Consumed;
            if(r.Produced<0||r.Consumed<0||r.Births<0||r.Deaths<0||r.Need<0||r.AbleWorkers<0
               ||r.MigrationPressure<0||r.WaterPercent<0||r.Consumed>r.Need
               ||unpostedRation>checked(a.Grain+r.Produced)||(!dailyVitalsPosted && r.Deaths>checked(a.People+r.Births)))
                throw new InvalidOperationException("Regional production, consumption or census exceeds its allowance");
            if(r.ServiceWorkers<0||r.ServiceWorkers>a.ServiceLaborDue)throw new InvalidOperationException("Service exceeds the funded regional demand");
            a.ServiceWorkers=r.ServiceWorkers;
            if((r.NonfarmWorkers>0||r.ServiceWorkers>0) && checked(r.ServiceWorkers+r.NonfarmWorkers+r.AbleWorkers+r.QualifiedServiceWorkers)>a.People)
                throw new InvalidOperationException("Multiple occupations commit the same person-month");
            if(r.MedicineUsed<0||r.MedicineUsed>a.CareMedicine)
                throw new InvalidOperationException("Care exceeds medication already delivered");
            a.CareMedicine-=r.MedicineUsed;a.MedicineConsumed=checked(a.MedicineConsumed+r.MedicineUsed);
            checked
            {
                a.Grain+=r.Produced-unpostedRation;a.Produced+=r.Produced;a.Consumed+=unpostedRation;
                if(!dailyVitalsPosted){a.People+=r.Births-r.Deaths;a.Births+=r.Births;a.Deaths+=r.Deaths;}
            }
            if(r.QualifiedWorkers<0 || r.QualifiedServiceWorkers<0 || r.QualifiedServiceWorkers>r.QualifiedWorkers)
                throw new InvalidOperationException("Invalid certified workforce allocation");
            if(r.NonfarmWorkers<0 || r.NonfarmWorkers>a.People)throw new InvalidOperationException("Invalid nonfarm workforce");
            a.NonfarmWorkers=r.NonfarmWorkers;a.JudicialHoursUsed=0;
            a.QualifiedWorkers=r.QualifiedWorkers;a.QualifiedServiceWorkers=r.QualifiedServiceWorkers;
            a.Need=r.Need;a.LastYield=r.Produced;a.AbleWorkers=r.AbleWorkers;a.MigrationPressure=r.MigrationPressure;
            a.Shortfall=r.Need-r.Consumed;a.WaterPercent=r.WaterPercent;
        }
        private static string Key(params string[] parts)
        {return string.Join("/",parts.Select(p=>Uri.EscapeDataString(p??"")));}

        private static string Number(long n){return n.ToString(CultureInfo.InvariantCulture);}

        private void CommitMonth(int month,int dailyRationDay=0,WorldState previousClose=null)
        {
            SelectCorridorAccess(month);
            if(UsesWorldDay)PrepareMonthlyPost(month);
            var draft=Draft();
            bool dailyRationPosted=dailyRationDay!=0;
            if(dailyRationPosted && !UsesWorldDay)SettleDailyHouseholdFood(draft.Accounts,dailyRationDay);
            var assetChanges=OpenAssetPeriod(draft,month);
            if(!UsesWorldDay)ReleaseWorkingCapital(draft,month);
            foreach(var rid in opening.Regions.Keys)
            {
                var a=draft.Accounts[rid];
                if(state.Domains["public"].Rows.TryGetValue(rid,out var local))
                {a.PublicLaborDue=UsesWorldDay?PublicWorkDue(reservedDay,rid):local.N("public_labor");a.PublicWorks=local.N("works");a.PublicBacklog=local.N("backlog");}
                a.CivilCapacityBonus=state.AdminBonus.TryGetValue(rid,out var bonus)?bonus:0;
            }
            if(UsesWorldDay)DelayFreightServices(draft,month);
            RequestServiceWorkers(draft,month);
            var openingBalances=WorldSave.Copy(draft.Accounts);
            var active=state.FlowPools.Values.Where(p=>p.Status=="in_transit").ToList();
            var room=UsesWorldDay?Table(reservedRoadRoom):RouteRoom(active);
            // Monthly proposals depart at this close. An inaccessible first
            // section cannot acquire a new reservation, even on a route with
            // spare nominal capacity. Existing loads retain their custody.
            if(UsesWorldDay && (closedAt.Count>0 || segmentStops.Count>0))
                foreach(string edge in opening.Routes.Keys)
                    if(IsClosed(edge,CloseAt(30L*month)))room[edge]=0;
            var lastPolicies=state.Policies.Where(p=>p.StartMonth<=month && p.EndMonth>=month).ToList();
            var plans=new SortedDictionary<string,DomainPlan>(StringComparer.Ordinal);
            if(rules.ContainsKey("land"))
            {
                plans["land"]=Plan("land",Input("land",month,draft,openingBalances,state.Jurisdictions,active,room,lastPolicies));
                RegisterRents(draft,plans["land"]);
            }
            foreach(var name in new[]{"environment","history","polities"})
            {
                var input=Input(name,month,draft,openingBalances,state.Jurisdictions,active,room,lastPolicies);
                if(name=="environment" && plans.TryGetValue("land",out var land)) input.Land=WorldSave.Copy(land.Land);
                if(name=="environment" && dailyRationPosted)
                {
                    ReadMonthlyHouseholdRations(input);
                }
                plans[name]=Plan(name,input);
                if(name=="environment")
                {
                    if(dailyRationPosted)plans[name].Facts.RemoveAll(f=>f.Topic=="worker_food_use");
                    if(UsesWorldDay)
                    {
                        RecordMealCauses(input,plans[name]);
                        RecordPublicShifts(plans[name],reservedDay);
                    }
                    BindPriorWorkEvidence(input,plans[name]);
                    ChooseWorkerGroupFood(input,plans[name]);
                }
            }
            var natural=plans["environment"];var civil=plans["polities"];
            if(!natural.Regions.Keys.SequenceEqual(opening.Regions.Keys) || !civil.Jurisdictions.Keys.SequenceEqual(opening.Regions.Keys))
                throw new InvalidOperationException("Nationwide cutoff is missing a region or civil jurisdiction");
            var wageJournal=new List<Fact>();
            List<Fact> agreements=null;
            foreach(var pair in natural.Regions)
            {
                var a=draft.Accounts[pair.Key];Post(a,pair.Value,dailyRationPosted,UsesWorldDay);CheckCensus(a,pair.Value);
                if(dailyRationPosted) JournalDailyWorkerFood(a,month,wageJournal);
                else if(EarnedLivelihood)
                {
                    long groupRation=UseWorkerFood(draft,pair.Key,natural,month,wageJournal);
                    TakeCommercialStock(a,"grain",pair.Value.Consumed-groupRation);
                }
            }
            if(UsesEmployment)JournalTrialFood(draft,month,wageJournal);
            ValidateJurisdictions(civil,month);
            if(UsesWorldDay)IssueLevyOrders(civil,month);
            draft.Jurisdictions=WorldSave.Copy(civil.Jurisdictions);
            draft.Policies=state.Policies.Where(p=>p.EndMonth>=month).ToList();
            foreach(var p in civil.Policies)
            {
                if(!(p.Kind=="tax"||p.Kind=="relief")||!opening.Regions.ContainsKey(p.Region)||p.Limit<0 ||
                    p.StartMonth<month||p.EndMonth<p.StartMonth||!opening.Polities.ContainsKey(p.Polity))
                    throw new InvalidOperationException("Invalid fiscal authority or period");
                draft.Policies.Add(WorldSave.Copy(p));
            }
            var current=draft.Policies.Where(p=>p.StartMonth<=month && p.EndMonth>=month).ToList();
            if(UsesWorldDay)current=EffectiveLevyOrders(current,draft,month);
            var courtInput=Input("public",month,draft,draft.Accounts,draft.Jurisdictions,active,room,current);
            if(plans.TryGetValue("land",out var courtLand))ProjectControlledTitle(draft,courtInput,courtLand.Land);
            plans["public"]=Plan("public",courtInput);
            HandOffRepairMaterials(draft,plans["public"]);
            var market=Input("economy",month,draft,draft.Accounts,draft.Jurisdictions,active,room,current);
            if(UsesWorldDay)LimitCivilAuthority(draft,plans["public"],market);
            foreach(var kv in plans["public"].OfficeHoursUsed)
            {
                if(!opening.Regions.ContainsKey(kv.Key)||kv.Value<0 || kv.Value>ClosingOfficeCapacity(draft,kv.Key,draft.Accounts[kv.Key].QualifiedServiceWorkers))
                    throw new InvalidOperationException("Civil office exceeds available certified staff");
                draft.Accounts[kv.Key].JudicialHoursUsed=kv.Value;
                var staff=market.Accounts[kv.Key];staff.QualifiedServiceWorkers-=kv.Value;
                if(CompositionEnabled)
                {
                    plans["public"].ClericalHoursUsed.TryGetValue(kv.Key,out var used);
                    staff.ClericalServiceWorkers=Math.Min(staff.QualifiedServiceWorkers,staff.ClericalServiceWorkers-used);
                }
            }
            // Fingerprint the actual account inputs before the rule runs.
            // Receipts are observer evidence and never enter a plan or a message.
            var decisions=UsesWorldDay ? DistrictDecisions(market) : null;
            plans["economy"]=Plan("economy",market);
            if(UsesWorldDay)ReviewCreditApplications(plans["economy"],month);
            if(EarnedLivelihood)PrivateEmployment.OfferWorkerFood(market,plans["economy"]);
            foreach(var use in plans["economy"].OfficeHoursUsed)
            {
                long civilHours=plans["public"].OfficeHoursUsed.TryGetValue(use.Key,out var n)?n:0;
                if(!opening.Regions.ContainsKey(use.Key)||use.Value<0||
                    use.Value>ClosingOfficeCapacity(draft,use.Key,draft.Accounts[use.Key].QualifiedServiceWorkers)-civilHours)
                    throw new InvalidOperationException("Market office exceeds remaining certified hours");
            }
            var arrivalStatusWork=PlanArrivalStatusWork(draft,month,plans["public"],plans["economy"],
                out var arrivalOfficeDispositions);
            if(rules.ContainsKey("nonfarm"))
            {
                var input=Input("nonfarm",month,draft,draft.Accounts,draft.Jurisdictions,active,room,current);
                if(plans.TryGetValue("land",out var land))input.Land=WorldSave.Copy(land.Land);
                foreach(var rid in opening.Regions.Keys)
                    if(natural.State.Rows.TryGetValue("region/"+rid,out var row))
                    {
                        var physical=input.Environment.Row("region/"+rid);
                        physical.Numbers["fiber_water_percent"]=row.N("fiber_water_percent");
                        physical.Numbers["bast_water_percent"]=row.N("bast_water_percent");
                        physical.Numbers["bast_processing_water"]=row.N("bast_processing_water");
                        physical.Numbers["bast_established_units"]=row.N("bast_established_units");
                    }
                var ceilings=opening.Regions.Keys.ToDictionary(id=>id,id=>IndustryCapacity.For(input,id),StringComparer.Ordinal);
                var jobs=ReservePrivateWork(draft,input,natural,ceilings,previousClose);
                plans["nonfarm"]=Plan("nonfarm",input);
                MergePaidOutput(plans["nonfarm"],jobs);
                PostIndustry(draft,plans["nonfarm"],ceilings);
                SettlePrivateWork(draft,jobs,wageJournal);
                if(UsesEmployment)agreements=jobs.Where(j=>j.Agreement!=null).Select(j=>j.Agreement).ToList();
                if(EarnedLivelihood)
                    foreach(var industry in plans["nonfarm"].Industry)
                    {
                        var draw=TakeCommercialStock(draft.Accounts[industry.Key],"fiber",industry.Value.FiberUsed,
                            recordProductionEvidence:ProductionAttributionEnabled);
                        if(ProductionAttributionEnabled)AttributeSpinning(industry.Key,industry.Value,draw,wageJournal);
                    }
            }
            foreach(var p in plans["history"].Modifiers)
            {
                if(p.StartMonth<=month||p.EndMonth<p.StartMonth||draft.Modifiers.Any(x=>x.Key==p.Key))
                    throw new InvalidOperationException("Historic condition cannot change its own cutoff or apply twice");
                draft.Modifiers.Add(WorldSave.Copy(p));
            }
            var previous=state.Month>0?state.Batches[state.Month].Id:"opening";
            var inputs=WorldSave.Digest(behaviourKey,previous,openingBalances,state.Known,state.Domains,state.Modifiers,active,room,state.Credits,state.RentClaims,state.AwardDebits,state.AwardSettled,state.FiberOfferSold,state.ServiceAccounts);
            if(AssetsEnabled)inputs=WorldSave.Digest(inputs,draft.Assets,draft.AssetProjects,assetChanges);
            var seasonal=Continuity.SeasonalWindow.Resolve(opening.StartYear,opening.StartMonth,month,UsesWorldDay);
            var batch=new Batch{Id="batch/"+Number(month)+"/"+WorldSave.Digest(inputs,plans).Substring(0,24),
                PreviousBatch=previous,Month=month,Year=seasonal.Year,MonthOfYear=seasonal.Season,
                CutoffExclusive=month*30,InputHash=inputs,OpeningBalances=openingBalances,
                Regions=WorldSave.Copy(natural.Regions),Policies=WorldSave.Copy(current)};
            batch.OfficeHoursUsed=Table(plans["public"].OfficeHoursUsed);
            batch.EconomyOfficeHoursUsed=Table(plans["economy"].OfficeHoursUsed);
            batch.ClericalHoursUsed=Table(plans["public"].ClericalHoursUsed);
            batch.EconomyClericalHoursUsed=Table(plans["economy"].ClericalHoursUsed);
            if(plans.TryGetValue("land",out var landPlan))batch.Land=WorldSave.Copy(landPlan.Land);
            if(plans.TryGetValue("nonfarm",out var industrial))batch.Industry=WorldSave.Copy(industrial.Industry);
            foreach(var pair in plans)
            {
                draft.Domains[pair.Key]=WorldSave.Copy(pair.Value.State);
                if(pair.Key=="public")
                {
                    ClearDayOfficeQueueRows(draft.Domains[pair.Key]);
                    RemoveArrivalWorkReads(draft.Domains[pair.Key]);
                    ArchiveArrivalWorkReads(state.Domains[pair.Key],batch);
                }
                batch.Facts[pair.Key]=WorldSave.Copy(pair.Value.Facts);
            }
            foreach(var e in plans["public"].CapacityBonus)
                if(!opening.Routes.ContainsKey(e.Key)||e.Value<0) throw new InvalidOperationException("Invalid public route capacity");
            foreach(var e in plans["public"].AdminBonus)
                if(!opening.Regions.ContainsKey(e.Key)||e.Value<0) throw new InvalidOperationException("Invalid public administrative capacity");
            draft.AdminBonus=Table(plans["public"].AdminBonus);
            draft.CapacityBonus=Table(plans["public"].CapacityBonus);
            if(AssetsEnabled)
            {
                batch.Facts["assets"]=assetChanges;
                ValidateAssetEvidence(draft,batch);
                if(UsesWorldDay)ProjectConstructionMonth(draft,batch);
            }
            if(UsesWorldDay)CheckAuthorityFacts(draft,batch);
            CheckClericalTraining(draft,batch);
            CheckScopedRegisterPerformance(draft,batch);
            if(agreements!=null && agreements.Count>0)batch.Facts.Add("employment_agreement",agreements);
            if(wageJournal.Count>0)
            {
                if(!batch.Facts.TryGetValue("settlement",out var settlements))batch.Facts["settlement"]=settlements=new List<Fact>();
                settlements.AddRange(wageJournal);
            }
            var materialCost=new Dictionary<string,long>(StringComparer.Ordinal);
            Clear(draft,batch,plans,room,materialCost);
            if(UsesWorldDay)batch.Facts["districts"].AddRange(decisions);
            SettleWorkerFood(draft,batch,natural,plans["economy"]);
            PublishWorkerFoodOutcomes(draft,batch);
            PublishDailyWagePayments(draft,batch);
            if(UsesEmployment)PublishWageDisputes(draft,batch);
            RecordEmigrants(draft,batch);
            if(UsesWorldDay)CaptureVitalOpening(batch);
            CloseResidentExposure(draft,batch);
            if(estateBindings.Count>0)PublishEstates(draft,batch);
            if(UsesWorldDay)CloseFreightMonth(draft,batch,reservedDay);
            else Settle(draft,batch,active);
            CloseServicePeriod(draft,batch);
            MatureKnowledge(draft,batch);
            CottonProceeds(draft,batch,materialCost);
            if(UsesWorldDay)SummarizeFreight(batch,reservedDay);
            foreach(var court in plans["public"].Signals.Where(s=>s.Topic=="justice_award"||s.Topic=="inheritance_warrant")
                         .GroupBy(s=>s.Values.S("region")))
                if(!batch.OfficeHoursUsed.TryGetValue(court.Key,out var charged)||court.Count()>charged)
                    throw new InvalidOperationException("Warrants exceed real locally assigned court hours");
            foreach(var pair in plans)
                foreach(var signal in pair.Value.Signals)
                {
                    if(TrySendScopedContact(draft,batch,pair.Key,signal))continue;
                    ValidateSender(draft,batch,pair.Key,signal);
                    AddSignal(draft,batch,RouteWorkerFoodPublication(batch,signal),false);
                }
            SendControlledTitle(draft,batch);
            CheckWorkingCapital(draft);
            CheckCommercialCustody(draft);
            draft.Batches.Add(month,batch);draft.Day=batch.CutoffExclusive;draft.Month=month;
            if(UsesEmployment)
            {
                if(CompositionEnabled || QualificationTransportEnabled)
                    MigrationProgress.Record(draft,UsesWorldDay?FreightIntake(batch,reservedDay):batch,QualificationTransportEnabled);
                CloseBeneficiaryCustody(draft,batch,room);
                if(UsesWorldDay)PackPassageFood(draft,batch,room);
                QuoteTrialFood(draft,batch);
            }
            RecordArrivalOrigins(draft,batch);
            CommitArrivalContacts(draft,batch);
            CommitArrivalStatus(draft,batch,arrivalStatusWork);
            if(dailyRationPosted)
                {
                CommitDailyArrivalStatusMail(draft,PrepareDailyArrivalStatusMail(dailyRationDay,draft));
                if(UsesEmployment)
                {
                    // Only new rows are hot. Close them once, without feeding them back to today's actors.
                    ArchiveArrivalWorkReads(draft.Domains["public"],batch);
                    RemoveArrivalWorkReads(draft.Domains["public"]);
                }
            }
            if(arrivalOfficeDispositions.Count>0)batch.Facts.Add(ArrivalOfficeDispositionTopic,arrivalOfficeDispositions);
            ReserveArrivalOffice(draft,batch);
            state=draft;
        }

        private SortedDictionary<string,long> RouteRoom(List<FlowPool> active)
        {
            var room=new SortedDictionary<string,long>(StringComparer.Ordinal);
            foreach(var e in opening.Routes)
            {
                room[e.Key]=(atlas==null?blocked.Contains(e.Key):options.BlockedRoutes.Contains(e.Key))?0:LineLimit(e.Key,state);
            }
            OpenBookings(room);
            if(atlas!=null)
            {
                foreach(var hold in OriginBookings(state,state.Domains[DayFrame]))
                    DebitOrigin(room,hold.Key,hold.Value);
                return room;
            }
            // A named corridor is one physical transport resource. A return
            // settlement reserves one courier place on each leg while grain is out.
            foreach(var p in active)
            {
                int passed=UsesWorldDay?checked((int)state.Domains[DayFrame].Rows[FreightLine+p.Id].N("leg")):0;
                foreach(var e in p.Route.Skip(passed))DebitCorridor(room,e,p.Load);
                if(IsTrade(p.Kind)||p.Kind=="repair_purchase")foreach(var e in p.ReturnRoute)DebitCorridor(room,e,1);
            }
            return room;
        }

        private void DebitCorridor(SortedDictionary<string,long> room,string edge,long amount)
        {
            if(amount<0)throw new InvalidOperationException("Negative carrier reservation");
            if(atlas!=null){DebitOrigin(room,edge,amount);return;}
            foreach(var id in corridorEdges[edge])room[id]=Math.Max(0,room[id]-amount);
        }

        private sealed class Claim
        {
            public FlowProposal Order;
            public ProvisionOrder Provision;
            public Record RepairQuote;
            public string Payer {get{return Provision!=null||IsTrade(Order.Kind)||RepairDelivery(Order.Kind)?Order.Destination:Order.Origin;}}
            public string Identity,Limit="",RepairCase="",HousingLimit="",GrainOffer="",HostOffer="",HostSupport="";
            public List<string> Back=new List<string>();
            public long Target,Done,Grain,Silver,People,Fiber,WorkingUsed,CarrierDenied;
            public List<string> ExtraLimits=new List<string>();
            public List<KeyValuePair<string,long>> Reinvestment;
            public long Invested,ProtectedCash;
            public Continuity.Commitment? Consent;
            public int Days;
        }

        private static long Gcd(long a,long b)
        {while(b!=0){long t=a%b;a=b;b=t;}return a;}

        private Claim Authorize(WorldState draft,Batch batch,FlowProposal p,string domain,SortedDictionary<string,long> room,
                                Dictionary<string,long> limits)
        {
            if(!draft.Accounts.TryGetValue(p.Origin,out var a)||!draft.Accounts.TryGetValue(p.Destination,out var b)
               ||p.Origin==p.Destination||p.Fiber<0||p.Grain<0||p.Silver<0||p.People<0||p.Priority<0)
                throw new InvalidOperationException("Invalid physical volume or holder");
            if(p.Origin.StartsWith("wage:",StringComparison.Ordinal)||p.Destination.StartsWith("wage:",StringComparison.Ordinal))
                throw new InvalidOperationException("This rule has no authority over a worker group cash account");
            bool trade=IsTrade(p.Kind),mig=p.Kind=="migration",tax=p.Kind=="tax",money=!trade&&!mig;
            if(!RepairOrder(p.Kind) && (!PermittedFlow(domain,p.Kind) || (p.Kind=="trade"&&(p.Grain==0||p.Fiber!=0)) ||
               (p.Kind=="fiber_trade"&&(p.Fiber==0||p.Grain!=0)) || trade&&(p.Silver==0||p.People!=0) ||
               mig&&(p.People==0||p.Grain!=0||p.Fiber!=0||p.Silver!=0) ||
               money&&(p.Grain!=0||p.Fiber!=0||p.People!=0||p.Silver==0)))
                throw new InvalidOperationException("Asset or authority cannot submit this flow");
            var claim=new Claim{Order=p,Identity=Key(p.Kind,p.Origin,p.Destination,p.Purpose,p.Basis,p.Authorization,string.Join("|",p.Route))};
            if(UsesWorldDay && FrozenEstate(draft.Accounts[claim.Payer]))return null;
            if(RepairOrder(p.Kind))
            {
                claim=MatchRepair(draft,p,domain,limits);
                if(claim==null)return null;
            }
            else if(p.Kind=="tax"||p.Kind=="relief"||p.Kind=="investment")
            {
                var region=tax?p.Origin:p.Destination;var treasury=tax?p.Destination:p.Origin;
                if(!treasury.StartsWith("treasury:",StringComparison.Ordinal)||!draft.Jurisdictions.TryGetValue(region,out var j))return null;
                var pid=treasury.Substring(9);
                if(tax&&j.Collector!=pid || p.Kind=="relief"&&!options.Relief ||
                   p.Kind=="investment"&&pid!=j.Collector&&pid!=j.Controller)return null;
                if(UsesWorldDay && tax && p.Basis!=reservedDay.Rows[LevyDesk+region].S("order"))return null;
                if(p.Kind!="investment")
                {
                    claim.Limit=Key(p.Kind,region,pid,p.Purpose);
                    if(!limits.ContainsKey(claim.Limit))return null;
                }
            }
            else if(!AllowPrivateClaim(draft,claim,limits)||!AllowReinvestment(draft,batch,claim))return null;
            var visited=new HashSet<string>(StringComparer.Ordinal){a.Location};
            string site=a.Location;
            foreach(var id in p.Route)
            {
                if(!opening.Routes.TryGetValue(id,out var edge)||edge.Origin!=site||
                   (atlas==null?blocked.Contains(id):options.BlockedRoutes.Contains(id))||!visited.Add(edge.Destination))
                    return null;
                site=edge.Destination;claim.Days=checked(claim.Days+edge.TravelDays);
                if(trade||p.Kind=="repair_purchase")
                {
                    var back=opening.Routes.Where(x=>x.Value.Origin==edge.Destination && x.Value.Destination==edge.Origin && (atlas!=null?x.Value.Listed:room[x.Key]>0))
                           .OrderBy(x=>x.Value.TravelDays).ThenBy(x=>x.Key,StringComparer.Ordinal).FirstOrDefault();
                    if(back.Key==null)return null;
                    claim.Back.Insert(0,back.Key);
                }
            }
            if(site!=b.Location)return null;
            if(mig && (p.Purpose=="housing_displacement" || p.Purpose=="housing_return" ||
                AssetsEnabled && draft.Assets.ContainsKey(b.Location+"/housing") &&
                (p.Purpose=="hosted_migration" || p.Purpose=="supported_migration")) &&
                !AuthorizeHousingMove(draft,claim,limits))return null;
            if(mig && AssetsEnabled && (p.Purpose=="supported_migration" || !string.IsNullOrEmpty(p.Authorization)) &&
                !AuthorizeReception(draft,batch,claim,limits))return null;
            if(mig && draft.Assets.TryGetValue(b.Location+"/housing",out var housing))
            {
                claim.HousingLimit=Key("arrival-space",b.Location);
                if(!limits.ContainsKey(claim.HousingLimit))
                {
                    long incoming=state.FlowPools.Values.Where(x=>x.Status=="in_transit" && x.Kind=="migration"
                        && x.Destination==p.Destination).Sum(x=>x.People);
                    long remaining=Math.Max(0,housing.UsableCapacity-b.People-incoming);
                    limits.Add(claim.HousingLimit,ExperimentalHousingRoom(batch,p,remaining));
                }
            }
            if(mig && MigrationPassageSuspended(batch,p))return null;
            if(RepairOrder(p.Kind))return claim;
            claim.Target=Gcd(Gcd(Gcd(p.Grain,p.Silver),p.People),p.Fiber);
            if(claim.Target==0)return null;
            claim.Fiber=p.Fiber/claim.Target;claim.Grain=p.Grain/claim.Target;claim.Silver=p.Silver/claim.Target;claim.People=p.People/claim.Target;
            return claim;
        }

        private bool TakeLot(Claim c,SortedDictionary<string,Account> free,SortedDictionary<string,long> room,Dictionary<string,long> limits)
        {
            var p=c.Order; var src=free[p.Origin];var payer=free[c.Payer];
            long available=p.Kind=="fiber_trade"?payer.Silver:payer.Silver-payer.WorkingCapital;
            if(c.ProtectedCash>0)available=Math.Max(0,available-c.ProtectedCash);
            if(src.Grain<c.Grain||src.Fiber<c.Fiber||src.People<c.People||available<c.Silver || c.ExtraLimits.Any(k=>limits[k]<c.Silver) ||
               c.Limit!="" && limits[c.Limit]<c.Silver)return false;
            if(c.HousingLimit.Length>0 && (limits[c.HousingLimit]<c.People || free[p.Destination].Grain<c.People))return false;
            if(c.GrainOffer.Length>0 && limits[c.GrainOffer]<c.Grain)return false;
            if(c.HostOffer.Length>0 && limits[c.HostOffer]<c.People || c.HostSupport.Length>0 && limits[c.HostSupport]<c.People)return false;
            bool repair=RepairDelivery(p.Kind);
            if((repair&&!HasKit(src,c.RepairQuote)) || (c.RepairCase.Length>0 && limits[c.RepairCase]==0))return false;
            long bulk=repair?2:checked(c.Grain+c.People+c.Fiber);long load=bulk!=0?bulk:(c.Done==0?1:0);
            var costs=new Dictionary<string,long>(StringComparer.Ordinal);
            foreach(var e in HireLegs(p.Route))costs[e]=load;
            if(atlas==null && c.Done==0)foreach(var e in c.Back)costs[e]=(costs.TryGetValue(e,out var n)?n:0)+1;
            var physical=new Dictionary<string,long>(StringComparer.Ordinal);
            foreach(var charge in costs)
            {
                string corridor=HireKey(charge.Key);
                physical[corridor]=checked((physical.TryGetValue(corridor,out var n)?n:0)+charge.Value);
            }
            if(costs.Keys.Any(e=>room[e]<physical[HireKey(e)]) ||
               load>0 && SectionRoom(room,p.Route,c.Done==0?c.Back:null)<load)
            {
                // Record only the next funded lot actually attempted. The
                // untested remainder is neither a sale nor an application.
                if(atlas!=null && load>0 && p.Route.Count>0)c.CarrierDenied=load;
                return false;
            }
            foreach(var charge in physical)DebitCorridor(room,charge.Key,charge.Value);
            if(p.Kind=="fiber_trade")
            {
                long reserved=Math.Min(payer.WorkingCapital,c.Silver);
                payer.WorkingCapital-=reserved;c.WorkingUsed=checked(c.WorkingUsed+reserved);
            }
            if(c.GrainOffer.Length>0)limits[c.GrainOffer]-=c.Grain;
            if(c.HostOffer.Length>0)limits[c.HostOffer]-=c.People;
            if(c.HostSupport.Length>0)limits[c.HostSupport]-=c.People;
            if(c.HousingLimit.Length>0){limits[c.HousingLimit]-=c.People;free[p.Destination].Grain-=c.People;}
            if(repair)RemoveKit(src);
            if(c.RepairCase.Length>0)limits[c.RepairCase]--;
            src.Fiber-=c.Fiber;src.Grain-=c.Grain;src.People-=c.People;payer.Silver-=c.Silver;
            if(c.Limit!="")limits[c.Limit]-=c.Silver;
            foreach(var k in c.ExtraLimits)limits[k]-=c.Silver;
            c.Done++;
            return true;
        }

        private void Clear(WorldState draft,Batch batch,SortedDictionary<string,DomainPlan> plans,SortedDictionary<string,long> room,Dictionary<string,long> materialCost)
        {
            var free=WorldSave.Copy(draft.Accounts);
            foreach(var kv in ClearingAccounts(free,batch))
            {
                // A beneficiary opened at this cutoff has no spendable opening balance.
                if(!batch.OpeningBalances.TryGetValue(kv.Key,out var start))
                {
                    if(!UsesEmployment || !kv.Key.StartsWith("beneficiary/",StringComparison.Ordinal))
                        throw new InvalidOperationException("Unrecorded opening balance");
                    start=new Account();
                }
                kv.Value.People=Math.Min(start.People,kv.Value.People);
                if(atlas!=null && reservedDay.Rows.TryGetValue("local/"+kv.Key,out var today))
                {
                    long protectedPeople=checked(today.N("journey_workers")+today.N("initiative_workers"));
                    kv.Value.People=Math.Max(0,kv.Value.People-protectedPeople);
                }
                kv.Value.Silver=Math.Min(start.Silver,kv.Value.Silver);
                kv.Value.Grain=Math.Min(start.Grain,kv.Value.Grain);
                kv.Value.Fiber=start.Fiber-(batch.Industry.TryGetValue(kv.Key,out var ind)?ind.FiberUsed:0);
                if(EarnedLivelihood)
                    kv.Value.Fiber=Math.Max(0,kv.Value.Fiber-draft.Accounts[kv.Key].N(StockBook+"fiber/restricted/units"));
                if(RepairsEnabled)LimitOldMaterials(kv.Value,start,ind);
            }
            if(AssetsEnabled)
                foreach(var cohort in state.FlowPools.Values.Where(p=>p.Status=="in_transit" && p.Kind=="migration").GroupBy(p=>p.Destination))
                    if(draft.Assets.ContainsKey(cohort.Key+"/housing"))
                        free[cohort.Key].Grain=Math.Max(0,free[cohort.Key].Grain-cohort.Sum(p=>p.People));
            foreach(var pid in opening.Polities)
            {
                var treasury=free["treasury:"+pid.Key];
                treasury.Silver=Math.Max(0,treasury.Silver-pid.Value.N("reserve"));
            }
            var limits=new Dictionary<string,long>(StringComparer.Ordinal);
            if(AssetsEnabled)ReserveLocalAdmissions(draft,batch,limits);
            foreach(var p in batch.Policies)
            {
                var key=Key(p.Kind,p.Region,p.Polity,p.Purpose);
                limits[key]=Math.Max(limits.TryGetValue(key,out var n)?n:0,p.Limit);
            }
            ExcludeHeldWorking(draft,free,batch.CutoffExclusive);
            var claims=new List<Claim>();
            foreach(var name in plans.Keys)
                foreach(var proposal in plans[name].Flows)
                {
                    var c=Authorize(draft,batch,proposal,name,room,limits);
                    if(c!=null && BindCommitment(draft,batch,plans[name],c,limits) &&
                       !RefuseHeldAdvance(draft,batch,proposal))claims.Add(c);
                }
            AddProvisionClaims(draft,batch,plans,claims,room);
            AddRepairRefunds(draft,batch,claims,room);
            claims.Sort((a,b)=>StringComparer.Ordinal.Compare(a.Identity,b.Identity));
            DistrictLimits(batch,free,false);
            foreach(var group in claims.GroupBy(c=>c.Order.Priority).OrderBy(g=>g.Key))
            {
                // Weighted fair filling. Integral physical lots retain their exact
                // payment ratio. Stable identity breaks ties; iteration order has no vote.
                var available=group.ToList();
                while(available.Count>0)
                {
                    var first=available[0];
                    foreach(var c in available)
                        if((BigInteger)(c.Done+1)*first.Target<(BigInteger)(first.Done+1)*c.Target)first=c;
                    if(!TakeLot(first,free,room,limits)||first.Done==first.Target)available.Remove(first);
                }
            }
            if(atlas!=null)
            {
                // Reservation order is independent of district membership.
                var refused=claims.Where(c=>c.CarrierDenied>0).Select(c=>new Fact
                {
                    Topic="carrier_refused",Subject=opening.Routes[c.Order.Route[0]].Origin,Basis=c.Identity,
                    Text={["edge"]=c.Order.Route[0],["kind"]=c.Order.Kind},Numbers={["attempted"]=c.CarrierDenied}
                }).ToList();
                if(refused.Count>0)batch.Facts.Add("carrier_requests",refused);
            }
            DistrictLimits(batch,free,true);
            if(EarnedLivelihood)FundReinvestments(draft,batch,claims);
            foreach(var c in claims.Where(x=>x.Done>0))
            {
                var p=c.Order;var a=draft.Accounts[p.Origin];var pay=draft.Accounts[c.Payer];
                long grain=checked(c.Grain*c.Done),silver=checked(c.Silver*c.Done),people=checked(c.People*c.Done);
                long fiber=checked(c.Fiber*c.Done);a.Fiber-=fiber;a.Grain-=grain;pay.Silver-=silver;a.People-=people;
                RecordConsent(batch,c,silver);
                long ordinaryCost=OwnCashSpent(silver,c.WorkingUsed);
                long usedProceeds=c.Invested+UseCottonCash(pay,ordinaryCost-c.Invested);
                if(EarnedLivelihood&&usedProceeds<ordinaryCost)
                    usedProceeds+=UseDatedIncome(pay,GeneralIncome,ordinaryCost-usedProceeds);
                if(PrivateWorkEnabled && p.Kind=="fiber_trade" && ordinaryCost>usedProceeds)
                {
                    materialCost.TryGetValue(pay.Id,out var previousCost);
                    materialCost[pay.Id]=checked(previousCost+ordinaryCost-usedProceeds);
                }
                if(c.Provision!=null){if(EarnedLivelihood)TakeCommercialStock(a,"grain",grain);SettleProvision(draft,batch,c,grain,silver);continue;}
                if(p.Kind=="migration")a.MigrationOut=checked(a.MigrationOut+people);
                BookDeparture(draft,batch,p,silver,fiber);
                var pool=AddPool(draft,batch,p.Kind,p.Origin,p.Destination,p.Route,c.Back,grain,silver,people,c.Days,p.Purpose,p.Basis,0,fiber,0,p.Authorization);
                if(UsesWorldDay && p.Kind=="loan")RecordContractAdvance(draft,pool);
                if(RepairDelivery(p.Kind)){RemoveKit(a);pool.Load=2;}
                if(c.WorkingUsed>0)UseWorkingCapital(draft,pool,c.WorkingUsed,batch.CutoffExclusive);
                RecordSale(draft,batch,pool,checked(grain+fiber),silver,c.WorkingUsed,usedProceeds);
            }
            foreach(var key in batch.PostedFlows)
                if(draft.FlowPools[key].Kind=="tax") FlowSignal(draft,batch,draft.FlowPools[key],"tax_remitted");
            if(UsesEmployment)RecordAppropriations(draft,batch,plans["public"],room);
        }

        private static FlowPool AddPool(WorldState draft,Batch batch,string kind,string origin,string destination,
            List<string> route,List<string> back,long grain,long silver,long people,int days,string purpose,
            string basis,long underlyingGrain,long fiber=0,long underlyingFiber=0,string authorization="")
        {
            string id=Key("flow",Number(batch.Month),kind,origin,destination,purpose,string.Join("|",route),basis,authorization);
            if(draft.FlowPools.TryGetValue(id,out var existing))
            {
                // Several independent grants may require the same clearing cell.
                // Only the new (unpublished) cell of this batch may accumulate.
                if(existing.BatchId!=batch.Id || existing.Kind!=kind || !existing.ReturnRoute.SequenceEqual(back))
                    throw new InvalidOperationException("Conflicting aggregate identity");
                existing.Grain=checked(existing.Grain+grain);existing.People=checked(existing.People+people);
                existing.Silver=checked(existing.Silver+silver);existing.UnderlyingGrain=checked(existing.UnderlyingGrain+underlyingGrain);
                existing.Fiber=checked(existing.Fiber+fiber);existing.UnderlyingFiber=checked(existing.UnderlyingFiber+underlyingFiber);
                existing.Load=Math.Max(1,checked(existing.Grain+existing.People+existing.Fiber));
                return existing;
            }
            var pool=new FlowPool{Id=id,BatchId=batch.Id,Kind=kind,Origin=origin,Destination=destination,
                Route=new List<string>(route),ReturnRoute=new List<string>(back),Purpose=purpose,Basis=basis,
                Grain=grain,Fiber=fiber,Silver=silver,People=people,UnderlyingGrain=underlyingGrain,UnderlyingFiber=underlyingFiber,
                Authorization=authorization,Load=Math.Max(1,checked(grain+people+fiber)),
                StartMonth=batch.Month,DueMonth=checked(batch.Month+Math.Max(1,(days+29)/30))};
            draft.FlowPools.Add(id,pool);batch.PostedFlows.Add(id);return pool;
        }

        private void Settle(WorldState draft,Batch batch,List<FlowPool> active)
        {
            // V5 supplies only arrivals selected by actual completed travel.
            IEnumerable<FlowPool> due=UsesWorldDay?active:active.Where(p=>p.DueMonth==batch.Month);
            foreach(var old in due)
            {
                var pool=WorldSave.Copy(old);
                pool.Status="settled";pool.SettledMonth=batch.Month;
                draft.FlowPools[pool.Id]=pool;batch.SettledFlows.Add(pool.Id);
                var recipient=draft.Accounts[pool.Destination];
                bool aid=UsesWorldDay && ReceiveReliefGrain(draft,recipient,pool);
                checked{if(!aid)recipient.Grain+=pool.Grain;recipient.People+=pool.People;recipient.Fiber+=pool.Fiber;}
                if(RepairOrder(pool.Kind)||pool.Kind=="repair_refund"||pool.Kind=="repair_payment")
                {
                    SettleRepair(draft,batch,pool);continue;
                }
                if(IsTrade(pool.Kind))
                {
                    if(!aid)ReceiveCommercialStock(draft,pool);
                    int days=pool.ReturnRoute.Sum(id=>opening.Routes[id].TravelDays);
                    AddPool(draft,batch,"payment",pool.Destination,pool.Origin,pool.ReturnRoute,new List<string>(),
                        0,pool.Silver,0,days,pool.Purpose,pool.Id,pool.Grain,0,pool.Fiber);
                    FlowSignal(draft,batch,pool,pool.Fiber>0?"fiber_received":"trade_received");
                    continue;
                }
                if(UsesWorldDay && IsGrant(pool))ReceiveGrant(recipient,pool);
                else recipient.Silver=checked(recipient.Silver+pool.Silver);
                switch(pool.Kind)
                {
                    case "service_access":
                        var service=draft.ServiceAccounts[pool.Basis];
                        if(service.TransitPool!=pool.Id||service.Region!=pool.Origin||service.Target!=pool.Destination||
                            service.ArrivedMonth!=0||pool.Load!=service.FundedGrain)
                            throw new InvalidOperationException("Service passage differs from its funded term");
                        service.ArrivedMonth=batch.Month;
                        ServiceReport(draft,batch,service,"service_support_arrived","arrived",pool.Load);
                        break;
                    case "migration":
                        RecordImmigrants(recipient,old);
                        recipient.MigrationIn=checked(recipient.MigrationIn+pool.People);
                        FlowSignal(draft,batch,pool,"migration_arrived");break;
                    case "payment": FlowSignal(draft,batch,pool,pool.UnderlyingFiber>0?"fiber_paid":"trade_paid");break;
                    case "investment": FlowSignal(draft,batch,pool,"investment_settled");break;
                    case "tax": FlowSignal(draft,batch,pool,"tax_arrived");break;
                    case "relief": FlowSignal(draft,batch,pool,"relief_arrived");break;
                    default: SettleObligation(draft,batch,pool);break;
                }
            }
        }

        private void FlowSignal(WorldState draft,Batch batch,FlowPool pool,string topic)
        {
            var values=new Record();values.Numbers["as_of"]=batch.Month;values.Refs.Add(pool.Id);
            values.Numbers["fiber"]=pool.Kind=="payment"?pool.UnderlyingFiber:pool.Fiber;values.Numbers["amount"]=pool.Silver;values.Numbers["silver"]=pool.Silver;
            values.Numbers["grain"]=pool.Kind=="payment"?pool.UnderlyingGrain:pool.Grain;values.Numbers["people"]=pool.People;
            values.Text["origin"]=pool.Kind=="payment"?pool.Destination:pool.Origin;
            values.Text["destination"]=pool.Kind=="payment"?pool.Origin:pool.Destination;
            values.Text["purpose"]=pool.Purpose;
            if((CompositionEnabled || QualificationTransportEnabled) && topic=="migration_arrived")
                foreach(var part in pool.PeopleGroups)values.Numbers["people_group/"+part.Key]=part.Value;
            if(AssetsEnabled && topic=="migration_arrived")
                values.Numbers["people_by_purpose/"+pool.Purpose]=pool.People;
            // Keep actual consideration traceable when several markets (or fiscal
            // uses) pay the same pair of holders in one period.
            if(topic=="trade_received"||topic=="trade_paid"||topic=="tax_remitted"||topic=="tax_arrived")
            {
                values.Numbers["silver_by_purpose/"+pool.Purpose]=pool.Silver;
                values.Numbers["grain_by_purpose/"+pool.Purpose]=values.N("grain");
                values.Text["purpose_of/"+pool.Id]=pool.Purpose;
            }
            void Report(string source,string destination)
            {AddSignal(draft,batch,new Signal{Sender=source,Recipient=destination,Topic=topic,Values=values},true);}
            if(pool.Kind=="investment"||pool.Kind=="relief"||pool.Kind=="tax")
            {
                bool tax=pool.Kind=="tax";string region=tax?pool.Origin:pool.Destination;
                if(topic=="tax_arrived")values.Numbers["latest_departure_month"]=pool.StartMonth;
                string treasury=tax?pool.Destination:pool.Origin;string pid=treasury.Substring(9);
                values.Text["region"]=region;values.Text["polity"]=pid;
                if(topic=="tax_remitted"){values.Numbers["cumulative_remitted"]=draft.Accounts[region].TaxRemitted;Report("region:"+region,"region:"+region);return;}
                if(!tax)Report(treasury,"region:"+region);
                Report("region:"+region,"polity:"+pid);
            }
            else
            {
                if(pool.Kind=="payment")values.Refs.Add(pool.Basis);
                var merchant=PortMerchant(pool.Origin)?pool.Origin:PortMerchant(pool.Destination)?pool.Destination:null;
                if(merchant!=null&&(pool.Kind=="trade"||pool.Kind=="payment"))
                {
                    topic=pool.Kind=="trade"?"merchant_goods_received":"merchant_payment_received";
                    values.Text["merchant"]=merchant;values.Text["observation_key"]=Key(values.S("origin"),values.S("destination"));
                }
                Report("region:"+draft.Accounts[pool.Origin].Location,"region:"+draft.Accounts[pool.Destination].Location);
            }
        }

        private int TravelDays(string start,string end)
        {
            if(start==end)return 0;
            var pair=(start,end);
            if(administrativeTravel.TryGetValue(pair,out var cached))return cached;
            var costs=new Dictionary<string,int>(StringComparer.Ordinal){{start,0}};
            var visited=new HashSet<string>(StringComparer.Ordinal);
            while(true)
            {
                var nearest=costs.Where(p=>!visited.Contains(p.Key)).OrderBy(p=>p.Value)
                    .ThenBy(p=>p.Key,StringComparer.Ordinal).FirstOrDefault();
                if(nearest.Key==null)return administrativeTravel[pair]=-1;
                if(nearest.Key==end)return administrativeTravel[pair]=nearest.Value;
                visited.Add(nearest.Key);
                foreach(var edge in opening.Routes)
                {
                    var lane=edge.Value;
                    if(lane.Origin!=nearest.Key||blocked.Contains(edge.Key)||!lane.Listed)continue;
                    int next=checked(nearest.Value+lane.TravelDays);
                    if(!costs.TryGetValue(lane.Destination,out var old)||next<old)costs[lane.Destination]=next;
                }
            }
        }

        private void AddSignal(WorldState draft,Batch batch,Signal signal,bool clearing,string observerLocation=null,
            string scopedRecipientLocation=null)
        {
            string from=observerLocation??AddressLocation(signal.Sender),
                   to=scopedRecipientLocation??AddressLocation(signal.Recipient);
            if(signal.Lag<1||string.IsNullOrWhiteSpace(signal.Topic))throw new InvalidOperationException("Invalid publication");
            if(signal.Topic==People.Livelihood.WagePaymentNotice.Topic)
                throw new InvalidOperationException("Only settled payroll can issue a daily wage receipt.");
            if(scopedRecipientLocation==null && (signal.Sender.StartsWith("group:",StringComparison.Ordinal) ||
               (signal.Recipient.StartsWith("group:",StringComparison.Ordinal) &&
                (!WorkerGroupDelivery || signal.Topic!="worker_food_offer" && !(clearing && signal.Topic==WageFoodOutcome)))))
                throw new InvalidOperationException("This publication has no qualified wage-group address");
            if(!clearing && (signal.Topic=="repair_funds_received"||signal.Topic=="repair_materials_received"||signal.Topic=="repair_seller_paid"||signal.Topic=="service_support_arrived"||signal.Topic=="service_suspended"||signal.Topic=="service_performed"||signal.Topic=="merchant_goods_received"||signal.Topic=="merchant_payment_received"||signal.Topic=="muster_ready" || signal.Topic=="relief_arrived" || signal.Topic=="tax_arrived" ||
                signal.Topic=="tax_remitted" || signal.Topic=="investment_settled" || signal.Topic=="trade_received" ||
                signal.Topic=="trade_paid" || IsDepthReceipt(signal.Topic) || signal.Topic=="migration_arrived"))
                throw new InvalidOperationException("Only a physical clearing result may publish "+signal.Topic);
            string group=signal.Values.S("observation_key");
            if(UsesWorldDay && !clearing && signal.Topic==EstateNotice)
                throw new InvalidOperationException("Only the closed census can publish a registered estate notice");
            if(signal.Topic=="investment_settled"||signal.Topic=="relief_arrived")group=signal.Values.S("purpose");
            string key=Key("stat",Number(batch.Month),signal.Sender,signal.Recipient,signal.Topic,group);
            if(draft.SignalPools.TryGetValue(key,out var previous))
            {
                if(!clearing || previous.BatchId!=batch.Id)throw new InvalidOperationException("Duplicate aggregate statistic "+key);
                if(UsesWorldDay)draft.SignalPools[key]=previous=WorldSave.Copy(previous);
                foreach(var name in new[]{"amount","grain","fiber","silver","people"})Add(previous.Values,name,signal.Values.N(name));
                if(signal.Topic=="migration_arrived")
                {
                    if(CompositionEnabled || QualificationTransportEnabled)
                        foreach(var field in signal.Values.Numbers.Where(v=>v.Key.StartsWith("people_group/",StringComparison.Ordinal)))
                            Add(previous.Values,field.Key,field.Value);
                    // Housing return cohorts are independent of whether resident skills are tracked.
                    if(AssetsEnabled)
                        foreach(var field in signal.Values.Numbers.Where(v=>v.Key.StartsWith("people_by_purpose/",StringComparison.Ordinal)))
                            Add(previous.Values,field.Key,field.Value);
                }
                foreach(var name in new[]{"cumulative_remitted","cumulative_repaid","cumulative_collected","principal","paid","latest_departure_month"})
                    if(signal.Values.Numbers.TryGetValue(name,out var n))previous.Values.Numbers[name]=Math.Max(previous.Values.N(name),n);
                if(signal.Values.Text.Keys.Any(k=>k.StartsWith("purpose_of/",StringComparison.Ordinal)))
                {
                    if(previous.Values.S("purpose")!=signal.Values.S("purpose"))previous.Values.Text["purpose"]="mixed";
                    foreach(var pair in signal.Values.Text.Where(k=>k.Key.StartsWith("purpose_of/",StringComparison.Ordinal)))
                        previous.Values.Text.Add(pair.Key,pair.Value);
                    foreach(var pair in signal.Values.Numbers.Where(k=>k.Key.StartsWith("silver_by_purpose/",StringComparison.Ordinal)||
                        k.Key.StartsWith("grain_by_purpose/",StringComparison.Ordinal)))Add(previous.Values,pair.Key,pair.Value);
                }
                foreach(var id in signal.Values.Refs)
                    if(!previous.Values.Refs.Contains(id))previous.Values.Refs.Add(id);
                previous.Values.Refs.Sort(StringComparer.Ordinal);
                return;
            }
            // A settlement statistic records the local party's own delivery. Other
            // reports need a reachable path from the observer who originated them.
            bool localSettlement=clearing && !(signal.Recipient.StartsWith("polity:",StringComparison.Ordinal) &&
                (signal.Topic=="investment_settled"||signal.Topic=="relief_arrived"));
            if(signal.Topic=="service_support_arrived"||signal.Topic=="service_suspended"||signal.Topic=="service_performed"||signal.Topic=="muster_ready"||signal.Topic=="loan_settled"||signal.Topic=="repayment_settled"||signal.Topic=="court_collection_settled")
                localSettlement=from==to;
            int days=localSettlement?0:TravelDays(from,to);
            int lag=Math.Max(signal.Lag,(days+29)/30);
            var observation=new Observation{Id=key,BatchId=batch.Id,Source=signal.Sender,Recipient=signal.Recipient,
                Topic=signal.Topic,SourceMonth=batch.Month,DueMonth=checked(batch.Month+lag),
                Status=days<0?"undeliverable":"pending",Values=WorldSave.Copy(signal.Values)};
            if(localSettlement && signal.Topic=="migration_arrived" && UsesLocalArrivalReports)
            {
                // The actual journey has already ended. This is a handover at
                // the destination, not a second trip from the region of origin.
                int due=checked(batch.CutoffExclusive+LocalHandoverDays);
                observation.Values.Numbers[DailyStatusSent]=batch.CutoffExclusive;
                observation.Values.Numbers[DailyStatusDue]=due;
                observation.DueMonth=BusinessMonthForDay(due);
            }
            if(UsesWorldDay)DispatchPost(observation,batch,signal,localSettlement?to:from,to,days);
            if(UsesWorldDay && clearing && batch.Id==FreightBatch(batch.Month) && observation.Status=="pending")
                observation.Status="unpublished";
            draft.SignalPools.Add(key,observation);
        }

        private void MatureKnowledge(WorldState draft,Batch batch)
        {
            if(UsesWorldDay)IndexPostReceipts(draft,batch);
            // Index already delivered local reports once. A summary must not
            // deliver a withheld report, update knowledge or change its date.
            if(UsesLocalArrivalReports && state.Month>0)
                foreach(var report in LocalArrivalReports(state.Batches[state.Month]))
                    if(report.Status=="received" && report.ReceivedMonth==batch.Month)
                        batch.ReachedStatistics.Add(report.Id);
            foreach(var prior in draft.SignalPools.Values.Where(o=>o.Status=="pending" && o.DueMonth==batch.Month &&
                (!UsesWorldDay || !IsPost(o)) && !IsDailyMigrationReport(o) && !IsDailyArrivalStatusMail(o) && !IsDailyTitleAppearance(o) && !IsDailyWagePayment(o) && !IsDailyRecruitment(o) && !IsTrialMail(o)).ToArray())
            {
                var reached=WorldSave.Copy(prior);
                if((IsScopedContact(prior.Source,prior.Recipient,prior.Topic) &&
                    !MayReceiveScopedContact(draft,prior,batch.Month)) ||
                   (IsControlledTitleMail(prior) && !MayReceiveControlledTitle(draft,prior,batch.Month)))
                {
                    reached.Status="expired";
                    draft.SignalPools[reached.Id]=reached;
                    continue;
                }
                reached.Status="received";reached.ReceivedMonth=batch.Month;
                draft.SignalPools[reached.Id]=reached;batch.ReachedStatistics.Add(reached.Id);
                string key=Key(reached.Recipient,reached.Topic,reached.Source,
                    reached.Topic=="investment_settled"||reached.Topic=="relief_arrived"?reached.Values.S("purpose"):reached.Values.S("observation_key"));
                if(!draft.Known.TryGetValue(key,out var old)||old.SourceMonth<reached.SourceMonth)draft.Known[key]=reached;
            }
        }
    }
}
