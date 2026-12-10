using System;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    // Uses the official openings and actual settled public procurement; the faulting public
    // callback reroutes a completion while leaving its paid lot, cash and workforce unchanged.
    public static class HousingProcurementChecks
    {
        static void Require(bool condition,string reason)
        {
            if(!condition)throw new InvalidOperationException(reason);
        }

        internal static WorldOptions Options(bool shock)
        {
            var o=new WorldOptions{StartYear=shock?1640:1627,Seed=0,Shock=shock,HistoryEnabled=shock,
                Profile=shock?"jianghuai_shallow_storage":"standard"};
            foreach(string k in new[]{"building_assets","repair_procurement","cabinet_opportunity"})
                o.Parameters[k]=new Record{Numbers={["enabled"]=1}};
            o.Parameters["repair_procurement"].Text["mode"]="purchase";
            if(!shock)
            {
                o.Parameters["outcome_feedback"]=new Record{Numbers={["enabled"]=1}};
                var c=new Record{Numbers={["enabled"]=1,["opening_year"]=1627,["systematic_migration_sampling"]=1}};
                foreach(string r in Geography.Create(o).Regions.Keys)c.Numbers["initial_clerical/"+r]=r=="central_plains"?4:2;
                o.Parameters["population_composition"]=c;
            }
            return o;
        }

        static void ReportControls()
        {
            var o=Options(false);
            var a=new AssetStock{Family="housing",Region="test",CapacityPerUnit=10,Sound=5,Opening=5};
            var report=new Observation{Id="known",Topic="regional_return",Status="received",Source="region:test",
                Recipient="region:test",SourceMonth=4,ReceivedMonth=5};
            report.Values.Text["region"]="test";report.Values.Text["controller"]="p";
            report.Values.Numbers["as_of"]=4;report.Values.Numbers["people"]=100;report.Values.Numbers["housing_capacity"]=90;
            long Need()=>BuildingAssets.ReportedHousingShortfall(o,6,"test","p",report,57,a);
            Require(Need()==0,"candidate must be opt-in");
            o.Parameters["building_assets"].Numbers["local_crowding_new_build"]=1;
            Require(Need()==7,"both observed shortfalls bound the candidate in resident places");
            report.Values.Numbers["housing_capacity"]=97;Require(Need()==3,"observed shortfall did not bind");
            report.ReceivedMonth=6;Require(Need()==0,"same-batch report");report.ReceivedMonth=5;
            report.Source="region:other";Require(Need()==0,"another district's report");report.Source="region:test";
            report.Values.Text["controller"]="old";Require(Need()==0,"former office");report.Values.Text["controller"]="p";
            Require(BuildingAssets.ReportedHousingShortfall(o,9,"test","p",report,57,a)==0,"expired report");
            Require(BuildingAssets.ReportedHousingShortfall(o,6,"test","p",report,49,a)==0,"released housing shortfall");
        }

        static Fact Duplicate(Fact source)
        {
            var copy=new Fact{Topic=source.Topic,Subject=source.Subject,Basis=source.Basis};
            foreach(var field in source.Numbers)copy.Numbers[field.Key]=field.Value;
            foreach(var field in source.Text)copy.Text[field.Key]=field.Value;
            copy.Refs.AddRange(source.Refs);return copy;
        }

        static void RedirectSettledKit(bool wrongOperation)
        {
            var o=Options(wrongOperation);
            var normal=Game.Open(o);normal.AdvanceTo(48*30);
            var ledger=normal.State;
            string rid=wrongOperation?"lingnan":"sichuan",family=wrongOperation?"housing":"granary";
            string operation=wrongOperation?"repair":"new_build", redirectedFamily=wrongOperation?family:"housing";
            var actual=ledger.Batches.Values.SelectMany(b=>b.Facts["public"]).FirstOrDefault(f=>
                f.Subject==rid && f.Topic=="asset_project_completed" && f.S("family")==family && f.S("operation")==operation &&
                f.Refs.Any(id=>ledger.FlowPools.TryGetValue(id,out var k) && k.Kind=="repair_purchase"));
            Require(actual!=null,"positive control must actually consume a purchased kit: "+rid);
            var lot=actual.Refs.Select(id=>ledger.FlowPools.TryGetValue(id,out var value)?value:null)
                .First(p=>p!=null && p.Kind=="repair_purchase");
            var mandate=ledger.SignalPools[lot.Basis];
            Require(lot.Status=="settled" && mandate.Values.S("family")==family && mandate.Values.S("operation")==operation &&
                actual.N("workers_used")>0 && actual.N("silver_used")>0 &&
                actual.N("input/tools/"+lot.Id)>0 && actual.N("input/building_material/"+lot.Id)>0,
                "positive control lacks original office mandate, work, or settled inputs");
            int end=checked((int)actual.N("as_of"));
            string mirror="";
            DomainPlan BadOffice(MonthInput i)
            {
                var p=PublicWorks.Plan(i);
                var job=p.Facts.SingleOrDefault(f=>f.Basis==actual.Basis && f.Topic=="asset_project_started");
                if(job!=null)
                {
                    var extra=Duplicate(job);
                    mirror="asset-work/"+i.Month+"/"+rid+"/"+redirectedFamily+"/new_build";
                    extra.Basis=mirror;extra.Text["family"]=redirectedFamily;extra.Text["operation"]="new_build";
                    p.Facts.Add(extra);
                }
                var done=p.Facts.SingleOrDefault(f=>f.Basis==actual.Basis && f.Topic=="asset_project_completed");
                if(done!=null)
                {
                    Require(i.Month==end && mirror.Length>0,"unexpected control job");
                    done.Basis=mirror;done.Text["family"]=redirectedFamily;done.Text["operation"]="new_build";
                }
                return p;
            }
            var rules=MacroScaleProbe.FormalRules().Select(r=>r.Id!="public"?r:
                new DomainRule(r.Id,r.Version,r.Initial,BadOffice){ImplementationId=SourceIdentity.Sha256+"/test-redirect"});
            var fault=new World(Geography.Create(o),o,rules);
            fault.AdvanceTo((end-1)*30);
            Require(fault.State.AssetProjects.ContainsKey(mirror),"negative control requires a genuinely registered receiving project");
            string before=fault.StateHash();
            try{fault.AdvanceTo(end*30);}
            catch(InvalidOperationException e) when(e.Message.Contains("Material lot does not authorize"))
            {
                Require(before==fault.StateHash(),"rejected completion changed the month's accounts");
                Console.WriteLine(rid+" M"+end+" original "+family+"/"+operation+" accepted; "+redirectedFamily+
                    "/new_build refused with whole-batch rollback; kit "+lot.Id);return;
            }
            throw new InvalidOperationException("Original material mandate was bypassed");
        }

        static void NewRequestNeedsSettledService(bool fakeBalance)
        {
            var o=Options(false);
            o.Parameters["building_assets"].Numbers["local_crowding_new_build"]=1;
            const string region="jianghuai",local="region:jianghuai",scenario="test/local-crowding";
            int published=0;string evidence="";
            DomainPlan Office(MonthInput input)
            {
                var p=PublicWorks.Plan(input);
                if(published>0 || !input.PreviousFacts.TryGetValue("environment",out var previous))return p;
                var social=previous.SingleOrDefault(f=>f.Subject==region && f.Topic=="region_social_settled");
                var pressure=previous.SingleOrDefault(f=>f.Subject==region && f.Topic=="group_pressure");
                if(social==null || pressure==null || social.N("migration_in")!=0 || pressure.N("people_at_risk")!=0)return p;
                var asset=input.Assets[region+"/housing"];string controller=input.Jurisdictions[region].Controller;
                var report=input.Observations(local,"regional_return").SingleOrDefault(n=>n.Source==local);
                var store=p.State.Row("recovery/"+region);
                if(BuildingAssets.ReportedHousingShortfall(o,input.Month,region,controller,report,social.N("people"),asset)==0 ||
                    (store.N("credits")==0)!=fakeBalance || p.Signals.Any(n=>n.Topic=="public_material_request" && n.Sender==local) ||
                    input.Accounts[region].QualifiedServiceWorkers<=p.OfficeHoursUsed[region])return p;
                var v=new Record();
                v.Text["case_id"]=scenario;v.Text["observation_key"]=scenario;v.Text["region"]=region;
                v.Text["controller"]=controller;v.Text["family"]="housing";v.Text["operation"]="new_build";
                v.Numbers["as_of"]=v.Numbers["issued"]=input.Month;v.Numbers["units"]=1;v.Numbers["uncovered"]=1;
                v.Numbers["valid_until"]=input.Month+11;v.Refs.Add(asset.Basis);v.Refs.Add(report.Id);
                p.State.Rows["repair_request/"+region]=v;p.OfficeHoursUsed[region]++;
                if(fakeBalance)store.Numbers["credits"]=1;
                p.Signals.Add(new Signal{Sender=local,Recipient=local,Topic="public_material_request",Values=v});
                published=input.Month;evidence=report.Id;return p;
            }
            var rules=MacroScaleProbe.FormalRules().Select(r=>r.Id!="public"?r:
                new DomainRule(r.Id,r.Version,r.Initial,Office){ImplementationId=SourceIdentity.Sha256+"/test-local-credit"});
            var w=new World(Geography.Create(o),o,rules);
            for(int month=1;month<=60 && published==0;month++)
            {
                string before=w.StateHash();
                try{w.AdvanceTo(30*month);}
                catch(InvalidOperationException e) when(fakeBalance && published==month &&
                    e.Message.Contains("Repair request lacks local authority or observed damage"))
                {
                    Require(before==w.StateHash(),"fabricated spending power partially committed the new month");
                    Console.WriteLine(region+" M"+month+" real crowding receipt "+evidence+" and unfunded counter refused");return;
                }
            }
            Require(!fakeBalance && published>0 && w.State.SignalPools.Values.Any(n=>n.Topic=="public_material_request" &&
                n.Source==local && n.Recipient==local && n.Values.S("case_id")==scenario && n.Values.Refs.Contains(evidence)),
                "missing positive request on original paid recovery service");
            Console.WriteLine(region+" M"+published+" eligible from actual unspent service and "+evidence);
        }

        public static void Run()
        {
            ReportControls();
            NewRequestNeedsSettledService(true);
            NewRequestNeedsSettledService(false);
            RedirectSettledKit(false);
            RedirectSettledKit(true);
        }

        public static int Main()
        {
            try {Run();return 0;}
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
    }
}
