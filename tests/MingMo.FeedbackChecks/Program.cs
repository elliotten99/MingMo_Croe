using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using MingMo.Core;

namespace MingMo.FeedbackChecks
{
    // Independent custody identities and a real Game observation runner. No domain rules here.
    internal static class Program
    {
        static readonly JsonSerializerOptions Json=new JsonSerializerOptions{IncludeFields=true};
        static readonly List<string> failures=new List<string>();
        static long assertions;
        static void Check(bool ok,string why){assertions++;if(!ok)failures.Add(why);}
        static long[] Totals(IEnumerable<Account> accounts,IEnumerable<FlowPool> transit)
        {
            var a=accounts.ToArray();var p=transit.ToArray();
            return new[]{a.Sum(x=>x.Silver)+p.Sum(x=>x.Silver),a.Sum(x=>x.Grain)+p.Sum(x=>x.Grain),
                a.Sum(x=>x.People)+p.Sum(x=>x.People),a.Sum(x=>x.Fiber)+p.Sum(x=>x.Fiber),
                a.Sum(x=>x.BastFiber),a.Sum(x=>x.Yarn),a.Sum(x=>x.Cloth)};
        }
        static void Ledger(WorldState state,WorldState opening)
        {
            long[] initial=Totals(opening.Accounts.Values,opening.FlowPools.Values);
            foreach(var entry in state.Batches) {
                int m=entry.Key;var b=entry.Value;
                var accounts=(state.Batches.TryGetValue(m+1,out var next)?next.OpeningBalances:state.Accounts).Values.ToArray();
                var transit=state.FlowPools.Values.Where(p=>p.StartMonth<=m&&(p.SettledMonth==0||p.SettledMonth>m));
                long[] total=Totals(accounts,transit);
                long[] expected={initial[0],initial[1]+accounts.Sum(a=>a.Produced-a.Consumed),
                    initial[2]+accounts.Sum(a=>a.Births-a.Deaths),initial[3]+accounts.Sum(a=>a.FiberProduced-a.FiberUsed),
                    initial[4]+accounts.Sum(a=>a.BastFiberProduced-a.BastFiberUsed),
                    initial[5]+accounts.Sum(a=>a.YarnProduced-a.YarnUsed),initial[6]+accounts.Sum(a=>a.ClothProduced-a.ClothUsed)};
                foreach(int k in Enumerable.Range(0,total.Length))Check(total[k]==expected[k],"custody identity resource="+k+" month="+m+" got="+total[k]+" expected="+expected[k]);
                Check(b.Month==m&&b.CutoffExclusive==m*30,"exclusive frozen cutoff "+m);
                Check(b.PreviousBatch==(m==1?"opening":state.Batches[m-1].Id),"single batch predecessor "+m);
                foreach(var id in b.PostedFlows)Check(state.FlowPools[id].StartMonth==m,"actual departure period "+id);
                foreach(var id in b.SettledFlows)Check(state.FlowPools[id].SettledMonth==m&&state.FlowPools[id].StartMonth<m,"actual later receipt "+id);
                foreach(var f in b.Facts.Values.SelectMany(x=>x)) {
                    if(f.Topic=="regional_shelter_balance") {
                        long partition=new[]{"ordinary_housed","kin_hosted","service_hosted","unsheltered","other_shortfall"}.Sum(k=>f.N(k));
                        long census=b.OpeningBalances[f.Subject].People+b.Regions[f.Subject].Births-b.Regions[f.Subject].Deaths;
                        Check(partition==census&&partition==f.N("people"),"housing subsets are post-natural/pre-flow local census "+f.Subject+"/"+m);
                    }
                    if(f.Topic=="group_pressure")Check(new[]{"infirm","strained","recovering","stable_people"}.Sum(k=>f.N(k))==f.N("actual_people"),"health groups share one actual census "+f.Subject+"/"+m);
                    if(f.Topic=="cabinet_opportunity_rank") {
                        foreach(string id in f.Refs)Check(state.SignalPools.TryGetValue(id,out var o)&&o.Status=="received"&&o.Recipient=="polity:"+f.Subject&&o.ReceivedMonth<m,"cabinet basis must be delivered to actual decision maker before this batch "+id+"/"+m);
                        Check(f.N("authorized")<=f.N("budget_before"),"one candidate exceeds real remaining budget "+m);
                        if(f.N("authorized")>0)Check(f.N("slots_before")>0,"authorized candidate exceeds remaining partner slots "+m);
                        if(f.N("external")==1&&f.N("stake")==0)Check(f.N("authorized")==0,"unobserved external interest received authorization "+m);
                    }
                }
                foreach(var group in b.Facts.Values.SelectMany(x=>x).Where(f=>f.Topic=="cabinet_opportunity_rank").GroupBy(f=>f.Subject))
                    Check(group.Sum(f=>f.N("authorized"))<=group.Select(f=>f.N("budget_before")).DefaultIfEmpty(0).Max(),"all candidates compete for one remaining budget "+group.Key+"/"+m);
                var water=state.Domains["environment"].Rows["water/"+m];
                Check(water.N("opening_water")+water.N("recharge")==water.N("closing_water")+water.N("evaporation")+water.N("pressure_loss")+water.N("crop_use")+water.N("processing_use")+water.N("spill"),"finite water custody "+m);
            }
        }
        static WorldOptions Options(string scenario,long seed)
        {
            var o=new WorldOptions{Seed=seed,StartYear=1640,Shock=scenario!="ordinary",HistoryEnabled=scenario!="ordinary",Details=false,
                Profile=scenario=="buffer"?"jianghuai_limited_water":scenario=="ordinary"?"standard":"jianghuai_shallow_storage"};
            foreach(string domain in new[]{"building_assets","cabinet_opportunity","repair_procurement"}){o.Parameters[domain]=new Record();o.Parameters[domain].Numbers["enabled"]=1;}
            o.Parameters["repair_procurement"].Text["mode"]="purchase";return o;
        }
        public static int Main(string[] args)
        {
            string scenario="ordinary",output=null,hold=null;long seed=0;int months=72,holdMonth=0;
            var settings=new List<Tuple<string,string,long>>();
            for(int i=0;i<args.Length;i++)switch(args[i]) {
                case "--case":scenario=args[++i];break;case "--seed":seed=long.Parse(args[++i]);break;
                case "--months":months=int.Parse(args[++i]);break;case "--out":output=args[++i];break;
                case "--hold":hold=args[++i];break;case "--hold-month":holdMonth=int.Parse(args[++i]);break;
                case "--set":settings.Add(Tuple.Create(args[++i],args[++i],long.Parse(args[++i])));break;
                default:throw new ArgumentException(args[i]);
            }
            if(!new[]{"ordinary","pressure","buffer"}.Contains(scenario)||months<13||output==null||Directory.Exists(output))throw new ArgumentException("New output, >=13 months and known scenario required");
            Directory.CreateDirectory(output);var options=Options(scenario,seed);
            foreach(var s in settings){if(!options.Parameters.ContainsKey(s.Item1))options.Parameters[s.Item1]=new Record();options.Parameters[s.Item1].Numbers[s.Item2]=s.Item3;}
            var opening=Geography.Create(options);var world=Game.Open(options);var initial=world.State;bool replay=false;string replayHash="";
            if(hold==null) {
                world.AdvanceTo(359);string save=world.Save();File.WriteAllText(Path.Combine(output,"day359.mms"),save);
                world.AdvanceTo(390);var resumed=Game.Restore(save);resumed.AdvanceTo(390);replayHash=world.StateHash();replay=replayHash==resumed.StateHash();Check(replay,"cross-year same-version replay at day390");
            } else {
                world.AdvanceTo(holdMonth*30);var before=world.State;
                Check(before.SignalPools.ContainsKey(hold)&&before.SignalPools[hold].Status=="pending","intervention requires one actual pending statistic");
                string balance=JsonSerializer.Serialize(before.Accounts,Json),pools=JsonSerializer.Serialize(before.FlowPools,Json);
                world.WithholdStatistic(hold,"qa/feedback/one-statistic");
                Check(balance==JsonSerializer.Serialize(world.State.Accounts,Json)&&pools==JsonSerializer.Serialize(world.State.FlowPools,Json),"knowledge cut must not erase money/material/population already settled");
                File.WriteAllText(Path.Combine(output,"fork-held.mms"),world.Save());
            }
            world.AdvanceTo(months*30);var state=world.State;Ledger(state,initial);
            if(hold!=null)Check(state.Interventions.Count==1&&state.SignalPools[hold].Status=="withheld"&&!state.Known.Values.Any(o=>o.Id==hold),"exactly one withheld reply never arrives");
            using(var file=File.Create(Path.Combine(output,"world.json.gz")))using(var gzip=new GZipStream(file,CompressionLevel.Optimal))JsonSerializer.Serialize(gzip,new{source=SourceIdentity.Sha256,scenario,seed,months,options,opening,initial=initial.Accounts,state_sha256=world.StateHash(),world=state},Json);
            File.WriteAllText(Path.Combine(output,"final.mms"),world.Save());
            var receipt=new{passed=failures.Count==0,source=SourceIdentity.Sha256,scenario,seed,months,assertions,failures,cross_year_replay_day390=replay,replay_day390_state_sha256=replayHash,interventions=state.Interventions,state_sha256=world.StateHash(),details=options.Details};
            File.WriteAllText(Path.Combine(output,"checks.json"),JsonSerializer.Serialize(receipt,Json)+"\n");Console.WriteLine(JsonSerializer.Serialize(receipt,Json));return failures.Count==0?0:1;
        }
    }
}
