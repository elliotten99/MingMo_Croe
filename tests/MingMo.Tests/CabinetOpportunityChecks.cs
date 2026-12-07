using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MingMo.Core;

namespace MingMo.Tests
{
    // The oracle checks custody, authority, time, and actual choices. It contains no scoring weights.
    public static class CabinetOpportunityChecks
    {
        static readonly JsonSerializerOptions Json = new JsonSerializerOptions { IncludeFields=true };
        static int months=72;
        static long[] seeds=new long[]{0,7,29};
        static string output="",inputs="";
        static readonly List<object> results=new List<object>();
        static readonly List<Tuple<long,WorldState,WorldState>> tracks=new List<Tuple<long,WorldState,WorldState>>();
        static void Check(bool value,string message) { if(!value)throw new InvalidOperationException(message); }
        static void Same(long value,long expected,string message) { Check(value==expected,message+": "+value+" != "+expected); }
        static string Encode(object value) => JsonSerializer.Serialize(value,Json);
        static void Export(string name,object value)
        { if(output!="")File.WriteAllText(Path.Combine(output,name),Encode(value)+"\n"); }
        static WorldOptions Options(long seed,bool enabled)
        {
            var o=new WorldOptions{Seed=seed,StartYear=1627,Shock=false,HistoryEnabled=false,Details=false};
            o.Parameters["cabinet_opportunity"]=new Record();o.Parameters["cabinet_opportunity"].Numbers["enabled"]=enabled?1:0;
            return o;
        }
        static IEnumerable<Tuple<int,Fact>> Facts(WorldState s,string topic)
        { foreach(var b in s.Batches)foreach(var rows in b.Value.Facts.Values)foreach(var f in rows)if(f.Topic==topic)yield return Tuple.Create(b.Key,f); }
        static Observation Latest(WorldState s,string recipient,string topic,string source,int month) =>
            s.SignalPools.Values.Where(o=>o.Recipient==recipient&&o.Topic==topic&&o.Source==source&&
                o.Status=="received"&&o.SourceMonth>0&&o.SourceMonth<month&&o.ReceivedMonth>o.SourceMonth&&o.ReceivedMonth<month)
                .OrderByDescending(o=>o.SourceMonth).ThenByDescending(o=>o.ReceivedMonth).FirstOrDefault();
        static bool Received(Observation o,string actor,int month,int maxAge) =>
            o!=null&&o.Status=="received"&&o.Recipient==actor&&o.SourceMonth>0&&o.SourceMonth<month&&
            o.ReceivedMonth>o.SourceMonth&&o.ReceivedMonth<month&&month-o.SourceMonth<=maxAge;
        static long[] Identity(WorldState s)
        {
            var n=new long[7];
            checked {
                foreach(var a in s.Accounts.Values) {
                    n[0]+=a.Grain-a.Produced+a.Consumed;n[1]+=a.Silver;n[2]+=a.People-a.Births+a.Deaths;
                    n[3]+=a.Fiber-a.FiberProduced+a.FiberUsed;n[4]+=a.BastFiber-a.BastFiberProduced+a.BastFiberUsed;
                    n[5]+=a.Yarn-a.YarnProduced+a.YarnUsed;n[6]+=a.Cloth-a.ClothProduced+a.ClothUsed;
                    Check(new[]{a.Grain,a.Silver,a.People,a.Fiber,a.BastFiber,a.Yarn,a.Cloth}.All(v=>v>=0),"negative actual holder "+a.Id);
                    Check(a.WorkingCapital>=0&&a.WorkingCapital<=a.Silver,"working capital is an existing cash subset");
                }
                foreach(var p in s.FlowPools.Values.Where(p=>p.Status=="in_transit")) {n[0]+=p.Grain;n[1]+=p.Silver;n[2]+=p.People;n[3]+=p.Fiber;}
            }
            Same(s.Accounts.Values.Sum(a=>a.MigrationOut-a.MigrationIn),s.FlowPools.Values.Where(p=>p.Status=="in_transit").Sum(p=>p.People),"no duplicate moving population");
            return n;
        }
        static void Ledger(WorldState s,long[] initial)
        {
            Check(Identity(s).SequenceEqual(initial),"seven actual asset identities");
            foreach(var c in s.Credits.Values)Check(c.Repaid+c.InRepayment<=c.Principal,"one shared actual debt ceiling");
        }
        static string PhysicalProjection(WorldState s)
        {
            return Encode(new {
                holders=s.Accounts.Select(p=>new {p.Key, values=typeof(Account).GetFields().Where(f=>f.FieldType==typeof(long)).OrderBy(f=>f.Name,StringComparer.Ordinal).Select(f=>new {name=f.Name,value=(long)f.GetValue(p.Value)}), p.Value.SectorStock}),
                frozen=s.Batches.Select(b=>new {b.Key,holders=b.Value.OpeningBalances.Select(p=>new {p.Key,p.Value.Grain,p.Value.Silver,p.Value.People,p.Value.Produced,p.Value.Consumed,p.Value.Births,p.Value.Deaths}),
                    policy=b.Value.Policies.Select(p=>new {p.Kind,p.Polity,p.Region,p.Purpose,p.Limit,p.StartMonth,p.EndMonth})}),
                flows=s.FlowPools.Values.Select(p=>new {p.Kind,p.Origin,p.Destination,p.Purpose,p.StartMonth,p.DueMonth,p.SettledMonth,p.Status,p.Grain,p.Silver,p.People,p.Fiber,p.Load,p.Route}).OrderBy(p=>Encode(p),StringComparer.Ordinal),
                control=s.Jurisdictions.Select(p=>new {p.Key,p.Value.LegalPolity,p.Value.Controller,p.Value.Collector,p.Value.ControllerSince,p.Value.CollectorSince})});
        }
        static void BaselineCompatibility()
        {
            var d=new WorldOptions{Seed=0,StartYear=1627,Shock=false,HistoryEnabled=false};
            var a=Game.Open(d);var b=Game.Open(Options(0,false));var initial=Identity(a.State);
            a.AdvanceTo(360);b.AdvanceTo(360);
            Check(PhysicalProjection(a.State)==PhysicalProjection(b.State),"explicit disabled option changed actual holdings, frozen accounts, custody, authority or transfers");
            Ledger(a.State,initial);Ledger(b.State,initial);
            Check(!Facts(b.State,"cabinet_opportunity_rank").Any(),"disabled feature published scored candidate ranks");
            Check(b.State.FlowPools.Values.Any(p=>p.Kind=="trade"&&p.Status=="settled"),"baseline actual trade missing");
            Export("baseline-compatibility.json",new{default_state=a.StateHash(),disabled_state=b.StateHash(),actual_world_state_equal=true,month=12});
        }
        static MonthInput EmptyFrame()
        {
            var o=Options(0,true);var opening=Geography.Create(o);
            return new MonthInput{Month=10,Day=300,Year=1627,MonthOfYear=10,Seed=0,Options=o,Opening=opening,State=Polities.Initial(opening)};
        }
        static Observation Note(string actor,string source,string topic,string id,int sourceMonth=8,int receivedMonth=9)
        { return new Observation{Id=id,Recipient=actor,Source=source,Topic=topic,SourceMonth=sourceMonth,DueMonth=receivedMonth,ReceivedMonth=receivedMonth,Status="received"}; }
        static MonthInput NoInterestFrame()
        {
            var i=EmptyFrame();
            foreach(var p in i.Opening.Polities.Values) {
                var cash=Note("polity:"+p.Id,"treasury:"+p.Id,"treasury_statement","qa/cash/"+p.Id);
                cash.Values.Text["polity"]=p.Id;cash.Values.Numbers["available_silver"]=100;i.Known[cash.Id]=cash;
                foreach(var r in i.Opening.Regions.Values) {
                    var report=Note("polity:"+p.Id,"region:"+r.Id,"regional_return","qa/need/"+p.Id+"/"+r.Id);
                    report.Values.Text["region"]=r.Id;report.Values.Text["controller"]=r.Controller;report.Values.Text["collector"]=r.Controller;
                    report.Values.Numbers["food_need"]=9;i.Known[report.Id]=report;
                }
            }
            return i;
        }
        static void ZeroUnobservedOrInvalidExternalInterest()
        {
            // Pure public-domain negative controls; these do not claim an actual historical or whole-world positive chain.
            var empty=Polities.Plan(EmptyFrame());Check(!empty.Policies.Any()&&!empty.Provisions.Any(),"no received funds/needs created spending");
            foreach(string variant in new[]{"none","future_tax","stale_tax","other_recipient","expired_service","diplomatic_agreement"}) {
                var input=NoInterestFrame();
                var pair=(from p in input.Opening.Polities.Values where p.Active
                          from r in input.Opening.Regions.Values where r.Controller!=p.Id&&
                          r.Claimants.Concat(new[]{r.Controller,r.LegalPolity}).Contains(p.Id) select new{p,r}).First();
                var n=Note("polity:"+pair.p.Id,"region:"+pair.r.Id,"tax_arrived","qa/invalid/"+variant);
                n.Values.Text["polity"]=pair.p.Id;n.Values.Text["region"]=pair.r.Id;n.Values.Numbers["amount"]=5;n.Values.Refs.Add("qa/not-an-authorized-physical-claim");
                if(variant=="future_tax")n.ReceivedMonth=n.DueMonth=input.Month;
                if(variant=="stale_tax"){n.SourceMonth=3;n.ReceivedMonth=n.DueMonth=4;}
                if(variant=="other_recipient")n.Recipient="polity:"+pair.r.Controller;
                if(variant=="expired_service"){n.Topic="service_performed";n.Values.Text["target"]=pair.r.Id;n.Values.Numbers["units"]=2;n.Values.Numbers["through_month"]=input.Month-1;}
                if(variant=="diplomatic_agreement"){n.Topic="diplomatic_reply";n.Source="polity:"+pair.r.Controller;n.Values.Text["decision"]="agree";n.Values.Numbers["until"]=input.Month+20;}
                if(variant!="none")input.Known[n.Id]=n;
                var result=Polities.Plan(input);var ranks=result.Facts.Where(f=>f.Topic=="cabinet_opportunity_rank"&&f.Subject==pair.p.Id&&f.N("external")==1&&f.N("mandate")==0).ToArray();
                Check(ranks.Length>0,"candidate contract absent for negative "+variant);
                foreach(var rank in ranks) {
                    Same(rank.N("authorized"),0,"unobserved/invalid interest authorized foreign aid: "+variant);
                    Check(rank.S("reason")=="no_observed_interest","foreign rejection did not retain explicit no-interest reason: "+variant);
                    Check(!rank.Refs.Contains(n.Id),"invalid or unrelated record became candidate evidence: "+variant);
                }
            }
        }
        static void DeliveredTaxHasOnlyItsOwnActorsInterest()
        {
            var i=NoInterestFrame();var pair=(from p in i.Opening.Polities.Values where p.Active
                from r in i.Opening.Regions.Values where r.Controller!=p.Id&&r.Claimants.Concat(new[]{r.LegalPolity,r.Controller}).Contains(p.Id)
                select new{p,r}).First();
            var note=Note("polity:"+pair.p.Id,"region:"+pair.r.Id,"tax_arrived","qa/synthetic-delivered-tax");
            note.Values.Text["polity"]=pair.p.Id;note.Values.Text["region"]=pair.r.Id;note.Values.Numbers["amount"]=2;note.Values.Refs.Add("qa/synthetic-authority-receipt");i.Known[note.Id]=note;
            var plan=Polities.Plan(i);var rank=plan.Facts.Single(f=>f.Topic=="cabinet_opportunity_rank"&&f.Subject==pair.p.Id&&f.S("region")==pair.r.Id);
            Check(rank.N("fiscal_interest")>0&&rank.Refs.Contains(note.Id),"a synthetic already-delivered fiscal return was not recognized");
            Check(!plan.Facts.Where(f=>f.Topic=="cabinet_opportunity_rank"&&f.Subject!=pair.p.Id).Any(f=>f.Refs.Contains(note.Id)),"another cabinet borrowed a fiscal return");
            foreach(var summary in plan.Facts.Where(f=>f.Topic=="aggregate_cabinet_plan"))
                Check(plan.Policies.Where(p=>p.Polity==summary.Subject&&p.Kind=="relief").Sum(p=>p.Limit)<=summary.N("budget"),"synthetic fixture exceeded its finite budget");
        }
        internal static void ActualReceiptOrdersOnlyEqualProjects()
        {
            var input=NoInterestFrame();
            var polity=input.Opening.Polities["ming"];
            polity.Numbers["partners"]=1;
            string Payee() => Polities.Plan(input).Policies.Single(p=>p.Kind=="relief" && p.Polity==polity.Id).Region;
            string first=Payee();
            var opt=input.Options.Parameters["outcome_feedback"]=new Record();
            opt.Numbers["enabled"]=1;
            Check(Payee()==first,"a cabinet without received payment evidence changed its choice");
            var receipt=Note("polity:ming","region:"+first,"relief_arrived","qa/cleared");
            var v=receipt.Values;
            v.Text["purpose"]="food_relief";v.Text["polity"]="ming";v.Text["origin"]="treasury:ming";
            v.Text["destination"]=first;v.Text["region"]=first;v.Numbers["silver"]=2;v.Refs.Add("qa/settlement");
            input.Known[receipt.Id]=receipt;
            string alternate=Payee();
            Check(alternate!=first,"equal outstanding needs were resolved by region ID despite an actual earlier payment");
            var plan=Polities.Plan(input);
            var rank=plan.Facts.Single(f=>f.Topic=="cabinet_opportunity_rank" && f.Subject=="ming" && f.S("region")==first);
            Check(rank.N("last_known_paid_month")==8 && rank.S("last_payment_receipt")==receipt.Id &&
                rank.Refs.Contains(receipt.Id),"payment timing or its actual payer evidence was lost");
            void First(string reason) => Check(Payee()==first,reason);
            receipt.ReceivedMonth=input.Month;First("same-batch receipt changed policy");receipt.ReceivedMonth=9;
            receipt.Recipient="polity:khorchin";First("another polity's knowledge changed policy");receipt.Recipient="polity:ming";
            v.Text["purpose"]="recovery_service";First("unrelated payment purpose changed policy");v.Text["purpose"]="food_relief";
            v.Numbers["silver"]=0;First("zero delivery displaced an eligible region");v.Numbers["silver"]=2;
            v.Refs.Clear();First("an unsupported announcement displaced an eligible region");v.Refs.Add("qa/settlement");
            var current=input.Known["qa/need/ming/"+first];
            current.Values.Numbers["food_need"]+=1;First("past payments overrode a more urgent need");current.Values.Numbers["food_need"]-=1;
            opt.Numbers["cabinet_receipt_order"]=0;First("single-cut changed the original policy order");
            Check(v.N("silver")==2,"cutting the ranking changed the recorded settlement");
        }
        // CI uses this small contract suite; long ordinary tracks remain an explicit independent command.
        public static void RunQuick()
        { BaselineCompatibility();ZeroUnobservedOrInvalidExternalInterest();DeliveredTaxHasOnlyItsOwnActorsInterest();ActualReceiptOrdersOnlyEqualProjects(); }
        static string Location(Opening opening,string holder) => opening.Regions.ContainsKey(holder)?holder:opening.PrivateHolders[holder].Region;
        static void PhysicalReceipt(WorldState s,Opening opening,Observation o,string receiver,string origin,bool goods)
        {
            Check(o.Recipient=="region:"+receiver&&o.Source=="region:"+origin&&o.Values.S("origin")==origin&&o.Values.S("destination")==receiver,"receipt counterparties");
            var flows=o.Values.Refs.Select(id=>s.FlowPools.TryGetValue(id,out var f)?f:null).ToArray();
            Check(flows.Length>0&&flows.All(f=>f!=null&&f.Status=="settled"&&f.SettledMonth==o.SourceMonth&&Location(opening,f.Origin)==origin&&Location(opening,f.Destination)==receiver&&f.Kind==(goods?"trade":"migration")),"interest receipt lacks actual matching physical handover");
            Same(goods?o.Values.N("grain"):o.Values.N("people"),flows.Sum(f=>goods?f.Grain:f.People),"actual receipt units");
        }
        static bool RelayInterest(WorldState s,Opening opening,Observation relay,string pid,string candidate,int month,bool goods)
        {
            if(!Received(relay,"polity:"+pid,month,3)||relay.Topic!="civil_alignment"||relay.Values.S("controller")!=pid)return false;
            string receiver=relay.Values.S("region"),key=(goods?"import/":"arrivals/")+candidate;
            if(!relay.Values.Text.ContainsKey(key))return false;
            Check(relay.Source=="region:"+receiver&&relay.Values.N(key)>0,"relay source/amount");
            Check(s.SignalPools.TryGetValue(relay.Values.S(key),out var original),"relay original receipt missing");
            Check(Received(original,"region:"+receiver,relay.SourceMonth,4),"local original was not received before publication or expired");
            Same(original.SourceMonth,relay.Values.N(key+"/month"),"relay preserves actual original source month");
            Same(original.Values.N(goods?"grain":"people"),relay.Values.N(key),"relay does not inflate actual arrival");
            Check(month-original.SourceMonth<=6,"reprinted original receipt prolonged its life");
            Check(s.SignalPools.TryGetValue(relay.Values.S("local_need_basis"),out var local)&&Received(local,"region:"+receiver,relay.SourceMonth,3)&&local.Source=="region:"+receiver&&local.Values.N("food_need")>0&&local.Values.S("controller")==pid,"local real shortage or local jurisdiction missing");
            var fresh=Latest(s,"polity:"+pid,"regional_return","region:"+receiver,month);
            Check(Received(fresh,"polity:"+pid,month,3)&&fresh.Values.N("food_need")>0&&fresh.Values.S("controller")==pid,"upper actor lacks a fresh current-own shortage report");
            PhysicalReceipt(s,opening,original,receiver,candidate,goods);
            return true;
        }
        static void Ranks(WorldState s,Opening opening)
        {
            var all=Facts(s,"cabinet_opportunity_rank").ToArray();Check(all.Length>0,"score option produced no candidate facts");
            foreach(var group in all.GroupBy(x=>x.Item1+"|"+x.Item2.Subject)) {
                var sorted=group.OrderBy(x=>x.Item2.N("rank")).ToArray();long remaining=-1,slots=-1;
                foreach(var item in sorted) {
                    int m=item.Item1;var f=item.Item2;string pid=f.Subject,rid=f.S("region"),actor="polity:"+pid;var b=s.Batches[m];
                    Check(opening.Regions.ContainsKey(rid)&&opening.Polities.ContainsKey(pid),"unknown candidate holder");
                    Check(s.SignalPools.TryGetValue(f.Basis,out var demand),"rank demand record missing");
                    Check(f.Refs.Contains(f.Basis)&&Received(demand,actor,m,3)&&demand.Source=="region:"+rid&&demand.Topic=="regional_return","rank demand was not actually received/fresh");
                    var alignment=Latest(s,actor,"civil_alignment","region:"+rid,m);
                    var authority=alignment!=null&&alignment.SourceMonth>=demand.SourceMonth?alignment:demand;
                    Same(f.N("external"),authority.Values.S("controller")==pid?0:1,"candidate latest known controller");
                    Check(f.N("mandate")==0||authority.Values.S("controller")==pid||authority.Values.S("collector")==pid,"invented domestic/collector responsibility");
                    foreach(string id in f.Refs)Check(s.SignalPools.TryGetValue(id,out var note)&&Received(note,actor,m,Math.Max(4,m)),"rank used another actor/future/nonexistent evidence");
                    if(remaining>=0){Same(f.N("budget_before"),remaining,"same budget across all candidates");Same(f.N("slots_before"),slots,"same partner slots across candidates");}
                    long amount=f.N("authorized");Check(amount>=0&&amount<=f.N("budget_before"),"candidate overdraw");
                    Check(amount==0||f.N("slots_before")>0,"authorized without a partner place");
                    Same(amount,b.Policies.Where(p=>p.Polity==pid&&p.Region==rid&&p.Kind=="relief").Sum(p=>p.Limit),"rank is not its actual authority");
                    remaining=f.N("budget_before")-amount;slots=f.N("slots_before")-(amount>0?1:0);
                    var refs=f.Refs.Select(id=>s.SignalPools[id]).ToArray();
                    bool imported=refs.Any(o=>RelayInterest(s,opening,o,pid,rid,m,true));
                    bool arrivals=refs.Any(o=>RelayInterest(s,opening,o,pid,rid,m,false));
                    Check(f.N("import_interest")==0||imported,"import score lacks a valid actual two-hop supply chain");
                    Check(f.N("arrival_interest")==0||arrivals,"arrival score lacks a valid actual two-hop migration chain");
                    bool fiscal=refs.Any(o=>o.Topic=="tax_arrived"&&Received(o,actor,m,4)&&o.Source=="region:"+rid&&o.Values.S("polity")==pid&&o.Values.N("amount")>0&&o.Values.Refs.Count>0&&o.Values.Refs.All(id=>s.FlowPools.TryGetValue(id,out var p)&&p.Kind=="tax"&&p.Status=="settled"&&p.Origin==rid&&p.Destination=="treasury:"+pid&&p.SettledMonth==o.SourceMonth)&&o.Values.N("amount")==o.Values.Refs.Sum(id=>s.FlowPools[id].Silver));
                    bool service=refs.Any(o=>o.Topic=="service_performed"&&Received(o,actor,m,4)&&o.Source=="region:"+rid&&o.Values.S("polity")==pid&&o.Values.N("units")>0&&o.Values.N("through_month")>=m&&s.ServiceAccounts.TryGetValue(o.Values.S("service_id"),out var work)&&work.ArrivedMonth>0&&work.ArrivedMonth<=o.SourceMonth&&s.Batches[o.SourceMonth].ServiceWorked.TryGetValue(work.Id,out var worked)&&worked==o.Values.N("units"));
                    Check(f.N("fiscal_interest")==0||fiscal,"fiscal interest is not a received real tax settlement");
                    Check(f.N("service_interest")==0||service,"service interest is expired or no real work");
                    if(f.N("external")==1&&f.N("mandate")==0&&!imported&&!arrivals&&!fiscal&&!service) {
                        Same(amount,0,"no evidence authorized foreign spending");Check(f.S("reason")=="no_observed_interest"||f.S("reason")=="local_changed_collector","missing no-interest rejection");
                    }
                    var summary=b.Facts["polities"].Single(x=>x.Topic=="aggregate_cabinet_plan"&&x.Subject==pid);
                    var cash=Latest(s,actor,"treasury_statement","treasury:"+pid,m);var spec=opening.Polities[pid];
                    long knownLimit=Received(cash,actor,m,3)?Math.Max(0,cash.Values.N("available_silver")-spec.N("reserve",1)):0;
                    Check(summary.N("outstanding")>=0&&summary.N("budget")<=knownLimit&&summary.N("budget")<=spec.N("aid_ceiling",10),"budget exceeded its received cash or finite ceiling");
                    Check(b.Policies.Where(p=>p.Kind=="relief"&&p.Polity==pid).Sum(p=>p.Limit)+b.Provisions.Where(p=>p.Polity==pid).Sum(p=>p.Silver)<=summary.N("budget"),"civil and strategic spending exceeded one known budget");
                }
            }
        }
        static SortedDictionary<string,long> Actual(WorldState s,string pid,int after,string region=null,bool settledOnly=false)
        {
            var r=new SortedDictionary<string,long>(StringComparer.Ordinal);
            foreach(var f in s.FlowPools.Values.Where(f=>f.Kind=="relief"&&f.Origin=="treasury:"+pid&&f.StartMonth>after&&(region==null||f.Destination==region)&&(!settledOnly||f.Status=="settled")))
                r[f.StartMonth+"|"+f.Destination+"|"+f.Purpose]=r.TryGetValue(f.StartMonth+"|"+f.Destination+"|"+f.Purpose,out var n)?n+f.Silver:f.Silver;
            return r;
        }
        static bool Different(SortedDictionary<string,long> a,SortedDictionary<string,long> b) => a.Keys.Union(b.Keys).Any(k=>(a.TryGetValue(k,out var x)?x:0)!=(b.TryGetValue(k,out var y)?y:0));
        static World RunTrack(long seed,bool enabled)
        {
            var w=Game.Open(Options(seed,enabled));var initial=Identity(w.State);
            w.AdvanceTo(359);string save=w.Save();var restored=Game.Restore(save);
            w.AdvanceTo(months*30);restored.AdvanceTo(months*30);
            Check(w.StateHash()==restored.StateHash(),"same-version, in-transit/cross-year restore drift seed="+seed+" on="+enabled);
            Ledger(w.State,initial);
            Export("seed-"+seed+"-"+(enabled?"on":"off")+".json",new{seed,enabled,months,source=SourceIdentity.Sha256,state_sha256=w.StateHash(),initial_identity=initial,world=w.State});
            if(output!="")File.WriteAllText(Path.Combine(output,"seed-"+seed+"-"+(enabled?"on":"off")+"-day359.mms"),save);
            Export("seed-"+seed+"-"+(enabled?"on":"off")+"-day359-save.json",new{save_sha256_base64=System.Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(System.Text.Encoding.UTF8.GetBytes(save))),same_version_replay_equal=true});
            return w;
        }
        sealed class TrackDocument
        {
            public long seed=0; public bool enabled=false; public int months=0; public string source=""; public long[] initial_identity=Array.Empty<long>(); public WorldState world=null;
        }
        static WorldState ReadTrack(long seed,bool enabled)
        {
            string path=Path.Combine(inputs,"seed-"+seed+"-"+(enabled?"on":"off")+".json");
            var data=JsonSerializer.Deserialize<TrackDocument>(File.ReadAllText(path),Json);
            Check(data.seed==seed&&data.enabled==enabled&&data.months==months&&data.source==SourceIdentity.Sha256,"loaded observation is another seed, version or horizon");
            Check(data.world.Month==months&&data.world.Day==months*30,"loaded world observation incomplete");
            var initial=Identity(Game.Open(Options(seed,enabled)).State);Check(data.initial_identity.SequenceEqual(initial),"loaded opening identity differs");
            Ledger(data.world,initial);return data.world;
        }
        static void CandidateTracksAndActualCrossControlAid()
        {
            tracks.Clear();long cross=0;bool changed=false;
            foreach(long seed in seeds) {
                WorldState a,b;
                if(inputs=="") {var off=RunTrack(seed,false);var on=RunTrack(seed,true);a=off.State;b=on.State;}
                else {a=ReadTrack(seed,false);b=ReadTrack(seed,true);}
                var opening=Geography.Create(Options(seed,true));Ranks(b,opening);
                foreach(string pid in opening.Polities.Keys)changed|=Different(Actual(a,pid,0),Actual(b,pid,0));
                var controls=opening.Regions.ToDictionary(x=>x.Key,x=>x.Value.Controller);var prior=new Dictionary<int,Dictionary<string,string>>();
                foreach(var batch in b.Batches.Values) {
                    prior[batch.Month]=new Dictionary<string,string>(controls);
                    foreach(var f in batch.Facts["polities"].Where(f=>f.Topic=="aggregate_administration_changed"||f.Topic=="aggregate_contested_control"))controls[f.Subject]=f.S("polity");
                }
                foreach(var f in Facts(b,"cabinet_opportunity_rank").Where(x=>x.Item2.N("authorized")>0&&x.Item2.N("external")==1)) {
                    string pid=f.Item2.Subject,rid=f.Item2.S("region");
                    var pools=b.FlowPools.Values.Where(p=>p.Kind=="relief"&&p.Origin=="treasury:"+pid&&p.Destination==rid&&p.StartMonth==f.Item1&&p.Status=="settled"&&prior[p.StartMonth][rid]!=pid).ToArray();
                    cross+=pools.Sum(p=>p.Silver);
                }
                tracks.Add(Tuple.Create(seed,a,b));
            }
            Check(changed,"scores changed no actual finite allocation in any ordinary seed");
            Check(cross>0,"no evidence-backed actual cross-controller aid reached another party in this horizon");
            Export("candidate-positive.json",new{actual_choice_differs=true,actual_cross_controller_silver_received=cross,seeds,months});
        }
        sealed class FeedbackCandidate
        {
            public long Seed; public string Polity,Region; public Observation Return,Original; public FlowPool Earlier;
        }
        static void OneActualReceiverFeedbackChangesLaterRealChoice()
        {
            Check(tracks.Count>0,"run candidate tracks before feedback search");var attempts=new List<object>();
            foreach(var track in tracks) {
                long seed=track.Item1;var s=track.Item3;
                var queue=new List<FeedbackCandidate>();var seen=new HashSet<string>(StringComparer.Ordinal);
                foreach(var voucher in Facts(s,"cabinet_opportunity_rank").Where(x=>x.Item2.N("authorized")>0)) {
                    string pid=voucher.Item2.Subject,rid=voucher.Item2.S("region");
                    foreach(string id in voucher.Item2.Refs) {
                        var returned=s.SignalPools[id];Observation original=returned;
                        if(returned.Status!="received"||returned.ReceivedMonth+2>=months)continue;
                        if(returned.Topic=="civil_alignment") {
                            string key=returned.Values.Text.ContainsKey("import/"+rid)?"import/"+rid:
                                returned.Values.Text.ContainsKey("arrivals/"+rid)?"arrivals/"+rid:"";
                            if(key==""||!s.SignalPools.TryGetValue(returned.Values.S(key),out original))continue;
                        } else if(returned.Topic!="tax_arrived"||returned.Values.S("region")!=rid||returned.Values.N("amount")<=0)continue;
                        if(!seen.Add(id+"|"+rid))continue;
                        var earlier=s.FlowPools.Values.Where(p=>p.Kind=="relief"&&p.Origin=="treasury:"+pid&&p.Destination==rid&&
                            p.Status=="settled"&&p.SettledMonth<original.SourceMonth).OrderByDescending(p=>p.SettledMonth).FirstOrDefault();
                        if(earlier==null)continue;
                        bool actualLocalReceipt=s.SignalPools.Values.Any(o=>o.Topic=="relief_arrived"&&o.Recipient=="region:"+rid&&
                            o.Values.Refs.Contains(earlier.Id)&&o.SourceMonth==earlier.SettledMonth&&o.Status=="received"&&o.ReceivedMonth<original.SourceMonth);
                        if(actualLocalReceipt)queue.Add(new FeedbackCandidate{Seed=seed,Polity=pid,Region=rid,Return=returned,Original=original,Earlier=earlier});
                    }
                }
                // This orders experiments; it does not predict their result or reproduce the score.
                foreach(var candidate in queue.OrderBy(c=>c.Return.Topic=="civil_alignment"?0:1).ThenBy(c=>c.Return.SourceMonth)) {
                    var returned=candidate.Return;string pid=candidate.Polity,rid=candidate.Region;
                    var fork=Game.Open(Options(seed,true));fork.AdvanceTo(returned.SourceMonth*30);var before=fork.State;
                    Check(before.SignalPools.TryGetValue(returned.Id,out var pending)&&pending.Status=="pending","feedback was never pending at the actual fork");
                    string save=fork.Save();var cut=Game.Restore(save);var physical=PhysicalProjection(cut.State);cut.WithholdStatistic(returned.Id,"qa/cabinet/one-feedback");
                    Check(physical==PhysicalProjection(cut.State),"withholding knowledge changed physical stocks, pools, commitments or control");
                    Same(cut.State.Interventions.Count,before.Interventions.Count+1,"only one intervention at the actual fork");
                    for(int n=1;n<=before.Month;n++)Check(Encode(cut.State.Batches[n])==Encode(before.Batches[n]),"withholding rewrote a frozen earlier batch");
                    cut.AdvanceTo(months*30);var c=cut.State;
                    Check(c.SignalPools[returned.Id].Status=="withheld"&&!c.Known.Values.Any(o=>o.Id==returned.Id),"withheld feedback reached its actor");
                    bool different=Different(Actual(s,pid,returned.ReceivedMonth,rid,true),Actual(c,pid,returned.ReceivedMonth,rid,true));
                    attempts.Add(new{seed,feedback=returned.Id,first_actual_receipt=candidate.Earlier.Id,original= candidate.Original.Id,different});
                    if(!different) { if(attempts.Count>=8)break;continue; }
                    Ledger(c,Identity(Game.Open(Options(seed,true)).State));
                    Export("feedback-positive.json",new{seed,proof_scope="actual settlement -> received fiscal/supply report -> later actual allocation; one report withheld",unproved_link="earlier aid causing the later trade/tax is temporal context, not established causation",earlier_disbursement_temporal_context=candidate.Earlier,original=candidate.Original,returned,
                        normal=Actual(s,pid,returned.ReceivedMonth,rid,true),withheld=Actual(c,pid,returned.ReceivedMonth,rid,true),normal_state=s,withheld_state=c});
                    Export("feedback-attempts.json",attempts);return;
                }
                if(attempts.Count>=8)break;
            }
            Export("feedback-attempts.json",attempts);
            throw new InvalidOperationException("No actual received return/supply -> referenced later choice -> actual later disbursement single-statistic counterfactual was proved (bounded search attempts="+attempts.Count+").");
        }
        public static void Run()
        {
            BaselineCompatibility();ZeroUnobservedOrInvalidExternalInterest();CandidateTracksAndActualCrossControlAid();OneActualReceiverFeedbackChangesLaterRealChoice();
        }
        public static int Execute(string[] args)
        {
            string mode="candidate";
            for(int i=0;i<args.Length;i++)switch(args[i]) {
                case "--mode":mode=args[++i];break;
                case "--months":months=int.Parse(args[++i]);break;
                case "--seeds":seeds=args[++i].Split(',').Select(long.Parse).ToArray();break;
                case "--out":output=args[++i];Directory.CreateDirectory(output);break;
                case "--inputs":inputs=args[++i];break;
                default:throw new ArgumentException("Unknown independent QA argument "+args[i]);
            }
            Check(months>=24,"cross-year comparison requires at least 24 months");
            int errors=0;
            void Case(string name,Action run) {
                try {run();results.Add(new{name,status="passed"});Console.WriteLine("PASS "+name);}
                catch(Exception e){errors++;results.Add(new{name,status="failed",reason=e.ToString()});Console.WriteLine("FAIL "+name+": "+e.Message);}
            }
            Case("DefaultAndExplicitOffKeepExistingFacts",BaselineCompatibility);
            if(mode=="candidate"||mode=="quick"||mode=="resume") {
                Case("NoEvidenceFutureStaleOtherActorAndDiplomacyDoNotAuthorizeForeignAid",ZeroUnobservedOrInvalidExternalInterest);
                Case("SyntheticDeliveredFiscalEvidenceIsActorScoped",DeliveredTaxHasOnlyItsOwnActorsInterest);
                if(mode=="candidate"||mode=="resume") {
                    Case("SameBudgetRealEvidenceThreeSeedsAndActualCrossControllerReceipt",CandidateTracksAndActualCrossControlAid);
                    Case("ActualReceiverFeedbackChangesLaterDisbursementWithOneStatisticWithheld",OneActualReceiverFeedbackChangesLaterRealChoice);
                }
            }
            Export("checks.json",new{source=SourceIdentity.Sha256,mode,seeds,months,errors,observation_inputs=inputs,checks=results});
            return errors==0?0:1;
        }
    }
}
