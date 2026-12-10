using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static void TestFiberAcquisition(Account a,string id,string bucket,long quantity,long silver)
        {
            string prefix=StockBook+"fiber/"+bucket+"/";
            var arrival=new FlowPool{Id=id,Kind="fiber_trade",Destination=a.Id,Fiber=quantity,Silver=silver,Status="settled"};
            NoteFiberPurchase(a,prefix,arrival,quantity,silver);
            Add(a,prefix+"units",quantity);Add(a,prefix+"cost",silver);a.Fiber+=quantity;
        }

        private static Fact TestProductionDraw(Account holder,long batch,long paid)
        {
            var f=TakeCommercialStock(holder,"fiber",batch,recordProductionEvidence:true);
            holder.Fiber-=batch;
            var journal=new List<Fact>();var work=new IndustrySettlement{FiberUsed=batch,YarnProduced=batch,WorkersUsed=batch};
            if(paid>0)
            {
                var wage=new Fact{Topic="private_wage_settled",Subject=holder.Id,Basis="test-paid-work"};
                wage.Text["employer"]=holder.Id;wage.Text["recipient"]=WageHolder(holder.Id);
                foreach(string key in new[]{"output_units","worked_hours","fiber_used","paid_silver"})wage.Numbers[key]=paid;
                journal.Add(wage);
            }
            AttributeSpinning(holder.Id,work,f,journal);
            return journal.SingleOrDefault(row=>row.Topic=="production_attributed");
        }

        public static void CheckAttributionLimits()
        {
            const string region="local-producer";
            var a=new Account{Id=region};
            TestFiberAcquisition(a,"received-market-4","unverified",4,4);
            var homogenous=TestProductionDraw(a,2,1);
            Require(homogenous.N("material_cost_known")==1&&homogenous.N("material_cost_silver")==1&&
                homogenous.N("verified_material_and_wage")==2&&homogenous.N("unverified_units_min")==1&&
                homogenous.S("operator")==a.Id&&homogenous.S("output_holder")==a.Id&&homogenous.S("worker_holder")==WageHolder(region)&&
                homogenous.Refs.Contains("received-market-4"),"Verified region's purchase price was lost or transferred to the wage holder");
            a=new Account{Id=region,Fiber=1};TestFiberAcquisition(a,"purchased-one","business",1,4);
            var mixed=TestProductionDraw(a,2,1);
            Require(mixed.N("priced_input_min")==0&&mixed.N("priced_input_max")==1&&mixed.N("material_cost_known")==0&&
                !mixed.Numbers.ContainsKey("material_cost_silver")&&!mixed.Numbers.ContainsKey("verified_material_and_wage")&&
                mixed.N("paid_silver")==1,"Mixed locally made and bought fibre acquired an invented price");
            a=new Account{Id=region};
            TestFiberAcquisition(a,"at-one","business",1,1);TestFiberAcquisition(a,"at-three","business",1,3);
            var subset=TestProductionDraw(a,1,1);var rest=TestProductionDraw(a,1,1);
            foreach(var row in new[]{subset,rest})
                Require(row.N("priced_input_min")==1&&row.N("priced_input_max")==1&&row.N("material_cost_known")==0&&
                    !row.Numbers.ContainsKey("material_cost_silver"),"Average cost of a blended stock masqueraded as an exact unit purchase price");
            a=new Account{Id=region};
            TestFiberAcquisition(a,"at-one","business",1,1);TestFiberAcquisition(a,"at-three","business",1,3);
            var full=TestProductionDraw(a,2,2);
            Require(full.N("material_cost_silver")==4&&full.N("verified_material_and_wage")==6&&full.Refs.Contains("at-one")&&
                full.Refs.Contains("at-three"),"Complete unbroken purchase cohort did not preserve its true aggregate acquisition cost");
            a=new Account{Id=region};TestFiberAcquisition(a,"input-loan-financed","restricted",1,5);
            var loan=TestProductionDraw(a,1,1);
            Require(loan.N("restricted_units_min")==1&&loan.N("material_cost_silver")==5&&loan.S("output_sale")=="unobserved"&&
                !loan.Numbers.ContainsKey("profit")&&!loan.Numbers.ContainsKey("revenue"),"A funded raw input was presented as free income");
            Require(TestProductionDraw(new Account{Id=region,Fiber=1},1,0)==null,"Unpaid household output acquired a private wage work attribution");
            Console.WriteLine("PASS production ownership and acquisition costs: priced, mixed price, blended bought/local, funded and unpaid inputs; incomplete coverage leaves the cost unknown");
        }
    }

    internal static class ProductionAttributionGame
    {
        static void Need(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
        static List<Fact> Attributions(Batch b) => b.Facts.TryGetValue("settlement",out var facts)
            ?facts.Where(f=>f.Topic=="production_attributed").ToList():new List<Fact>();

        public static void Run(string oldConfig,string oldTrajectory,string dest)
        {
            Directory.CreateDirectory(dest);
            const string rid="jianghuai";const int end=19;
            // Read configuration, not state, from the previous locked release.
            string old=File.ReadAllText(oldConfig);
            var opt=WorldSave.ReadOptions(old);
            using var stream=new GZipStream(File.OpenRead(oldTrajectory),CompressionMode.Decompress);
            using var json=JsonDocument.Parse(stream);
            Need(json.RootElement.GetProperty("rules_sha").GetString()=="25d7c079b908355e530d9131b40cc8e23e222f05b2a8b32d0e61d923c78536ed","Expected archived 25d7 baseline");
            var baseline=Game.Open(opt);
            var enabled=WorldSave.ReadOptions(old);enabled.Parameters["earned_livelihood"].Numbers["production_attribution_enabled"]=1;
            var normal=Game.Open(enabled);string common=null,single=null;World held=null;
            var observed=new List<object>();int equalRegionPeriods=0;
            for(int m=1;m<=end;m++)
            {
                normal.AdvanceTo(m*30);baseline.AdvanceTo(m*30);
                var s=normal.State;var t=baseline.State;var act=s.Batches[m];
                foreach(var region in json.RootElement.GetProperty("periods")[m-1].GetProperty("regions").EnumerateObject())
                {
                    var a=s.Accounts[region.Name];var b=t.Accounts[region.Name];var x=region.Value;
                    foreach(var triple in new[]{("people",a.People,b.People),("grain",a.Grain,b.Grain),("silver",a.Silver,b.Silver),
                        ("Fiber",a.Fiber,b.Fiber),("Yarn",a.Yarn,b.Yarn),("Cloth",a.Cloth,b.Cloth)})
                        Need(triple.Item2==triple.Item3&&triple.Item3==x.GetProperty(triple.Item1).GetInt64(),"Changed real account "+region.Name+"/"+m+"/"+triple.Item1);
                    equalRegionPeriods++;
                }
                Need(Attributions(t.Batches[m]).Count==0,"Old options published candidate attribution");
                if(m==5)
                {
                    common=normal.Save();single=s.SignalPools.Values.Single(o=>o.SourceMonth==5&&o.Topic=="fiber_paid"&&
                        o.Source=="region:nanjing"&&o.Recipient=="region:"+rid).Id;
                    held=Game.Restore(common);held.WithholdStatistic(single,"controlled-cut-one-actual-pay-source");
                    File.WriteAllText(Path.Combine(dest,"before-one-receipt.mms"),common);
                }
                if(held!=null)held.AdvanceTo(m*30);
                var local=Attributions(act).Where(f=>f.Subject==rid).ToList();
                foreach(var f in local)
                {
                    Need(f.N("worked_hours")==1&&f.N("paid_silver")==1&&f.N("output_units")==1&&f.S("operator")==rid&&
                        f.S("input_holder")==rid&&f.S("output_holder")==rid&&f.S("worker_holder")=="wage:"+rid+":textile_workers","Wrong work or holder");
                    Need(act.Facts["settlement"].Any(e=>e.Topic=="private_wage_settled"&&f.Refs.Contains(e.Basis)),"Missing paid-work source");
                    foreach(string id in f.Refs.Where(id=>id.StartsWith("flow/",StringComparison.Ordinal)))
                        Need(s.FlowPools[id].Status=="settled"&&s.FlowPools[id].Destination==rid&&s.FlowPools[id].Fiber>0,"Referenced input was not actually delivered to its operator");
                }
                if(m==7||m==18)Need(local.Count==1&&local[0].N("material_cost_known")==1&&local[0].N("material_cost_silver")==1&&
                    local[0].N("verified_material_and_wage")==2&&local[0].Refs.Any(id=>id.StartsWith("flow/",StringComparison.Ordinal)),"Ordinary fully evidenced purchased input lost its true landed cost");
                if(m==12)Need(local.Count==1&&local[0].N("material_cost_known")==0&&!local[0].Numbers.ContainsKey("material_cost_silver"),"Newly harvested local input gained an invented price");
                if(m==8||m==19)Need(act.OpeningBalances[rid].Yarn==2&&act.Industry[rid].YarnUsed==2&&act.Industry[rid].ClothProduced==2,
                    "The previous two yarn units were not both consumed by local weaving");
                var hn=held?.State;
                if(m==7)
                {
                    var replacement=hn.Batches[m].Facts["settlement"].Single(f=>f.Topic=="private_wage_settled"&&f.Subject==rid);
                    var original=act.Facts["settlement"].Single(f=>f.Topic=="private_wage_settled"&&f.Subject==rid);
                    var substitute=replacement.Numbers.Single(v=>v.Key.StartsWith("funding/",StringComparison.Ordinal)&&v.Value==1);
                    var replacementNotice=hn.SignalPools[substitute.Key.Substring(8)];
                    var heldOutput=Attributions(hn.Batches[m]).Single(f=>f.Subject==rid);
                    Need(original.N("funding/"+single)==1&&replacement.N("funding/"+single)==0&&
                        replacementNotice.Source=="region:songjiang"&&replacementNotice.Recipient=="region:"+rid&&
                        replacementNotice.Status=="received"&&replacementNotice.ReceivedMonth<m&&
                        heldOutput.N("material_cost_silver")==1&&heldOutput.N("output_units")==1&&
                        heldOutput.S("output_holder")==rid,"Withholding a true fund did not preserve the distinct physical input and settled alternative payment evidence");
                }
                if(m==9||m==12)
                {
                    string title="private:jianghuai:land_title";
                    Need(act.SettledFlows.Select(id=>s.FlowPools[id]).Any(f=>f.Kind=="rent"&&f.Destination==title&&f.Silver==2)&&
                        !Attributions(act).Any(f=>f.S("operator")==title||f.S("output_holder")==title),
                        "Actual title rent was used to claim a different producer's output");
                }
                observed.Add(new{month=m,openingYarn=act.OpeningBalances[rid].Yarn,book=local,
                    fiberUsed=act.Industry[rid].FiberUsed,yarnUsed=act.Industry[rid].YarnUsed,cloth=act.Industry[rid].ClothProduced,
                    held=hn==null?null:Attributions(hn.Batches[m]).Where(f=>f.Subject==rid).ToList(),
                    funding=act.Facts.TryGetValue("settlement",out var nr)?nr.Where(f=>f.Topic=="private_wage_settled"&&f.Subject==rid).ToList():null,
                    heldFunding=hn!=null&&hn.Batches[m].Facts.TryGetValue("settlement",out var hr)?hr.Where(f=>f.Topic=="private_wage_settled"&&f.Subject==rid).ToList():null});
            }
            Need(Game.Restore(normal.Save()).Save()==normal.Save()&&Game.Restore(held.Save()).Save()==held.Save(),"New production record changed on native replay");
            File.WriteAllText(Path.Combine(dest,"ordinary.mms"),normal.Save());File.WriteAllText(Path.Combine(dest,"single-receipt-held.mms"),held.Save());
            File.WriteAllText(Path.Combine(dest,"native-evidence.json"),JsonSerializer.Serialize(new{
                rules=SourceIdentity.Sha256,archivedRules=json.RootElement.GetProperty("rules_sha").GetString(),equalRegionPeriods,
                dimensionsPerRegion=6,singleHeldStatistic=single,oldConfigReadOnly=true,sameVersionReplay=true,observed},new JsonSerializerOptions{IncludeFields=true,WriteIndented=true}));
            Console.WriteLine("PASS ordinary 1644/0 M1–19: verified 361 region-periods across 6 real stocks against archived 25d7 and disabled current branch; M7/M18 paid yarn 1 material + 1 wage, M12 only wage priced; native receipt fork and both replays.");
        }
    }
}
