using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    // Controlled domain participants submit proposals to the unmodified clearing engine.
    public static class RepairSettlementChecks
    {
        static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
        static DomainState Initial(Opening o)=>new DomainState();
        static DomainPlan Idle(MonthInput i)=>new DomainPlan{State=i.State};
        static DomainPlan Nature(MonthInput i)
        {
            var p=Idle(i);foreach(string r in i.Opening.Regions.Keys)p.Regions[r]=new RegionSettlement{QualifiedWorkers=1,QualifiedServiceWorkers=1};
            var f=new Fact{Topic="group_pressure",Subject="b"};f.Numbers["infrastructure_damage"]=1;p.Facts.Add(f);return p;
        }
        static DomainPlan Cabinet(MonthInput i)
        {
            var p=Idle(i);foreach(string r in i.Opening.Regions.Keys)
                p.Jurisdictions[r]=new Jurisdiction{Region=r,LegalPolity="p",Controller="p",Collector="p"};
            return p;
        }
        static Record Params(MonthInput i)=>i.Options.Parameters["repair_procurement"];
        static string Seller(MonthInput i)=>Params(i).S("seller","a");
        static Record Letter(MonthInput i)
        {
            var v=new Record();v.Text["case_id"]="repair/b/1";v.Text["region"]="b";v.Text["controller"]="p";
            v.Numbers["as_of"]=i.Month;v.Numbers["valid_until"]=Params(i).N("expires",24);v.Numbers["units"]=1;return v;
        }
        static DomainPlan Office(MonthInput i)
        {
            var p=Idle(i);if(!RepairProcurement.Enabled(i.Options))return p;
            var active=p.State.Row("repair_request/b");active.Numbers["reviewed"]=i.Month;
            if(i.Month==2)
            {
                var v=Letter(i);v.Text["observation_key"]=v.S("case_id");
                active.Text["case_id"]=v.S("case_id");active.Text["controller"]="p";
                active.Numbers["issued"]=i.Month;active.Numbers["uncovered"]=1;p.OfficeHoursUsed["b"]=1;v.Refs.Add("group_pressure/b/1");
                foreach(string dst in new[]{"region:a","region:b","polity:p"})
                    p.Signals.Add(new Signal{Topic="public_material_request",Sender="region:b",Recipient=dst,Values=v});
            }
            if(i.PreviousFacts.TryGetValue("settlement",out var receipts))
                foreach(var f in receipts)
                {
                    Check(f.Subject=="b"&&f.N("tools")==1&&f.N("building_material")==1&&f.N("as_of")==i.Month-1,"unbacked stock receipt");
                    var intake=p.State.Row("repair_delivery/b/"+f.Basis);
                    intake.Text["case_id"]=f.S("case_id");intake.Numbers["received_month"]=i.Month;
                    intake.Numbers["settled_month"]=f.N("settled_month");intake.Refs.Add(f.Basis);
                    foreach(string asset in new[]{"tools","building_material"})
                        p.State.Row("public_store/b/"+asset).Numbers[f.Basis]=1;
                    var r=p.State.Row("delivery");Check(!r.Refs.Contains(f.Basis),"second receipt for same physical lot");
                    r.Numbers["units"]=r.N("units")+1;r.Numbers["month"]=i.Month;r.Refs.Add(f.Basis);
                }
            return p;
        }
        static DomainPlan Market(MonthInput i)
        {
            var p=Idle(i);if(!RepairProcurement.Enabled(i.Options))return p;
            string seller=Seller(i), mode=Params(i).S("mode","purchase");
            string escrow=RepairProcurement.Escrow("b"),key="repair/b/1";
            Observation read(string dst,string topic)=>i.Observations(dst,topic).FirstOrDefault();
            var request=read("region:"+seller,"public_material_request");
            if(mode!="refuse"&&request!=null&&i.Month<=Params(i).N("expires",24)&&p.State.Row("offered").N("month")==0)
            {
                var v=Letter(i);v.Text["seller"]=seller;v.Text["mode"]=mode;v.Text["observation_key"]=key+"/"+seller;
                v.Numbers["unit_price"]=mode=="gift"?0:3;v.Numbers["retained_timber"]=1;v.Numbers["retained_iron_tools"]=1;
                v.Refs.Add(request.Id);foreach(string dst in new[]{"region:b","polity:p"})
                    p.Signals.Add(new Signal{Sender="region:"+seller,Recipient=dst,Topic="public_material_offer",Values=v});
                p.State.Row("offered").Numbers["month"]=i.Month;
            }
            foreach(bool funding in new[]{true,false})
            {
                string dst=funding?"polity:p":"region:b";
                var demand=read(dst,"public_material_request");var quote=read(dst,"public_material_offer");
                if(demand==null||quote==null||funding&&mode!="purchase")continue;
                var f=new FlowProposal{Kind=funding?"repair_funding":mode=="gift"?"repair_gift":"repair_purchase",
                    Origin=funding?"treasury:p":seller,Destination=escrow,Silver=mode=="gift"?0:3,Purpose=key,
                    Basis=demand.Id,Authorization=Params(i).N("forge")==1?"unknown":quote.Id};
                if((funding?"a":seller)!="b")f.Route.Add("ab");
                p.Flows.Add(f);
            }
            return p;
        }
        static DomainRule[] Rules()=>new[]{
            new DomainRule("environment","1",Initial,Nature),new DomainRule("polities","1",Initial,Cabinet),
            new DomainRule("history","1",Initial,Idle),new DomainRule("public","1",Initial,Office),
            new DomainRule("economy","1",Initial,Market)};
        static void Scenario(string name,string mode,long funds,long capacity,bool closed,bool local,bool forge,long stock,bool expected,bool refund=false)
        {
            var opt=new WorldOptions();
            var cfg=new Record();cfg.Numbers["enabled"]=1;cfg.Text["mode"]=mode;cfg.Text["seller"]=local?"b":"a";
            cfg.Numbers["expires"]=18;cfg.Numbers["forge"]=forge?1:0;opt.Parameters["repair_procurement"]=cfg;
            if(closed)opt.BlockedRoutes.Add("ab");
            var o=new Opening{StartYear=opt.StartYear,StartMonth=1,Profile=opt.Profile};
            foreach(var rid in new[]{"a","b"})
                o.Regions[rid]=new RegionSpec{Id=rid,Controller="p",LegalPolity="p",Polity="p",People=10};
            string seller=local?"b":"a";
            o.Regions[seller].SectorStock["timber"]=stock;o.Regions[seller].SectorStock["iron_tools"]=2;
            o.Polities["p"]=new PolitySpec{Id="p",Seat="a",TreasurySilver=funds};
            o.Routes["ab"]=new RouteSpec{Id="ab",Origin="a",Destination="b",Capacity=capacity,TravelDays=10,Corridor="shared"};
            o.Routes["ba"]=new RouteSpec{Id="ba",Origin="b",Destination="a",Capacity=capacity,TravelDays=10,Corridor="shared"};
            var w=new World(o,opt,Rules());bool restored=false,seenEscrow=false,seenCargo=false;
            for(int m=1;m<=23;m++)
            {
                w.AdvanceTo(30*m);var s=w.State;var flows=s.FlowPools.Values;
                Check(s.Accounts.Values.Sum(a=>a.Silver)+flows.Where(f=>f.Status=="in_transit").Sum(f=>f.Silver)==funds,name+" silver conservation M"+m);
                var custody=w.Conservation();
                Check(custody.N("sector/timber")==stock&&custody.N("sector/iron_tools")==2,name+" all custody M"+m);
                var funded=flows.FirstOrDefault(f=>f.Kind=="repair_funding");
                var cargo=flows.FirstOrDefault(f=>f.Kind=="repair_purchase"||f.Kind=="repair_gift");
                if(s.Accounts[RepairProcurement.Escrow("b")].Silver>0)seenEscrow=true;
                if(cargo!=null&&cargo.Status=="in_transit")
                {
                    seenCargo=true;Check(cargo.Load==2&&s.Accounts[seller].Silver==0,name+" premature payment or cargo");
                    Check(!s.Domains["public"].Rows.ContainsKey("delivery"),"warehouse credited before landing");
                    if(!restored)
                    {
                        var copy=World.Load(w.Save(),o,opt,Rules());copy.AdvanceTo(23*30);
                        var whole=new World(o,opt,Rules());whole.AdvanceTo(23*30);
                        Check(copy.StateHash()==whole.StateHash(),"in-transit replay");restored=true;
                    }
                }
                if(funded!=null&&funded.Status=="in_transit")Check(cargo==null,"spent remittance in transit");
                if(cargo!=null&&cargo.SettledMonth==m)Check(!s.Domains["public"].Rows.ContainsKey("delivery"),"same batch consumed settlement");
            }
            var end=w.State;var list=end.FlowPools.Values.ToList();
            int delivered=list.Count(f=>(f.Kind=="repair_purchase"||f.Kind=="repair_gift")&&f.Status=="settled");
            Check(delivered==(expected?1:0),name+" delivered "+delivered);
            Check(end.Accounts[seller].SectorStock["timber"]==stock-delivered&&end.Accounts[seller].SectorStock["iron_tools"]==2-delivered,name+" materials");
            if(expected){var got=end.Domains["public"].Rows["delivery"];
                var cargo=list.Single(f=>f.Kind=="repair_purchase"||f.Kind=="repair_gift");
                Check(seenCargo&&restored&&got.N("month")==cargo.SettledMonth+1&&got.N("units")==1&&got.Refs.Single()==cargo.Id,name+" custody");}
            long price=expected&&mode=="purchase"?3:0;
            Check(end.Accounts[seller].Silver==price&&end.Accounts["treasury:p"].Silver==funds-price&&
                end.Accounts[RepairProcurement.Escrow("b")].Silver==0,name+" final silver");
            Check(list.Count(f=>f.Kind=="repair_refund")== (refund?1:0),name+" returned");
            if(price>0||refund)Check(seenEscrow,name+" never funded");
        }
        public static void Run()
        {
            Scenario("priced crossing","purchase",9,4,false,false,false,2,true);
            Scenario("priced same location","purchase",9,4,false,true,false,2,true);
            Scenario("gift with no silver","gift",0,2,false,false,false,2,true);
            Scenario("seller refusal","refuse",9,4,false,false,false,2,false);
            Scenario("no public funds","purchase",0,4,false,false,false,2,false);
            Scenario("closed route","purchase",9,4,true,false,false,2,false);
            Scenario("two places without return courier","purchase",9,2,false,false,false,2,false,true);
            Scenario("reserved last timber","purchase",9,4,false,false,false,1,false,true);
            Scenario("unknown quote","purchase",9,4,false,false,true,2,false);
        }
    }
}
