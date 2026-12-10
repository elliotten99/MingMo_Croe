using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    internal static class HousingOfferChecks
    {
        private static DomainState Initial(Opening _) => new DomainState();
        private static DomainPlan Idle(MonthInput _) => new DomainPlan();
        private static DomainPlan Local(MonthInput i)
        {
            var p=new DomainPlan();
            foreach(var r in i.Opening.Regions.Keys)p.Regions[r]=new RegionSettlement();
            return p;
        }
        private static DomainPlan Authorities(MonthInput i)
        {
            var plan=new DomainPlan();
            foreach(string r in i.Opening.Regions.Keys)
                plan.Jurisdictions[r]=new Jurisdiction{Region=r,LegalPolity="p",Collector="p",Controller="p"};
            return plan;
        }
        private static DomainPlan Requests(MonthInput i)
        {
            var p=new DomainPlan();var opt=i.Options.Parameters["fixture"];
            if(i.Month==1)
            {
                var v=new Record();v.Text["region"]="host";v.Numbers["as_of"]=1;
                v.Numbers["host_places"]=2;v.Numbers["housing_room"]=4;
                p.Signals.Add(new Signal{Sender="region:host",Recipient="region:home",Topic="regional_offer",Lag=1,Values=v});
            }
            bool repeat=opt.N("repeat")==1;
            if(i.Month!=opt.N("month") && !(repeat && i.Month==opt.N("month")+1))return p;
            var seen=i.Observations("region:home","regional_offer").SingleOrDefault();
            string id=opt.N("forge")==1?"invented-offer":seen?.Id??"no-receipt";
            p.Flows.Add(new FlowProposal{Kind="migration",Origin="home",Destination="host",People=repeat && i.Month==opt.N("month")?1:4,
                Purpose="housing_displacement",Basis=id,Authorization=opt.N("fake_support")==1?"fictional-seat":"",
                Route=new List<string>{"outward"}});
            return p;
        }
        private static World Trial(int month,bool forge=false,bool support=false,bool cut=false,bool repeat=false,string saved=null,int until=0)
        {
            var o=new WorldOptions{StartYear=1627,HistoryEnabled=false};
            o.Parameters["fixture"]=new Record();o.Parameters["fixture"].Numbers["month"]=month;
            o.Parameters["fixture"].Numbers["repeat"]=repeat?1:0;
            o.Parameters["fixture"].Numbers["forge"]=forge?1:0;o.Parameters["fixture"].Numbers["fake_support"]=support?1:0;
            o.Parameters["building_assets"]=new Record();o.Parameters["building_assets"].Numbers["enabled"]=1;
            var g=new Opening{StartYear=1627};g.Polities["p"]=new PolitySpec{Seat="host"};
            foreach(string id in new[]{"home","host"})
            {
                var r=new RegionSpec{Id=id,People=4,Grain=8,Controller="p",LegalPolity="p",Polity="p"};
                r.MarketContacts.Add(id=="home"?"host":"home");
                const string k="asset/housing/";r.Text[k+"basis"]="fixture/"+id;r.Text[k+"unit"]="building";
                r.Text[k+"capacity_unit"]="resident_place";r.Numbers[k+"opening"]=id=="host"?8:1;r.Numbers[k+"capacity_per_unit"]=1;
                g.Regions[id]=r;
            }
            g.Routes["outward"]=new RouteSpec{Id="outward",Origin="home",Destination="host",Capacity=8,TravelDays=1};
            g.Routes["notice"]=new RouteSpec{Id="notice",Origin="host",Destination="home",Capacity=8,TravelDays=1};
            if(cut)o.BlockedRoutes.Add("notice");
            var rules=new[]{new DomainRule("history","1",Initial,Idle),new DomainRule("public","1",Initial,Idle),
                new DomainRule("environment","1",Initial,Local),new DomainRule("economy","1",Initial,Requests),
                new DomainRule("polities","1",Initial,Authorities)};
            var w=saved==null?new World(g,o,rules):World.Load(saved,g,o,rules);
            w.AdvanceTo(until>0?until:(month+1)*30);
            return w;
        }
        public static void Run()
        {
            var checkpoint=Trial(3,repeat:true,until:90).Save();
            var direct=Trial(3,repeat:true,until:150);
            var fromSave=Trial(3,repeat:true,saved:checkpoint,until:150);
            var admissions=direct.State.FlowPools.Values.Where(p=>p.Kind=="migration").OrderBy(p=>p.StartMonth).ToArray();
            if(admissions.Length!=2 || admissions[0].People!=1 || admissions[1].People!=1 ||
                direct.State.Accounts["host"].People!=6 || fromSave.Save()!=direct.Save())
                throw new Exception("One two-place invitation exceeded after partial departure: moved="+admissions.Sum(x=>x.People));
            var s=Trial(3).State;var actual=s.FlowPools.Values.Single(x=>x.Kind=="migration");
            if(actual.People!=2 || actual.Status!="settled" || s.Accounts["home"].People!=2 || s.Accounts["host"].People!=6)
                throw new Exception("Actual admitted people must fit the delivered two-place local offer");
            foreach(var rejected in new[]{Trial(2),Trial(3,true),Trial(3,false,true),Trial(5),Trial(3,false,false,true)})
                if(rejected.State.FlowPools.Values.Any(x=>x.Kind=="migration") || rejected.State.Accounts["home"].People!=4)
                    throw new Exception("Premature, fabricated, expired or undelivered permission cannot move people");
        }
    }
}
