using MingMo.Core;
using MingMo.Core.Continuity;
internal static class Program
{
    const string R="nanjing", Board="selection/"+R, Desk="desk/"+R, PublicDesk="administration/"+R;
    const string Session="register-session/4/nanjing", Office="register-appointment/6/nanjing", Seat="selection/nanjing/7/0";
    const string Prefix="appointment_case/";
    const long Day=World.SecondsPerDay, Hour=3600, Work=8*Hour;
    // Control a vacancy, grain cover, an occupational distribution and a
    // first budget request. Real graduates, treasury/corridor limits, signed
    // sessions, and all later decisions remain with the production rules.
    static void Check(bool yes,string why) { if(!yes)throw new InvalidOperationException(why); }
    static DomainState PublicOpening(Opening opening)
    {
        var p=PublicWorks.Initial(opening);
        var o=p.Rows["nanjing"];
        o.Numbers["backlog"]=1;
        return p;
    }
    static DomainPlan Public(MonthInput input)
    {
        var p=PublicWorks.Plan(input);
        if(input.Month!=1)return p;
        var paths=new Dictionary<string,List<string>> { [input.Opening.Polities["ming"].Seat]=new() };
        var q=new Queue<string>(paths.Keys);
        while(q.TryDequeue(out var place))
            foreach(var route in input.Opening.Routes.Values.Where(r=>r.Origin==place))
                if(paths.TryAdd(route.Destination,new List<string>(paths[place]){route.Id}))q.Enqueue(route.Destination);
        foreach(string purpose in new[]{"register_review","commission_review"})
            p.Flows.Add(new FlowProposal{Kind="investment",Origin="treasury:ming",Destination="nanjing",Priority=22,
                Purpose=purpose,Basis="controlled/"+purpose,Route=paths["nanjing"],Silver=5});
        return p;
    }
    static World Fixture(string save=null)
    {
        var options=new WorldOptions();
        var population=new Record{Numbers={["enabled"]=1}};
        foreach (string id in Geography.Create(options).Regions.Keys)
            population.Numbers["initial_clerical/"+id]=id=="nanjing"?10:0;
        options.Parameters["population_composition"]=population;
        options.Parameters["v5/revoke_appointment/register-appointment/6/nanjing"]=new Record{Text={["region"]="nanjing"},Numbers={["day"]=305}};
        options=Game.PrepareNewOptions(options,Game.WorldBaseline);
        // Keep the fixed commission and revocation calendar for the staffing experiment.
        options.Parameters["v5/atlas"]=new Record{Numbers={["enabled"]=0}};
        var opening=Geography.Create(options);
        opening.Regions["shuntian"].Grain=5000;opening.Regions["nanjing"].Grain=5000;
        // At the original four care places the first class now qualifies
        // in M8. Two more available places keep this M6->M7 control, with
        // every actual visit, teacher and classroom still charged in full.
        opening.Regions[R].Numbers["care_slots"]=6;
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicOpening,Public),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Economy.Plan)};
        return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
    }
    static Record Closed(World w,string id)=>w.ReadWorldDay().Rows[Prefix+id];
    static Record Live(World w,string id)=>w.ReadWorldTime().Rows[Prefix+id];
    static Record Ledger(World w,string key)=>w.State.Domains["public"].Rows[key];
    static Fact[] Facts(World w,int month)=>w.State.Batches[month].Facts["public"].Where(f=>f.Subject==R).ToArray();

    static World Suppress(World w,string id)
    {
        var other=Fixture(w.Save());
        var note=other.State.SignalPools.Values.Single(o=>o.Status=="pending" && o.Values.S("observation_key")==id);
        other.WithholdStatistic(note.Id,"not_delivered/"+id);
        return other;
    }

    static void Capacity()
    {
        var book=new Record{Numbers={["day"]=11,["free"]=4,["available_clerical"]=2,["review_today"]=1}};
        Check(OfficeShift.Reserve(book,"selection",true) && OfficeShift.Reserve(book,"compact") &&
            OfficeShift.Reserve(book,"selection",true) && OfficeShift.Remaining(book)==0 &&
            !OfficeShift.Reserve(book,"compact") && book.N("extra_clerical_today")==2,"Double-booked a specialist");
        book.Numbers["day"]=30;book.Numbers["free"]=20;
        Check(!OfficeShift.Reserve(book,"selection"),"Month-end office hours were spent twice");
        book.Numbers["day"]=31;
        Check(!OfficeShift.Reserve(book,"selection",true),"Ordinary staff inherited a specialist seat");
        Console.WriteLine("PASS single daily ledger, specialty overlap and period close");
    }

    static void Shift(World w,int day,string id,string task,string state,long seats=1)
    {
        w.AdvanceTo(day);
        var row=Closed(w,id);
        var ledger=w.ReadWorldDay().Rows[PublicDesk];
        Check(row.S("task")==task && row.S("state")==state && row.N(task+"_day")==day &&
            row.N(task+"_seconds")==Work*seats && row.N("finished_at")==Day*(day-1)+17*Hour &&
            row.N("shifts")==seats && ledger.N("selection_today")>=seats &&
            ledger.N("extra_person_seconds")==ledger.N("extra_today")*Work &&
            ledger.N("extra_today")==ledger.N("selection_today")+ledger.N("compact_today") &&
            ledger.N("free")>=ledger.N("review_today")+ledger.N("service_today")+ledger.N("extra_today"),
            "Wrong time, status or occupied seat for "+id+"/"+task+" on "+day);
    }

    static void Main()
    {
        Capacity();
        var w=Fixture();
        long silver=w.Conservation().N("silver");
        w.AdvanceTo(120);
        Check(Facts(w,4).Count(f=>f.Topic=="register_session_commissioned")==1 &&
            Ledger(w,"register/"+R).N("spent")==0 && Closed(w,Session).S("state")=="ordered",
            "Register fee alone created attendance");
        var held=Suppress(w,Session);
        w.AdvanceTo(121);
        Check(Closed(w,Session).S("waiting_for")=="awaiting_notice" && Ledger(w,"register/"+R).N("spent")==0,
            "The recipient acted at the delivery cut");
        Shift(w,122,Session,"accept","accepted");
        Check(Closed(w,Session).N("accept_clerks")==1,"A deputy accepted work without a local clerical shift");
        w.AdvanceTo(150);held.AdvanceTo(150);
        var survey=Facts(w,5).Single(f=>f.Topic=="regional_register_surveyed");
        Check(survey.S("signer_role")=="commissioned_survey_clerks" &&
            survey.Refs.Contains(Session) && survey.Refs.Contains(Closed(w,Session).S("payment")) && Ledger(w,"register/"+R).N("spent")==1 &&
            Ledger(held,"register/"+R).N("spent")==0 && Closed(held,Session).S("state")=="ordered" &&
            !Facts(held,5).Any(f=>f.Topic=="regional_register_surveyed"),
            "Delegate exceeded the task or acted without receiving it");
        Console.WriteLine("PASS paid register commission, local receipt D121, clerk D122, witnessed survey 1/0");
        w.AdvanceTo(180);
        var issued=Facts(w,6).Single(f=>f.Topic=="register_officer_appointed");
        Check(issued.Basis==Office && issued.Refs.Contains(survey.Basis) && Ledger(w,Desk).S("on_duty_appointment")=="",
            "Survey authority or nomination became a seal");
        Shift(w,182,Office,"checkin","arrived");
        Check(Ledger(w,Desk).S("on_duty_appointment")=="","Check-in implied transfer");
        Shift(w,183,Office,"report","on_duty");
        Check(Ledger(w,Desk).S("on_duty_appointment")==Office && Closed(w,Office).N("report_clerks")==1,
            "Missing clerk or different appointment");
        w.AdvanceTo(210);
        var archived=Facts(w,7).Single(f=>f.Topic=="register_officer_reported_for_duty");
        Check(archived.Basis==Office && archived.N("daily_clerical_shifts")==1 && archived.N("clerical_hours")==0 &&
            !Facts(w,7).Any(f=>f.Topic=="regional_register_certified"),"Repeated attendance or same-cut certificate");
        Check(Closed(w,Seat).S("state")=="summoned" && Ledger(w,Board).N("passed")==0 &&
            Ledger(w,Board).N("examined")==0 && Ledger(w,R).N("slots")==0 &&
            w.State.Batches[6].Facts["environment"].Single(f=>f.Subject==R && f.Topic=="region_social_settled").N("new_qualifications")>0,
            "Registration granted an instant pass, lacked graduates or filled a seat");
        held=Suppress(w,Seat);
        w.AdvanceToSecond(211*Day+12*Hour);
        Check(Live(w,Seat).N("elapsed")==4*Hour && Live(w,Seat).S("progress")=="recess","Wrong recess");
        w.AdvanceToSecond(211*Day+13*Hour-1);
        Check(Live(w,Seat).N("remaining")==4*Hour,"Exam continued at lunch");
        var restored=Fixture(w.Save());
        w.AdvanceToSecond(211*Day+17*Hour-1);
        Check(Live(w,Seat).N("remaining")==1 && Ledger(w,Board).N("examined")==0,"Premature paper");
        w.AdvanceToSecond(211*Day+17*Hour);
        Check(Live(w,Seat).S("state")=="examined" && Ledger(w,Board).N("passed")==0,"Exam graded itself");
        Shift(w,212,Seat,"exam","examined",2);
        Shift(w,213,Seat,"review","passed");
        restored.AdvanceTo(213);held.AdvanceTo(213);
        Check(restored.StateHash()==w.StateHash() && Ledger(w,Board).N("passed")==1 &&
            Ledger(held,Board).N("examined")==0 && Closed(held,Seat).S("waiting_for")=="awaiting_notice",
            "Restore changed the result or an absent candidate passed");
        Console.WriteLine("PASS real graduates, two seats D212, recess, last second, restore, D213 review, absent 1/0");
        w.AdvanceTo(240);
        var certificate=Facts(w,8).Single(f=>f.Topic=="regional_register_certified");
        Check(certificate.S("appointment_id")==Office && certificate.S("signer_role")=="registrar" &&
            Closed(w,Seat).S("state")=="ordered" && Ledger(w,R).N("slots")==0 &&
            Ledger(w,Board).N("passed")==0 && Ledger(w,Board).N("appointed")==0 &&
            Facts(w,8).Single(f=>f.Topic=="local_officer_designated").Refs.Contains(Seat),
            "Appointment did not consume the named exam exactly once");
        held=Suppress(w,Seat);
        Shift(w,242,Seat,"checkin","arrived");
        w.AdvanceToSecond(242*Day+17*Hour-1);
        Check(w.State.AdminBonus[R]==0 && Ledger(w,R).N("backlog")==1,"Assumed authority before handover");
        Shift(w,243,Seat,"report","on_duty");
        Check(w.State.AdminBonus[R]==1 && w.State.Accounts[R].CivilCapacityBonus==1 &&
            Ledger(w,R).N("backlog")==0 && Ledger(w,Board).N("appointed")==1,"No real service capacity");
        held.AdvanceTo(244);w.AdvanceTo(244);
        var desk=w.ReadWorldDay().Rows[PublicDesk];var vacant=held.ReadWorldDay().Rows[PublicDesk];
        Check(held.State.AdminBonus[R]==0 && Ledger(held,R).N("backlog")==1 &&
            vacant.N("free")==desk.N("free") && desk.N("general")==vacant.N("general")+1,
            "Withheld order changed the staff total or produced the same public capacity");
        Console.WriteLine("PASS registrar certificate D240, local arrival D242, separate handover D243, next-day capacity 1/0");
        w.AdvanceTo(300);
        Check(w.State.Domains["economy"].Rows["tax/"+R].N("register_certified_capacity")>0,
            "The received certificate never reached the tax ledger");
        w.AdvanceToSecond(304*Day+17*Hour-1);
        Check(Ledger(w,Desk).S("on_duty_appointment")==Office,"Revoked early");
        w.AdvanceToSecond(304*Day+17*Hour);
        Check(Ledger(w,Desk).S("on_duty_appointment")=="" && Live(w,Office).S("state")=="lapsed",
            "Officer still held the seal after withdrawal");
        restored=Fixture(w.Save());
        restored.AdvanceTo(306);w.AdvanceTo(306);
        Check(w.StateHash()==restored.StateHash(),"Replayed withdrawal changed the register");
        w.AdvanceTo(330);
        Check(w.State.Domains["economy"].Rows["tax/"+R].N("register_certified_capacity")==0 &&
            Facts(w,11).Single(f=>f.Topic=="register_commission_lapsed").Basis==Office,
            "Previous officer's certificate survived revocation");
        w.AdvanceTo(360);
        Check(w.State.AdminBonus[R]==0 && w.State.Accounts[R].CivilCapacityBonus==0 &&
            Closed(w,Seat).S("reason")=="turnover" && Ledger(w,R).N("backlog")>=1,
            "Routine turnover kept the departed officer's capacity");
        w.AdvanceTo(390);
        string replacement=Ledger(w,Desk).S("appointment_id");
        Check(replacement!="" && replacement!=Office && Ledger(w,Desk).S("on_duty_appointment")=="",
            "New officer inherited the previous seal");
        w.AdvanceTo(420);
        var board=Ledger(w,Board);
        Check(Ledger(w,Desk).S("on_duty_appointment")==replacement && w.State.AdminBonus[R]==1 &&
            board.N("financed")==board.N("credits")+board.N("spent")+board.N("expired") &&
            board.N("appointed")==2 && board.N("departed")==1 && w.Conservation().N("silver")==silver,
            "Replacement failed, lost funding or invented assets");
        Console.WriteLine("PASS D305 mid-period revocation, old authority removed, turnover, fresh mandates and silver conservation");
    }
}
