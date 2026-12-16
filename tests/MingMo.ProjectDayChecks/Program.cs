using MingMo.Core;

static class ProjectChecks
{
    static void Check(bool ok,string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    // Controlled opening with a storage deficit, two ordinary kits and
    // a single actual appropriation. Nothing is injected after opening.
    static World Fixture(out string site,int cap=2,string saved=null,bool buy=false,string loss="")
    {
        var o = Game.PrepareNewOptions(new WorldOptions { HistoryEnabled=false, Relief=true },Game.WorldBaseline);
        o.Parameters["building_assets"] = new Record { Numbers={["enabled"]=1} };
        if(buy)o.Parameters["repair_procurement"]=new Record { Numbers={["enabled"]=1}, Text={["mode"]="purchase"} };
        var opening = Geography.Create(o);
        foreach (var route in opening.Routes.Keys) o.BlockedRoutes.Add(route);
        string id = site = opening.Polities["ming"].Seat;
        opening.Regions[id].Grain=500000;
        opening.Regions[id].Numbers["asset/granary/opening"]=0;
        if(buy)foreach(var key in new[]{"timber","iron_tools"})opening.Regions[id].SectorStock[key]=80;
        if(loss!="")
        {
            foreach(string family in new[]{"granary","public_service","waterworks"})
                opening.Regions[id].Numbers["asset/"+family+"/exposure_bp"]=0;
            opening.Regions[id].Numbers["asset/housing/exposure_bp"]=1000;
            opening.Regions[id].Numbers["asset/housing/destroy_resistance_bp"]=loss=="repair"?10000:0;
        }
        OpeningEvidence.Apply(opening);
        DomainPlan Disaster(MonthInput i)
        {
            var p=History.Plan(i);
            if(loss!="" && i.Month==1)
                p.Modifiers.Add(new Modifier{Key="test/loss",Target=id,Channel="infrastructure_shock_bp",Source="qa/physical",
                    Value=10000,StartMonth=2,EndMonth=2});
            if(loss=="second_shock" && i.Month==4)
                p.Modifiers.Add(new Modifier{Key="test/aftershock",Target=id,Channel="infrastructure_shock_bp",Source="qa/aftershock",
                    Value=10000,StartMonth=5,EndMonth=5});
            return p;
        }
        DomainPlan Grant(MonthInput input)
        {
            var p=Polities.Plan(input);
            // Allow one care credit alongside two grant-backed kits. Purchased
            // kits still depend on the original seller payment.
            if(input.Month==1)p.Policies.Add(new Policy {Kind="relief", Purpose="recovery_service", Region=id,
                Polity="ming", Limit=3, Basis="test/appropriation",StartMonth=1,EndMonth=1});
            return p;
        }
        DomainState Store(Opening opening)
        {
            var p=PublicWorks.Initial(opening);
            if(buy)return p;
            foreach(string kind in new[]{"building_material","tools"})
            {
                p.Row("recovery/"+id).Numbers[kind]=2;
                var lots=p.Row("public_store/"+id+"/"+kind);
                lots.Refs.Add("local/test-kit");
                lots.Numbers["local/test-kit"]=2;
            }
            return p;
        }
        DomainPlan Roster(MonthInput i)
        {
            var p=PublicWorks.Plan(i);
            if(i.Month==4 && p.State.Rows.TryGetValue("asset_office/"+id,out var job))
                p.State.Rows[id].Numbers["public_labor"]=job.N("prior_calls")+cap;
            return p;
        }
        var rules=new[]{
            new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("history","history/1",History.Initial,Disaster),
            new DomainRule("polities","polities/2",Polities.Initial,Grant),
            new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan),
            new DomainRule("public","public/1",Store,Roster)};
        foreach(var rule in rules)rule.ImplementationId=SourceIdentity.Sha256+"/qa-build/"+cap+"/"+buy+"/"+loss;
        return saved==null?new World(opening,o,rules):World.Load(saved,opening,o,rules);
    }

