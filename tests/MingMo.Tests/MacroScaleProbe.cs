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
        public static int Main(string[] args)
        {
            long multiplier=1,assetMultiplier=1,basePeople=10000;int months=6,extraRegions=0,startYear=1627;bool assetsEnabled=false,preserve=false,feedback=false;string outFile=null,scenario="ordinary";
            for(int i=0;i<args.Length;i++)switch(args[i]) {
                case "--population-multiplier":multiplier=long.Parse(args[++i]);break;
                case "--asset-multiplier":assetMultiplier=long.Parse(args[++i]);break;
                case "--base-people-per-region":basePeople=long.Parse(args[++i]);break;
                case "--months":months=int.Parse(args[++i]);break;
                case "--extra-active-regions":extraRegions=int.Parse(args[++i]);break;
                case "--building-assets":assetsEnabled=true;break;
                case "--preserve-opening-quantities":preserve=true;break;
                case "--feedback-candidates":feedback=true;break;
                case "--scenario":scenario=args[++i];break;
                case "--start-year":startYear=int.Parse(args[++i]);break;
                case "--out":outFile=args[++i];break;
                default:throw new ArgumentException("Unknown probe option "+args[i]);
            }
            if(multiplier<1||assetMultiplier<1||basePeople<1||months<1||outFile==null)throw new ArgumentException("Positive scale, horizon and output required");
            var options=new WorldOptions{Seed=0,StartYear=startYear,Shock=scenario=="pressure",HistoryEnabled=scenario=="pressure",Details=false,Profile=scenario=="pressure"?"jianghuai_shallow_storage":"standard"};
            if(assetsEnabled){options.Parameters["building_assets"]=new Record();options.Parameters["building_assets"].Numbers["enabled"]=1;}
            if(feedback){foreach(string domain in new[]{"cabinet_opportunity","repair_procurement","outcome_feedback"}){options.Parameters[domain]=new Record();options.Parameters[domain].Numbers["enabled"]=1;}options.Parameters["repair_procurement"].Text["mode"]="purchase";}
            var smoke=Geography.Create(options);var standard=Game.Open(options);var adapter=new World(smoke,options,FormalRules());
            if(standard.StateHash()!=adapter.StateHash())throw new InvalidOperationException("Public constructor did not reproduce the formal Game assembly at opening");
            var opening=Geography.Create(options);AddSyntheticActiveRegions(opening,extraRegions);long originalPeople=opening.Regions.Values.Sum(r=>r.People);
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
            if(!preserve||extraRegions>0||assetMultiplier!=1)opening.Metadata.Text["qa_scale_scope"]="synthetic_public_opening_quantity_probe_not_historical_population";
            byte[] openingBytes=JsonSerializer.SerializeToUtf8Bytes(opening,Json);
            var process=Process.GetCurrentProcess();long allocated0=GC.GetTotalAllocatedBytes(false);
            var init=Stopwatch.StartNew();var world=new World(opening,options,FormalRules());init.Stop();
            var before=world.State;var initialCounts=Counts(before);before=null;
            var monthly=new List<object>();var milliseconds=new List<double>();double advanceMilliseconds=0;string splitSave=null;int splitMonth=months/2;
            for(int month=1;month<=months;month++){
                var step=Stopwatch.StartNew();world.AdvanceTo(checked(month*30));step.Stop();advanceMilliseconds+=step.Elapsed.TotalMilliseconds;milliseconds.Add(step.Elapsed.TotalMilliseconds);
                var read=Stopwatch.StartNew();var sample=world.State;read.Stop();
                monthly.Add(new{month,advance_ms=step.Elapsed.TotalMilliseconds,snapshot_read_ms=read.Elapsed.TotalMilliseconds,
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
            var report=new {
                schema="mingmo.headless-quantity-probe/1",rules=SourceIdentity.Sha256,
                scope="Synthetic quantity-only public Opening/World; formal seven domain handlers; no model/player/UI",
                monthly,latency=new{samples=months,p50_ms=Percentile(.50),p95_ms=Percentile(.95),p99_ms=Percentile(.99),max_ms=sorted.Last(),method="nearest-rank; no warmup; snapshot reads outside advance timer; GC effects remain"},
                replay=new{split_month=splitMonth,equal_final_state=splitEqual,replay_ms=replayMilliseconds,requires_same_custom_opening=true},
                workload=new{scenario,start_year=startYear,preserve_opening_quantities=preserve,feedback_candidates=feedback},
                wakeup_backoff_scope="No wakeup, throttling or backoff implementation tested. Zero due pools in these samples does not prove no omitted obligations.",
                population_multiplier=multiplier,asset_multiplier=assetMultiplier,base_people_per_region=basePeople,
                original_game_opening_people=originalPeople,initial_people=opening.Regions.Values.Sum(r=>r.People),final_resident_people=state.Accounts.Values.Sum(a=>a.People),
                active_regions=opening.Regions.Count,directional_routes=opening.Routes.Count,
                physical_corridors=opening.Routes.Values.Select(r=>r.Corridor==""?r.Id:r.Corridor).Distinct().Count(),
                stock_resource_kind_count=stockKinds.Count,stock_resource_kinds=stockKinds,
                low_frequency_background_status="No separate uncontacted/background region API measured in this source; all existing 19 regions active",
                extra_active_regions=extraRegions,map_expansion_status=extraRegions>0?"Explicit synthetic active topology accepted through public Opening/World; no dormant/contact-triggered activation tested":"No map expansion in this quantity series; see separate explicit topology probe",
                months,day=state.Day,building_axis=assetsEnabled?"explicit existing asset opening quantities scaled":"unmeasured; asset option not enabled",
                explicit_asset_declarations=declarations,opening_sha256=Sha(openingBytes),
                init_wall_ms=init.Elapsed.TotalMilliseconds,advance_wall_ms=advanceMilliseconds,save_wall_ms=saveWatch.Elapsed.TotalMilliseconds,
                peak_working_set_through_advance_bytes=advancePeak,peak_working_set_including_export_bytes=process.PeakWorkingSet64,
                managed_allocated_bytes=GC.GetTotalAllocatedBytes(false)-allocated0,managed_live_bytes=GC.GetTotalMemory(false),
                standard_save_bytes=Encoding.UTF8.GetByteCount(save),standard_save_semantics="Replay header plus inputs/result identity, not a full materialized state snapshot",
                full_state_export_bytes=full.Length,initial_records=initialCounts,final_records=finalCounts,
                state_sha256=world.StateHash(),acceptance_threshold="None invented; raw measurements only"
            };
            File.WriteAllText(outFile,JsonSerializer.Serialize(report,Json)+"\n");Console.WriteLine(JsonSerializer.Serialize(report,Json));return 0;
        }
    }
}
