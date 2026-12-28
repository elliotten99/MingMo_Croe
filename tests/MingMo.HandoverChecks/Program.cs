using MingMo.Core;

internal static class HandoverChecks
{
    const long Day=World.SecondsPerDay, Hour=3600, Work=8*Hour;
    const string R="songjiang", Credit="credit/3/suzhou/songjiang", Case="case/"+Credit;
    const string Officer="selection/songjiang/4/0";
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static Record Closed(World w)=>w.ReadWorldDay().Rows["justice/"+Credit];
    static Record Live(World w)=>w.ReadWorldTime().Rows["justice/"+Credit];

    // Match the credit terms from JusticeChecks. Once the real loan leaves
    // Suzhou the ordinary rules handle every subsequent petition and payment.
    static DomainPlan Market(MonthInput i)
    {
        if(i.Month>=4)return Economy.Plan(i);
        var p=new DomainPlan{State=i.State};
        p.State.Row("assessment_period").Numbers["month"]=i.Month;
        if(i.Month==1)
            CreditIntents.Petition(p,i.Month,R,"suzhou",3,1);
        if(i.Month==3)
        {
            var request=i.Known.Values.Single(o=>o.Topic=="credit_request" && o.Recipient=="region:suzhou");
            p.State.Rows.Add("credit/offer/"+Credit,new Record
                {Text={["borrower"]=R,["lender"]="suzhou",["purpose"]="working_capital"},
                 Numbers={["issue_month"]=3,["term_months"]=1,["limit"]=3},Refs={request.Id}});
            CreditIntents.Approve(p,R,"suzhou",request.Id,Credit,3);
            p.Flows.Add(new FlowProposal{Kind="loan",Origin="suzhou",Destination=R,
                Purpose="working_capital",Basis=Credit,Silver=3,Route={"suzhou>songjiang"}});
        }
        return p;
    }

