using System;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class PublicWorksChecks
    {
        public static void Run()
        {
            var o=Geography.Create(new WorldOptions());
            var i=new MonthInput { Opening=o,State=PublicWorks.Initial(o),Month=1 };
            foreach (var r in o.Regions.Values)
            {
                i.Accounts.Add(r.Id,new Account { AbleWorkers=r.People, Silver=r.Silver });
                i.Jurisdictions.Add(r.Id,new Jurisdiction { Region=r.Id,Controller=r.Controller,Collector=r.Controller });
            }
            foreach (var p in o.Polities.Values) i.Accounts.Add("treasury:"+p.Id,new Account { Silver=p.TreasurySilver });
            foreach (var e in o.Routes.Values) i.RouteRoom[e.Id]=e.Capacity;
            var opening=PublicWorks.Plan(i);
            if (!opening.Flows.Any() || opening.CapacityBonus.Count!=0)
                throw new Exception("Grant announcements changed capacity before workers were paid.");
            i.Month=2;i.State=opening.State;
            var payment=new Observation { Source="treasury:ming",Recipient="region:shuntian",Topic="investment_settled",
                SourceMonth=1,ReceivedMonth=2,BatchId="batch/1" };
            payment.Values.Text["region"]="shuntian";payment.Values.Text["polity"]="ming";
            payment.Values.Text["purpose"]="route_upkeep";payment.Values.Numbers["amount"]=2;
            i.Known.Add("settled",payment);
            var done=PublicWorks.Plan(i);
            if (done.CapacityBonus.Values.Sum()!=2 || done.State.Row("shuntian").N("public_labor")!=2)
                throw new Exception("Executed wages did not consume local work or produce usable capacity.");
            i.Month=3;i.State=done.State;
            var repeated=PublicWorks.Plan(i);
            if (repeated.CapacityBonus.Values.Sum()!=2 || repeated.State.Row("shuntian").N("public_labor")!=0)
                throw new Exception("A repeated payment observation funded duplicate work.");
        }
    }
}
