using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MingMo.Core;

namespace MingMo.Tests
{
    // Headless measurement only. Quantity overrides are synthetic opening data, never a second simulator.
    public static class MacroScaleProbe
    {
        static readonly JsonSerializerOptions Json=new JsonSerializerOptions{IncludeFields=true};
        internal static IEnumerable<DomainRule> FormalRules()
        {
            yield return new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("history","history/1",History.Initial,History.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan){ImplementationId=SourceIdentity.Sha256};
            yield return new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan){ImplementationId=SourceIdentity.Sha256};
        }
        static object Member(object value,string name)
        { var t=value.GetType();return t.GetField(name)?.GetValue(value)??t.GetProperty(name)?.GetValue(value); }
        static string PublicConstant(Type type,string name)
        { return type.GetField(name,BindingFlags.Public|BindingFlags.Static)?.GetRawConstantValue() as string; }
        static string ConfigureBaseline(ref WorldOptions options,string requested,out World standard,out bool apiAvailable)
        {
            var type=typeof(Game);
            var prepare=type.GetMethod("PrepareNewOptions",BindingFlags.Public|BindingFlags.Static,null,
                new[]{typeof(WorldOptions),typeof(string)},null);
            var openNew=type.GetMethod("OpenNew",BindingFlags.Public|BindingFlags.Static,null,
                new[]{typeof(WorldOptions),typeof(string)},null);
            var current=PublicConstant(type,"CurrentBaseline");
            var legacy=PublicConstant(type,"LegacyBaseline");
            apiAvailable=prepare!=null&&openNew!=null&&current!=null&&legacy!=null;
            if(!apiAvailable)
            {
                if(requested=="daily-livelihood-v1")
                    throw new NotSupportedException("This source revision does not expose Game.PrepareNewOptions/OpenNew; daily-livelihood-v1 is unsupported here.");
                if(requested!="auto"&&requested!="monthly-legacy")
                    throw new NotSupportedException("This source revision only supports its original monthly-legacy opening.");
                standard=Game.Open(options);
                return "monthly-legacy";
            }
            var effective=requested=="auto"?current:requested;
            if(effective!=current&&effective!=legacy&&effective!=PublicConstant(type,"QualificationBaseline")&&
               effective!=PublicConstant(type,"EmploymentBaseline"))
                throw new NotSupportedException("Unsupported world baseline: "+effective);
            options=(WorldOptions)prepare.Invoke(null,new object[]{options,effective});
            standard=(World)openNew.Invoke(null,new object[]{options,effective});
            var read=type.GetMethod("ReadBaseline",BindingFlags.Public|BindingFlags.Static,null,
                new[]{typeof(WorldOptions)},null);
            if(read==null||(string)read.Invoke(null,new object[]{options})!=effective)
                throw new InvalidOperationException("Prepared options do not preserve the requested world baseline.");
            return effective;
        }
        static object DailyRationReceipt(World world,string region)
        {
            var method=typeof(World).GetMethod("ReadDailyHouseholdRation",BindingFlags.Public|BindingFlags.Instance,
                null,new[]{typeof(string)},null);
            if(method==null)return null;
            var fact=method.Invoke(world,new object[]{region});
            if(fact==null)return null;
            var numbers=(IDictionary)Member(fact,"Numbers");
            return new{region,day=Convert.ToInt64(numbers["day"]),need=Convert.ToInt64(numbers["need"]),
                consumed=Convert.ToInt64(numbers["consumed"]),shortfall=Convert.ToInt64(numbers["shortfall"])};
        }
        static List<object> AssetValues(WorldState s)
        {
            var field=typeof(WorldState).GetField("Assets");var list=new List<object>();
            if(field==null)return list;
            foreach(var item in (IEnumerable)field.GetValue(s))list.Add(Member(item,"Value"));
            return list;
        }
        static string Sha(byte[] data)
        { using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(data)).Replace("-","").ToLowerInvariant(); }
        static object Counts(WorldState s)
        {
            var rows=s.Domains.ToDictionary(p=>p.Key,p=>p.Value.Rows.Count);
            var environment=s.Domains["environment"];
            var assets=AssetValues(s);
            var groups=s.Batches.Count==0?Array.Empty<Fact>():s.Batches[s.Month].Facts["environment"].Where(f=>f.Topic=="group_pressure").ToArray();
            var categories=new[]{"infirm","strained","recovering","stable_people"};
            foreach(var f in groups)if(categories.All(f.Numbers.ContainsKey)&&categories.Sum(k=>f.N(k))!=f.N("actual_people"))throw new InvalidOperationException("Pressure categories are not a subset partition");
            return new {
                accounts=s.Accounts.Count,domains=s.Domains.Count,domain_rows_by_domain=rows,
                domain_rows=rows.Values.Sum(),periods=s.Batches.Count,
                period_facts=s.Batches.Values.Sum(b=>b.Facts.Values.Sum(v=>v.Count)),
                period_posted_pools=s.Batches.Values.Sum(b=>b.PostedFlows.Count),
                period_settled_pools=s.Batches.Values.Sum(b=>b.SettledFlows.Count),
                flow_pools=s.FlowPools.Count,signal_pools=s.SignalPools.Count,known_cells=s.Known.Count,
                credits=s.Credits.Count,rent_claims=s.RentClaims.Count,paid_service_cohorts=s.ServiceAccounts.Count,
                age_cohort_records=environment.Rows.Keys.Count(k=>k.StartsWith("social_age/",StringComparison.Ordinal)),
                training_cohort_records=environment.Rows.Keys.Count(k=>k.StartsWith("social_training/",StringComparison.Ordinal)),
                pending_qualification_records=environment.Rows.Keys.Count(k=>k.StartsWith("social_pending/",StringComparison.Ordinal)),
                pressure_region_records=groups.Length,population_category_cells=groups.Sum(f=>categories.Count(f.Numbers.ContainsKey)),
                asset_interface_present=typeof(WorldState).GetField("Assets")!=null,asset_stock_records=assets.Count,
                asset_family_count=assets.Select(a=>(string)Member(a,"Family")).Distinct().Count(),
                asset_segment_count=assets.Select(a=>(string)Member(a,"Segment")).Where(k=>k!="").Distinct().Count(),
                asset_quantity=assets.Sum(a=>Convert.ToInt64(Member(a,"Sound"))+Convert.ToInt64(Member(a,"Damaged"))+Convert.ToInt64(Member(a,"Destroyed"))+Convert.ToInt64(Member(a,"Repairing"))+Convert.ToInt64(Member(a,"Rebuilding")))
            };
        }
        static void AddSyntheticActiveRegions(Opening opening,int count)
        {
            if(count==0)return;
            // This is explicit active opening data, not a contact-triggered or historical map activation.
            var template=opening.Regions["central_plains"];
            for(int i=1;i<=count;i++) {
                string id="qa_active_"+i;
                var r=JsonSerializer.Deserialize<RegionSpec>(JsonSerializer.Serialize(template,Json),Json);
                r.Id=id;r.Label="Synthetic active expansion probe "+i;
                foreach(string key in r.Text.Keys.ToArray())r.Text[key]=r.Text[key].Replace(template.Id,id);
                r.MarketContacts=new List<string>{template.Id};
                foreach(string family in new[]{"housing","granary","public_service","waterworks"}) {
                    string prefix="asset/"+family+"/";
                    if(r.Numbers.ContainsKey(prefix+"opening"))r.Text[prefix+"basis"]="qa/synthetic-opening/"+id+"/"+family;
                }
                opening.Regions.Add(id,r);
                foreach(var h in opening.PrivateHolders.Values.Where(h=>h.Region==template.Id).ToArray()) {
                    string holder=h.Id.Replace(template.Id,id);opening.PrivateHolders.Add(holder,new PrivateHolder{Id=holder,Region=id,Role=h.Role,OpeningSilver=h.OpeningSilver});
                }
                foreach(bool reverse in new[]{false,true}) {
                    string from=reverse?template.Id:id,to=reverse?id:template.Id,key=from+">"+to;
                    opening.Routes.Add(key,new RouteSpec{Id=key,Origin=from,Destination=to,Corridor="qa_probe_corridor_"+i,Capacity=1,TravelDays=2});
                }
            }
            OpeningEvidence.Apply(opening);
        }
        // Keep the real population and split only the recorded occupational composition.
        // Use the same eligibility bound applied by PopulationOpening.Configure.
        static void ConfigureCensus(WorldOptions options)
        {
            var composition=new Record{Numbers={["enabled"]=1,["systematic_migration_sampling"]=1}};
            foreach(var r in Geography.Create(options).Regions.Values)
            {
                long dependents=checked(r.People*r.N("dependent_share_bp"))/10000;
                long qualified=checked((r.People-dependents)*r.N("initial_qualified_bp"))/10000;
                composition.Numbers["initial_clerical/"+r.Id]=qualified/2;
            }
            options.Parameters.Add("population_composition",composition);
        }
        static void AddCorridors(Opening opening,int count)
        {
            if(count==0)return;
            var ids=opening.Regions.Keys.OrderBy(id=>id,StringComparer.Ordinal).ToArray();
            for(int i=0;i<ids.Length;i++)
            for(int j=i+1;j<ids.Length;j++)
            {
                string a=ids[i],b=ids[j];
                if(opening.Routes.ContainsKey(a+">"+b)||opening.Routes.ContainsKey(b+">"+a))continue;
                foreach(var source in new[]{a,b})
                {
                    string destination=source==a?b:a,key=source+">"+destination;
                    var edge=new RouteSpec{Id=key,Origin=source,Destination=destination,
                        Corridor=a+":"+b,Capacity=1,TravelDays=2};
                    edge.Text["route_transport_class"]="overland";
                    opening.Routes.Add(key,edge);
                    opening.Regions[source].MarketContacts.Add(destination);
                }
                if(--count==0){OpeningEvidence.Apply(opening);return;}
            }
            throw new ArgumentException("Too many extra pairs for the available regions.");
        }
        // Timings are collected separately. This reads the already copied month-end snapshot.
        static object Workload(WorldState s)
        {
            int m=s.Month;
            var b=s.Batches[m];
            var current=s.FlowPools.Values.Where(p=>p.StartMonth==m).ToArray();
            var used=current.SelectMany(p=>p.Route).Distinct(StringComparer.Ordinal).Count();
            // Use reflection for fields added since monthly-legacy, as in the older probe.
            int Positive(object item,string key)
            {
                var rows=Member(item,key) as IDictionary;
                return rows==null?0:rows.Values.Cast<object>().Count(x=>Convert.ToInt64(x)>0);
            }
            int PositiveRows(string prefix)=>s.Domains["environment"].Rows
                .Count(p=>p.Key.StartsWith(prefix,StringComparison.Ordinal)&&p.Value.N("count")>0);
            return new {
                resident_census_cells=b.Regions.Values.Sum(r=>Positive(r,"ResidentGroups")),
                inbound_migration_cells=s.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.SettledMonth==m)
                    .Sum(p=>Positive(p,"PeopleGroups")),
                age_cohorts=PositiveRows("social_age/"),training_cohorts=PositiveRows("social_training/"),
                qualification_cohorts=PositiveRows("social_pending/"),
                used_route_directions=used,posted_transports=current.Length,
                transport_due=s.FlowPools.Values.Count(p=>p.DueMonth==m),
                transport_settled=s.FlowPools.Values.Count(p=>p.SettledMonth==m),
                transport_overdue_by_months=s.FlowPools.Values.Where(p=>p.Status=="in_transit"&&p.DueMonth<=m)
                    .Select(p=>m-p.DueMonth).DefaultIfEmpty(0).Max(),
                account_count=s.Accounts.Count,fact_count=b.Facts.Values.Sum(x=>x.Count)
            };
        }
        // Reconstruct from immutable requests and actual office dispositions, never from an
        // inferred office capacity. Received mail still lacking a disposition is right-censored.
        static object Office(WorldState s)
        {
            var requests=s.SignalPools.Values.Where(o=>o.Topic=="arrival_status_review_request" &&
                o.Status=="received" && o.Values.N("received_day")>0)
                .OrderBy(o=>o.Id,StringComparer.Ordinal).ToArray();
            var outcomes=s.Batches.Values.SelectMany(b=>b.Facts.Values).SelectMany(x=>x)
                .Where(f=>f.Topic=="arrival_status_review_performed" ||
                    (f.Topic=="arrival_status_review_booking_disposition" &&
                     (f.S("status")=="released"||f.S("status")=="expired")))
                .ToLookup(f=>(f.S("ticket"),f.S("change")));
            var cases=requests.Select(o=>{
                var matches=outcomes[(o.Values.S("ticket"),o.Values.S("change"))]
                    .Where(f=>f.Refs.Contains(o.Id)||f.S("request")==o.Id).ToArray();
                if(matches.Length>1)throw new InvalidDataException("Duplicate office outcome for "+o.Id);
                var result=matches.SingleOrDefault();
                long received=o.Values.N("received_day");
                string status=result==null?"unresolved":result.Topic=="arrival_status_review_performed"?"performed":result.S("status");
                long? closed=result==null?(long?)null:result.N("day");
                if(received>s.Day || closed<received || (closed==received&&status!="expired") || closed>s.Day)
                    throw new InvalidDataException("Office disposition has a noncausal date");
                return new{request=o.Id,office=o.Recipient,received,closed,status,
                    observed_wait_days=(closed??s.Day)-received};
            }).ToArray();
            var periods=Enumerable.Range(1,s.Month).Select(month=>{
                int first=(month-1)*30,end=month*30;
                var entering=cases.Where(x=>x.received<=first && (!x.closed.HasValue || x.closed>first)).ToArray();
                int intake=cases.Count(x=>x.received>first && x.received<=end);
                var resolved=cases.Where(x=>x.closed>first&&x.closed<=end).ToArray();
                int remaining=cases.Count(x=>x.received<=end&&(!x.closed.HasValue || x.closed>end));
                if(entering.Length+intake!=remaining+resolved.Length)
                    throw new InvalidDataException("Unbalanced review queue");
                return new{month,carried_in=entering.Length,intake,performed=resolved.Count(x=>x.status=="performed"),
                    released=resolved.Count(x=>x.status=="released"),expired=resolved.Count(x=>x.status=="expired"),
                    cleared_from_carried=entering.Count(x=>x.closed<=end),remaining};
            }).ToArray();
            long? MaxWait(string status)=>cases.Where(x=>x.status==status).Select(x=>(long?)x.observed_wait_days).Max();
            var due=s.SignalPools.Values.Where(o=>o.Topic=="arrival_status_review_request"&&
                o.Values.N("due_day")>0&&o.Values.N("due_day")<=s.Day).GroupBy(o=>o.Values.N("due_day"))
                .OrderBy(g=>g.Key).Select(g=>new{day=g.Key,count=g.Count()}).ToArray();
            return new{scope="Daily status-review requests. Wait from receipt to performed, released or expired at office. Unresolved ages censored at horizon. Due mail is distinct from office capacity.",
                due,cases,periods,longest_performed_wait_days=MaxWait("performed"),
                oldest_unresolved_days=MaxWait("unresolved")};
        }
        public static int Main(string[] args)
        {
            long multiplier=1,assetMultiplier=1,basePeople=10000;int months=6,extraCorridors=0,extraRegions=0,startYear=1627;bool detailed=false,checkpoints=false,dayTiming=false,assetsEnabled=false,preserve=false,feedback=false;string outFile=null,scenario="ordinary",requestedBaseline="auto";
            for(int i=0;i<args.Length;i++)switch(args[i]) {
                case "--population-multiplier":multiplier=long.Parse(args[++i]);break;
                case "--asset-multiplier":assetMultiplier=long.Parse(args[++i]);break;
                case "--base-people-per-region":basePeople=long.Parse(args[++i]);break;
                case "--months":months=int.Parse(args[++i]);break;
                case "--extra-active-regions":extraRegions=int.Parse(args[++i]);break;
                case "--detailed-census":detailed=true;break;
                case "--extra-corridors":extraCorridors=int.Parse(args[++i]);break;
                case "--day-checkpoints":checkpoints=true;break;
                case "--day-timing":dayTiming=true;break;
                case "--building-assets":assetsEnabled=true;break;
                case "--preserve-opening-quantities":preserve=true;break;
                case "--feedback-candidates":feedback=true;break;
                case "--scenario":scenario=args[++i];break;
                case "--start-year":startYear=int.Parse(args[++i]);break;
                case "--world-baseline":requestedBaseline=args[++i];break;
                case "--out":outFile=args[++i];break;
                default:throw new ArgumentException("Unknown probe option "+args[i]);
            }
            if(multiplier<1||assetMultiplier<1||basePeople<1||months<1||outFile==null)throw new ArgumentException("Positive scale, horizon and output required");
            var options=new WorldOptions{Seed=0,StartYear=startYear,Shock=scenario=="pressure",HistoryEnabled=scenario=="pressure",Details=false,Profile=scenario=="pressure"?"jianghuai_shallow_storage":"standard"};
            if(assetsEnabled){options.Parameters["building_assets"]=new Record();options.Parameters["building_assets"].Numbers["enabled"]=1;}
            if(feedback){foreach(string domain in new[]{"cabinet_opportunity","repair_procurement","outcome_feedback"}){options.Parameters[domain]=new Record();options.Parameters[domain].Numbers["enabled"]=1;}options.Parameters["repair_procurement"].Text["mode"]="purchase";}
            if(detailed)ConfigureCensus(options);
            if(checkpoints)
            {
                var key=PublicConstant(typeof(World),"DailyPhaseCheckpointOption");
                if(key==null)throw new NotSupportedException("No daily checkpoint support");
                options.Parameters[key]=new Record{Numbers={["enabled"]=1}};
            }
            World standard;bool baselineApiAvailable;
            string effectiveBaseline=ConfigureBaseline(ref options,requestedBaseline,out standard,out baselineApiAvailable);
            var smoke=Geography.Create(options);var adapter=new World(smoke,options,FormalRules());
            if(standard.StateHash()!=adapter.StateHash())throw new InvalidOperationException("Public constructor did not reproduce the formal Game assembly at opening");
            var opening=Geography.Create(options);long originalPeople=opening.Regions.Values.Sum(r=>r.People);
            AddSyntheticActiveRegions(opening,extraRegions);
            AddCorridors(opening,extraCorridors);
            if(!preserve)foreach(var r in opening.Regions.Values)r.People=checked(basePeople*multiplier);
            int declarations=0;
            if(assetsEnabled) {
                if(typeof(WorldState).GetField("Assets")==null)throw new NotSupportedException("No public asset interface; building scale is unmeasured at this source");
                foreach(var r in opening.Regions.Values)foreach(string family in new[]{"housing","granary","public_service","waterworks"}) {
                    string key="asset/"+family+"/opening";
                    if(r.Numbers.TryGetValue(key,out var n)){r.Numbers[key]=checked(n*assetMultiplier);declarations++;}
                }
                if(declarations==0)throw new NotSupportedException("No explicit asset opening declarations; building scale is unmeasured");
            }
            if(!preserve||extraRegions>0||extraCorridors>0||assetMultiplier!=1)opening.Metadata.Text["qa_scale_scope"]="synthetic_public_opening_quantity_probe_not_historical_population";
            object dailyFoodSmoke=null;
            if(effectiveBaseline!="monthly-legacy") {
                var receiptWorld=new World(opening,options,FormalRules());
                var dayReceipts=new List<object>();
                foreach(int day in new[]{1,2}) {
                    receiptWorld.AdvanceTo(day);
                    var receipt=DailyRationReceipt(receiptWorld,"jianghuai");
                    if(receipt==null||Convert.ToInt32(Member(receipt,"day"))!=day)
                        throw new InvalidOperationException("New daily baseline did not expose the requested D"+day+" ration receipt.");
                    dayReceipts.Add(receipt);
                }
                dailyFoodSmoke=new{api="ReadDailyHouseholdRation",region="jianghuai",receipts=dayReceipts,
                    scope="Separate startup receipt probe; not included in scale timing."};
            } else {
                dailyFoodSmoke=new{api=baselineApiAvailable?"available_but_disabled":"not_in_this_source_revision",
                    region="jianghuai",receipts=new object[]{null,null},
                    scope="Legacy opening; no daily household ration claimed."};
            }
            byte[] openingBytes=JsonSerializer.SerializeToUtf8Bytes(opening,Json);
            var process=Process.GetCurrentProcess();long allocated0=GC.GetTotalAllocatedBytes(false);
            var init=Stopwatch.StartNew();var world=new World(opening,options,FormalRules());init.Stop();
            int initialSave=Encoding.UTF8.GetByteCount(world.Save());
            var before=world.State;var initialCounts=Counts(before);before=null;
            var monthly=new List<object>();var milliseconds=new List<double>();double advanceMilliseconds=0;string splitSave=null;int splitMonth=months/2;
            var ordinary=new List<double>();var cutoff=new List<double>();
            for(int month=1;month<=months;month++){
                int end=checked(month*30);
                double elapsed=0;
                for(int day=dayTiming?end-29:end;day<=end;day++){
                    var step=Stopwatch.StartNew();world.AdvanceTo(day);step.Stop();
                    elapsed+=step.Elapsed.TotalMilliseconds;
                    if(dayTiming)(day==end?cutoff:ordinary).Add(step.Elapsed.TotalMilliseconds);
                }
                advanceMilliseconds+=elapsed;milliseconds.Add(elapsed);
                var read=Stopwatch.StartNew();var sample=world.State;read.Stop();
                process.Refresh();
                monthly.Add(new{month,load=Workload(sample),peak_bytes=process.PeakWorkingSet64,advance_ms=elapsed,snapshot_read_ms=read.Elapsed.TotalMilliseconds,
                    due_unsettled_transport=sample.FlowPools.Values.Count(x=>x.Status=="in_transit"&&x.DueMonth<=month),
                    normal_in_transit=sample.FlowPools.Values.Count(x=>x.Status=="in_transit"&&x.DueMonth>month),
                    due_undelivered_statistics=sample.SignalPools.Values.Count(x=>x.Status=="pending"&&x.DueMonth<=month),
                    normal_pending_statistics=sample.SignalPools.Values.Count(x=>x.Status=="pending"&&x.DueMonth>month),
                    intentionally_withheld_statistics=sample.SignalPools.Values.Count(x=>x.Status=="withheld")});
                if(month==splitMonth)splitSave=world.Save();
            }
            process.Refresh();long advancePeak=process.PeakWorkingSet64;
            var state=world.State;var finalCounts=Counts(state);
            var saveWatch=Stopwatch.StartNew();string save=world.Save();saveWatch.Stop();
            byte[] full=JsonSerializer.SerializeToUtf8Bytes(state,Json);process.Refresh();
            var stockKinds=new SortedSet<string>(new[]{"grain","silver","fiber","bast_fiber","yarn","cloth","care_medicine"},StringComparer.Ordinal);
            foreach(var a in state.Accounts.Values)foreach(string key in a.SectorStock.Keys)stockKinds.Add(key);
            bool splitEqual=false;double replayMilliseconds=0;
            if(splitSave!=null){var replay=Stopwatch.StartNew();var restored=World.Load(splitSave,opening,options,FormalRules());restored.AdvanceTo(months*30);replay.Stop();replayMilliseconds=replay.Elapsed.TotalMilliseconds;splitEqual=restored.StateHash()==world.StateHash();if(!splitEqual)throw new InvalidOperationException("same-opening split save drift");}
            var sorted=milliseconds.OrderBy(x=>x).ToArray();
            double Percentile(double q)=>sorted[Math.Max(0,(int)Math.Ceiling(q*sorted.Length)-1)];
            object DayLatency(List<double> values)
            {
                values.Sort();
                double Rank(double q)=>values[(int)Math.Ceiling(q*values.Count)-1];
                return new {samples=values.Count,p50_ms=Rank(.50),p95_ms=Rank(.95),max_ms=values.Last()};
            }
            var report=new {
                schema="mingmo.headless-quantity-probe/1",rules=SourceIdentity.Sha256,
                scope="Public Opening/World with selected workload; formal seven domain handlers; no model/player/UI",
                world_baseline=effectiveBaseline,baseline_requested=requestedBaseline,baseline_api_available=baselineApiAvailable,
                new_game_profile_entry=baselineApiAvailable?"Game.PrepareNewOptions + Game.OpenNew":"original Game.Open legacy constructor",
                daily_food_startup_receipts=dailyFoodSmoke,
                day_latency=dayTiming?new {ordinary=DayLatency(ordinary),month_end=DayLatency(cutoff),
                    method="nearest-rank per AdvanceTo(day); month totals sum 30 calls; snapshots excluded"}:null,
                monthly,latency=new{samples=months,p50_ms=Percentile(.50),p95_ms=Percentile(.95),p99_ms=Percentile(.99),max_ms=sorted.Last(),method="nearest-rank; no warmup; snapshot reads outside advance timer; GC effects remain"},
                replay=new{split_month=splitMonth,equal_final_state=splitEqual,replay_ms=replayMilliseconds,requires_same_custom_opening=true},
                office=Office(state),
                workload=new{scenario,start_year=startYear,day_checkpoints=checkpoints,extra_corridors=extraCorridors,detailed_census=detailed,preserve_opening_quantities=preserve,feedback_candidates=feedback},
                wakeup_backoff_scope="No wakeup, throttling or backoff implementation tested. Zero due pools in these samples does not prove no omitted obligations.",
                population_multiplier=multiplier,asset_multiplier=assetMultiplier,base_people_per_region=basePeople,
                original_game_opening_people=originalPeople,initial_people=opening.Regions.Values.Sum(r=>r.People),final_resident_people=state.Accounts.Values.Sum(a=>a.People),
                active_regions=opening.Regions.Count,directional_routes=opening.Routes.Count,
                physical_corridors=opening.Routes.Values.Select(r=>r.Corridor==""?r.Id:r.Corridor).Distinct().Count(),
                stock_resource_kind_count=stockKinds.Count,stock_resource_kinds=stockKinds,
                low_frequency_background_status="No dormant map activation measured. All loaded regions active.",
                extra_active_regions=extraRegions,map_expansion_status=(extraRegions>0||extraCorridors>0)?"Explicit synthetic active topology accepted through public Opening/World; no dormant/contact-triggered activation tested":"No map expansion in this quantity series; see separate explicit topology probe",
                months,day=state.Day,building_axis=assetsEnabled?"explicit existing asset opening quantities scaled":"unmeasured; asset option not enabled",
                explicit_asset_declarations=declarations,opening_sha256=Sha(openingBytes),
                init_wall_ms=init.Elapsed.TotalMilliseconds,advance_wall_ms=advanceMilliseconds,save_wall_ms=saveWatch.Elapsed.TotalMilliseconds,
                peak_working_set_through_advance_bytes=advancePeak,peak_working_set_including_export_bytes=process.PeakWorkingSet64,
                managed_allocated_bytes=GC.GetTotalAllocatedBytes(false)-allocated0,managed_live_bytes=GC.GetTotalMemory(false),
                initial_save_bytes=initialSave,save_growth_bytes=Encoding.UTF8.GetByteCount(save)-initialSave,
                standard_save_bytes=Encoding.UTF8.GetByteCount(save),split_save_bytes=splitSave==null?(int?)null:Encoding.UTF8.GetByteCount(splitSave),standard_save_semantics=checkpoints?"Materialized daily checkpoint":"Replay header plus inputs/result identity, not a full materialized state snapshot",
                full_state_export_bytes=full.Length,initial_records=initialCounts,final_records=finalCounts,
                state_sha256=world.StateHash(),acceptance_threshold="None invented; raw measurements only"
            };
            File.WriteAllText(outFile,JsonSerializer.Serialize(report,Json)+"\n");Console.WriteLine(JsonSerializer.Serialize(report,Json));return 0;
        }
    }
}
