using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class CorridorWindowChecks
    {
        private static DomainState Initial(Opening opening) => new DomainState();
        private static DomainPlan Idle(MonthInput input) => new DomainPlan();

        private static DomainPlan SettleRegions(MonthInput input)
        {
            var plan=new DomainPlan();
            foreach (string id in input.Opening.Regions.Keys) plan.Regions[id]=new RegionSettlement();
            return plan;
        }

        private static DomainPlan Govern(MonthInput input)
        {
            var plan=new DomainPlan();
            foreach (string id in input.Opening.Regions.Keys)
                plan.Jurisdictions[id]=new Jurisdiction{Region=id,LegalPolity="p",Collector="p",Controller="p"};
            return plan;
        }

        private static DomainPlan Market(MonthInput input)
        {
            var plan=new DomainPlan();
            Check(!input.Options.Parameters.Keys.Any(k=>k.StartsWith("corridor_closure/",StringComparison.Ordinal)),
                "Future closure dates were exposed to the planner");
            foreach (var edge in input.Opening.Routes.Values)
            {
                var status=plan.State.Row(edge.Id);
                status.Numbers["blocked"]=input.Options.BlockedRoutes.Contains(edge.Id)?1:0;
                status.Numbers["room"]=input.RouteRoom[edge.Id];
                plan.Signals.Add(new Signal{Sender="region:"+edge.Origin,Recipient="region:"+edge.Destination,Topic="fixture_offer"});
                // Deliberately submit even on a closed road to exercise the shared settlement boundary.
                plan.Flows.Add(new FlowProposal{Kind="migration",Origin=edge.Origin,Destination=edge.Destination,
                    People=1,Basis="fixture_admission",Purpose="migration",Route=new List<string>{edge.Id}});
            }
            if(input.Month==1)
                plan.Flows.Add(new FlowProposal{Kind="trade",Origin="a",Destination="b",Grain=2,Silver=2,
                    Basis="fixture_trade",Purpose="food",Route=new List<string>{"ab"}});
            return plan;
        }

        private static World Open(int first,int last,string save=null,bool permanent=false,string corridor="river")
        {
            var opening=new Opening{StartYear=1627};
            opening.Polities["p"]=new PolitySpec{Seat="a"};
            foreach (var id in new[]{"a","b","c"})
                opening.Regions[id]=new RegionSpec{Id=id,Polity="p",Controller="p",LegalPolity="p",People=40,Grain=30,Silver=20};
            void Route(string id,string from,string to,string group,int days) =>
                opening.Routes.Add(id,new RouteSpec{Id=id,Origin=from,Destination=to,Corridor=group,Capacity=12,TravelDays=days});
            Route("ab","a","b","river",40); Route("ba","b","a","river",40);
            Route("ac","a","c","road",10); Route("ca","c","a","road",10);
            var options=new WorldOptions{StartYear=1627};
            var window=new Record();
            window.Numbers["first_month"]=first;window.Numbers["last_month"]=last;
            options.Parameters["corridor_closure/"+corridor]=window;
            if(permanent)options.BlockedRoutes.Add("ba");
            var rules=new[]{new DomainRule("environment","fixture",Initial,SettleRegions),new DomainRule("polities","fixture",Initial,Govern),
                new DomainRule("economy","fixture",Initial,Market),new DomainRule("public","fixture",Initial,Idle),new DomainRule("history","fixture",Initial,Idle)};
            return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
        }

        private static void Check(bool condition,string message)
        {if(!condition)throw new InvalidOperationException(message);}

        private static void CheckMonth(World w,int month,bool closed)
        {
            w.AdvanceTo(month*30);
            var state=w.State;
            foreach(string edge in new[]{"ab","ba","ac","ca"})
            {
                bool blocked=closed && (edge=="ab" || edge=="ba");
                var row=state.Domains["economy"].Rows[edge];
                Check(row.N("blocked")== (blocked?1:0) && (row.N("room")==0)==blocked,"Wrong current planner access for "+edge);
                var migration=state.FlowPools.Values.Where(p=>p.Kind=="migration" && p.StartMonth==month && p.Route.Single()==edge);
                Check(migration.Sum(p=>p.People)==(blocked?0:1),"Planning/actual dispatch disagreed for "+edge);
                var report=state.SignalPools.Values.Single(o=>o.Topic=="fixture_offer" && o.SourceMonth==month &&
                    o.Source=="region:"+edge[0] && o.Recipient=="region:"+edge[1]);
                Check(report.Status==(blocked?"undeliverable":"pending"),"Administrative path/cache mismatch for "+edge);
            }
            var totals=w.Conservation();
            Check(totals.N("people")==120 && totals.N("grain")==90 && totals.N("silver")==60,"Outstanding flows failed custody conservation");
        }

        public static void Run()
        {
            var startClosed=Open(1,2);
            CheckMonth(startClosed,1,true);CheckMonth(startClosed,2,true);
            string closedSave=startClosed.Save();
            CheckMonth(startClosed,3,false);
            var restart=Open(1,2,closedSave);restart.AdvanceTo(90);
            Check(restart.Save()==startClosed.Save(),"A closed-window save failed to reopen at the same boundary");
            Check(!startClosed.State.SignalPools.Values.Any(o=>o.Topic=="fixture_offer" && o.SourceMonth==1 &&
                o.Source=="region:a" && o.Recipient=="region:b" && o.Status!="undeliverable"),"An undeliverable offer was retroactively delivered");

            var w=Open(2,3);
            CheckMonth(w,1,false);
            var original=w.State.FlowPools.Values.Single(p=>p.Kind=="trade");string atDispatch=w.Save();
            CheckMonth(w,2,true);CheckMonth(w,3,true);string beforeReopen=w.Save();
            Check(w.State.FlowPools[original.Id].SettledMonth==3 && w.State.FlowPools[original.Id].DueMonth==3,
                "Closure retimed an existing delivery");
            var payment=w.State.FlowPools.Values.Single(p=>p.Kind=="payment" && p.Basis==original.Id);
            Check(payment.Silver==2 && payment.StartMonth==3 && payment.DueMonth==5,"Closure lost the contracted return");
            Check(w.Recall("region:b",3,"fixture_offer").Any(o=>o.Source=="region:a" && o.SourceMonth==1),"A previously sent report lost its due date");
            CheckMonth(w,4,false);CheckMonth(w,5,false);
            Check(w.State.FlowPools[payment.Id].SettledMonth==5 && w.State.Accounts["a"].Silver==22,
                "A previously reserved return was not actually received");
            foreach(string snapshot in new[]{atDispatch,beforeReopen})
            {
                var resumed=Open(2,3,snapshot);resumed.AdvanceTo(150);
                Check(resumed.Save()==w.Save(),"Transit or access differed after loading");
            }

            var partial=Open(1,2,permanent:true);partial.AdvanceTo(90);
            var views=partial.State.Domains["economy"].Rows;
            Check(views["ab"].N("blocked")==0 && views["ba"].N("blocked")==1,"Reopening erased a permanent directional restriction");
            foreach(var bad in new[]{(0,1,"river"),(3,1,"river"),(1,2,"unknown")})
            {
                try {Open(bad.Item1,bad.Item2,corridor:bad.Item3);}
                catch(ArgumentException){continue;}
                throw new InvalidOperationException("Invalid corridor interval was accepted");
            }
        }
    }
}
