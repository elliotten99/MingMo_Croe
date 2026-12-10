using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    internal static class ShelterCertificateChecks
    {
        private static DomainState Empty(Opening _) => new DomainState();
        private static DomainPlan Idle(MonthInput _) => new DomainPlan();
        private static DomainPlan Environment(MonthInput i)
        {
            var plan=new DomainPlan();
            foreach(string r in i.Opening.Regions.Keys)
            {
                plan.Regions[r]=new RegionSettlement();
                var labor=new Fact{Topic="region_social_settled",Subject=r};
                labor.Numbers["public_labor_used"]=r=="host" && i.Month==3?2:0;
                plan.Facts.Add(labor);
            }
            return plan;
        }
        private static DomainPlan Politics(MonthInput i)
        {
            var plan=new DomainPlan();
            foreach(var r in i.Opening.Regions.Values)
                plan.Jurisdictions[r.Id]=new Jurisdiction{Region=r.Id,Collector=r.Polity,Controller=r.Polity,LegalPolity=r.Polity};
            if(i.Month==1)plan.Policies.Add(new Policy{Kind="relief",Polity=i.Options.Parameters["probe"].S("sponsor"),
                Region="host",Limit=2,StartMonth=1,EndMonth=1,Purpose="recovery_service",Basis="eligible/host"});
            return plan;
        }
        private static DomainPlan Office(MonthInput i)
        {
            var plan=new DomainPlan();var opt=i.Options.Parameters["probe"];
            if(i.Month!=4 && !(i.Month==5 && opt.N("reissue")==1))return plan;
            var receipt=i.Observations("region:host","relief_arrived").Single();
            var done=new Fact{Topic="local_recovery_completed",Subject="host",Basis="reception/host/4"};
            done.Numbers["resident_places"]=opt.N("reserved");done.Numbers["as_of"]=4;done.Numbers["labor_month"]=3;done.Numbers["workers_used"]=2;
            done.Numbers["reception_units"]=2;done.Numbers["service_units"]=2;done.Numbers["grant_sessions"]=2;
            done.Refs.Add("region_social_settled/host/3");done.Refs.Add(receipt.Id);done.Refs.AddRange(receipt.Values.Refs);
            if(i.Month==4)
            {
                var grant=plan.State.Row("recovery_grant/"+receipt.Id);
                grant.Numbers["paid"]=receipt.Values.N("amount");grant.Numbers["remaining"]=0;
                plan.Facts.Add(done);
            }
            var v=new Record();v.Text["region"]="host";v.Text["controller"]="home_office";
            v.Numbers["resident_places"]=opt.N("reserved");v.Numbers["as_of"]=i.Month;v.Numbers["valid_until"]=7;v.Numbers["hosting_places"]=2;
            v.Refs.Add(done.Basis);v.Refs.AddRange(done.Refs);
            plan.Signals.Add(new Signal{Topic="local_recovery_return",Sender="region:host",Recipient="region:host",Values=v,Lag=1});
            return plan;
        }
        private static DomainPlan Economy(MonthInput i)
        {
            var p=new DomainPlan();var opt=i.Options.Parameters["probe"];
            if(i.Month==1)
            {
                var flow=new FlowProposal{Kind="relief",Origin="treasury:"+opt.S("sponsor"),Destination="host",Silver=2,
                    Purpose="recovery_service",Basis="eligible/host"};
                if(opt.S("sponsor")=="visiting_office")flow.Route.Add("out");
                p.Flows.Add(flow);
            }
            if(i.Month==4 || i.Month==5)
            {
                var v=new Record();v.Text["region"]="host";v.Numbers["as_of"]=i.Month;v.Numbers["host_places"]=3;
                p.Signals.Add(new Signal{Topic="regional_offer",Sender="region:host",Recipient="region:home",Values=v,Lag=1});
            }
            bool splitHousing=opt.N("split_housing")==1;
            if(splitHousing && i.Month>=8)return MingMo.Core.Economy.Plan(i);
            if(i.Month!=6 && (i.Month!=7 || splitHousing))return p;
            var service=i.Observations("region:host","local_recovery_return").Single();
            var board=new Fact{Topic="regional_shelter_balance",Subject="host",Basis="shelter/host/"+i.Month};
            long used=i.Month==7 && opt.N("overclaim")==1?2:1;
            board.Numbers["service_places_used/"+service.Id]=used;
            board.Numbers["service_occupants/"+service.Id]=i.Month==6?used:0;
            board.Refs.Add(service.Id);p.Facts.Add(board);
            var invitation=i.Observations("region:home","regional_offer").Single();
            if(splitHousing)
                p.Flows.Add(new FlowProposal{Kind="migration",Origin="home",Destination="host",Purpose="housing_displacement",
                    People=1,Basis=invitation.Id,Route=new List<string>{"out"}});
            p.Flows.Add(new FlowProposal{Kind="migration",Origin="home",Destination="host",
                Purpose=splitHousing?"housing_displacement":"supported_migration",People=splitHousing?1:3,
                Basis=invitation.Id,Authorization=service.Id,Route=new List<string>{"out"}});
            return p;
        }
        private static World Open(string sponsor,bool reissue=false,bool overclaim=false,string saved=null,long reserved=0,bool splitHousing=false)
        {
            var o=new WorldOptions{StartYear=1627,HistoryEnabled=false};
            o.Parameters["building_assets"]=new Record();o.Parameters["building_assets"].Numbers["enabled"]=1;
            var opt=new Record();opt.Text["sponsor"]=sponsor;opt.Numbers["reissue"]=reissue?1:0;
            opt.Numbers["reserved"]=reserved;opt.Numbers["overclaim"]=overclaim?1:0;o.Parameters["probe"]=opt;opt.Numbers["split_housing"]=splitHousing?1:0;
            var g=new Opening{StartYear=1627};
            foreach(string id in new[]{"host","home"})
            {
                string pid=id=="host"?"home_office":"visiting_office";
                g.Polities[pid]=new PolitySpec{Id=pid,Seat=id,TreasurySilver=3};
                var r=new RegionSpec{Id=id,People=6,Grain=12,Polity=pid,Controller=pid,LegalPolity=pid};
                r.MarketContacts.Add(id=="home"?"host":"home");
                const string k="asset/housing/";r.Text[k+"basis"]="synth/"+id;r.Text[k+"unit"]="building";
                r.Text[k+"capacity_unit"]="resident_place";r.Numbers[k+"opening"]=12;r.Numbers[k+"capacity_per_unit"]=1;g.Regions[id]=r;
            }
            g.Routes["out"]=new RouteSpec{Id="out",Origin="home",Destination="host",Capacity=8,TravelDays=1};
            g.Routes["back"]=new RouteSpec{Id="back",Origin="host",Destination="home",Capacity=8,TravelDays=1};
            var rules=new[]{new DomainRule("environment","1",Empty,Environment),new DomainRule("history","1",Empty,Idle),
                new DomainRule("polities","1",Empty,Politics),new DomainRule("public","1",Empty,Office),new DomainRule("economy","1",Empty,Economy)};
            return saved==null?new World(g,o,rules):World.Load(saved,g,o,rules);
        }
        internal static void SplitHousingArrivalsBothCountForReturn()
        {
            var world=Open("home_office",splitHousing:true);world.AdvanceTo(270);
            var state=world.State;
            var arrived=state.FlowPools.Values.Where(p=>p.Kind=="migration" && p.Purpose=="housing_displacement" &&
                p.Origin=="home" && p.Destination=="host" && p.Status=="settled").ToArray();
            if(arrived.Length!=2 || arrived.Any(p=>p.SettledMonth!=7 || p.People!=1 || p.PeopleGroups.Count!=0) ||
                arrived.Count(p=>p.Authorization.Length>0)!=1)
                throw new Exception("Expected one ordinary and one supported housing arrival without group tracking");
            var receipt=state.SignalPools.Values.Single(o=>o.Topic=="migration_arrived" &&
                o.Recipient=="region:host" && o.Source=="region:home" && o.SourceMonth==7);
            if(receipt.Status!="received" || receipt.ReceivedMonth!=8 || receipt.Values.N("people")!=2 || receipt.Values.Refs.Count!=2)
                throw new Exception("Expected both arrivals in one received local clearing receipt");
            long purpose=receipt.Values.N("people_by_purpose/housing_displacement");
            long homeCohort=state.Domains["economy"].Rows["shelter/host"].N("from/home");
            if(purpose!=2 || homeCohort!=2)
                throw new Exception("Both actual arrivals should qualify for return: purpose="+purpose+", cohort="+homeCohort);
        }

        internal static void Run()
        {
            SplitHousingArrivalsBothCountForReturn();
            foreach(string sponsor in new[]{"home_office","visiting_office"})
            {
                var w=Open(sponsor);w.AdvanceTo(180);var mid=w.Save();w.AdvanceTo(240);
                var s=w.State;var moved=s.FlowPools.Values.Where(x=>x.Kind=="migration").ToArray();
                if(moved.Length!=1 || moved[0].People!=1 || moved[0].Status!="settled" ||
                    s.Accounts["host"].People!=7 || s.Accounts["host"].Silver!=2 ||
                    s.Accounts["treasury:"+sponsor].Silver!=1 || s.Accounts["home"].People!=5)
                    throw new Exception("Two paid places: local=1, travelling="+moved.Sum(x=>x.People)+", sponsor="+sponsor);
                var reload=Open(sponsor,saved:mid);reload.AdvanceTo(240);
                if(reload.Save()!=w.Save())throw new Exception("In-transit service capacity did not survive replay");
                Console.WriteLine("sponsor="+sponsor+" actual funding=2, local admissions=1, travelling=1, final host=7, in-transit replay matched");
            }
            var localOnly=Open("home_office",reserved:2);
            localOnly.AdvanceTo(240);
            if(localOnly.State.FlowPools.Values.Any(p=>p.Kind=="migration") || localOnly.State.Accounts["host"].People!=6)
                throw new Exception("An unoccupied resident-only place was offered for migration");
            CheckRollback(Open("home_office",reissue:true),4,"Reception report lacks its own completed local service");
            CheckRollback(Open("visiting_office",overclaim:true),6,"Local and travelling admissions exceed the same completed reception service");
        }
        private static void CheckRollback(World w,int goodMonth,string expected)
        {
            w.AdvanceTo(goodMonth*30);string before=w.Save();
            try {w.AdvanceTo((goodMonth+1)*30);}
            catch(InvalidOperationException e) when(e.Message==expected)
            {
                if(w.Save()==before && w.Day==goodMonth*30)return;
                throw new Exception("Rejection changed the last closed batch");
            }
            throw new Exception("Expected an invalid room or workforce claim to roll back");
        }
    }
}
