using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MingMo.Core
{
    // Controlled buyer/seller prices, population allocation and an operating
    // window. Every order, shipment, remittance, labour match and payroll is
    // settled through the public World, including its ordinary household workshop.
    internal static class NonCottonPayrollChecks
    {
        const string Mill="mill",Market="market",Worker="wage:mill:textile_workers";
        const int WorkMonth=15;

        static void Check(bool value,string failure)
        {
            if(!value)throw new InvalidOperationException(failure);
        }

        static Opening Setup(bool noSpinningCotton)
        {
            var o=new Opening{Version="controlled-retail-payroll/1",StartYear=1644};
            o.Polities["p"]=new PolitySpec{Id="p",Seat=Mill};
            foreach(string place in new[]{Mill,Market})
            {
                var r=new RegionSpec{Id=place,Polity="p",LegalPolity="p",Controller="p",People=20,Grain=5,
                    Silver=place==Mill?5:12,Fiber=place==Mill?(noSpinningCotton?4:5):0,Yarn=place==Mill?1:0};
                r.Numbers["textile_frames"]=1;
                o.Regions.Add(place,r);
                var other=place==Mill?Market:Mill;
                string lane=place+">"+other;
                o.Routes.Add(lane,new RouteSpec{Id=lane,Origin=place,Destination=other,Capacity=10,TravelDays=1,Corridor="two-markets"});
            }
            return o;
        }

        static WorldOptions Options()
        {
            var o=new WorldOptions{StartYear=1644,HistoryEnabled=false};
            foreach(var key in new[]{"earned_livelihood","private_employment"})o.Parameters[key]=new Record{Numbers={["enabled"]=1}};
            return o;
        }

        static IEnumerable<DomainRule> Rules()
        {
            return new[]{new DomainRule("environment","controlled-labour/1",Initial,Nature),
                new DomainRule("economy","controlled-grain-orders/1",Initial,MarketDecisions),
                new DomainRule("nonfarm","controlled-raw-orders-plus-normal-workshop/1",Initial,Workshop),
                new DomainRule("polities","opening-rights/1",Initial,Administration),
                new DomainRule("history","empty/1",Initial,Idle),new DomainRule("public","empty/1",Initial,Idle)};
        }

        static DomainState Initial(Opening o)
        {
            var s=new DomainState();
            foreach(string id in o.Regions.Keys)s.Row(id);
            return s;
        }

        static DomainPlan Idle(MonthInput input) => new DomainPlan();

        static DomainPlan Administration(MonthInput i)
        {
            var p=new DomainPlan();
            foreach(var r in i.Opening.Regions.Values)
                p.Jurisdictions[r.Id]=new Jurisdiction{Region=r.Id,Controller="p",Collector="p",LegalPolity="p",Basis="opening"};
            return p;
        }

        static DomainPlan Nature(MonthInput i)
        {
            var p=new DomainPlan();
            foreach(var r in i.Opening.Regions.Values)p.Regions[r.Id]=new RegionSettlement{
                Need=1,Produced=1,Consumed=1,NonfarmWorkers=r.Id==Mill&&i.Month==WorkMonth?1:0};
            WageLivelihoodRules.Plan(i,p);
            return p;
        }

        static Signal Quote(string seller,string buyer,string topic,long price,int month,long units=1)
        {
            var q=new Signal{Topic=topic,Sender="region:"+seller,Recipient="region:"+buyer,Lag=1};
            q.Values.Text["region"]=seller;
            q.Values.Numbers["as_of"]=month;
            q.Values.Numbers["unit_price"]=price;
            q.Values.Numbers[topic=="fiber_offer"?"units":"grain"]=units;
            return q;
        }

        static void Respond(MonthInput i,DomainPlan p,string seller,string buyer,string topic)
        {
            var q=i.Observations("region:"+buyer,topic).Single(o=>o.Source=="region:"+seller);
            bool raw=topic=="fiber_offer";
            long units=q.Values.N(raw?"units":"grain");
            p.Flows.Add(new FlowProposal{Kind=raw?"fiber_trade":"trade",Origin=seller,Destination=buyer,
                Purpose=raw?"textile_input":"temporary_market",Grain=raw?0:units,Fiber=raw?units:0,
                Silver=checked(units*q.Values.N("unit_price")),Basis=q.Id,Authorization=q.Id,Route=new List<string>{seller+">"+buyer}});
        }

        static DomainPlan Workshop(MonthInput i)
        {
            // At the test payroll cutoff the full ordinary (unpaid) production
            // planner can still use the very same material, frames and person-month.
            if(i.Month==WorkMonth)return Nonfarm.Plan(i);
            var p=new DomainPlan();
            foreach(var r in i.Opening.Regions.Keys)
            {
                p.Industry[r]=new IndustrySettlement();
                p.State.Row(r).Numbers["labor_requested"]=r==Mill&&i.Month==WorkMonth-1?1:0;
            }
            if(i.Month==1)p.Signals.Add(Quote(Mill,Market,"fiber_offer",2,i.Month,4));
            if(i.Month==3)Respond(i,p,Mill,Market,"fiber_offer");
            return p;
        }

        static DomainPlan MarketDecisions(MonthInput i)
        {
            var p=new DomainPlan();
            if(i.Month==5)p.Signals.Add(Quote(Market,Mill,"regional_offer",2,i.Month,4));
            if(i.Month==7&&i.Observations("region:"+Mill,"fiber_paid").Any(o=>o.Values.N("silver")==8))
                Respond(i,p,Market,Mill,"regional_offer");
            if(i.Month==9&&i.Accounts[Mill].Grain>i.Accounts[Mill].Need)
                p.Signals.Add(Quote(Mill,Market,"regional_offer",3,i.Month));
            if(i.Month==11)Respond(i,p,Mill,Market,"regional_offer");
            return p;
        }

        static object RunArm(World w,bool held,bool rawAvailable,string folder,string label)
        {
            var before=w.State;var cash=before.Accounts[Mill].Silver;
            var sale=before.Batches[13].Facts["settlement"].Single(f=>f.Topic=="commodity_margin_settled"&&f.Subject==Mill);
            string id=sale.Refs.Last();var beforeCash=before.Accounts[Mill];
            string first=before.Batches[5].Facts["settlement"].Single(f=>f.Topic=="commodity_margin_settled").Refs.Last();
            var purchase=before.FlowPools.Values.Single(p=>p.Kind=="trade"&&p.StartMonth==7);
            var resale=before.FlowPools.Values.Single(p=>p.Kind=="trade"&&p.StartMonth==11);
            Check(before.SignalPools[id].Status=="pending"&&before.SignalPools[id].Topic=="trade_paid"&&
                before.SignalPools[id].Values.Refs.Contains(sale.Basis)&&before.FlowPools[sale.Basis].Status=="settled","Missing physical grain remittance before fork");
            Check(purchase.Status=="settled"&&purchase.Silver==8&&purchase.Grain==4&&purchase.Destination==Mill&&
                resale.Status=="settled"&&resale.Silver==3&&resale.Grain==1&&resale.Origin==Mill&&
                sale.N("cost_basis")==2&&sale.N("actual_silver")==3&&sale.N("net_earnings")==1&&
                beforeCash.N("commercial_proceeds/"+id)==1&&beforeCash.N("cotton_proceeds/"+first)==0,
                "Raw legacy income still available or same holder's grain margin missing");
            foreach(int month in new[]{9,10,11})Check(before.Batches[month].Regions[Mill].Consumed==1,
                "Consumption of the three other units was not booked during storage");
            Check(before.Accounts[Mill].N("merchandise/grain/business/units")==0&&
                before.Accounts[Mill].N("merchandise/grain/business/cost")==0,
                "Other purchased units or their acquisition cost were spent twice");
            if(held)w.WithholdStatistic(id,"withhold-mill-grain-remittance");
            Check(w.State.Accounts[Mill].Silver==cash&&w.State.Accounts[Mill].N("commercial_proceeds/"+id)==1,
                "Withholding the report changed realised money or pre-existing margin");
            w.AdvanceTo(14*30);var prior=w.State;
            Check(prior.SignalPools[id].Status==(held?"withheld":"received")&&prior.Accounts[Mill].Silver==cash,"Unexpected receipt or physical cash change");
            w.AdvanceTo(WorkMonth*30);
            var after=w.State;var b=after.Batches[WorkMonth];var a=after.Accounts[Mill];var purse=after.Accounts[Worker];
            var journal=b.Facts.TryGetValue("settlement",out var records)?records:new List<Fact>();
            var pay=journal.SingleOrDefault(f=>f.Topic=="private_wage_settled"&&f.Subject==Mill);
            var reserved=journal.SingleOrDefault(f=>f.Topic=="private_wage_reserved"&&f.Subject==Mill);
            var available=b.Facts["environment"].Single(f=>f.Topic=="private_wage_labor_available"&&f.Subject==Mill);
            var work=b.Industry[Mill];
            bool signed=!held&&rawAvailable;long paid=signed?1:0;
            Check(available.N("workers")==1&&work.WorkersUsed==1&&a.NonfarmWorkers==1&&purse.People==0,"Synthetic setup did not preserve one shared local shift");
            Check(a.Silver==cash-paid&&purse.Silver==paid&&a.N("commercial_proceeds/"+id)==1-paid&&
                a.N("cotton_proceeds/"+first)==0&&w.Conservation().N("silver")==17,"Mismatch in payer, recipient, income source or conserved cash");
            if(signed)
                Check(pay!=null&&reserved!=null&&reserved.N("funding/"+id)==1&&pay.N("funding/"+id)==1&&pay.N("funding/"+first)==0&&
                    pay.S("employer")==Mill&&pay.S("recipient")==Worker&&pay.N("worked_hours")==1&&pay.N("paid_silver")==1&&
                    pay.N("output_units")==1&&pay.N("fiber_used")==1&&work.FiberUsed==1&&work.YarnProduced==1&&
                    work.ClothProduced==0&&a.Fiber==prior.Accounts[Mill].Fiber-1&&a.Yarn==prior.Accounts[Mill].Yarn+1,
                    "Did not see actual post-production payment and ordinary asset movements from the non-cotton receipt");
            else
                Check(pay==null&&reserved==null&&work.FiberUsed==0&&work.YarnProduced==0&&work.ClothProduced==1&&
                    a.Yarn==prior.Accounts[Mill].Yarn-1,"Unheard sale or absent raw input paid a shift or disabled household weaving");
            var result=new {label,source=id,upstreamCottonReceipt=first,sourceStatus=after.SignalPools[id].Status,
                purchaseId=purchase.Id,boughtUnits=purchase.Grain,boughtCost=purchase.Silver,
                resaleId=resale.Id,soldUnits=resale.Grain,soldFor=resale.Silver,payment=sale,priorMonthPayrollCash=prior.Accounts[Mill].Silver,
                closingEmployerCash=a.Silver,closingWorkerCash=purse.Silver,marginRemaining=a.N("commercial_proceeds/"+id),
                localWilling=available.N("workers"),localShift=work.WorkersUsed,rawUsed=work.FiberUsed,spunYarn=work.YarnProduced,
                wovenCloth=work.ClothProduced,openingFiber=prior.Accounts[Mill].Fiber,closingFiber=a.Fiber,openingYarn=prior.Accounts[Mill].Yarn,
                closingYarn=a.Yarn,reserved,settledWage=pay,conservedSilver=w.Conservation().N("silver"),end=w.StateHash()};
            if(folder!=null)File.WriteAllText(Path.Combine(folder,label+".mms"),w.Save());
            Console.WriteLine("PASS non-cotton payroll "+label+"; grain 2 cost / 3 paid / 1 margin, wage "+
                purse.Silver+", paid cotton spinning "+work.YarnProduced+", household weaving "+work.ClothProduced+", one actual labour shift");
            return result;
        }

        public static void Run(string folder=null)
        {
            if(folder!=null)Directory.CreateDirectory(folder);
            var o=Options();var opening=Setup(false);
            var baseWorld=new World(opening,o,Rules());baseWorld.AdvanceTo(13*30);
            var prefix=baseWorld.Save();
            if(folder!=null)File.WriteAllText(Path.Combine(folder,"before-receipt.mms"),prefix);
            var normal=World.Load(prefix,opening,o,Rules());var held=World.Load(prefix,opening,o,Rules());
            var outputs=new List<object>{RunArm(normal,false,true,folder,"received"),RunArm(held,true,true,folder,"withheld")};
            var rawOpening=Setup(true);var noRaw=new World(rawOpening,o,Rules());noRaw.AdvanceTo(13*30);
            outputs.Add(RunArm(noRaw,false,false,folder,"raw-exhausted"));
            Check(World.Load(held.Save(),opening,o,Rules()).Save()==held.Save()&&
                World.Load(normal.Save(),opening,o,Rules()).Save()==normal.Save(),"Same-config replay changed one of the terminal branches");
            if(folder!=null)File.WriteAllText(Path.Combine(folder,"evidence.json"),JsonSerializer.Serialize(
                new {rules=SourceIdentity.Sha256,synthetic=true,commonDay=390,workMonth=WorkMonth,outputs,receiptForkReplay=true},
                new JsonSerializerOptions{IncludeFields=true,WriteIndented=true}));
        }
    }
}