    static void Procurement()
    {
        var world=Fixture(out var id,buy:true);
        for(int m=1;m<=15;m++)
        {
            world.AdvanceTo(m*30);
            var s=world.State;
            var goods=s.FlowPools.Values.SingleOrDefault(f=>f.Kind=="repair_purchase" && f.Destination==RepairProcurement.Escrow(id));
            if(goods==null)continue;
            int day=m*30+1;
            string receipt="repair_delivery/"+id+"/"+goods.Id;
            world.AdvanceTo(day);
            var landed=world.State;
            Check(landed.FlowPools[goods.Id].Status=="settled" && !landed.Domains["public"].Rows.ContainsKey(receipt),
                "Delivery must enter escrow before warehouse receipt");
            world.AdvanceToSecond(day*86400L+8*3600-1);
            Check(!world.State.Domains["public"].Rows.ContainsKey(receipt),"Premature warehouse transfer");
            world.AdvanceToSecond(day*86400L+8*3600);
            var accepted=world.State;
            Check(accepted.Domains["public"].Rows.TryGetValue(receipt,out var r) && r.N("received_day")==day+1 &&
                r.S("family")=="granary" && r.S("operation")=="new_build" &&
                accepted.Domains["public"].Rows["public_store/"+id+"/tools"].N(goods.Id)==1,
                "Landed earmarked kit did not reach the warehouse next morning");
            Check(accepted.Accounts[goods.Destination].SectorStock["iron_tools"]==0,
                "Warehouse and dock both held the purchased tool");
            world.AdvanceTo(day+29);
            Check(!world.State.Domains["public"].Rows.ContainsKey("asset_office/"+id),"A grant substituted for missing seller receipt");
            world.AdvanceTo(day+120);
            var complete=world.State;
            var cash=complete.FlowPools.Values.Single(f=>f.Kind=="repair_payment" && f.Basis==goods.Id);
            Check(complete.AssetFundingUsed.TryGetValue(cash.Id,out long used) && used==cash.Silver &&
                complete.Assets[id+"/granary"].NewCompleted>=1 &&
                complete.Domains["public"].Rows["public_store/"+id+"/tools"].N(goods.Id)==0,
                "Seller payment and its originally delivered kit must fund a real unit exactly once");
            Console.WriteLine("PASS paid kit, daily dock handover and seller notification");
            return;
        }
        throw new Exception("Fixture never placed the purchase order");
    }

    static void Housing(string op,int first,int last)
    {
        var world=Fixture(out var id,loss:op);
        string key=id+"/housing";
        world.AdvanceTo(120);
        var start=world.State.Assets[key];
        var job=world.State.Domains["public"].Rows["asset_office/"+id];
        Check(job.S("family")=="housing" && job.S("operation")==op && start.UnderConstruction==2,
            "Fixture must book two damaged or destroyed houses");
        world.AdvanceTo(first-1);
        Check(world.State.Assets[key].UsableCapacity==start.UsableCapacity,"Uninspected homes released resident places");
        world.AdvanceTo(first);
        var one=world.State.Assets[key];
        Check(one.UsableCapacity==start.UsableCapacity+4 && one.UnderConstruction==1,
            "One inspection should release exactly four resident places");
        world.AdvanceTo(last);
        var two=world.State.Assets[key];
        Check(two.UsableCapacity==start.UsableCapacity+8 && two.UnderConstruction==0 && two.NewCompleted==0 &&
            two.Opening==two.RecordedSites && (op=="repair"?two.RepairsCompleted:two.RebuildsCompleted)==2,
            "On-site work inflated recorded sites or used the wrong completion counter");
        Console.WriteLine("PASS housing "+op+" delivered on days "+first+" and "+last);
    }

    static void Aftershock()
    {
        var world=Fixture(out var id,loss:"second_shock");
        world.AdvanceTo(150);
        var work=world.ReadWorldDay().Rows["project/"+id];
        Check(work.N("commissioned_units")==1 && work.N("work_days")==58 && work.N("lost_days")==2,
            "A 10% second exposure should spoil two whole shifts on the current unit only");
        world.AdvanceTo(158);
        Check(world.State.Assets[id+"/housing"].RebuildsCompleted==1,"Unfinished unit escaped reinspection");
        world.AdvanceTo(159);
        Check(world.State.Assets[id+"/housing"].RebuildsCompleted==2 && world.State.AssetFundingUsed[work.S("funding_pool")]==2,
            "Rework needs time without a duplicate kit debit");
        Console.WriteLine("PASS repeated exposure delays unfinished work only");
    }

