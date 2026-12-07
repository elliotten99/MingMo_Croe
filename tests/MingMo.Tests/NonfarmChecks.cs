using System;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    internal static class NonfarmChecks
    {
        private static void Require(bool condition,string message)
        {
            if(!condition) throw new InvalidOperationException(message);
        }

        private static MonthInput Fixture()
        {
            var opening=new Opening();
            foreach(var id in new[]{"source","mills"})
            {
                var spec=new RegionSpec{Id=id,People=100};
                spec.Numbers["textile_frames"]=4;
                spec.MarketContacts.Add(id=="source"?"mills":"source");
                opening.Regions.Add(id,spec);
            }
            foreach(var r in opening.Regions.Values)
            {
                string other=r.MarketContacts[0]; string key=r.Id+">"+other;
                opening.Routes.Add(key,new RouteSpec{Id=key,Origin=r.Id,Destination=other,TravelDays=1,Capacity=20,Corridor="shared"});
            }
            var input=new MonthInput{Month=4,MonthOfYear=4,Opening=opening,State=Nonfarm.Initial(opening)};
            foreach(var id in opening.Regions.Keys)
            {
                input.Accounts.Add(id,new Account{Id=id,Location=id,People=100,NonfarmWorkers=12,WaterPercent=100});
                var land=new Record(); land.Numbers["fiber_land_units"]=id=="source"?4:0;
                land.Numbers["fiber_harvest_month"]=4;
                input.Land.Add(id,land);
                input.Environment.Row("region/"+id).Numbers["fiber_water_percent"]=100;
            }
            foreach(var lane in opening.Routes) input.RouteRoom[lane.Key]=lane.Value.Capacity;
            return input;
        }

        public static void Run()
        {
            var input=Fixture();
            input.Accounts["source"].Fiber=20;
            input.Accounts["source"].Yarn=2;
            input.Accounts["source"].Cloth=5;
            input.Accounts["mills"].Silver=3;
            var quote=new Observation{Id="posted-and-received",Source="region:source",Recipient="region:mills",
                Topic="fiber_offer",SourceMonth=2,ReceivedMonth=3,BatchId="before"};
            quote.Values.Numbers["units"]=10;
            quote.Values.Numbers["unit_price"]=2;
            input.Known["quote"]=quote;
            var plan=Nonfarm.Plan(input);
            var worked=plan.Industry["source"];
            Require(worked.FiberProduced==12 && worked.YarnProduced==4 && worked.ClothProduced==0,
                "opening cloth satisfied demand; a confirmed crop takes four workers and spinning four more");
            Require(worked.WorkersUsed==8 && worked.FiberUsed==4 && worked.ClothUsed==2,"independent worker and raw material balances");
            Require(plan.Facts.Single(f=>f.Topic=="cloth_provided" && f.Subject=="source").N("amount")==1,
                "the office can only be offered cloth leaving private stores");
            Require(!plan.Flows.Any(),"cash for established local needs is unavailable to spend twice");
            var loan=plan.Signals.Single(s=>s.Topic=="working_capital_request" && s.Sender=="region:mills");
            Require(loan.Values.N("limit")==16,"four textile frames with eight missing fibre at two silver");
            input.Accounts["mills"].WorkingCapital=2;
            var funded=Nonfarm.Plan(input).Flows.Single();
            Require(funded.Fiber==1 && funded.Silver==2,"one settled, restricted input loan buys one previously unaffordable lot");
            input.Accounts["mills"].WorkingCapital=0;
            input.Accounts["mills"].Silver=10;
            plan=Nonfarm.Plan(input);
            var trade=plan.Flows.Single();
            Require(trade.Fiber==4 && trade.Silver==8 && trade.Authorization==quote.Id && trade.Route.SequenceEqual(new[]{"source>mills"}),
                "a real buying balance funds a feasible physical offer");
            input.Known.Clear();
            Require(!Nonfarm.Plan(input).Flows.Any() && !Nonfarm.Plan(input).Signals.Any(s=>s.Topic=="working_capital_request"),
                "a remote balance cannot substitute for a buyer's actual received quote");
            input.Accounts["source"].NonfarmWorkers=0;
            Require(Nonfarm.Plan(input).Industry["source"].FiberProduced==0,"land alone cannot harvest fibre");
            input.Accounts["source"].NonfarmWorkers=12; input.Accounts["source"].Fiber=0;input.Accounts["source"].Yarn=0;
            worked=Nonfarm.Plan(input).Industry["source"];
            Require(worked.FiberProduced==12 && worked.YarnProduced==0 && worked.ClothProduced==0,
                "newly harvested material cannot undergo a second or third operation in the same batch");
            input.Environment.Rows["region/source"].Numbers["fiber_water_percent"]=0;
            Require(Nonfarm.Plan(input).Industry["source"].FiberProduced==0,"water on the harvest date cannot replace growing-season exposure");
            input.Environment.Rows["region/source"].Numbers["fiber_water_percent"]=100;
            input.Options.Parameters.Add("nonfarm/raw/source",new Record());
            input.Options.Parameters["nonfarm/raw/source"].Numbers["harvest_capacity"]=0;
            Require(Nonfarm.Plan(input).Industry["source"].FiberProduced==0,"cutting one raw source preserves pre-existing stock");
        }
    }
}
