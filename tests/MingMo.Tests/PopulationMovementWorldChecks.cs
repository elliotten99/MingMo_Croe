using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    // Diagnostic only: the ordinary official Game and its existing transport path.
    public static class PopulationMovementWorldChecks
    {
        public static object Evidence;
        static string Source="xian",ThresholdReceiver="";
        static long ActiveSeed=29;static int Months=15;static bool SystematicSampling;
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException("PopulationMovementWorldChecks: "+why);}
        static WorldOptions Options(long clerical)
        {
            var o=new WorldOptions{Seed=ActiveSeed,StartYear=1627,HistoryEnabled=false};
            foreach(string key in new[]{"building_assets","outcome_feedback","cabinet_opportunity","repair_procurement"}){o.Parameters[key]=new Record();o.Parameters[key].Numbers["enabled"]=1;}
            o.Parameters["repair_procurement"].Text["mode"]="purchase";
            var ordinary=Geography.Create(o);var composition=new Record();composition.Numbers["enabled"]=1;composition.Numbers["opening_year"]=1627;
            foreach(var r in ordinary.Regions.Values)composition.Numbers["initial_clerical/"+r.Id]=r.Id=="central_plains"?4:2;
            composition.Numbers["initial_clerical/"+Source]=clerical;
            if(ThresholdReceiver.Length>0)composition.Numbers["initial_clerical/"+ThresholdReceiver]=1;
            if(SystematicSampling)composition.Numbers["systematic_migration_sampling"]=1;o.Parameters["population_composition"]=composition;return o;
        }
        static object Flow(FlowPool p)
        {return new {p.Id,p.Origin,p.Destination,p.People,p.PeopleGroups,p.Purpose,p.Basis,p.StartMonth,p.DueMonth,p.SettledMonth,p.Route,p.Status};}
        static string AssetDigest(WorldState s,string region)
        {return string.Join("|",s.Assets.Values.Where(a=>a.Region==region).Select(a=>a.Family+":"+a.Opening+":"+a.Sound+":"+a.Damaged+":"+a.Destroyed+":"+a.UnderConstruction+":"+a.UsableCapacity+":"+a.CapacityPerUnit));}
        static object LocalSnapshot(WorldState s,string region)
        {
            var a=s.Accounts[region];var books=new Dictionary<string,Record>();
            foreach(string key in new[]{"register/"+region,"desk/"+region,"selection/"+region,"office/"+region})if(s.Domains["public"].Rows.TryGetValue(key,out var r))books[key]=r;
            s.Domains["economy"].Rows.TryGetValue("tax/"+region,out var tax);
            return new{people=a.People,a.QualifiedWorkers,a.QualifiedServiceWorkers,a.ClericalServiceWorkers,a.Silver,a.PublicBacklog,public_books=books,tax_register=tax,received_funding=s.Known.Values.Where(o=>o.Recipient=="region:"+region&&o.Topic=="investment_settled").ToList()};
        }
        static object Window(WorldState s,FlowPool p,Dictionary<int,Dictionary<string,object>> snapshots)
        {
            int first=p.StartMonth,last=Math.Min(s.Month,p.DueMonth+3);var frames=new List<object>();
            for(int m=first;m<=last;m++)
            {
                var b=s.Batches[m];var source=b.Regions[p.Origin];var destination=b.Regions[p.Destination];
                long srcClerk,srcOffice,dstClerk,dstOffice,ecoClerk,ecoOffice;
                b.ClericalHoursUsed.TryGetValue(p.Origin,out srcClerk);b.OfficeHoursUsed.TryGetValue(p.Origin,out srcOffice);
                b.ClericalHoursUsed.TryGetValue(p.Destination,out dstClerk);b.OfficeHoursUsed.TryGetValue(p.Destination,out dstOffice);
                b.EconomyClericalHoursUsed.TryGetValue(p.Destination,out ecoClerk);b.EconomyOfficeHoursUsed.TryGetValue(p.Destination,out ecoOffice);
                var rows=b.Facts["environment"].Where(f=>(f.Subject==p.Origin||f.Subject==p.Destination)&&(f.Topic=="resident_composition_settled"||f.Topic=="region_social_settled"||f.Topic=="industrial_labor"||f.Topic=="region_environment_settled")).ToList();
                var office=b.Facts["public"].Where(f=>f.Subject==p.Destination&&(f.Topic.Contains("register")||f.Topic.Contains("clerical")||f.Topic.Contains("officer"))).ToList();
                frames.Add(new {month=m,batch=b.Id,source_after_cutoff=snapshots[m][p.Origin],destination_after_cutoff=snapshots[m][p.Destination],source=new{source.ResidentGroups,source.QualifiedWorkers,source.QualifiedServiceWorkers,source.ClericalServiceWorkers,source.AbleWorkers,source.NonfarmWorkers},destination=new{destination.ResidentGroups,destination.QualifiedWorkers,destination.QualifiedServiceWorkers,destination.ClericalServiceWorkers,destination.AbleWorkers,destination.NonfarmWorkers},source_hours=new{clerical=srcClerk,total=srcOffice},destination_hours=new{clerical=dstClerk,total=dstOffice,economy_clerical=ecoClerk,economy_total=ecoOffice},natural=rows,local_office=office,tax_posted=b.PostedFlows.Select(id=>s.FlowPools[id]).Where(f=>f.Kind=="tax"&&f.Origin==p.Destination).Select(f=>new{f.Id,f.Silver,f.Purpose,f.StartMonth,f.DueMonth,f.SettledMonth}),tax_settled=b.SettledFlows.Select(id=>s.FlowPools[id]).Where(f=>f.Kind=="tax"&&f.Origin==p.Destination).Select(f=>new{f.Id,f.Silver,f.Purpose,f.StartMonth,f.DueMonth,f.SettledMonth})});
            }
            return frames;
        }
        public static void Run(){Run(false,29,15,"xian","");}
        public static void Run(bool sampling,long seed,int months,string originId,string receiver)
        {
            SystematicSampling=sampling;ActiveSeed=seed;Months=months;Source=originId;ThresholdReceiver=receiver;
            var plain=Geography.Create(new WorldOptions{Seed=ActiveSeed,StartYear=1627,HistoryEnabled=false});var origin=plain.Regions[Source];
            long dependents=origin.People*origin.N("dependent_share_bp")/10000;
            long qualified=(origin.People-dependents)*origin.N("initial_qualified_bp")/10000;
            var lowOptions=Options(0);var highOptions=Options(qualified);var lowOpening=Geography.Create(lowOptions);var highOpening=Geography.Create(highOptions);
            foreach(string rid in lowOpening.Regions.Keys)
            {
                var a=lowOpening.Regions[rid];var b=highOpening.Regions[rid];
                Check(a.People==b.People&&a.Grain==b.Grain&&a.Silver==b.Silver&&a.NeedPerMonth==b.NeedPerMonth&&a.YieldPerMonth==b.YieldPerMonth&&a.N("qualified_service_slots")==b.N("qualified_service_slots"),"opening people, property, demand and job slots changed");
                foreach(string key in a.Numbers.Keys.Where(k=>k.StartsWith("asset/",StringComparison.Ordinal)))Check(a.N(key)==b.N(key),"asset/housing configuration changed");
            }
            var low=Game.Open(lowOptions);var high=Game.Open(highOptions);
            var lowSnapshots=new Dictionary<int,Dictionary<string,object>>();var highSnapshots=new Dictionary<int,Dictionary<string,object>>();
            var lowAssets=new Dictionary<int,Dictionary<string,string>>();var highAssets=new Dictionary<int,Dictionary<string,string>>();
            for(int month=1;month<=Months;month++)
            {
                low.AdvanceTo(month*30);high.AdvanceTo(month*30);var ls=low.State;var hs=high.State;
                lowSnapshots[month]=lowOpening.Regions.Keys.ToDictionary(k=>k,k=>LocalSnapshot(ls,k));highSnapshots[month]=highOpening.Regions.Keys.ToDictionary(k=>k,k=>LocalSnapshot(hs,k));
                lowAssets[month]=lowOpening.Regions.Keys.ToDictionary(k=>k,k=>AssetDigest(ls,k));highAssets[month]=highOpening.Regions.Keys.ToDictionary(k=>k,k=>AssetDigest(hs,k));
            }
            var l=low.State;var h=high.State;
            var lm=l.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Origin==Source).ToList();var hm=h.FlowPools.Values.Where(p=>p.Kind=="migration"&&p.Origin==Source).ToDictionary(p=>p.Id);
            var pairs=new List<object>();int same=0,skillChanges=0;
            var custody=new List<object>();
            foreach(var a in lm)
            {
                if(!hm.TryGetValue(a.Id,out var b)||a.People!=b.People||a.Destination!=b.Destination||!a.Route.SequenceEqual(b.Route))continue;
                Check(lowAssets[a.StartMonth][a.Origin]==highAssets[b.StartMonth][b.Origin]&&lowAssets[a.StartMonth][a.Destination]==highAssets[b.StartMonth][b.Destination],"source or host housing/facility stocks differ at the actual departure");
                Check(l.Batches[a.StartMonth].Regions[a.Origin].QualifiedServiceWorkers==h.Batches[b.StartMonth].Regions[b.Origin].QualifiedServiceWorkers&&l.Batches[a.StartMonth].Regions[a.Destination].QualifiedServiceWorkers==h.Batches[b.StartMonth].Regions[b.Destination].QualifiedServiceWorkers,"shared service job slots differ at the actual departure");
                Check(a.Status=="settled"&&b.Status=="settled"&&a.SettledMonth==b.SettledMonth,"same flow did not actually arrive at the same cutoff");
                Check(a.PeopleGroups.Values.Sum()==a.People&&b.PeopleGroups.Values.Sum()==b.People,"ticket composition differs from its one population pool");
                foreach(var state in new[]{l,h})
                {
                    var flow=state.FlowPools[a.Id];
                    foreach(var g in flow.PeopleGroups)
                    {
                        Check(state.Accounts[flow.Origin].N("skill_out/"+g.Key)>=g.Value&&state.Accounts[flow.Destination].N("skill_in/"+g.Key)>=g.Value,"real departure or arrival lost its carried composition");
                    }
                    var receipt=state.SignalPools.Values.Single(o=>o.Topic=="migration_arrived"&&o.Recipient=="region:"+flow.Destination&&o.Values.Refs.Contains(flow.Id));
                    Check(receipt.Status=="received"&&receipt.ReceivedMonth>flow.SettledMonth,"arrival report was available before physical arrival");
                    custody.Add(new{flow=flow.Id,flow.PeopleGroups,source_out=new[]{"clerical","other_qualified","other_residents"}.ToDictionary(k=>k,k=>state.Accounts[flow.Origin].N("skill_out/"+k)),destination_in=new[]{"clerical","other_qualified","other_residents"}.ToDictionary(k=>k,k=>state.Accounts[flow.Destination].N("skill_in/"+k)),receipt=receipt.Id,receipt.SourceMonth,receipt.ReceivedMonth});
                }
                same++;if(a.PeopleGroups.GetValueOrDefault("clerical")!=b.PeopleGroups.GetValueOrDefault("clerical"))skillChanges++;
                pairs.Add(new{flow_low=Flow(a),flow_high=Flow(b),low=Window(l,a,lowSnapshots),high=Window(h,b,highSnapshots)});
            }
            Check(same>0,"no strictly matching actual landed flow; do not substitute an intent or fixture");
            Evidence=new{source=SourceIdentity.Sha256,kind="official Game finite synthetic composition contrast; no new executor or migration proposal",seed=ActiveSeed,start_year=1627,months=Months,origin=Source,systematic_sampling=SystematicSampling,threshold_receiver=ThresholdReceiver,threshold_receiver_clerical=ThresholdReceiver.Length>0?1L:-1L,source_clerical_low=0L,source_clerical_high=qualified,same_people_origin=origin.People,same_general_qualified=qualified,same_actual_flow_pairs=same,skill_changed_pairs=skillChanges,custody,low_flows=lm.Select(Flow).ToList(),high_flows=hm.Values.Select(Flow).ToList(),pairs,local_funding_low=l.FlowPools.Values.Where(f=>f.Kind=="investment"&&f.Destination==ThresholdReceiver).Select(f=>new{f.Id,f.Purpose,f.Silver,f.Status,f.StartMonth,f.DueMonth,f.SettledMonth}).ToList(),local_funding_high=h.FlowPools.Values.Where(f=>f.Kind=="investment"&&f.Destination==ThresholdReceiver).Select(f=>new{f.Id,f.Purpose,f.Silver,f.Status,f.StartMonth,f.DueMonth,f.SettledMonth}).ToList(),terminal_local_low=ThresholdReceiver.Length>0?lowSnapshots[Months][ThresholdReceiver]:null,terminal_local_high=ThresholdReceiver.Length>0?highSnapshots[Months][ThresholdReceiver]:null,low_state=low.StateHash(),high_state=high.StateHash(),limits=new[]{"source occupational composition is the sole opening input difference; later endogenous paths may differ","only matching actual same-id/same-people tickets are paired","a seated qualified worker is not proof of employment or office work","zero classified migrants is a valid integer-threshold result","no return or resumption is inferred from an arrival","other_residents proves no age or worker identity; gross source labor change is not uniquely attributed to this one departure"}};
            Console.WriteLine("PopulationMovementWorldChecks: official Game actual matching flows="+same+" changed clerical payloads="+skillChanges);
        }
    }
}
