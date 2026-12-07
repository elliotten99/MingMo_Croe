using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class BuildingWorksChecks
    {
        const string R="lingnan";
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException("Building works: "+why);}

        static MonthInput Open(string family,long sound=0,long damaged=0,long destroyed=0)
        {
            var i=new MonthInput{Year=1640};i.Opening=Geography.Create(i.Options);i.State=PublicWorks.Initial(i.Opening);
            i.Options.Parameters["building_assets"]=new Record();i.Options.Parameters["building_assets"].Numbers["enabled"]=1;
            foreach(var s in i.Opening.Regions.Values)
            {
                i.Accounts[s.Id]=new Account{Id=s.Id,People=s.People,AbleWorkers=50,QualifiedWorkers=5,QualifiedServiceWorkers=3};
                i.Jurisdictions[s.Id]=new Jurisdiction{Region=s.Id,Controller=s.Controller,LegalPolity=s.LegalPolity,Collector=s.Controller};
            }
            foreach(var s in i.Opening.Polities.Values)i.Accounts["treasury:"+s.Id]=new Account();
            i.Assets[R+"/"+family]=new AssetStock{Region=R,Family=family,Unit="synthetic-unit/"+family,Basis="survey/"+R+"/"+family,
                CapacityPerUnit=10,DamagedCapacityBp=0,Opening=sound+damaged+destroyed,Sound=sound,Damaged=damaged,Destroyed=destroyed};
            return i;
        }

        static Fact Local(string topic,int m,params (string,long)[] numbers)
        {
            var f=new Fact{Topic=topic,Subject=R};f.Numbers["month"]=m;
            foreach(var x in numbers)f.Numbers[x.Item1]=x.Item2;return f;
        }

        static Observation Notice(MonthInput i,string id,string topic,string source,int m)
        {
            var n=new Observation{Id=id,Status="received",Topic=topic,Source=source,Recipient="region:"+R,SourceMonth=m,ReceivedMonth=m+1};
            n.Values.Text["region"]=R;n.Values.Numbers["as_of"]=m;i.Known[id]=n;return n;
        }

        static void Grant(MonthInput i,long amount)
        {
            var n=Notice(i,"grant/1","relief_arrived","treasury:ming",1);
            n.Values.Text["purpose"]="recovery_service";n.Values.Text["polity"]="ming";
            n.Values.Numbers["amount"]=amount;n.Values.Refs.Add("flow/real-cash");
        }

        static DomainPlan Step(MonthInput i,int m,long stock=0,long labor=0,long care=0,long arrivals=0)
        {
            i.Month=m;i.MonthOfYear=(m-1)%12+1;i.Day=m*30;
            i.PreviousFacts["environment"]=new List<Fact>{Local("region_social_settled",m-1,("people",100),("working_age",60),
                ("care_waiting",care),("migration_in",arrivals),("public_labor_used",labor),("qualified",5)),Local("group_pressure",m-1)};
            i.PreviousFacts["nonfarm"]=new List<Fact>{Local("regional_supplies_delivered",m-1,("tools",stock),("building_material",stock))};
            var p=PublicWorks.Plan(i);i.State=p.State;return p;
        }

        static Fact Event(DomainPlan p,string topic)=>p.Facts.SingleOrDefault(f=>f.Subject==R&&f.Topic==topic);
        static Fact Start(DomainPlan p)=>Event(p,"asset_project_started");
        static Fact Finish(DomainPlan p)=>Event(p,"asset_project_completed");

        // Supply a frozen ledger response from the prior cutoff. Only the World
        // integration checks assert the actual creation and retirement of stock.
        static void Book(MonthInput i,Fact start)
        {
            var s=i.Assets[R+"/"+start.S("family")];long n=start.N("units");
            switch(start.S("operation"))
            {
                case "repair":s.Damaged-=n;s.Repairing+=n;break;
                case "rebuild":s.Destroyed-=n;s.Rebuilding+=n;break;
                case "new_build":s.NewBuilding+=n;break;
                default:throw new Exception("Unknown project type");
            }
        }

        static void AggregatesAndSharedCrew()
        {
            var i=Open("housing",damaged:3);Grant(i,3);
            var p=Step(i,2,stock:3);var start=Start(p);var asset=i.Assets[R+"/housing"];
            Check(start!=null && start.N("units")==3 && start.Basis=="asset-work/2/lingnan/housing/repair" &&
                start.N("valid_until")==7 && p.OfficeHoursUsed[R]==1 && Finish(p)==null && asset.Sound==0 &&
                p.State.Rows["recovery/"+R].N("credits")==3,"three units became three cases or planning spent funds");
            Book(i,start);Check(Finish(Step(i,3,labor:3))==null,"used a shift before its labor return");
            p=Step(i,4,labor:3);var f=Finish(p);
            Check(f!=null && f.Basis==start.Basis && f.N("workers_used")==3 && f.N("labor_month")==3 &&
                f.N("input/tools/regional_supplies_delivered/lingnan/1")==3 && f.N("input/building_material/regional_supplies_delivered/lingnan/1")==3 &&
                f.S("funding_pool")=="flow/real-cash" && f.N("grant/grant/1")==3 && f.N("silver_used")==3 &&
                p.State.Rows["recovery/"+R].N("credits")==0 && asset.Sound==0,"completion missed paid resources or wrote foreign stock");
            Check(Finish(Step(i,4,labor:3))==null,"same cutoff reported twice");
            var crowded=Open("housing",damaged:2);Grant(crowded,3);
            var first=Step(crowded,2,stock:2,care:1);Book(crowded,Start(first));
            Check(first.State.Rows[R].N("public_labor")==3,"urgent care and one repair cohort oversubscribed");
            Step(crowded,3,care:1);
            p=Step(crowded,4,labor:1,care:1);
            Check(Event(p,"local_recovery_completed").N("care_units")==1 && Finish(p)==null &&
                p.State.Rows["recovery/"+R].N("tools")==2,"same single worker completed care and construction");
        }

        static void ClassAndAuthority()
        {
            var i=Open("granary",destroyed:2);Grant(i,2);var p=Step(i,2,stock:2);
            Check(Start(p).S("operation")=="rebuild" && Start(p).N("units")==2 && !p.Facts.Any(f=>f.S("operation")=="repair"),"rebuild also counted as repair");
            Book(i,Start(p));i.Jurisdictions[R].Controller="southern_court";
            for(int m=3;m<=8;m++)Check(Finish(Step(i,m,labor:4))==null,"old mandate survived authority transfer");
            Check(i.State.Rows["asset_office/"+R].S("status")=="expired" && i.State.Rows["recovery/"+R].N("credits")==2,"expired batch spent its budget");
            var missing=Open("housing",damaged:1);Check(Start(Step(missing,2,stock:1))==null,"inventory implied money");
            missing=Open("housing",damaged:1);Grant(missing,1);Check(Start(Step(missing,2))==null,"cash implied materials");
            missing=Open("housing",damaged:1);Grant(missing,1);missing.Accounts[R].QualifiedServiceWorkers=0;
            Check(Start(Step(missing,2,stock:1))==null,"unlicensed officer opened public works");
            var shelter=Open("housing",sound:9);Grant(shelter,1);
            Check(Start(Step(shelter,2,stock:1))==null && Start(Step(shelter,3,arrivals:1)).S("operation")=="new_build","housing expanded without a local need or ignored arrivals");
            var granary=Open("granary",sound:2);Grant(granary,2);
            var report=Notice(granary,"local-grain/2","regional_return","region:"+R,2);report.Values.Numbers["grain"]=40;
            Check(Start(Step(granary,2,stock:2))==null,"unreached grain return expanded storage");
            var g=Start(Step(granary,3));Check(g.S("operation")=="new_build" && g.N("units")==2 && g.Refs.Contains(report.Id),"qualified local storage pressure lost");
            var office=Open("public_service");Grant(office,3);
            Check(Start(Step(office,2,stock:3,care:2)).S("family")=="public_service","actual care queue ignored");
        }

        static void PaidKit()
        {
            var i=Open("housing",destroyed:1);
            i.Options.Parameters["repair_procurement"]=new Record();i.Options.Parameters["repair_procurement"].Numbers["enabled"]=1;
            var request=Step(i,2).Signals.Single(s=>s.Topic=="public_material_request" && s.Recipient==s.Sender);
            Check(request.Values.S("operation")=="rebuild" && request.Values.Refs.Contains("survey/lingnan/housing"),"typed material request lacked surveyed stock");
            var f=new Fact{Topic="repair_materials_delivered",Subject=R,Basis="lot/paid"};
            f.Text["case_id"]=request.Values.S("case_id");f.Text["kind"]="repair_purchase";f.Numbers["as_of"]=2;
            f.Numbers["tools"]=1;f.Numbers["building_material"]=1;f.Refs.AddRange(new[]{f.Basis,"offer/2","request/2"});
            i.PreviousFacts["settlement"]=new List<Fact>{f};
            Check(Start(Step(i,3))==null,"landed lot proved seller payment");
            var paid=Notice(i,"seller/3","repair_seller_paid","region:"+R,3);
            paid.Values.Text["case_id"]=f.S("case_id");paid.Values.Numbers["amount"]=3;paid.Values.Refs.AddRange(new[]{"cash/3",f.Basis});
            var s=Start(Step(i,4));Check(s!=null && s.S("operation")=="rebuild","locally known seller payment could not fund work");
            Book(i,s);Step(i,5);var done=Finish(Step(i,6,labor:1));
            Check(done!=null && done.S("funding_pool")=="cash/3" && done.N("silver_used")==3 &&
                done.N("input/tools/lot/paid")==1 && done.N("input/building_material/lot/paid")==1 &&
                i.State.Rows["recovery/"+R].N("spent")==0,"paid material charged cash twice or took someone else's goods");
        }

        // Slow full-world contrast. Use the public content binding procedure to
        // register one deliberately synthetic physical parameter before opening.
        public static void VerifyRebuildingOnTheSameSite()
        {
            var options=new WorldOptions{StartYear=1640,Seed=0,Shock=true,HistoryEnabled=true,Profile="jianghuai_shallow_storage"};
            foreach(string key in new[]{"building_assets","repair_procurement","cabinet_opportunity"})
            {options.Parameters[key]=new Record();options.Parameters[key].Numbers["enabled"]=1;}
            options.Parameters["repair_procurement"].Text["mode"]="purchase";
            var baseline=Game.Open(options);string initial=baseline.StateHash();
            VerifySite(baseline,"repair");
            var opening=Geography.Create(options);
            var rules=new[]{
                new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
                new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
                new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
                new DomainRule("history","history/1",History.Initial,History.Plan),
                new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan),
                new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan),
                new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan)};
            foreach(var r in rules)r.ImplementationId=SourceIdentity.Sha256;
            Check(new World(opening,options,rules).StateHash()==initial,"controlled opening has different rules or custody");
            const string resistance="asset/housing/destroy_resistance_bp";
            Check(opening.Regions[R].N(resistance)>0,"missing synthetic baseline housing resistance");
            opening.Regions[R].Numbers[resistance]=0;OpeningEvidence.Apply(opening);
            VerifySite(new World(opening,options,rules),"rebuild");
        }

        static void VerifySite(World w,string operation)
        {
            w.AdvanceTo(48*30);var state=w.State;
            var work=state.Batches.Values.SelectMany(b=>b.Facts["public"]).First(f=>f.Topic=="asset_project_completed" &&
                f.Subject==R && f.S("family")=="housing" && f.S("operation")==operation);
            var periods=state.Batches.Values;
            var started=periods.Single(b=>b.Facts["public"].Any(f=>f.Topic=="asset_project_started"&&f.Basis==work.Basis));
            var registered=periods.Single(b=>b.Facts["assets"].Any(f=>f.Topic=="asset_project_registered"&&f.Basis==work.Basis));
            var opened=periods.Single(b=>b.Facts["assets"].Any(f=>f.Topic=="asset_project_commissioned"&&f.Basis==work.Basis));
            var before=registered.Facts["assets"].Single(f=>f.Topic=="asset_stock_closed"&&f.Subject==R&&f.S("family")=="housing");
            var journal=opened.Facts["assets"].Single(f=>f.Topic=="asset_stock_closed"&&f.Subject==R&&f.S("family")=="housing");
            long units=work.N("units"),closed=work.N("as_of");
            var cash=state.FlowPools[work.S("funding_pool")];var materials=state.FlowPools[cash.Basis];
            Check(cash.Kind=="repair_payment"&&cash.Status=="settled"&&cash.SettledMonth<started.Month&&
                work.N("silver_used")==cash.Silver&&materials.Kind=="repair_purchase"&&materials.Status=="settled"&&
                work.N("input/tools/"+materials.Id)==units&&work.N("input/building_material/"+materials.Id)==units&&
                work.N("workers_used")==units&&work.N("labor_month")==closed-1,"site work lacked the paid lot or actual crew");
            string inProgress=operation=="repair"?"repairing":"rebuilding";
            Check(before.N("closing/sound")==before.N("opening/sound") &&
                before.N("closing/"+inProgress)-before.N("opening/"+inProgress)==units,"registration prematurely added usable structures");
            Check(registered.Month==started.Month+1&&registered.Month<closed&&opened.Month==closed+1&&
                journal.N("closing/sound")-journal.N("opening/sound")==units&&
                journal.N("closing/net_new_completed")==journal.N("opening/net_new_completed")&&
                journal.N("closing/gross_new_completed")-journal.N("opening/gross_new_completed")==
                    (operation=="rebuild"?units:0),"timing or site count changed");
            foreach(string op in new[]{"repair","rebuild"})
            {
                string counter=op=="repair"?"repairs_completed":"rebuilds_completed";
                Check(journal.N("closing/"+counter)-journal.N("opening/"+counter)==(operation==op?units:0),"wrong physical class");
            }
            Console.WriteLine("Lingnan housing "+operation+" units="+units+" seller paid="+cash.Silver+
                " at M"+cash.SettledMonth+" start/register/work/complete/commission M"+
                string.Join("/",new long[]{started.Month,registered.Month,work.N("labor_month"),closed,opened.Month}));
        }

        // Select this entry point with -p:StartupObject=MingMo.Tests.BuildingWorksChecks.
        // The ordinary managed test runner calls Run() only.
        public static int Main()
        {
            try {VerifyRebuildingOnTheSameSite();Console.WriteLine("PASS paid repair and on-site rebuilding");return 0;}
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }

        public static void Run()
        {
            AggregatesAndSharedCrew();ClassAndAuthority();PaidKit();
            Console.WriteLine("BuildingWorksChecks: aggregate custody, competing crews, legal term and paid kit passed");
        }
    }
}
