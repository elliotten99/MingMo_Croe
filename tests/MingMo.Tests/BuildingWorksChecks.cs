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

        static void LocalHousingDecision()
        {
            MonthInput District(bool enabled, long money=2)
            {
                var i=Open("housing",sound:8);
                i.Options.Parameters["building_assets"].Numbers["local_crowding_new_build"]=enabled?1:0;
                i.Options.Parameters["repair_procurement"]=new Record();
                i.Options.Parameters["repair_procurement"].Numbers["enabled"]=1;
                if(money>0)Grant(i,money);
                var n=Notice(i,"local-housing-report","regional_return","region:"+R,1);
                n.Values.Text["controller"]=i.Jurisdictions[R].Controller;
                n.Values.Numbers["housing_capacity"]=80;
                n.Values.Numbers["people"]=81;
                return i;
            }
            var baseline=District(false);
            Check(Start(Step(baseline,3,stock:2))==null,"old opening used the optional housing report");
            var candidate=District(true);
            var start=Start(Step(candidate,3,stock:2));
            Check(start!=null && start.S("family")=="housing" && start.S("operation")=="new_build" &&
                start.N("units")==1 && start.Refs.Contains("local-housing-report"),"actual one-place gap lost or extrapolated to later residents");
            var noKit=District(true);
            var filed=Step(noKit,3);
            var petition=filed.Signals.FirstOrDefault(o=>o.Topic=="public_material_request" && o.Recipient=="region:"+R);
            Check(Start(filed)==null && petition!=null && petition.Values.S("family")=="housing" &&
                petition.Values.Refs.Contains("local-housing-report"),"missing materials must lead to a funded request, not construction");
            var clean=District(true);
            clean.Options.Parameters["building_assets"].Numbers["reconfirm_expired_project"]=1;
            var blind=District(true);
            blind.Options.Parameters["building_assets"].Numbers["reconfirm_expired_project"]=1;
            blind.Pools.Add(new FlowPool{Id="another-office-unreported-lot",Kind="repair_purchase",Origin="suzhou",
                Destination="repair_escrow:"+R,Purpose="unrelated",Status="in_transit",People=0,StartMonth=2,DueMonth=4});
            Signal Intent(DomainPlan p)=>p.Signals.SingleOrDefault(o=>o.Topic=="public_material_request" && o.Recipient=="region:"+R);
            var clearIntent=Intent(Step(clean,3));var unseenIntent=Intent(Step(blind,3));
            Check(clearIntent!=null && unseenIntent!=null && clearIntent.Values.S("case_id")==unseenIntent.Values.S("case_id") &&
                clearIntent.Values.Refs.SequenceEqual(unseenIntent.Values.Refs),"foreign unpublished cargo blocked a district funding inquiry");
            var oldBlind=District(true);oldBlind.Pools.AddRange(blind.Pools);
            Check(Intent(Step(oldBlind,3))==null,"new knowledge boundary altered a disabled opening");
            Check(Intent(Step(clean,4))==null,"the office sent its still-valid own inquiry twice");
            var noFunds=District(true,0);
            var noOrder=Step(noFunds,3);
            Check(Start(noOrder)==null && !noOrder.Signals.Any(o=>o.Topic=="public_material_request"),
                "a housing gap alone issued an unfunded public order");
            var inherited=District(true);
            string oldLot="delivered-before-control-change";
            var record=inherited.State.Row("repair_delivery/"+R+"/"+oldLot);
            record.Text["controller"]="later_jin";record.Text["family"]="housing";record.Text["operation"]="new_build";
            var stores=inherited.State.Row("recovery/"+R);
            foreach(string material in new[]{"tools","building_material"})
            {
                stores.Numbers[material]=1;
                var bin=inherited.State.Row("public_store/"+R+"/"+material);bin.Refs.Add(oldLot);bin.Numbers[oldLot]=1;
            }
            Check(Start(Step(inherited,3))==null,"new authority spent its predecessor's earmarked housing kit");
            var repair=District(true);
            repair.Assets[R+"/housing"].Damaged=1;
            Check(Start(Step(repair,3,stock:2)).S("operation")=="repair","new residential demand displaced existing repair priority");
            var foreign=District(true);
            foreign.Known["local-housing-report"].Values.Text["controller"]="later_jin";
            Check(Start(Step(foreign,3,stock:2))==null,"old controller supplied a current housing mandate");
            var early=District(true);
            early.Known["local-housing-report"].ReceivedMonth=3;
            Check(Start(Step(early,3,stock:2))==null,"same-period local report authorized construction");
        }

        static void ReconfirmationNeedsLocalKnowledge()
        {
            (string first,string next) Decide(string notice,long escrowSilver,bool warehouseFirst=false)
            {
                var i=Open("housing",sound:8);
                i.Assets[R+"/granary"]=new AssetStock{Region=R,Family="granary",Basis="survey/granary",Unit="building",Sound=1,Opening=1,CapacityPerUnit=10};
                i.Options.Parameters["building_assets"].Numbers["local_crowding_new_build"]=1;
                i.Options.Parameters["building_assets"].Numbers["reconfirm_expired_project"]=1;
                i.Options.Parameters["repair_procurement"]=new Record();
                i.Options.Parameters["repair_procurement"].Numbers["enabled"]=1;
                Grant(i,3);
                void Market(int source,long grain)
                {
                    var m=Notice(i,"regional/"+source,"regional_return","region:"+R,source);
                    m.Values.Text["controller"]=i.Jurisdictions[R].Controller;
                    m.Values.Numbers["people"]=100;m.Values.Numbers["housing_capacity"]=80;m.Values.Numbers["grain"]=grain;
                }
                Market(1,warehouseFirst?100:0);
                var first=Step(i,3).Signals.Single(x=>x.Topic=="public_material_request" && x.Recipient=="region:"+R);
                string claim=first.Values.S("case_id");
                Market(4,warehouseFirst?11:100);
                i.Accounts["repair_escrow:"+R]=new Account{Silver=escrowSilver};
                if(notice!="absent")
                {
                    var n=Notice(i,"funds","repair_funds_received","region:"+R,4);
                    n.Values.Text["controller"]=i.Jurisdictions[R].Controller;
                    n.Values.Text["case_id"]=notice=="other-case"?claim+"/other":claim;
                    if(notice=="just-arrived")n.ReceivedMonth=6;
                    n.Values.Numbers["amount"]=3;n.Values.Refs.AddRange(new[]{"flow/funds",first.Values.S("case_id"),"quote/current"});
                }
                Step(i,6);
                return (first.Values.S("family"),i.State.Rows["repair_request/"+R].S("family"));
            }
            Check(Decide("absent",3)==("housing","granary"),"undisclosed escrow altered the office ranking");
            Check(Decide("just-arrived",3)==("housing","granary"),"same-cutoff notice altered the earlier office decision");
            Check(Decide("other-case",3)==("housing","granary"),"another case's cash protected this housing request");
            Check(Decide("known",0)==("housing","granary"),"notice without remaining funds reserved a project");
            Check(Decide("known",3)==("housing","housing"),"district ignored its valid, locally known funded work");
            Check(Decide("known",3,true)==("granary","granary"),"a housing opportunity diverted an existing funded granary");
        }

        static void MarginalUses()
        {
            string Proposed(bool enabled=true,long consumed=2,long need=2,long shortage=0,
                long serviceHosted=0,bool priced=false,bool known=true,bool landed=false,bool published=true)
            {
                var i=Open("housing",sound:8);
                var policy=i.Options.Parameters["building_assets"];
                policy.Numbers["local_crowding_new_build"]=1;policy.Numbers["marginal_local_use"]=enabled?1:0;
                i.Assets[R+"/granary"]=new AssetStock{Region=R,Family="granary",Basis="survey/granary",
                    Unit="grain",CapacityPerUnit=10,Opening=8,Sound=8};
                i.Opening.Regions[R].SaleReserveMonths=2;
                i.Options.Parameters["repair_procurement"]=new Record();
                i.Options.Parameters["repair_procurement"].Numbers["enabled"]=1;
                Grant(i,3);
                var n=Notice(i,"regional-survey","regional_return","region:"+R,1);
                n.Values.Text["controller"]=i.Jurisdictions[R].Controller;
                foreach(var item in new (string,long)[]{("people",90),("housing_capacity",80),("grain",1000),
                    ("granary_capacity",80),("need",need),("shortfall",shortage),("food_need",0),("consumed",consumed),
                    ("kin_hosted",0),("service_hosted",serviceHosted),("food_kept_for_recovery",1)})
                    n.Values.Numbers[item.Item1]=item.Item2;
                if(!published)n.Values.Numbers.Remove("consumed");
                if(priced||landed)
                {
                    var active=i.State.Row("repair_request/"+R);
                    active.Text["case_id"]="earlier-granary";active.Text["controller"]=i.Jurisdictions[R].Controller;
                    active.Text["family"]="granary";active.Text["operation"]="new_build";
                    active.Numbers["issued"]=1;active.Numbers["valid_until"]=12;
                    i.Accounts["repair_escrow:"+R]=new Account{Silver=3};
                    if(priced && known)
                    {
                        var pay=Notice(i,"local-funds","repair_funds_received","region:"+R,1);
                        pay.Values.Text["controller"]=i.Jurisdictions[R].Controller;
                        pay.Values.Text["case_id"]=active.S("case_id");pay.Values.Numbers["amount"]=3;
                        pay.Values.Refs.AddRange(new[]{"funding","application","quote"});
                    }
                    if(landed)
                    {
                        const string lot="earmarked-granary-kit";
                        active.Text["delivered_pool"]=lot;
                        var seal=i.State.Row("repair_delivery/"+R+"/"+lot);
                        seal.Text["family"]="granary";seal.Text["operation"]="new_build";
                        seal.Text["controller"]=i.Jurisdictions[R].Controller;
                        foreach(string type in new[]{"tools","building_material"})
                        {
                            var store=i.State.Row("public_store/"+R+"/"+type);store.Refs.Add(lot);store.Numbers[lot]=1;
                            i.State.Row("recovery/"+R).Numbers[type]=1;
                        }
                    }
                }
                var plan=Step(i,3);
                var work=Start(plan);
                return work?.S("family")??plan.State.Rows["repair_request/"+R].S("family");
            }
            Check(Proposed(false)=="granary" && Proposed()=="housing","seats lost against a large unrelated stock");
            Check(Proposed(consumed:30,need:30)=="granary","a used grain buffer lost to housing");
            Check(Proposed(shortage:1)=="granary" && Proposed(serviceHosted:10)=="granary",
                "actual food shortage or already hosted people ignored");
            Check(Proposed(published:false)=="granary","unreported throughput treated as zero");
            Check(Proposed(priced:true)=="granary" && Proposed(landed:true)=="granary" &&
                Proposed(priced:true,known:false)=="housing","earmarked funds or goods taken or hidden money changed the choice");
        }

        static void DeferredWarehouse()
        {
            (Fact wait,Fact start,Signal request) Decide(string arm)
            {
                var i=Open("housing",sound:10);var housing=i.Assets[R+"/housing"];
                housing.Opening=9;housing.NewCompleted=arm=="unposted"?0:1;
                i.Assets[R+"/granary"]=new AssetStock{Region=R,Family="granary",Basis="survey/granary",
                    Unit="grain",CapacityPerUnit=10,Opening=8,Sound=8};
                var settings=i.Options.Parameters["building_assets"];
                settings.Numbers["local_crowding_new_build"]=settings.Numbers["marginal_local_use"]=1;
                settings.Numbers["defer_uncommitted_granary"]=arm=="off"?0:1;
                i.Options.Parameters["repair_procurement"]=new Record();i.Options.Parameters["repair_procurement"].Numbers["enabled"]=1;
                if(arm!="no-money")Grant(i,3);
                var last=i.State.Row("asset_office/"+R);
                last.Text["status"]="completed";last.Text["family"]="housing";last.Text["operation"]="new_build";
                last.Text["controller"]=arm=="other-controller"?"joseon":i.Jurisdictions[R].Controller;
                last.Text["project"]="asset-work/7/"+R+"/housing/new_build";last.Text["survey"]="old-local-survey";
                last.Numbers["observed_lead"]=arm=="no-paid-cycle"?0:5;
                last.Numbers["completed_month"]=arm=="old"?3:9;last.Numbers["survey_month"]=3;
                last.Numbers["survey_people"]=arm=="flat"?100:96;last.Numbers["survey_arrivals"]=0;
                var n=Notice(i,"latest-local-survey","regional_return","region:"+R,8);
                n.Values.Text["controller"]=i.Jurisdictions[R].Controller;
                foreach(var x in new (string,long)[]{("people",100),("migration_in",arm=="arrivals-only"?4:0),
                    ("need",2),("consumed",2),("shortfall",arm=="hungry"?1:0),("food_need",0),
                    ("food_kept_for_recovery",1),("grain",1000),("granary_capacity",80),("housing_capacity",100),
                    ("kin_hosted",0),("service_hosted",0)})n.Values.Numbers[x.Item1]=x.Item2;
                if(arm=="same-cutoff")n.ReceivedMonth=10;
                if(arm=="signed")
                {
                    var active=i.State.Row("repair_request/"+R);active.Text["case_id"]="existing-granary";
                    active.Text["controller"]=i.Jurisdictions[R].Controller;active.Text["family"]="granary";
                    active.Text["operation"]="new_build";active.Numbers["valid_until"]=12;
                }
                var plan=Step(i,10,stock:arm=="ready-kit"?1:0);
                return (Event(plan,"local_project_deferred"),Start(plan),
                    plan.Signals.SingleOrDefault(n=>n.Topic=="public_material_request" && n.Recipient=="region:"+R));
            }
            var yes=Decide("on");
            Check(yes.wait!=null && yes.wait.N("expected_local_growth")==4 && yes.wait.N("remaining_places")==0 &&
                yes.wait.Refs.SequenceEqual(new[]{"old-local-survey","latest-local-survey"}) &&
                yes.start==null && yes.request==null,"forecast awarded a house, funded an inquiry or failed to wait");
            foreach(string arm in new[]{"off","unposted","no-money","other-controller","no-paid-cycle","old","flat",
                                        "arrivals-only","hungry","same-cutoff","signed","ready-kit"})
                Check(Decide(arm).wait==null,"unsupported warehouse deferral: "+arm);
            Check(Decide("hungry").request?.Values.S("family")=="granary" &&
                Decide("ready-kit").start?.S("family")=="granary","food need or immediately workable materials did not retain warehouse option");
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
        public static int Main(string[] args)
        {
            if(args.Length==1 && args[0]=="local-use"){Run();return 0;}
            try {VerifyRebuildingOnTheSameSite();Console.WriteLine("PASS paid repair and on-site rebuilding");return 0;}
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }

        public static void Run()
        {
            LocalHousingDecision();ReconfirmationNeedsLocalKnowledge();MarginalUses();DeferredWarehouse();
            AggregatesAndSharedCrew();ClassAndAuthority();PaidKit();
            Console.WriteLine("BuildingWorksChecks: aggregate custody, competing crews, legal term and paid kit passed");
        }
    }
}
