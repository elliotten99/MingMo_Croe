using MingMo.Core;

internal static class Program
{
    const string Site="nanjing";
    const int Day=World.SecondsPerDay;

    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    static World Fixture(bool enabled=true,int absent=0,string save=null,bool gale=false,bool paid=false)
    {
        var options=Game.PrepareNewOptions(new WorldOptions{HistoryEnabled=false},Game.WorldBaseline);
        if(!enabled)options.Parameters["v5/mutual"]=new Record{Numbers={["enabled"]=0}};
        if(gale)options.Parameters["v5/weather/meeting"]=new Record {
            Text={["region"]=Site,["kind"]="gale"},
            Numbers={["from"]=152L*Day+17*3600-1,["until"]=152L*Day+17*3600,["rain_per_hour"]=0}};
        var opening=Geography.Create(options);
        foreach(var edge in opening.Routes.Keys)options.BlockedRoutes.Add(edge);
        var site=opening.Regions[Site];
        site.Grain=50000;
        site.Numbers["care_slots"]=site.Numbers["medicine_care_slots"]=0;
        site.Numbers["care_need_bp"]=200;
        if(paid)
        {
            var homes=opening.Regions["suzhou"];
            homes.Numbers["maturity_months"]=3;
            homes.Numbers["dependent_share_bp"]=600;
            homes.Numbers["care_need_bp"]=0;
        }
        OpeningEvidence.Apply(opening);
        DomainState Stores(Opening o)
        {
            var ledger=PublicWorks.Initial(o);
            ledger.Rows[Site].Numbers["cloth_stock"]=80;
            var lot=ledger.Row("public_store/"+Site+"/cloth");
            lot.Refs.Add("local/test-store");
            lot.Numbers["local/test-store"]=80;
            // A single already-settled local service credit and a
            // household refusal, both present at the opening.
            if(paid)
            {
                var r=ledger.Row("recovery/"+Site);
                r.Numbers["withholding"]=r.Numbers["credits"]=r.Numbers["financed"]=1;
                r.Refs.Add("prior-fee");
                var grant=ledger.Row("recovery_grant/prior-fee");
                grant.Text["sponsor"]="ming";
                grant.Numbers["paid"]=grant.Numbers["remaining"]=1;
                grant.Refs.Add("settled/prior");
            }
            return ledger;
        }
        DomainPlan Board(MonthInput i)
        {
            var p=PublicWorks.Plan(i);
            if(i.Month==absent)p.State.Rows[Site].Numbers["public_labor"]=0;
            return p;
        }
        var rules=new[]{
            new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("history","history/1",History.Initial,History.Plan),
            new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan),
            new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan),
            new DomainRule("public","public/1",Stores,Board)};
        foreach(var rule in rules)rule.ImplementationId=SourceIdentity.Sha256+"/qa-mutual/"+absent+"/"+paid;
        return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
    }

    static Record Pact(World w)=>w.ReadWorldTime().Rows["mutual/"+Site];
    static Record Local(World w)=>w.ReadWorldDay().Rows["local/"+Site];
    static Fact Report(World w,int month)=>w.State.Batches[month].Facts["public"]
        .Single(f=>f.Subject==Site && f.Topic=="mutual_attendance");
    static long Delivered(World w,int month)=>w.State.Batches[month].Facts["public"]
        .Where(f=>f.Subject==Site && f.Topic=="local_recovery_completed").Sum(f=>f.N("service_units"));

    static void Assembly()
    {
        var w=Fixture();
        w.AdvanceTo(120);
        Check(Delivered(w,4)==3 && Pact(w).N("volunteers")==0 && Pact(w).S("state")=="unformed",
            "A board proposal was heard before its receipt");
        w.AdvanceTo(121);
        Check(Pact(w).N("volunteers")==3 && Pact(w).N("house_trust/care")==1 &&
            Pact(w).N("formations")==0,"One service became a permanent organisation");
        w.AdvanceTo(150);
        Check(Pact(w).N("volunteers")==3 && Pact(w).N("house_trust/reception")==0,
            "Repeated, cross-service or anticipatory credit");
        w.AdvanceTo(151);
        Check(Pact(w).S("state")=="invited" && Pact(w).N("members")==0 && Local(w).N("mutual_today")==1,
            "The invitation was missing or already binding");
        w.AdvanceTo(152);
        Check(Pact(w).S("state")=="answered" && Pact(w).N("members")==0 &&
            Pact(w).S("crew_vote")=="yes" && Pact(w).S("house_vote")=="","One answer counted twice");
        long cut=152L*Day+17*3600;
        w.AdvanceToSecond(cut-1);
        var open=Pact(w);
        Check(open.N("elapsed")==28799 && open.N("remaining")==1 && open.N("participants")==2 &&
            open.N("members")==0 && open.N("formed")==0,"A future vote became a present mandate");
        var resumed=Fixture(save:w.Save());
        w.AdvanceToSecond(cut);
        Check(Pact(w).S("state")=="active" && Pact(w).N("formed")==153 && Pact(w).N("members")==2 &&
            Pact(w).N("person_days")==4 && Pact(w).N("person_seconds")==115200,"Unfunded or incomplete meeting");
        w.AdvanceTo(180);
        Check(Local(w).N("public_days")==94 && Local(w).N("public_routine_floor")==3 &&
            w.State.Batches[6].Facts["mutual"].Single(f=>f.Subject==Site).N("formed")==153 &&
            Report(w,6).S("choice")=="pledged" && Report(w,6).N("approved")==3 &&
            w.State.Domains["public"].Rows["recovery_shift/"+Site+"/0"].N("mutual_rank")==3,
            "Attendance became another ordinary service or extra volunteers");
        Console.WriteLine("PASS two verified local contacts, three sessions, four reserved shifts and last-second vote");
        w.AdvanceTo(210);
        Check(Report(w,7).S("choice")=="await_receipt" && Report(w,7).N("asked")==3 &&
            w.State.Domains["public"].Rows["recovery/"+Site].N("volunteer_hours_declined")==1 &&
            Report(w,7).N("approved")==2 && w.State.Domains["public"].Rows[Site].N("public_labor")==2,
            "A volunteer still awaiting a receipt was promised again");
        w.AdvanceTo(240);
        Check(Local(w).N("public_routine_floor")==2 && Report(w,8).N("member_kept")==1 &&
            Report(w,8).N("volunteers")==3 && Report(w,8).N("paid")==0,"A promised seat was not reconciled");
        w.AdvanceTo(241);
        Check(Pact(w).N("pledges_kept")==1 && Pact(w).N("members")==2,"Lost a verified pledge");
        w.AdvanceTo(243);
        Check(Pact(w).N("members")==0 && Pact(w).S("reason")=="term","Unbounded mandate");
        w.AdvanceTo(270);
        resumed.AdvanceTo(270);
        Check(resumed.StateHash()==w.StateHash(),"Interrupted meeting duplicated a decision");
        var control=Fixture(enabled:false);
        control.AdvanceTo(270);
        Check(!control.ReadWorldTime().Rows.ContainsKey("mutual/"+Site) && Delivered(w,9)==2 &&
            Delivered(control,9)==3 && Delivered(w,6)==Delivered(control,6),
            "Prior commitment did not alter only the later actual service");
        Console.WriteLine("PASS three calls to two, actual care 3 -> 2, expiry, restore and disabled control");
    }

    static void Withdrawal()
    {
        var w=Fixture(absent:6,gale:true);
        w.AdvanceToSecond(152L*Day+17*3600);
        Check(Pact(w).N("members")==0 && Pact(w).S("state")=="answered" &&
            Pact(w).N("stopped_seconds")==1 && Pact(w).N("lost_seconds")==2,
            "An interrupted vote bound either member");
        w.AdvanceTo(154);
        Check(Pact(w).N("formed")==154 && Pact(w).N("person_days")==6,
            "An interrupted meeting reopened for free");
        w.AdvanceTo(240);
        var missing=Report(w,8);
        Check(missing.N("promised")==3 && missing.N("attended")==0 && missing.N("member_missing")==1 &&
            missing.N("paid")==0 && Delivered(w,8)==0 && Pact(w).N("members")==2,
            "Missing labour was rewarded or leaked before the report");
        w.AdvanceTo(241);
        Check(Pact(w).N("members")==0 && Pact(w).S("reason")=="missing_worker" &&
            Pact(w).N("pledges_kept")==0,"An absent party retained the mandate");
        Console.WriteLine("PASS weather delay, new meeting cost, missing labour, withdrawal after receipt");
    }

    static void Substitute()
    {
        var w=Fixture(paid:true);
        w.AdvanceTo(34);
        Check(w.ReadWorldDay().Rows["kin/suzhou"].N("handoffs")>0 &&
            w.ReadWorldDay().Rows["mutual/suzhou"].N("kin_day")==0,
            "A promised handoff became mutual work before the actual visit");
        w.AdvanceTo(35);
        var contact=w.ReadWorldDay().Rows["mutual/suzhou"];
        Check(contact.N("kin_day")==34 && contact.S("kin").StartsWith("kin_case/suzhou/") &&
            contact.N("members")==0 && Pact(w).N("kin_day")==0,
            "A local introduction created a group by itself or spread to another district");
        Console.WriteLine("PASS household handoff credited only after attendance and only in its own district");
        w.AdvanceTo(120);
        var report=Report(w,4);
        Check(report.N("promised")==1 && report.N("paid")==1 && report.N("volunteers")==0 &&
            report.N("substitutes_present")==1 && report.Refs.Contains("settled/prior"),
            "A paid substitute counted as a volunteer");
        w.AdvanceTo(121);
        var board=w.State.Domains["public"].Rows;
        Check(Pact(w).N("paid")==1 && Pact(w).N("volunteers")==0 &&
            board["recovery_grant/prior-fee"].N("remaining")==0 && board["recovery/"+Site].N("spent")==1,
            "The association charged or credited the substitute twice");
        Console.WriteLine("PASS paid replacement certified once without creating a volunteer or a second payment");
    }

    static void Main(string[] args)
    {
        if(args.Length==0 || args.Contains("paid"))Substitute();
        if(args.Length==0 || args.Contains("missing"))Withdrawal();
        if(args.Length==0 || args.Contains("assembly"))Assembly();
    }
}
