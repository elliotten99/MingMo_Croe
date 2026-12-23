using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class JusticeChecks
{
    const long Day=World.SecondsPerDay,Hour=3600,Work=8*Hour;
    const string R="songjiang", Credit="credit/3/suzhou/songjiang",Other="credit/3/jianghuai/songjiang";
    const string Case="case/"+Credit,Log="justice/"+Credit,Board="administration/"+R,Officer="selection/songjiang/4/0";
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static Record Closed(World w,string id=Log)=>w.ReadWorldDay().Rows[id];
    static Record Live(World w)=>w.ReadWorldTime().Rows[Log];
    static Record Legal(World w)=>w.State.Domains["public"].Rows[Case];
    static string Mode(MonthInput i)=>i.Options.Parameters["justice_checks"].S("mode");

    // Control only the initial working-capital request and quote. The
    // production market observes the advance, writes down the overdue loan,
    // files the petition and records actual recovery.
    static DomainPlan Market(MonthInput i)
    {
        if(i.Month>=4)return Economy.Plan(i);
        var p=new DomainPlan{State=i.State};
        p.State.Row("assessment_period").Numbers["month"]=i.Month;
        foreach(string lender in Mode(i)=="queue"?new[]{"suzhou","jianghuai"}:new[]{"suzhou"})
        {
            string id="credit/3/"+lender+"/"+R;
            if(i.Month==1)
                p.Signals.Add(new Signal{Sender="region:"+R,Recipient="region:"+lender,Topic="credit_request",
                    Values={Text={["borrower"]=R,["lender"]=lender,["purpose"]="working_capital"},
                        Numbers={["term_months"]=1,["limit"]=3}}});
            if(i.Month==3)
            {
                string request=i.Known.Values.Single(o=>o.Topic=="credit_request" && o.Recipient=="region:"+lender).Id;
                p.State.Rows.Add("credit/offer/"+id,new Record
                    {Text={["borrower"]=R,["lender"]=lender,["purpose"]="working_capital"},
                     Numbers={["issue_month"]=3,["term_months"]=1,["limit"]=3},Refs={request}});
                p.Flows.Add(new FlowProposal{Kind="loan",Origin=lender,Destination=R,
                    Purpose="working_capital",Basis=id,Silver=3,Route={lender+">"+R}});
            }
        }
        return p;
    }

    static DomainPlan Office(MonthInput i)
    {
        var p=PublicWorks.Plan(i);
        string mode=Mode(i);
        if(i.Month==1)
        {
            if(mode!="forged")Grant("civil_justice",mode=="queue"?6:3);
            if(mode=="normal")Grant("commission_review",2);
            void Grant(string purpose,long amount)=>p.Flows.Add(new FlowProposal{Kind="investment",
                Origin="treasury:ming",Destination=R,Purpose=purpose,Silver=amount,Priority=20,
                Basis="controlled/"+purpose,Route={"shuntian>jianghuai","jianghuai>songjiang"}});
        }
        if(mode=="queue" && (i.Month==6 || i.Month==7))
        {
            // The monthly projection already excludes canal duty. Leave room for
            // market registration here, then check the next day's actual roster.
            long leave=i.Month==7?i.Options.Parameters["justice_checks"].N("leave"):0;
            long occupied=i.Accounts[R].QualifiedServiceWorkers-leave;
            Check(p.OfficeHoursUsed[R]<=occupied,"Old docket already consumed the test office");
            p.OfficeHoursUsed[R]=occupied;
        }
        if(i.Month==8 && mode=="forged")
        {
            var request=i.Known.Values.Single(o=>o.Topic=="credit_dispute" && o.Values.S("claim")==Credit);
            Check(i.Accounts[R].QualifiedServiceWorkers>p.OfficeHoursUsed[R],"No free unrelated seat");
            p.OfficeHoursUsed[R]++;
            p.Signals.Add(new Signal{Sender="region:"+R,Recipient="region:"+R,Topic="justice_award",
                Values={Text={["claim"]=Credit,["observation_key"]=Credit,["region"]=R,
                    ["creditor"]="suzhou",["debtor"]=R,["asset"]="silver",
                    ["jurisdiction"]=i.Jurisdictions[R].Controller},Numbers={["limit"]=2},Refs={request.Id}}});
        }
        return p;
    }

    static WorldOptions Options(string mode)
    {
        var o=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        o.Parameters["justice_checks"]=new Record{Text={["mode"]=mode}};
        o.Parameters["economy"]=new Record{Numbers={["voluntary_repayment_enabled"]=0,["private_credit_enabled"]=0}};
        if(mode=="paid")
        {
            o.Parameters["economy"].Numbers["voluntary_repayment_enabled"]=1;
            // A real interruption strands both payment and petition. All
            // freight and mail must respect the same physical interruption.
            var network=Geography.Create(o);
            DirectPost.ExcludeDetours(network,o,"suzhou",R,180);
            foreach(var route in network.Routes.Values.Where(r=>r.Origin==R))
                o.Parameters["v5/closure/"+route.Id]=new Record{Text={["corridor"]=route.Corridor},
                    Numbers={["from"]=122*Day+1,["until"]=185*Day}};
        }
        if(mode=="normal")
        {
            o.Parameters["justice"]=new Record{Numbers={["review_request/"+Credit]=1}};
            o.Parameters["v5/revoke_appointment/"+Officer]=new Record{Text={["region"]=R},Numbers={["day"]=213}};
        }
        return o;
    }

    static World Fixture(string mode="normal",string save=null,int queueSeats=2)
    {
        var options=Options(mode);
        if(mode=="queue")options.Parameters["justice_checks"].Numbers["leave"]=queueSeats;
        var opening=Geography.Create(options);
        opening.Regions[R].Silver=1000;
        opening.Regions[R].Grain=3000;
        opening.Regions[R].Numbers["initial_qualified_bp"]=5000;
        opening.Regions["shuntian"].Grain=3000;
        static DomainState Initial(Opening data)
        {
            var p=PublicWorks.Initial(data);
            p.Rows[R].Numbers["eligible_candidates"]=p.Rows[R].Numbers["backlog"]=1;
            return p;
        }
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",mode=="normal"?Initial:PublicWorks.Initial,Office),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Market)};
        return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
    }


    static World Held(World w,string topic)
    {
        var stop=Fixture("normal",w.Save());
        var notice=stop.State.SignalPools.Values.Single(o=>o.Topic==topic && o.Values.S("claim")==Credit);
        stop.WithholdStatistic(notice.Id,"test-"+topic);
        return stop;
    }

    // Detached replay of the real M8 docket under a new tenure of the same
    // controller. Only the district plan is invoked. Never overwrite the World.
    static void NewTenure(World w)
    {
        var s=w.State;
        var options=Options("normal");
        var i=new MonthInput{Day=270,Month=9,Year=1640,MonthOfYear=9,Opening=Geography.Create(options),
            Options=options,State=s.Domains["public"],Environment=s.Domains["environment"],
            PreviousFacts=s.Batches[8].Facts,Accounts=s.Accounts,Jurisdictions=s.Jurisdictions};
        i.Jurisdictions[R].ControllerSince=9;
        var p=PublicWorks.Plan(i);
        var row=p.State.Rows[Case];
        Check(row.S("stage")=="filed" && row.N("court_since")==9 && row.N("authorized_month")==0 &&
              row.N("enforceable")==0 && row.N("claimed")==3 && row.S("petition_id")==Legal(w).S("petition_id") &&
              p.Facts.Single(f=>f.Topic=="civil_warrant_returned" && f.Basis==Credit).N("former_award")==3 &&
              !p.Signals.Any(s=>s.Topic=="justice_award"),"Successor inherited the power to execute an old order");
    }

    static void Judgment()
    {
        var w=Fixture();
        long silver=w.Conservation().N("silver");
        w.AdvanceTo(180);
        var deferred=Held(w,"credit_dispute");
        deferred.AdvanceTo(185);
        w.AdvanceTo(182);
        Check(!w.State.Domains["public"].Rows.ContainsKey(Case) &&
              !deferred.State.Domains["public"].Rows.ContainsKey(Case),"Petition entered without delivery and next reading");
        w.AdvanceTo(183);
        Check(Closed(w).S("stage")=="filed" && Closed(w).N("shifts")==0,"Inbox was treated as a paid acceptance");
        w.AdvanceTo(184);
        Check(Closed(w).S("stage")=="accepted" && Closed(w).N("fee")==1 &&
              Closed(w).S("commission")==Officer && Closed(w).N("worked_seconds")==Work,"No staffed intake");
        w.AdvanceTo(210);
        var summoned=Held(w,"credit_mediation");
        summoned.AdvanceTo(216);
        Check(Closed(summoned).S("stage")=="accepted" && Closed(summoned).S("waiting_for")=="notice" &&
              summoned.State.Domains["public"].Rows[R].N("justice_spent")==1,"Undelivered notice changed the debt");
        w.AdvanceTo(211);
        Check(Closed(w).S("waiting_for")=="notice" && Closed(w).N("answer_day")==0,"Same-day response");
        w.AdvanceTo(212);
        Check(Closed(w).S("stage")=="opposed" && Closed(w).N("objection")==212,"Objection did not suspend hearing");
        w.AdvanceTo(213);
        Check(Closed(w).S("waiting_for")=="custody" && Closed(w).N("shifts")==0,"Revoked official heard an objection");
        w.AdvanceTo(214);
        Check(Closed(w).S("task")=="handover" && Closed(w).S("commission")!=Officer &&
              Closed(w).S("stage")=="opposed" && Closed(w).N("real_remaining")==3,"Handover waived a debt or objection");
        w.AdvanceTo(215);
        Check(Closed(w).N("review_day")==215 && Closed(w).N("awarded")==0,"Review also decided the case");
        w.AdvanceToSecond(215*Day+12*Hour);
        Check(Live(w).S("progress")=="recess" && Live(w).N("elapsed")==Work/2,"Hearing failed to pause");
        w.AdvanceToSecond(215*Day+13*Hour-1);
        var resumed=Fixture("normal",w.Save());
        Check(Live(resumed).N("remaining")==Work/2,"Time advanced during recess or reload");
        w.AdvanceToSecond(215*Day+17*Hour-1);
        Check(Live(w).S("stage")=="answered" && Live(w).N("remaining")==1 &&
              Legal(w).N("awarded")==0,"Hearing decided early");
        w.AdvanceToSecond(215*Day+17*Hour);
        Check(Live(w).S("stage")=="decided" && Live(w).N("awarded")==3 &&
              Live(w).N("worked_seconds")==5*Work,"Missing hearing shift");
        resumed.AdvanceTo(216);
        w.AdvanceTo(216);
        Check(w.StateHash()==resumed.StateHash(),"Split hearing changed the closed world");
        Console.WriteLine("PASS received petition, paid intake, withheld notice, objection, removal, transfer, hearing and resume");
        w.AdvanceTo(240);
        var paid=w.State;
        var desk=paid.Domains["public"].Rows[R];
        var order=paid.SignalPools.Values.Single(o=>o.Topic=="justice_award" && o.Values.S("claim")==Credit);
        Check(Closed(w).S("stage")=="authorized" && desk.N("justice_financed")==3 &&
              desk.N("justice_spent")==3 && desk.N("justice_credits")==0 && paid.Credits[Credit].Repaid==0 &&
              paid.Domains["economy"].Rows["credit/account/"+Credit].N("written_off_balance")==3 &&
              paid.Batches[8].Facts["public"].Single(f=>f.Topic=="civil_case_authorized" && f.Basis==Credit)
                  .N("office_hours")==1,"Unfunded order, missing write-down or early recovery");
        NewTenure(w);
        var blocked=Held(w,"justice_award");
        blocked.AdvanceTo(245);
        Check(Closed(blocked).S("waiting_for")=="warrant" && !blocked.State.AwardDebits.ContainsKey(order.Id),
            "Withheld order spent money");
        w.AdvanceTo(241);
        Check(Closed(w).N("verified_day")==0 && Closed(w).N("real_in_transit")==0,"Delivery was execution");
        w.AdvanceTo(242);
        Check(Closed(w).N("verified_day")==242 && Closed(w).N("real_in_transit")==0,"Inspection spent money");
        w.AdvanceToSecond(242*Day+14*Hour-1);
        Check(!w.State.AwardDebits.ContainsKey(order.Id),"Early debit");
        w.AdvanceToSecond(242*Day+14*Hour);
        var now=w.State;
        Check(now.AwardDebits[order.Id]==3 && now.Credits[Credit].InRepayment==3 && now.Credits[Credit].Repaid==0 &&
              w.Conservation().N("contract_custody")>=3 && w.Conservation().N("silver")==silver,"Missing custody");
        w.AdvanceTo(245);
        Check(Closed(w).N("real_paid")==3 && Closed(w).N("real_remaining")==0 &&
              Closed(w).N("executed")==0 && Closed(w).S("stage")=="authorized","Payment invented an immediate receipt");
        w.AdvanceTo(300);
        Check(Closed(w).N("executed")==0 &&
              w.State.Domains["economy"].Rows["credit/account/"+Credit].N("written_off_balance")==3,
              "A distant return was visible at once");
        w.AdvanceTo(330);
        var final=w.State;
        var ledger=final.Domains["economy"].Rows["credit/account/"+Credit];
        var leg=final.FlowPools.Values.Single(f=>f.Kind=="court_collection" && f.Basis==Credit);
        Check(Closed(w).S("stage")=="executed" && Closed(w).N("executed")==3 && Closed(w).N("known_repaid")==3 &&
              final.AwardDebits[order.Id]==3 && final.AwardSettled[order.Id]==3 &&
              TransferContact.Read(final,leg.Id)?.ReceivedByAccount("suzhou")==true &&
              ledger.N("written_off_balance")==0 && ledger.N("recovered_after_writeoff")==3 &&
              final.Batches[11].Facts["public"].Count(f=>f.Topic=="civil_execution_returned" && f.Basis==Credit)==1 &&
              w.Conservation().N("silver")==silver,"Lost, duplicated, or prematurely recovered principal");
        Console.WriteLine("PASS new tenure, unpaid write-down, signed order, next-cut inspection, custody, real freight and returned recovery");
    }

    static void Queue(int seats)
    {
        var w=Fixture("queue",queueSeats:seats);
        var route=w.ReadMapRoute("jianghuai",R);
        Check(w.ReadWorldMap().Rows["map"].N("enabled")==1 && route.N("metres")>0 &&
              route.N("service_days")>w.ReadMapRoute("suzhou",R).N("service_days"),"Missing distinct atlas journeys");
        int arrival=checked(180+(int)route.N("service_days"));
        string tail="justice/"+Other;
        w.AdvanceTo(arrival);
        var mail=w.State.SignalPools.Values.Single(o=>o.Topic=="credit_dispute" && o.Values.S("claim")==Other);
        Check(mail.Status=="received" && mail.Values.N("post_sent_day")==180 &&
              mail.Values.N("post_arrived_at")==180*Day+route.N("seconds") &&
              mail.Values.N("post_received_day")==arrival && !w.ReadWorldDay().Rows.ContainsKey(tail),
              "Second petition skipped transit or entered the queue before the reading cut");
        w.AdvanceTo(arrival+1);
        Check(Closed(w,tail).N("filed_day")==arrival+1 && Closed(w,tail).S("petition_id")==mail.Id &&
              Closed(w,tail).N("shifts")==0,"Second petition was not filed separately on the next day");
        w.AdvanceTo(arrival+2);
        Check(Closed(w).N("filed_day")<Closed(w,tail).N("filed_day") &&
              Closed(w).S("waiting_for")=="office_shift" && Closed(w,tail).S("waiting_for")=="office_shift" &&
              w.State.Domains["public"].Rows[R].N("justice_credits")==6,"A paid session created its own worker");
        w.AdvanceTo(210);
        var close=Closed(w,Board);
        var batch=w.State.Batches[7];
        Check(close.N("present")==6 && close.N("canal")==1 && close.N("docket_shifts")==0 &&
              close.N("justice_today")==0 && Closed(w).S("waiting_for")=="review_cut" &&
              Closed(w,tail).S("waiting_for")=="review_cut","Double use of month close");
        Check(batch.OfficeHoursUsed[R]==5-seats && batch.EconomyOfficeHoursUsed[R]==1,
              "D210 public and market bookings must respect canal duty");

        for(int day=211;day<=213;day++)
        {
            w.AdvanceTo(day);
            var desk=Closed(w,Board);
            var first=Closed(w);
            var second=Closed(w,tail);
            var office=w.State.Domains["public"].Rows[R];
            int used=day==211?seats:day==212?2-seats:0;
            int total=day==211?seats:2;
            Check(desk.N("present")==6 && desk.N("canal")==0 && desk.N("civic")==5-seats &&
                  desk.N("market")==1 && desk.N("free")==seats,"Unexpected intake capacity D"+day);
            Check(desk.N("extra_today")==used && desk.N("justice_today")==used &&
                  desk.N("extra_person_seconds")==used*Work && first.N("shifts")+second.N("shifts")==used,
                  "Wrong intake hours D"+day);
            Check(first.S("stage")=="accepted" && first.N("shifts")==(day==211?1:0) &&
                  second.S("stage")==(total==2?"accepted":"filed") &&
                  (total==2 || second.S("waiting_for")=="office_shift"),"Wrong filing priority D"+day);
            Check(office.N("justice_spent")==total && office.N("justice_credits")==6-total,
                  "Missing or repeated intake fee D"+day);
        }
        Console.WriteLine($"PASS concurrent claims, {seats} free seats, D211-D213 hours and two distinct fees");
    }

    static void Forged()
    {
        var w=Fixture("forged");
        w.AdvanceTo(189);
        Check(Closed(w).S("waiting_for")=="funding" && Closed(w).N("shifts")==0,"Free seat created a paid hearing");
        try { w.AdvanceTo(240); }
        catch(InvalidOperationException ex) when(ex.Message.Contains("credit adjudication",StringComparison.Ordinal))
        {
            Console.WriteLine("PASS unrelated office allocation cannot replace an adjudication");
            return;
        }
        throw new InvalidOperationException("Forged credit warrant was accepted");
    }

    static void Paid()
    {
        var w=Fixture("paid");
        long silver=w.Conservation().N("silver");
        w.AdvanceTo(184);
        Check(!w.State.Domains["public"].Rows.ContainsKey(Case) && w.State.Credits[Credit].Repaid==0,
            "A cut route carried a petition or repayment");
        w.AdvanceTo(187);
        var petition=w.State.SignalPools.Values.Single(o=>o.Topic=="credit_dispute" && o.Values.S("claim")==Credit);
        Check(petition.Values.S("post_edge/0")=="suzhou>"+R && petition.Values.N("post_received_day")==187 &&
            !w.ReadWorldDay().Rows.ContainsKey("justice/"+Credit),"Filing before the direct petition was readable");
        w.AdvanceTo(188);
        Check(Closed(w).S("stage")=="filed" && Closed(w).N("real_paid")==3 &&
              Closed(w).N("known_repaid")==0,"Local filing leaked an unreceived settlement");
        w.AdvanceTo(212);
        var sent=w.State.FlowPools.Values.Single(p=>p.Basis==Credit && p.Kind=="repayment");
        Check(Closed(w).S("stage")=="opposed" && Closed(w).N("disputed_paid")==3 &&
              Closed(w).S("payment_ticket")==sent.Id,"The debtor did not present its own remittance");
        w.AdvanceTo(213);
        Check(Closed(w).S("waiting_for")=="payment_receipt" && Closed(w).N("shifts")==0,"Ignored payment objection");
        w.AdvanceTo(240);
        Check(Closed(w).S("stage")=="opposed" && Closed(w).N("awarded")==0,"Hearing bypassed a missing return");
        w.AdvanceTo(270);
        var final=w.State;
        Check(Closed(w).S("stage")=="satisfied_with_other_payments" && Closed(w).N("known_repaid")==3 &&
              final.Domains["public"].Rows[R].N("justice_spent")==1 &&
              !final.SignalPools.Values.Any(o=>o.Topic=="justice_award" && o.Values.S("claim")==Credit) &&
              !final.FlowPools.Values.Any(f=>f.Kind=="court_collection" && f.Basis==Credit) &&
              w.Conservation().N("silver")==silver,"Voluntary payment was collected or charged twice");
        Console.WriteLine("PASS corridor interruption, independent settlement objection, delayed receipt and dismissal without second debit");
    }

    static void Main(string[] args)
    {
        if(args.Length==0 || args.Contains("normal"))Judgment();
        if(args.Length==0 || args.Contains("paid"))Paid();
        if(args.Length==0 || args.Contains("queue")){Queue(1);Queue(2);}
        if(args.Length==0 || args.Contains("forged"))Forged();
    }
}
