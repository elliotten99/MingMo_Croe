using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public static class PublicWorks
    {
        public static DomainState Initial(Opening opening)
        {
            var state=new DomainState();
            foreach (var r in opening.Regions.Values)
            {
                var row=state.Row(r.Id);
                row.Text["controller"]=r.Controller;
                row.Text["collector"]=r.Controller;
                row.Numbers["backlog"]=r.Controller==r.LegalPolity?0:1;
            }
            return state;
        }

        public static DomainPlan Plan(MonthInput input)
        {
            var output=new DomainPlan();
            foreach (var pair in input.State.Rows)
            {
                var row=output.State.Row(pair.Key);
                foreach (var n in pair.Value.Numbers) row.Numbers[n.Key]=n.Value;
                foreach (var t in pair.Value.Text) row.Text[t.Key]=t.Value;
            }
            var roads=new Economy.Roads(input.Opening.Routes.Values.Where(e=>input.RouteRoom.TryGetValue(e.Id,out long room)&&room>0)
                .Select(e=>(e.Id,e.Origin,e.Destination,e.TravelDays)));
            foreach (var rid in input.Opening.Regions.Keys) Perform(input,output,rid);
            foreach (var p in input.Opening.Polities.Values) Fund(input,output,roads,p);
            return output;
        }

        private static void Perform(MonthInput input,DomainPlan output,string rid)
        {
            var office=output.State.Row(rid);
            var j=input.Jurisdictions[rid];
            long backlog=office.N("backlog"), works=office.N("works"), slots=office.N("slots");
            if (office.S("collector")!=j.Collector) ++backlog;
            if (office.S("controller")!=j.Controller) ++backlog;
            office.Text["collector"]=j.Collector;
            office.Text["controller"]=j.Controller;
            if (input.Month%6==0 && works>0) --works;
            if (input.Month%4==0 && slots>0) --slots;
            long remaining=Math.Max(0,input.Accounts[rid].AbleWorkers/25), used=0;
            foreach (var notice in input.Observations("region:"+rid,"investment_settled").OrderBy(o=>o.Source,StringComparer.Ordinal))
            {
                var v=notice.Values;
                string key="receipt/"+notice.Source, pid=v.S("polity"), purpose=v.S("purpose");
                if (v.S("region")!=rid || notice.SourceMonth<=office.N(key)) continue;
                office.Numbers[key]=notice.SourceMonth;
                if (pid!=j.Controller && pid!=j.Collector) continue;
                long funded=v.N("amount"), service=Math.Min(remaining,funded);
                if (purpose=="commission_review")
                {
                    service=Math.Min(service,backlog);
                    backlog-=service;
                    slots=Math.Min(4,slots+service);
                    office.Numbers["appointments_reviewed"]=office.N("appointments_reviewed")+service;
                }
                else if (purpose=="route_upkeep")
                {
                    service=Math.Min(service,8-works);
                    works+=service;
                }
                else continue;
                if (service<=0) continue;
                remaining-=service;
                used+=service;
                var fact=new Fact { Topic="public_service_performed",Subject=rid,Basis=notice.BatchId };
                fact.Text["purpose"]=purpose; fact.Text["polity"]=pid;
                fact.Numbers["units"]=service; fact.Numbers["funded"]=funded; fact.Numbers["effective_month"]=input.Month+1;
                output.Facts.Add(fact);
            }
            office.Numbers["works"]=works;
            office.Numbers["backlog"]=backlog;
            office.Numbers["slots"]=slots;
            office.Numbers["public_labor"]=used;
            output.AdminBonus[rid]=slots;
            if (works>0)
            {
                var lane=input.Opening.Routes.Values.Where(e=>e.Origin==rid)
                    .OrderByDescending(e=>e.Capacity).ThenBy(e=>e.Id,StringComparer.Ordinal).FirstOrDefault();
                if (lane!=null) output.CapacityBonus[lane.Id]=works;
            }
        }

        private static void Fund(MonthInput input,DomainPlan output,Economy.Roads roads,PolitySpec p)
        {
            var previous=output.State.Row("budget/"+p.Id);
            long free=input.Accounts["treasury:"+p.Id].Silver-p.N("reserve");
            if (!p.Active || free<=0 || input.Month-previous.N("month",-4)<3) return;
            var choices=new List<(string Place,string Purpose,long Need,long Works,Economy.Path Route,string Basis)>();
            foreach (var r in input.Opening.Regions.Values)
            {
                var report=input.Observations("polity:"+p.Id,"regional_return").FirstOrDefault(o=>o.Source=="region:"+r.Id);
                if (r.Id!=p.Seat && (report==null || !report.Values.Numbers.ContainsKey("public_works"))) continue;
                var seat=output.State.Row(p.Seat);
                string collector= r.Id==p.Seat ? seat.S("collector") : report.Values.S("collector");
                if (p.Id!=collector) continue;
                long reviews=r.Id==p.Seat ? seat.N("backlog") : report.Values.N("public_backlog");
                long works=r.Id==p.Seat ? seat.N("works") : report.Values.N("public_works");
                if (reviews==0 && works>=5) continue;
                var route=roads.Find(p.Seat,r.Id);
                if (route!=null) choices.Add((r.Id,reviews>0?"commission_review":"route_upkeep",reviews,works,route,
                    report?.BatchId??"seat/"+p.Seat));
            }
            if (choices.Count==0) return;
            var c=choices.OrderByDescending(x=>x.Need).ThenBy(x=>x.Works).ThenBy(x=>x.Place==previous.S("region"))
                .ThenBy(x=>x.Route.Days).ThenBy(x=>x.Place,StringComparer.Ordinal).First();
            var claim=new FlowProposal { Kind="investment",Origin="treasury:"+p.Id,Destination=c.Place,
                Route=c.Route.Edges.ToList(),Silver=Math.Min(2,free),Priority=24,Purpose=c.Purpose,Basis=c.Basis };
            output.Flows.Add(claim);
            previous.Numbers["month"]=input.Month;
            previous.Text["region"]=c.Place;
            previous.Text["purpose"]=c.Purpose;
            var fact=new Fact { Topic="public_appropriation_proposed",Subject=c.Place,Basis=c.Basis };
            fact.Text["polity"]=p.Id;fact.Text["purpose"]=c.Purpose;fact.Numbers["amount"]=claim.Silver;
            output.Facts.Add(fact);
        }
    }
}