    static World Fixture(int candidates=1,int revoke=213,string save=null,bool paid=false,bool changed=false,bool older=false)
    {
        var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        options.Parameters["economy"]=new Record{Numbers={["voluntary_repayment_enabled"]=paid?1:0,["private_credit_enabled"]=0}};
        options.Parameters["justice"]=new Record{Numbers={["review_request/"+Credit]=1,[paid?"custody":"custody/"+R]=1}};
        if(revoke>0)
            options.Parameters["v5/revoke_appointment/"+Officer]=new Record{Text={["region"]=R},Numbers={["day"]=revoke}};
        // Only the timed cross-polity control pins relief, tax and archive cuts to the old calendar.
        if(changed)options.Parameters["v5/atlas"]=new Record{Numbers={["enabled"]=0}};
        var opening=Geography.Create(options);
        // Restrict cash and reopen the roads briefly. The contract ledger
        // determines how much can travel before the second interruption.
        if(paid)foreach(var route in opening.Routes.Values.Where(r=>r.Origin==R))
        {
            options.Parameters["v5/closure/"+route.Id]=new Record{Text={["corridor"]=route.Corridor},
                Numbers={["from"]=122*Day+1,["until"]=185*Day}};
            options.Parameters["v5/closure/second/"+route.Id]=new Record{Text={["corridor"]=route.Corridor},
                Numbers={["from"]=189*Day+1,["until"]=244*Day}};
        }
        if(paid)DirectPost.ExcludeDetours(opening,options,"suzhou",R,180,210);
        // A second control uses the single five-silver courier obligation
        // from TravelKindChecks. It falls due on the last closed day, to the
        // same creditor. Its handover cannot count towards the disputed loan.
        if(older)options.Parameters["v5/debt/earlier"]=new Record {
            Text={["claim"]="earlier",["from"]=R,["to"]="suzhou",["route"]="songjiang>suzhou"},
            Numbers={["silver"]=5,["due_day"]=185,["start_second"]=123}};

        opening.Regions[R].Silver=paid?6:1000;
        // Controlled eligibility only. Both offices must still be won through
        // the normal settled relief, tax and report path.
        if(changed)
        {
            opening.Regions[R].Claimants.Add("northwest");
            opening.Regions[R].AuthorityContacts.Add("northwest");
        }
        opening.Regions[R].Grain=3000;
        opening.Regions[R].Numbers["initial_qualified_bp"]=5000;
        opening.Regions["shuntian"].Grain=3000;
        DomainState Initial(Opening data)
        {
            var p=PublicWorks.Initial(data);
            p.Rows[R].Numbers["eligible_candidates"]=p.Rows[R].Numbers["backlog"]=candidates;
            return p;
        }
        DomainPlan Office(MonthInput i)
        {
            var p=PublicWorks.Plan(i);
            if(i.Jurisdictions[R].Controller=="northwest" && i.Jurisdictions[R].ControllerSince==i.Month)
            {
                foreach(string service in new[]{"civil_justice","commission_review"})
                {
                    string basis="controlled/new/"+service;
                    long amount=service=="civil_justice"?1:2;
                    CreditIntents.Appropriate(p,"northwest",R,service,basis,amount);
                    p.Flows.Add(new FlowProposal{Kind="investment",Origin="treasury:northwest",Destination=R,
                        Purpose=service,Silver=amount,Priority=1,Basis=basis,
                        Route={"shaanxi_frontier>shanxi","shanxi>central_plains","central_plains>jianghuai","jianghuai>songjiang"}});
                }
            }
            if(i.Month==1)
            {
                Grant("civil_justice",3);
                Grant("commission_review",2*candidates);
            }
            void Grant(string purpose,long amount)
            {
                string basis="controlled/"+purpose;
                CreditIntents.Appropriate(p,"ming",R,purpose,basis,amount);
                p.Flows.Add(new FlowProposal{Kind="investment",Origin="treasury:ming",Destination=R,
                    Purpose=purpose,Silver=amount,Priority=20,Basis=basis,Route={"shuntian>jianghuai","jianghuai>songjiang"}});
            }
            return p;
        }
        static DomainPlan Civil(MonthInput i)
        {
            var p=Polities.Plan(i);
            if(i.Month==6)p.Policies.Add(new Policy{Kind="relief",Purpose="food_relief",Polity="northwest",
                Region=R,Limit=6,StartMonth=i.Month,EndMonth=i.Month,Basis="controlled/public-relief"});
            return p;
        }
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",Initial,Office){ImplementationId="controlled-docket-"+candidates},
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,changed?Civil:Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Market)};
        return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
    }

    static void Vacancy()
    {
        var retained=Fixture(revoke:0);
        retained.AdvanceTo(214);
        Check(Closed(retained).S("commission")==Officer && Closed(retained).N("review_day")==213 &&
            Closed(retained).N("hearing_day")==214 && Closed(retained).N("awarded")==3,
            "Uninterrupted appointment needed a handover");
        var w=Fixture();
        w.AdvanceTo(212);
        var old=Closed(w);
        Check(old.S("stage")=="opposed" && old.S("commission")==Officer,"Missing objection or incumbent");
        Check(old.S("petition_id")==Closed(retained).S("petition_id") && old.N("objection")==Closed(retained).N("objection"),
            "The vacancy and retention arms examined different petitions");
        w.AdvanceTo(214);
        var c=Closed(w);
        Check(c.S("waiting_for")=="vacancy" && c.N("worked_seconds")==2*Work && c.N("handover_day")==0,
              "A vacant office took the file without a commission or delivered dossier");
        w.AdvanceTo(241);
        var s=w.State;
        Check(Closed(w).S("stage")=="opposed" && Closed(w).N("objection")==212 && Closed(w).N("real_remaining")==3 &&
            s.Domains["public"].Rows[R].N("justice_spent")==1 && !s.SignalPools.Values.Any(o=>
              o.Topic=="civil_dossier" && o.Values.S("claim")==Credit),"Vacancy created a recipient or exercised authority");
        Console.WriteLine("PASS retained hearing day 214 vs day 213 withdrawal, vacant through 241, objection pending, paid intake retained, principal 3");
    }

    static void Transfer()
    {
        var w=Fixture(3);
        long silver=w.Conservation().N("silver");
        w.AdvanceTo(212);
        var old=Closed(w);
        Check(old.S("commission")==Officer && old.N("objection")==212,"Missing named acceptance");
        w.AdvanceTo(213);
        Check(Closed(w).S("waiting_for")=="custody" && Closed(w).N("shifts")==0,"Revoked officer heard the objection");
        w.AdvanceTo(214);
        Check(Closed(w).S("waiting_for")=="dossier" && Closed(w).N("handover_day")==0,"Missing file did not block");
        w.AdvanceTo(240);
        var sent=w.State;
        var mail=sent.SignalPools.Values.Single(o=>o.Topic=="civil_dossier" && o.Values.S("claim")==Credit);
        string next=mail.Values.S("successor");
        var mandate=sent.Domains["public"].Rows["appointment_case/"+next];
        Check(mail.Status=="pending" && mail.Values.N("post_sent_day")==240 && mail.Values.S("former")==Officer &&
              next!=Officer && mandate.S("state")=="on_duty" && mandate.N("report_day")>mandate.N("checkin_day") &&
              mail.Values.Refs.Contains(mandate.S("report_notice")) && mail.Values.Refs.Contains(old.S("served_notice")) &&
              mail.Values.Refs.Contains(old.S("petition_id")) && mail.Values.N("objection")==212,"Wrong dispatch evidence");
        var withheld=Fixture(3,save:w.Save());
        withheld.WithholdStatistic(mail.Id,"withhold-old-case");
        withheld.AdvanceTo(270);
        Check(Closed(withheld).S("stage")=="opposed" && Closed(withheld).N("handover_day")==0 &&
            Closed(withheld).N("worked_seconds")==old.N("worked_seconds") &&
            withheld.State.Domains["public"].Rows[R].N("justice_spent")==1,"Undelivered file obtained a hearing");
        w.AdvanceTo(241);
        Check(Closed(w).S("waiting_for")=="dossier" && w.State.SignalPools[mail.Id].Values.N("post_received_day")==241,
              "Court read the file before the next cut");
        w.AdvanceToSecond(241*Day+12*Hour);
        Check(Live(w).S("task")=="handover" && Live(w).N("remaining")==Work/2,"Missing half shift");
        var reloaded=Fixture(3,save:w.Save());
        w.AdvanceToSecond(241*Day+17*Hour-1);
        Check(Live(w).N("remaining")==1 && Live(w).S("commission")==Officer && Live(w).N("handover_day")==0,
            "Custody changed before close");
        w.AdvanceToSecond(241*Day+17*Hour);
        var c=Live(w);
        Check(c.N("handover_day")==242 && c.S("commission")==next && c.S("stage")=="opposed" &&
            c.N("worked_seconds")==3*Work && c.N("review_day")==0 && c.S("handover_receipt")==mail.Id &&
            c.N("accepted_day")==old.N("accepted_day") && c.N("answer_day")==212 && c.S("served_notice")==old.S("served_notice"),
            "Custody did not change exactly once with the objection and evidence intact");
        w.AdvanceTo(270);
        reloaded.AdvanceTo(270);
        Check(w.StateHash()==reloaded.StateHash(),"Handover replay diverged");
        var f=w.State.Batches[9].Facts["public"].Single(f=>f.Topic=="civil_credit_handover" && f.Basis==Credit);
        Check(f.N("day")==242 && f.N("person_seconds")==Work && f.N("daily_office_shifts")==1 &&
            f.S("commission")==next && f.S("former")==Officer && f.Refs.Contains(mail.Id) &&
            Closed(w).N("review_day")==243 && Closed(w).N("hearing_day")==244 && Closed(w).N("authorized_month")==9 &&
            Closed(w).N("real_paid")==0,"Missing chain of custody, separate review or later signature");
        w.AdvanceTo(275);
        Check(Closed(w).N("real_paid")==3 && w.Conservation().N("silver")==silver &&
            w.State.FlowPools.Values.Single(p=>p.Kind=="court_collection" && p.Basis==Credit).Silver==3,
            "Court remittance missing or duplicated");
        Console.WriteLine("PASS dispatch 240, arrival 241, handover 242 at 17h, review 243, hearing 244, payment 3, withheld and reload controls");
    }

    static World Reopen(bool older)
    {
        var w=Fixture(3,paid:true,older:older);
        long silver=w.Conservation().N("silver");
        w.AdvanceTo(184);
        Check(w.State.Accounts[R].Silver==22 && w.State.Credits[Credit].Repaid==0,
            "Reopening controls diverged before the older obligation fell due");
        w.AdvanceTo(185);
        if(older)
        {
            var held=w.ReadWorldDay().Rows["due/earlier"];
            Check(held.S("state")=="await_reopening" && held.N("held")==5 && held.N("sent_day")==0 &&
                w.State.Accounts[R].Silver==17,"The earlier remittance escaped its closed route");
        }
        var phase=w.CommitDayPhase(186,"P1",w.DayPhaseToken());
        var resumed=Fixture(3,save:w.Save(),paid:true,older:older);
        resumed.CommitDayPhase(186,"P2",phase.ResultToken);
        resumed.CommitDayPhase(186,"P2",phase.ResultToken);
        w.CommitDayPhase(186,"P2",phase.ResultToken);
        Check(resumed.StateHash()==w.StateHash() && resumed.Conservation().N("silver")==silver,
            "Restoring or retrying the reopening cut duplicated a debit");
        return resumed;
    }

    static void Partial()
    {
        // The original opening can now fund all three. Retain that history
        // alongside the partial payment and compare both physical receipts.
        var full=Reopen(false);
        var funded=full.ReadWorldDay().Rows["contract/credit/"+Credit];
        Check(funded.N("cash_before")==22 && funded.N("protected")==15 && funded.N("fund_today")==3 &&
            full.State.Credits[Credit].InRepayment==3 && full.State.Credits[Credit].Repaid==0,
            "The original reopening lost its full repayment");
        var w=Reopen(true);
        var route=w.ReadMapRoute("suzhou",R);
        var payment=w.ReadWorldDay().Rows["contract/credit/"+Credit];
        var loan=w.State.Credits[Credit];
        Check(loan.Principal==3 && loan.InRepayment==2 && loan.Repaid==0 &&
              payment.N("cash_before")==17 && payment.N("protected")==15 && payment.N("fund_today")==2,
              $"Expected 2 of 3 in transit after reopening, cash={payment.N("cash_before")}, "+
              $"protected={payment.N("protected")}, funded={payment.N("fund_today")}");
        var pending=w.State.SignalPools.Values.Single(o=>o.Topic=="credit_dispute" && o.Values.S("claim")==Credit);
        Check(pending.Status=="pending","Petition skipped the remaining journey");
        w.AdvanceTo(187);
        var petition=w.State.SignalPools[pending.Id].Values;
        Check(!w.ReadWorldDay().Rows.ContainsKey("justice/"+Credit),"Court filed before the reading cut");
        w.AdvanceTo(188);
        full.AdvanceTo(188);
        var original=full.State;
        var partial=w.State;
        var earlier=w.ReadWorldDay().Rows["due/earlier"];
        Check(earlier.N("sent_day")==186 && earlier.N("paid_day")>186 && earlier.N("held")==0 &&
            earlier.N("funded")==5 && partial.Credits[Credit].Repaid==2 && original.Credits[Credit].Repaid==3 &&
            partial.Accounts["suzhou"].Silver==original.Accounts["suzhou"].Silver+4 &&
            partial.Accounts[R].Silver==original.Accounts[R].Silver-4,
            "The two loans and the older courier payment did not reconcile");
        var filed=Closed(w);
        Check(filed.S("petition_id")==pending.Id && filed.S("stage")=="filed","Court did not file the delivered petition");
        w.AdvanceTo(212);
        var old=Closed(w);
        Check(w.ReadWorldMap().Rows["map"].N("enabled")==1 && route.N("metres")>0 &&
            petition.N("post_arrived_at")==185*Day+route.N("seconds") &&
            old.S("petition_id")==pending.Id && old.N("filed_day")==petition.N("post_received_day")+1,"Incorrect atlas arrival or reading cut");
        Check(petition.N("post_sent_day")==180 && petition.S("post_edge/0")=="suzhou>songjiang" &&
            petition.N("post_stopped_seconds")==5*Day && petition.N("post_received_day")==187,
            "Petition failed to wait for reopening before its two-day journey");
        string ticket=old.S("payment_ticket");
        Check(old.N("disputed_paid")==2 && old.N("known_repaid")==0 && w.State.FlowPools[ticket].Silver==2,
            "Lost the debtor's actual remittance or leaked the return");
        w.AdvanceTo(243);
        var c=Closed(w);
        Check(c.N("handover_day")==242 && c.S("payment_ticket")==ticket && c.S("waiting_for")=="payment_receipt" &&
            c.N("real_paid")==2 && c.N("real_remaining")==1 && c.N("known_repaid")==0 && c.N("review_day")==0 &&
            w.State.SignalPools[c.S("handover_receipt")].Values.Refs.Contains(ticket),
            "Transfer rewrote a payment or prematurely cleared its objection");
        var receipt=w.State.SignalPools.Values.Single(o=>o.Topic=="repayment_settled" &&
            o.Recipient=="region:"+R && o.Values.S("claim")==Credit);
        Check(receipt.Status=="pending" && receipt.Values.N("post_sent_day")==210 &&
            receipt.Values.Refs.Contains(ticket),"Missing independent return for the disputed payment");
        w.AdvanceTo(246);
        var returned=w.State.SignalPools[receipt.Id];
        Check(returned.Status=="received" && returned.Values.N("post_arrived_at")==244*Day+route.N("seconds") &&
            returned.Values.N("post_received_day")==246 && returned.Values.N("post_stopped_seconds")==34*Day &&
            returned.Values.N("cumulative_repaid")==2 && Closed(w).N("known_repaid")==0,
            "Payment receipt skipped the closure or became readable on arrival");
        Console.WriteLine("PASS day 243 after handover, ticket for 2 retained, 1 still owed, independent receipt arrived day 246");
    }

    static void Jurisdiction()
    {
        var w=Fixture(3,0,changed:true);
        w.AdvanceTo(214);
        var c=Closed(w);
        Check(c.N("review_day")==213 && c.N("hearing_day")==214 && c.S("commission")==Officer &&
            c.N("awarded")==3 && c.N("handover_day")==0,"Continuing incumbent failed to hear the case");
        w.AdvanceTo(270);
        var a=w.State;
        var change=a.Batches[9].Facts["polities"].Single(f=>f.Subject==R && f.Topic=="aggregate_collector_changed");
        Check(a.Jurisdictions[R].Collector=="northwest" && a.Jurisdictions[R].Controller=="ming" &&
            change.Refs.Any(id=>a.FlowPools.TryGetValue(id,out var pool) && pool.Kind=="relief" &&
                pool.Status=="settled" && pool.Origin=="treasury:northwest") &&
            Closed(w).N("authorized_month")==0 && Closed(w).N("awarded")==3,"Fiscal authority became judicial authority");
        w.AdvanceTo(511);
        var b=w.State;
        var transfer=b.Batches[17].Facts["polities"].Single(f=>f.Subject==R && f.Topic=="aggregate_administration_changed");
        Check(b.Jurisdictions[R].Controller=="northwest" && b.Jurisdictions[R].ControllerSince==17 &&
            transfer.Refs.Any(id=>b.FlowPools.TryGetValue(id,out var pool) && pool.Kind=="tax" &&
                pool.Status=="settled" && pool.Destination=="treasury:northwest") &&
            Closed(w).S("waiting_for")=="vacancy" && Closed(w).S("court")=="ming" &&
            Closed(w).S("stage")=="decided" && Closed(w).N("hearing_day")==214 && Closed(w).N("real_remaining")==3,
            "New court lacked a settled basis or took custody automatically");
        w.AdvanceTo(632);
        c=Closed(w);
        var received=w.State;
        var mandate=received.Domains["public"].Rows["appointment_case/"+c.S("commission")];
        var notice=received.SignalPools[c.S("handover_receipt")];
        Check(mandate.S("controller")=="northwest" && mandate.N("controller_since")==17 &&
            mandate.N("checkin_day")>510 && mandate.N("report_day")>mandate.N("checkin_day") &&
            notice.Values.N("post_sent_day")==630 && notice.Values.N("post_received_day")==631 &&
            notice.Values.Refs.Contains(mandate.S("report_notice")),"Wrong tenure, mandate or archive delivery");
        Check(c.N("handover_day")==632 && c.S("court")=="northwest" && c.N("court_since")==17 &&
            c.S("stage")=="decided" && c.N("awarded")==3 && c.N("hearing_day")==214 &&
            c.S("decided_controller")=="ming" && c.N("authorized_month")==0,
            "Handover erased the old decision or signed it retroactively");
        w.AdvanceTo(660);
        var signed=w.State;
        var order=signed.SignalPools.Values.Single(o=>o.Topic=="justice_award" && o.Values.S("claim")==Credit);
        Check(Closed(w).S("stage")=="authorized" && Closed(w).S("authorized_controller")=="northwest" &&
            order.SourceMonth==22 && order.Values.S("commission")==c.S("commission") && order.Values.N("limit")==3 &&
            signed.Domains["public"].Rows[R].N("justice_spent")==3 && signed.Credits[Credit].Repaid==0,
            "A single new signature required the old award, actual funding and a later court cut");
        Console.WriteLine("PASS relief, M9 collector, settled tax, M17 controller, M21 archive, day 632 handover, M22 single new signature on day 214 award");
    }

    static void Main(string[] args)
    {
        foreach(string key in new[]{"custody/no-such-region","custody/songjiang","custody"})
        {
            var invalid=new WorldOptions();
            invalid.Parameters["justice"]=new Record{Numbers={[key]=key.Contains("no-such")?1:2}};
            try { Game.OpenNew(invalid,Game.WorldBaseline); }
            catch(ArgumentException) { continue; }
            throw new InvalidOperationException("Unknown jurisdiction or custody policy accepted");
        }
        if(args.Length==0 || args.Contains("transfer"))Transfer();
        if(args.Length==0 || args.Contains("vacancy"))Vacancy();
        if(args.Length==0 || args.Contains("partial"))Partial();
        if(args.Length==0 || args.Contains("jurisdiction"))Jurisdiction();
    }
}
