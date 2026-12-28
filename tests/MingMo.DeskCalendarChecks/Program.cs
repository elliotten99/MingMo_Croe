using MingMo.Core;
using MingMo.Core.Continuity;

static class DeskCalendarChecks
{
    const long Day=World.SecondsPerDay, Hour=3600, Work=8*Hour;
    const string N="nanjing", Levy="administration/"+N;
    const string R="songjiang", Credit="credit/3/suzhou/songjiang", Officer="selection/songjiang/4/0";
    const string Case="case/"+Credit, Log="justice/"+Credit, Board="administration/"+R;
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static Record Closed(World w,string id)=>w.ReadWorldDay().Rows[id];
    static Record Live(World w,string id)=>w.ReadWorldTime().Rows[id];

    static World Fixture(int duty=0,string save=null,bool overbook=false,bool fund=true,bool lend=true,bool limited=true)
    {
        var o=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        var map=Geography.Create(o);
        bool court=duty!=0;
        if(court)
        {
            // Interrupt an already posted petition. Keep the original direct
            // corridor and the same household size, fees and jurisdiction.
            o.Parameters["economy"]=new Record{Numbers={["voluntary_repayment_enabled"]=0,["private_credit_enabled"]=0}};
            o.Parameters["v5/closure/claim"]=new Record{Text={["corridor"]=map.Routes["suzhou>songjiang"].Corridor},
                Numbers={["from"]=180*Day+1,["until"]=206*Day+1}};
            o.Parameters["v5/member/songjiang/clerk/1"]=new Record{Text={["id"]="incumbent"},Numbers={["duty"]=duty}};
            o.Parameters["v5/revoke_appointment/"+Officer]=new Record{Text={["region"]=R},Numbers={["day"]=211}};
            map.Regions[R].Silver=1000;
            map.Regions[R].Grain=map.Regions["shuntian"].Grain=3000;
            map.Regions[R].Numbers["initial_qualified_bp"]=5000;
        }
        else
        {
            // Keep the original two-stage service window under a constrained
            // roster. The ordinary opening now completes all three by D119.
            if(limited)o.Parameters[World.RationPacing]=new Record{Numbers={["max_defer_bp"]=3333}};
            foreach(string id in new[]{"shuntian","north_china","jianghuai"})
                map.Regions[id].Grain+=6*map.Regions[id].NeedPerMonth;
        }

        DomainState Initial(Opening data)
        {
            var p=PublicWorks.Initial(data);
            if(court)p.Rows[R].Numbers["eligible_candidates"]=p.Rows[R].Numbers["backlog"]=1;
            return p;
        }
        DomainPlan Office(MonthInput i)
        {
            var p=PublicWorks.Plan(i);
            if(court && i.Month==1)
                foreach(string purpose in new[]{"civil_justice","commission_review"})
                {
                    if(fund)p.Facts.Add(new Fact{Topic="public_appropriation_proposed",Subject=R,
                        Basis="controlled/"+purpose,Text={["polity"]="ming",["purpose"]=purpose},
                        Numbers={["amount"]=3}});
                    p.Flows.Add(new FlowProposal{Kind="investment",Origin="treasury:ming",Destination=R,
                        Purpose=purpose,Silver=3,Priority=20,Basis="controlled/"+purpose,
                        Route={"shuntian>jianghuai","jianghuai>songjiang"}});
                }
            // Three prior public shifts remain booked during this levy period.
            if(!court && limited && i.Month==3)p.OfficeHoursUsed[N]=p.OfficeHoursUsed.GetValueOrDefault(N)+3;
            if(overbook && i.Month==4)p.OfficeHoursUsed[N]=i.Accounts[N].QualifiedServiceWorkers+1;
            return p;
        }
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",Initial,Office) {
                ImplementationId=overbook?"desk-overbooking":!fund?"desk-unfunded":court?"desk-justice":limited?"desk-levy-limited":"desk-levy"
            },
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,court?(lend?Market:WithoutApproval):Economy.Plan)};
        return save==null?new World(map,o,rules):World.Load(save,map,o,rules);
    }

    // Seed only a real request and an advance. Normal default, petition
    // delivery, funding, commissions and court procedures must follow.
    static DomainPlan Market(MonthInput i)
    {
        if(i.Month>=4)return Economy.Plan(i);
        var p=new DomainPlan{State=i.State};
        p.State.Row("assessment_period").Numbers["month"]=i.Month;
        if(i.Month==1)
            p.Signals.Add(new Signal{Sender="region:"+R,Recipient="region:suzhou",Topic="credit_request",
                Values={Text={["borrower"]=R,["lender"]="suzhou",["purpose"]="working_capital"},
                    Numbers={["term_months"]=1,["limit"]=3}}});
        if(i.Month==3)
        {
            string request=i.Known.Values.Single(o=>o.Topic=="credit_request" && o.Recipient=="region:suzhou").Id;
            p.State.Rows.Add("credit/offer/"+Credit,new Record
                {Text={["borrower"]=R,["lender"]="suzhou",["purpose"]="working_capital"},
                 Numbers={["issue_month"]=3,["term_months"]=1,["limit"]=3},Refs={request}});
            p.Facts.Add(new Fact{Topic="private_finance_authorized",Subject=R,Basis=request,
                Text={["lender"]="suzhou",["claim"]=Credit,["purpose"]="working_capital"},
                Numbers={["limit"]=3}});
            p.Flows.Add(new FlowProposal{Kind="loan",Origin="suzhou",Destination=R,
                Purpose="working_capital",Basis=Credit,Silver=3,Route={"suzhou>"+R}});
        }
        return p;
    }

    static DomainPlan WithoutApproval(MonthInput i)
    {
        var p=Market(i);
        p.Facts.RemoveAll(f=>f.Topic=="private_finance_authorized");
        return p;
    }

    static void LevyService()
    {
        var ordinary=Fixture(limited:false);
        ordinary.AdvanceTo(119);
        var early=Closed(ordinary,Levy);
        Check(early.N("received_day")==117 && early.N("verified")==3 && early.N("served")==3 &&
            early.N("review_day")==118 && ordinary.State.Accounts[N].TaxRemitted==0,
            "Earlier review did not preserve the settlement boundary.");
        ordinary.AdvanceTo(120);
        Check(Closed(ordinary,Levy).N("unpaid")==1 && ordinary.State.Accounts[N].TaxRemitted==2,
            "Three completed services overrode the collectible limit.");
        var w=Fixture();
        long silver=w.Conservation().N("silver");
        w.AdvanceTo(119);
        var prior=Closed(w,Levy);
        Check(prior.N("received_day")==117 && prior.N("verified")==2 && prior.N("served")==1 &&
            prior.N("review_day")==119 && prior.N("limit")==3,"Expected one reviewed and one unreviewed claim");
        var split=Fixture(save:w.Save());
        string token=split.CommitDayPhase(120,"P1",split.DayPhaseToken()).ResultToken;
        Check(Live(split,Levy).N("served")==1 && split.State.Accounts[N].TaxRemitted==0,"P1 leaked service");
        long start=119*Day;
        split.AdvanceToSecond(start+12*Hour);
        var rest=Live(split,Levy);
        Check(rest.N("elapsed")==Work/2 && rest.N("reserved_service")==1 && rest.N("served")==1 &&
            rest.N("signed_at")==0 && rest.S("status")=="recess","Premature or unstaffed service");
        split=Fixture(save:split.Save());
        split.AdvanceToSecond(start+13*Hour);
        Check(Live(split,Levy).N("elapsed")==Work/2,"Worked through lunch");
        split.AdvanceToSecond(start+17*Hour-1);
        Check(Live(split,Levy).N("served")==1,"Signed before closing");
        split.AdvanceToSecond(start+17*Hour);
        Check(Live(split,Levy).N("served")==2 && split.State.Accounts[N].TaxRemitted==0,"Work bypassed settlement");
        string signed=split.Save();
        split=Fixture(save:signed);
        split.CommitDayPhase(120,"P2",token);
        split.CommitDayPhase(120,"P2",token);
        w.AdvanceTo(120);
        Check(split.StateHash()==w.StateHash() && Fixture(save:w.Save()).StateHash()==w.StateHash(),"Replay charged twice");

        var s=w.State;
        var batch=s.Batches[4];
        var desk=Closed(w,Levy);
        var decision=Closed(w,"judgment/nanjing/desk/1");
        var care=batch.Facts["public"].Single(f=>f.Subject==N && f.Topic=="local_service_choice");
        var bill=batch.Facts["administration"].Single(f=>f.Subject==N && f.Topic=="levy_period_closed");
        var tax=s.Domains["economy"].Rows["tax/"+N];
        Check(decision.S("actor")!=care.S("actor") && care.S("choice")=="care" && care.N("office_hours")==1 &&
            bill.S("service_actor/1")==decision.S("actor") && decision.S("choice")=="service" && decision.S("target")==prior.S("order") &&
            Closed(w,decision.S("seat")).N("worked_day")==120 && desk.N("docket_shifts")==1 &&
            tax.N("qualified_service_workers")+batch.OfficeHoursUsed[N]+1==desk.N("present"),
            "Recovery and settlement reused a worker");
        Check(bill.N("service_day")==120 && bill.N("review_today")==0 && bill.N("worked_seconds")==4*Work &&
            bill.N("signed_at")==start+17*Hour && bill.N("debited")==2 && desk.N("debited")==2 &&
            desk.N("unserved")==1 && desk.N("outstanding")==26 && desk.Refs.SequenceEqual(bill.Refs) &&
            s.FlowPools[desk.Refs.Single()].Silver==2 && s.Accounts[N].TaxRemitted==2 &&
            w.Conservation().N("silver")==silver,"Service and the archived debit disagree");

        var invalid=Fixture(overbook:true);
        invalid.AdvanceToSecond(start+17*Hour);
        string before=invalid.StateHash();
        try {invalid.AdvanceTo(120);throw new InvalidOperationException("Double booking succeeded");}
        catch(InvalidOperationException ex) when(ex.Message.Contains("Civil office exceeds")) {}
        Check(invalid.StateHash()==before && Live(invalid,Levy).N("served")==2,"Failed close consumed the receipt");
        Console.WriteLine("PASS D120 reviewed service only, separate care, 17h signature, debit 2, rollback and replay");
    }

    static void Court()
    {
        var w=Fixture(3);
        var unfunded=Fixture(3,fund:false);
        unfunded.AdvanceTo(30);
        w.AdvanceTo(30);
        var funded=w.State;
        var refusal=unfunded.State;
        foreach(string purpose in new[]{"civil_justice","commission_review"})
        {
            string basis="controlled/"+purpose;
            var payment=funded.FlowPools.Values.Single(p=>p.Basis==basis);
            Check(!refusal.FlowPools.Values.Any(p=>p.Basis==basis) && payment.Origin=="treasury:ming" &&
                payment.Destination==R && payment.Silver==3 && payment.Purpose==purpose &&
                funded.Batches[1].Facts["settlement"].Single(f=>f.Topic=="commitment_used" &&
                    f.S("authority/basis")==basis).N("authority/amount")==3,
                "Public payment did not follow its own appropriation.");
        }
        var rejected=Fixture(3,lend:false);
        rejected.AdvanceTo(90);
        w.AdvanceTo(90);
        var denied=rejected.State;
        var issued=w.State;
        var request=denied.SignalPools.Values.Single(o=>o.Topic=="credit_request");
        var approval=issued.Batches[3].Facts["economy"].Single(f=>f.Topic=="private_finance_authorized");
        Check(request.Status=="received" && denied.Domains["economy"].Rows["credit/offer/"+Credit].Refs.Single()==request.Id &&
            !denied.Credits.ContainsKey(Credit) && !denied.FlowPools.Values.Any(p=>p.Basis==Credit) &&
            denied.Accounts["suzhou"].Silver==issued.Accounts["suzhou"].Silver+3 &&
            approval.Basis==issued.Credits[Credit].Request &&
            issued.Batches[3].Facts["settlement"].Single(f=>f.Topic=="commitment_used" &&
                f.S("authority/source")==approval.Basis).N("authority/amount")==3,
            "A received application substituted for the lender's approval.");
        Console.WriteLine("PASS two treasury approvals and a separate lender signature, absent approvals paid 0");
        string commission="appointment_case/"+Officer;
        w.AdvanceToSecond(119*Day+17*Hour);
        Check(!w.State.Domains["public"].Rows.ContainsKey(commission),"Read a future commission");
        w.AdvanceTo(120);
        Check(Closed(w,commission).S("state")=="summoned" && Closed(w,commission).N("exam_day")==0,
            "An unreceived call became an examination");
        w.AdvanceTo(209);
        var filed=Closed(w,Log);
        Check(filed.N("filed_day")==209 && filed.S("stage")=="filed" && filed.N("worked_seconds")==0 &&
            w.State.SignalPools[filed.S("petition_id")].Values.N("post_received_day")==208,"Bypassed delayed petition");
        long end=209*Day+17*Hour;
        var split=Fixture(3,w.Save());
        split.AdvanceToSecond(end-1);
        Check(Live(split,Log).N("remaining")==1 && Live(split,Log).S("stage")=="filed" &&
            split.State.Domains["public"].Rows[R].N("justice_spent")==0,"Intake posted early");
        split=Fixture(3,split.Save());
        split.AdvanceToSecond(end);
        Check(Live(split,Log).S("stage")=="accepted" && Live(split,Log).N("posted_at")==end,"No intake at close");
        split=Fixture(3,split.Save());
        split.AdvanceTo(210);
        w.AdvanceTo(210);
        var state=w.State;
        var claim=state.Domains["public"].Rows[Case];
        var vote=Closed(w,"judgment/songjiang/desk/1");
        Check(w.StateHash()==split.StateHash() && vote.S("actor")=="local/incumbent" && vote.S("choice")=="accept" &&
            Closed(w,Log).S("desk_actor")==vote.S("actor") && Closed(w,Board).N("justice_today")==1 && claim.N("accepted_day")==210 && claim.S("commission")==Officer &&
            claim.N("notice_month")==0 && state.Domains["public"].Rows[R].N("justice_spent")==1 &&
            state.Batches[7].Facts["public"].Single(f=>f.Basis==Credit && f.Topic=="civil_case_accepted").N("person_seconds")==Work &&
            !state.SignalPools.Values.Any(o=>o.Topic=="credit_mediation" && o.Values.S("claim")==Credit),
            "Double-booked intake or same-day summons");
        w=Fixture(3,w.Save());
        w.AdvanceTo(211);
        Check(Closed(w,Log).S("waiting_for")=="custody" && Closed(w,Log).N("shifts")==0,"Revoked seal reused");
        w.AdvanceTo(212);
        Check(Closed(w,Log).S("task")=="handover" && Closed(w,Log).S("commission")!=Officer &&
            Closed(w,Log).N("fee")==0,"Transfer invented another paid intake");
        w.AdvanceTo(240);
        Check(w.State.Domains["public"].Rows[Case].N("notice_month")==8,"Notice was lost at the next legal review");
        var other=Fixture(1);
        other.AdvanceTo(210);
        Check(Closed(other,"judgment/songjiang/desk/1").S("choice")=="retain" && Closed(other,Log).S("stage")=="filed" &&
            Closed(other,Board).N("justice_today")==0 && other.State.Domains["public"].Rows[R].N("justice_spent")==0,
            "Changing one incumbent's duty had no effect");
        Console.WriteLine("PASS D209 filing, D210 local choice and paid intake 1/0, removal, transfer and later summons");
    }

    static void MonthlyAttendance(bool trace=false)
    {
        var w=Game.OpenNew(new WorldOptions{StartYear=1640,Seed=0},Game.WorldBaseline);
        int shortAttendance=0,canalBookings=0,observed=0;
        int through=trace?240:180;
        var failures=new List<string>();
        for(int day=30;day<=through;day+=30)
        {
            w.AdvanceTo(day);
            var s=w.State;
            var batch=s.Batches[day/30];
            var rows=w.ReadWorldDay().Rows;
            foreach(var (id,region) in batch.Regions)
            {
                var desk=rows["administration/"+id];
                long docket=desk.N("docket_shifts");
                observed++;

                // Compare the two rosters at review, before closing movements.
                // Building damage can only lower this upper bound.
                long prior=batch.OpeningBalances[id].QualifiedServiceWorkers;
                long qualified=region.QualifiedServiceWorkers, added=Math.Max(0,qualified-prior);
                long present=desk.Numbers["present"], canal=desk.Numbers["canal"];
                long available=Math.Min(qualified,present+added);
                long limit=Math.Max(0,available-canal-docket);
                if(docket==0 && available<qualified && canal==0)shortAttendance++;
                if(docket==0 && available==qualified && limit<available)canalBookings++;

                // Tax staffing is net of market work. Arrival reviews are
                // charged to the public ledger only after tax assessment.
                var tax=s.Domains["economy"].Rows["tax/"+id];
                long staffed=tax.Numbers["qualified_service_workers"], market=tax.Numbers["market_office_hours"];
                long civil=batch.OfficeHoursUsed.GetValueOrDefault(id);
                if(batch.Facts.TryGetValue("arrival_status_review_performed",out var reviews))
                    civil-=reviews.Where(r=>r.Subject==id).Sum(r=>r.N("office_hours"));
                long performed=batch.OfficeHoursUsed.GetValueOrDefault(id)+batch.EconomyOfficeHoursUsed.GetValueOrDefault(id);
                if(trace)
                {
                    var reports=s.SignalPools.Values.Where(o=>o.Topic=="regional_return" && o.Source=="region:"+id && o.SourceMonth==batch.Month);
                    var known=s.Known.Values.Where(o=>o.Topic=="regional_return" && o.Source=="region:"+id &&
                        o.Recipient.StartsWith("polity:",StringComparison.Ordinal));
                    var orders=batch.Policies.Where(p=>p.Kind=="tax" && p.Region==id);
                    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new {
                        day,id,prior,qualified,present,canal,docket,limit,civil,market,staffed,performed,
                        collectible=tax.N("collectible"),remitted=s.Accounts[id].TaxRemitted,
                        sent=reports.Select(o=>new{o.Recipient,o.DueMonth,amount=o.Values.N("available_silver")}),
                        received=known.Select(o=>new{o.Recipient,o.SourceMonth,o.ReceivedMonth,amount=o.Values.N("available_silver")}),
                        orders=orders.Select(p=>new{p.Polity,p.Basis,p.Limit})
                    }));
                }
                if(civil<0 || staffed+market+civil>limit || performed>limit)
                    failures.Add($"D{day} {id} qualified={prior}->{qualified} present={present} canal={canal} "+
                        $"docket={docket} tax={staffed} market={market} civil={civil} performed={performed} limit={limit}");
            }
        }
        Check(failures.Count==0,"Overbooked monthly office\n"+string.Join("\n",failures));
        Check(shortAttendance>0 && canalBookings>0,"Missing independent attendance or canal constraint");
        Console.Error.WriteLine($"PASS {observed} district months, zero docket constrained by attendance {shortAttendance}, canal {canalBookings}");
    }

    static void Main(string[] args)
    {
        if(args.SequenceEqual(new[]{"--audit"})){MonthlyAttendance(true);return;}
        if(args.Length!=0)throw new ArgumentException("Usage: DeskCalendarChecks [--audit]");
        var seat=new Record{Numbers={["day"]=30,["free"]=1}};
        Check(!OfficeShift.Reserve(seat,"justice") && !OfficeShift.Reserve(seat,"selection"),"Unwitnessed slot");
        MonthlyAttendance();
        LevyService();
        Court();
    }
}