    static void Main(string[] args)
    {
        if(args.Contains("shock")){ Aftershock(); return; }
        if(args.Contains("housing")){ Housing("repair",127,134); Housing("rebuild",139,158); return; }
        if(args.Contains("purchase")){ Procurement(); return; }
        if(args.Length==0)
        {
            Aftershock();
            Housing("repair",127,134);
            Housing("rebuild",139,158);
            Procurement();
        }
        var world=Fixture(out var region);
        var site=region+"/granary";
        world.AdvanceTo(120);
        var start=world.State;
        var job=start.Domains["public"].Rows["asset_office/"+region];
        string id=job.S("project");
        string cash=job.S("funding_pool");
        Check(job.S("family")=="granary" && job.N("units")==2 && start.Assets[site].NewBuilding==2 &&
            start.Assets[site].Sound==0,"Registration must hold two unfinished granaries");
        long At(int day,int hour)=>(day-1L)*World.SecondsPerDay+hour*3600;
        world.AdvanceToSecond(At(121,8)-1);
        Check(!world.State.AssetFundingUsed.ContainsKey(cash),"Morning issue was posted early");
        world.AdvanceToSecond(At(121,8));
        var issued=world.State;
        Check(issued.AssetFundingUsed[cash]==1 && issued.Domains["public"].Rows["public_store/"+region+"/tools"].N("local/test-kit")==1,
            "First unit needs one real kit and one settled grant");
        world.AdvanceToSecond(At(121,12));
        var view=world.ReadWorldTime().Rows["works/"+id];
        Check(view.N("elapsed")==8*3600 && view.N("remaining")==376*3600,"Two workers must earn only elapsed shift time");
        var resumed=Fixture(out _,saved:world.Save());
        world.AdvanceTo(121);
        Check(world.ReadWorldDay().Rows["project/"+region].N("work_days")==2,"Two actual shifts must enter day one");
        world.AdvanceToSecond(At(133,18)-1);
        Check(world.State.Assets[site].Sound==0,"Work alone must not open capacity");
        world.AdvanceToSecond(At(133,18));
        var partial=world.State;
        Check(partial.Assets[site].Sound==1 && partial.Assets[site].NewBuilding==1 && partial.AssetProjects[id].Units==1,
            "Only the inspected unit should enter service");
        var afterInspection=Fixture(out _,saved:world.Save());
        world.AdvanceTo(146);
        resumed.AdvanceTo(146);
        afterInspection.AdvanceTo(146);
        Check(afterInspection.StateHash()==world.StateHash(),"Replayed inspection changed the commissioned balance");
        var done=world.State;
        Check(world.StateHash()==resumed.StateHash(),"Mid-shift restore changed deliveries");
        Check(done.Assets[site].NewCompleted==2 && !done.AssetProjects.ContainsKey(id) && done.AssetFundingUsed[cash]==2,
            "Two commissioned units require two debits and release their site");
        world.AdvanceTo(150);
        Check(world.State.Assets[site].NewCompleted==2 && world.State.AssetFundingUsed[cash]==2,"Month duplicated physical work");
        Console.WriteLine("PASS committed shifts, live seconds, two staged inspections, restore and month close");

        var slow=Fixture(out _,cap:1);
        slow.AdvanceTo(146);
        Check(slow.State.Assets[site].Sound==1 && slow.ReadWorldDay().Rows["project/"+region].N("work_days")==25,
            "A short roster must postpone the second opening");
        slow.AdvanceTo(150);
        Check(slow.ReadWorldDay().Rows["project/"+region].N("work_days")==29,"Partial work lost at review");
        slow.AdvanceTo(170);
        Check(slow.State.Assets[site].NewCompleted==2,"Partial work must carry through subsequent shifts");
        Console.WriteLine("PASS reduced roster defers capacity across monthly review");

        var stopped=Fixture(out _,cap:0);
        stopped.AdvanceTo(150);
        var hold=stopped.ReadWorldDay().Rows["project/"+region];
        Check(hold.N("stopped_days")==30 && hold.S("reason")=="crew" &&
            hold.N("work_days")==0 && hold.N("issued_units")==0 && stopped.State.Assets[site].Sound==0,
            "A vacant crew must not draw a kit, work or commission");
        stopped.AdvanceTo(176);
        Check(stopped.State.Assets[site].NewCompleted==2,"Restored roster did not restart the stalled project");
        Console.WriteLine("PASS thirty-day crew stoppage and resumption");
    }
}
