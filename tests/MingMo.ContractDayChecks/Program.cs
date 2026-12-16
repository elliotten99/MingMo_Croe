using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class ContractDayChecks
{
    const long Day=World.SecondsPerDay, Clearing=14*3600;
    const string Credit="credit/3/suzhou/songjiang",Loan="contract/credit/"+Credit;
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }
    static Record Closed(World w,string key)=>w.ReadWorldDay().Rows[key];
    static Record Live(World w,string key)=>w.ReadWorldTime().Rows[key];

    static void Native()
    {
        var w=Game.OpenNew(new WorldOptions(),Game.WorldBaseline);
        var initial=w.Conservation();
        long silver=initial.N("silver");
        w.AdvanceTo(150);
        var s=w.State;
        var rents=s.RentClaims.Values.Where(r=>r.DueMonth==5).ToArray();
        Check(rents.Length>0 && rents.All(r=>r.Paid==0 && r.InPayment==0),
              "Same-cut rent paid before local assessment became readable.");
        var r=rents.Single(x=>x.Region=="lingnan");
        string key="contract/rent/"+r.Id;
        Check(Closed(w,key).N("due_day")==150 && r.Assessed==2,"Wrong assessment date or amount.");
        w.AdvanceToSecond(150*Day+Clearing-1);
        Check(w.State.RentClaims[r.Id].InPayment==0,"A provisional rent payment spent cash early.");
        w.AdvanceToSecond(150*Day+Clearing);
        Check(w.State.RentClaims[r.Id].InPayment==2 && w.Conservation().N("contract_custody")>=2 &&
              w.Conservation().N("silver")==silver && Live(w,key).S("state")=="reserved",
              "Rent reservation missing or double-counted in the silver total.");
        w=Game.Restore(w.Save());
        w.AdvanceTo(151);
        var sent=w.State;
        var leg=sent.FlowPools.Values.Single(x=>x.Basis==r.Id && x.Kind=="rent");
        Check(leg.Status=="in_transit" && sent.RentClaims[r.Id].Paid==0 &&
              sent.Accounts[r.Payee].Silver==s.Accounts[r.Payee].Silver,"Private lessor paid before handover.");
        w.AdvanceTo(152);
        var done=w.State;
        Check(done.RentClaims[r.Id].Paid==2 && done.RentClaims[r.Id].InPayment==0 &&
              done.Accounts[r.Payee].Silver==s.Accounts[r.Payee].Silver+2 &&
              Closed(w,key).N("paid_day")==152 && w.Conservation().N("silver")==silver,"Local handover did not settle once.");
        w.AdvanceTo(180);
        var journal=w.State.Batches[6];
        Check(journal.PostedFlows.Count(x=>x==leg.Id)==1 && journal.SettledFlows.Count(x=>x==leg.Id)==1 &&
              w.State.FlowPools.Values.Count(x=>x.Basis==r.Id)==1,"Monthly rent replay or missing freight proof.");
        var archived=w.State;
        Check(TransferContact.Read(archived,leg.Id)?.ReceivedByAccount(r.Payee)==true,
              "The actual recipient lost a daily receipt at monthly archive.");
        archived.FlowPools[leg.Id].Destination="suzhou";
        Check(TransferContact.Read(archived,leg.Id)==null,"A different destination claimed the receipt.");
        archived=w.State;
        archived.Batches[6].Facts["freight"].Single(f=>f.Basis==leg.Id).Numbers["arrived_day"]=151;
        Check(TransferContact.Read(archived,leg.Id)==null,"Zero-duration transfer passed receipt verification.");
        Console.WriteLine("PASS contract real harvest, first local read cut, custody and one physical receipt");
        // A first-year request need not win shared freight space in year one.
        FirstCredit(w,initial,730,"default");
        WorkingCredit();
    }

    // Controlled first-year demand, as in YearAuditChecks. Winter output,
    // loom demand and a prior debt leave little free cash. All seven planners
    // still have to solicit, approve, fund, carry and review the new loan.
    static void WorkingCredit()
    {
        var o=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        o.Parameters["v5/debt/old"]=new Record {
            Text={["from"]="songjiang",["to"]="suzhou",["route"]="songjiang>suzhou",["claim"]="old"},
            Numbers={["silver"]=74,["due_day"]=123}};
        var opening=Geography.Create(o);
        opening.Regions["suzhou"].Fiber+=150;
        opening.Regions["suzhou"].Grain+=600;
        var site=opening.Regions["songjiang"];
        site.Grain+=600;
        site.Numbers["rent_silver_per_harvest"]=9;
        site.HarvestMonths.Add(12);
        site.Numbers["textile_frames"]=26;
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,PublicWorks.Plan),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Economy.Plan)};
        var w=new World(opening,o,rules);
        FirstCredit(w,w.Conservation(),365,"controlled");
    }

    static void FirstCredit(World w,Record initial,int deadline,string scenario)
    {
        Check(w.ReadWorldMap().Rows["map"].N("enabled")==1,"Missing atlas.");
        while(w.Day<deadline && !w.ReadWorldDay().Rows.Keys.Any(k=>k.StartsWith("contract/credit/",StringComparison.Ordinal)))
            w.AdvanceTo(Math.Min(deadline,w.Day+30));
        var delivered=w.State;
        var contracts=delivered.Domains[World.DayFrame].Rows;
        var c=delivered.Credits.Values.Where(x=>contracts.ContainsKey("contract/credit/"+x.Id))
            .OrderBy(x=>contracts["contract/credit/"+x.Id].N("opened_day"))
            .ThenBy(x=>x.Id,StringComparer.Ordinal).FirstOrDefault();
        Check(c!=null,$"{scenario} credit missing by D{deadline}.");
        var due=Closed(w,"contract/credit/"+c.Id);
        Check(due.N("opened_day")>0 && due.N("opened_day")<=deadline && due.N("due_day")>=w.Day,
              "First loan needs a handover before its future review.");
        Check(c.Principal>0 && due.N("due_day")==due.N("opened_day")+30L*c.TermMonths,
            "Ordinary credit did not mature from its actual handover.");
        var principal=delivered.FlowPools.Values.Single(f=>f.Kind=="loan" && f.Basis==c.Id);
        Check(principal.Silver==c.Principal && principal.Status=="settled" &&
              TransferContact.Read(delivered,principal.Id)?.ReceivedByAccount(c.Borrower)==true,
              "First credit lacks a unique receipted principal.");
        w.AdvanceTo((int)due.N("due_day")+1);
        var right=Closed(w,"contract/credit/"+c.Id);
        Check(right.S("advice")!="" && right.N("arrears_days")==1 &&
              right.S("state")=="waiting_cash" && right.N("fund_today")==0 &&
              Closed(w,"local/"+c.Borrower).N("due_cash")>=c.Principal &&
              w.Conservation().N("silver")==initial.N("silver"),"Ordinary credit did not bind its debtor's operating cash.");
        var total=w.Conservation();
        Check(total.N("grain")+total.N("consumed")==initial.N("grain")+total.N("produced") &&
              total.N("people")+total.N("deaths")==initial.N("people")+total.N("births"),
              "Population or grain mismatch after credit review.");
        Console.WriteLine($"PASS {scenario} credit {c.Id} received D{due.N("opened_day")} reviewed D{w.Day}");
    }

    // Only the credit request and quote are controlled. World still validates
    // counterparties, request delivery, principal, route room and every debit.
    static DomainPlan Market(MonthInput i)
    {
        var p=new DomainPlan{State=i.State};
        if(i.Month==1)
            p.Signals.Add(new Signal{Sender="region:songjiang",Recipient="region:suzhou",Topic="credit_request",
                Values={Text={["borrower"]="songjiang",["lender"]="suzhou",["purpose"]="working_capital"},
                    Numbers={["term_months"]=1,["limit"]=3}}});
        if(i.Month==3)
        {
            string request=i.Known.Values.Single(o=>o.Topic=="credit_request").Id;
            p.State.Rows.Add("credit/offer/"+Credit,new Record
                {Text={["borrower"]="songjiang",["lender"]="suzhou",["purpose"]="working_capital"},
                 Numbers={["issue_month"]=3,["term_months"]=1,["limit"]=3},Refs={request}});
            p.Flows.Add(new FlowProposal{Kind="loan",Origin="suzhou",Destination="songjiang",
                Purpose="working_capital",Basis=Credit,Silver=3,Route={"suzhou>songjiang"}});
        }
        // Even a second rule proposing a stale payment may not issue one.
        if(i.Month==5)
            p.Flows.Add(new FlowProposal{Kind="repayment",Origin="songjiang",Destination="suzhou",
                Purpose="working_capital",Basis=Credit,Silver=3,Route={"songjiang>suzhou"}});
        if(i.Month==6 && i.Options.Parameters.ContainsKey("contract_checks/award"))
        {
            var note=i.Known.Values.Single(o=>o.Topic=="loan_settled" && o.Recipient=="region:suzhou");
            p.Signals.Add(new Signal{Sender="region:suzhou",Recipient="region:songjiang",Topic="credit_dispute",
                Values={Text={["claim"]=Credit,["observation_key"]=Credit,["region"]="songjiang",
                    ["creditor"]="suzhou",["debtor"]="songjiang",["asset"]="silver"},
                    Numbers={["arrears"]=2,["principal"]=3,["as_of"]=6,["due_month"]=5},Refs={Credit,note.Id}}});
        }
        return p;
    }

    static DomainPlan Office(MonthInput i)
    {
        var p=PublicWorks.Plan(i);
        // Limit the suit to two units of a real three-unit debt. Finance
        // the district's actual sessions without injecting a signed order.
        if(i.Month==1 && i.Options.Parameters.ContainsKey("contract_checks/award"))
            p.Flows.Add(new FlowProposal{Kind="investment",Origin="treasury:ming",Destination="songjiang",
                Purpose="civil_justice",Silver=3,Priority=20,Basis="controlled/court-budget",
                Route={"shuntian>jianghuai","jianghuai>songjiang"}});
        return p;
    }

    static World Fixture(string save=null,string mode="")
    {
        var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        options.Parameters["v5/closure/partial"]=new Record {Text={["corridor"]="songjiang:suzhou"},
            Numbers={["from"]=124*Day+1,["until"]=124*Day+38}};
        if(mode=="award")
        {
            options.Parameters["contract_checks/award"]=new Record();
            options.Parameters["economy"]=new Record{Numbers={["voluntary_repayment_enabled"]=0}};
        }
        if(mode=="prior")
            options.Parameters["v5/debt/old"]=new Record{Text={["claim"]="older",["from"]="songjiang",
                ["to"]="suzhou",["route"]="songjiang>suzhou"},
                Numbers={["silver"]=10000,["due_day"]=123,["start_second"]=18*3600}};
        var opening=Geography.Create(options);
        opening.Regions["songjiang"].Silver=1000;
        if(mode=="award")
        {
            opening.Regions["songjiang"].Grain=1000;
            opening.Regions["songjiang"].Numbers["initial_qualified_bp"]=5000;
        }
        opening.Regions["nanjing"].Numbers["head_rent_silver_per_harvest"]=5;
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,Office),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Market)};
        return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
    }

    static void CreditAndRent()
    {
        var w=Fixture();
        long silver=w.Conservation().N("silver");
        w.AdvanceTo(92);
        Check(w.State.Domains["economy"].Rows["credit/account/"+Credit].N("advanced")==3,
              "Cash already advanced vanished from lender exposure before confirmation.");
        Check(w.State.Credits[Credit].WorkingBalance==3 && w.ReadWorldDay().Rows.TryGetValue(Loan,out var calendar) &&
              calendar.N("due_day")==122,
              "Credit maturity must start at the actual day of principal handover.");
        w.AdvanceTo(120);
        var branch=w.Save();
        var blocked=Fixture(branch);
        string notice=blocked.State.SignalPools.Values.Single(o=>o.Topic=="loan_settled" &&
            o.Recipient=="region:songjiang").Id;
        blocked.WithholdStatistic(notice,"defer-loan-notice");
        w.AdvanceToSecond(122*Day-1);
        Check(w.State.Domains["economy"].Rows["credit/account/"+Credit].N("advanced")==3,
              "Cash already advanced vanished from lender exposure before confirmation.");
        Check(w.State.Credits[Credit].WorkingBalance==3 && Live(w,Loan).N("remaining")==1,
              "Unmatured working capital was released early.");
        w.AdvanceTo(122);
        var due=w.State.Credits[Credit];
        Check(due.WorkingBalance==0 && due.WorkingReleased==3 && due.InRepayment==0,"Maturity spent funds or missed release.");
        w.AdvanceToSecond(122*Day+Clearing-1);
        Check(w.State.Credits[Credit].InRepayment==0,"Intraday reservation posted too early.");
        w.AdvanceToSecond(122*Day+Clearing);
        var current=Live(w,Loan);
        Check(current.S("state")=="reserved" && current.N("in_payment")==3 && current.Refs.Contains(notice) &&
              w.Conservation().N("silver")==silver,"Missing known authorization or duplicated silver.");
        var resume=Fixture(w.Save());
        var phase=resume.CommitDayPhase(123,"P2",resume.DayPhaseToken());
        resume.CommitDayPhase(123,"P2",phase.BaseToken);
        var transit=resume.State.FlowPools.Values.Single(p=>p.Kind=="repayment");
        Check(transit.Basis==Credit && transit.Silver==3 && transit.Status=="in_transit" &&
              Closed(resume,Loan).N("last_sent")==123,"Repeated or unbound repayment.");
        resume.AdvanceToSecond(125*Day+36);
        Check(resume.ReadWorldTime().Rows["route/freight/"+transit.Id].N("remaining")==1 &&
              resume.State.Credits[Credit].Repaid==0,"A stopped journey was rounded down.");
        resume=Fixture(resume.Save());
        resume.AdvanceTo(126);
        var paid=resume.State.Credits[Credit];
        Check(paid.InRepayment==0 && paid.Repaid==3 && Closed(resume,Loan).N("paid_day")==126,
              "Loan did not settle at the actual recipient handover.");
        resume.AdvanceTo(150);
        w.AdvanceTo(150);
        blocked.AdvanceTo(150);
        var delayed=blocked.State.Credits[Credit];
        Check(delayed.Repaid==0 && delayed.InRepayment==0 && Closed(blocked,Loan).S("state")=="await_notice" &&
              Closed(blocked,"local/songjiang").N("due_cash")==0,
              "Hidden debt seized the household reserve or monthly processing bypassed the withheld receipt.");
        Check(w.StateHash()==resume.StateHash() && w.State.FlowPools.Values.Count(p=>p.Kind=="repayment")==1 &&
              w.State.Credits[Credit].Repaid==3 && w.Conservation().N("silver")==silver,
              "The interrupted run or second rule changed a settled payment.");
        Console.WriteLine("PASS contract maturity, missing receipt, exact stoppage, P2 retry, unique settlement and archive");

        w.AdvanceTo(180);
        var rent=w.State.RentClaims.Values.Single(r=>r.Payer=="private:nanjing:land_head" && r.DueMonth==6);
        w.AdvanceTo(181);
        Check(w.State.RentClaims[rent.Id].InPayment==2,"Head tenant spent another holder's future rent.");
        w.AdvanceTo(182);
        var one=w.State.RentClaims[rent.Id];
        Check(one.Paid==2 && one.InPayment==0,"Today's tenant receipt paid the head landlord retroactively.");
        w.AdvanceTo(183);
        var second=w.State.RentClaims[rent.Id];
        Check(second.Paid==2 && second.InPayment==3,"Unpaid portion did not resume on available cash.");
        w.AdvanceTo(210);
        var state=w.State;
        var parts=state.FlowPools.Values.Where(f=>f.Kind=="rent" && f.Basis==rent.Id).ToArray();
        var receipt=state.SignalPools.Values.Single(o=>o.Topic=="rent_settled" && o.Values.S("obligation_id")==rent.Id);
        Check(state.RentClaims[rent.Id].Paid==5 && parts.Length==2 && parts.All(f=>receipt.Values.Refs.Contains(f.Id)) &&
              receipt.Values.N("paid")==5 && receipt.Values.N("amount")==5 && w.Conservation().N("silver")==silver,
              "Partial payments coalesced, duplicated or reported a stale paid amount.");
        Console.WriteLine("PASS contract separate private holders, two instalments and one cumulative statement");
    }

    static void PriorClaim()
    {
        var w=Fixture(mode:"prior");
        long silver=w.Conservation().N("silver");
        w.AdvanceTo(120);
        var hidden=Fixture(w.Save(),"prior");
        var note=hidden.State.SignalPools.Values.Single(o=>o.Topic=="loan_settled" && o.Recipient=="region:songjiang");
        hidden.WithholdStatistic(note.Id,"delay-receipt");
        w.AdvanceTo(123);
        hidden.AdvanceTo(123);
        Check(Closed(w,"local/songjiang").N("due_cash")==3 && Closed(hidden,"local/songjiang").N("due_cash")==0 &&
              Closed(w,"due/older").N("held")+3==Closed(hidden,"due/older").N("held") &&
              Closed(w,Loan).S("state")=="waiting_cash" && w.State.Credits[Credit].InRepayment==0 &&
              w.Conservation().N("silver")==silver && hidden.Conservation().N("silver")==silver,
              "The later posting of an earlier commitment did not respect actual notice and limited funds.");
        Console.WriteLine("PASS prior commitment at 18:00 and household reserve share the one silver balance");
    }

    static void Award()
    {
        var w=Fixture(mode:"award");
        long silver=w.Conservation().N("silver");
        w.AdvanceTo(240);
        var held=Fixture(w.Save(),"award");
        var order=held.State.SignalPools.Values.Single(o=>o.Topic=="justice_award" && o.Values.S("claim")==Credit);
        held.WithholdStatistic(order.Id,"defer-warrant");
        w.AdvanceTo(241);
        Check(w.State.Credits[Credit].InRepayment==0,"Newly received warrant applied before the next read cut.");
        w.AdvanceTo(242);
        Check(w.State.Credits[Credit].InRepayment==0 && Closed(w,"justice/"+Credit).N("verified_day")==242,
            "A local inspection and its debit shared the same cut.");
        w.AdvanceTo(243);
        var prior=w.State;
        Check(prior.AwardDebits[order.Id]==2 && prior.Credits[Credit].InRepayment==2 &&
              prior.Credits[Credit].Repaid==0,"Authorization not bounded by a received warrant.");
        w.AdvanceTo(270);
        held.AdvanceTo(270);
        var s=w.State;
        var leg=s.FlowPools.Values.Single(f=>f.Kind=="court_collection" && f.Basis==Credit);
        Check(s.Credits[Credit].Repaid==2 && s.Credits[Credit].InRepayment==0 &&
              s.AwardSettled[order.Id]==2 && s.AwardDebits[order.Id]==2 &&
              s.Credits[Credit].Principal==3 && TransferContact.Read(s,leg.Id)?.ReceivedByAccount("suzhou")==true &&
              held.State.Credits[Credit].Repaid==0 && !held.State.AwardDebits.ContainsKey(order.Id) &&
              w.Conservation().N("silver")==silver && held.Conservation().N("silver")==silver,
              "A second debit, missing receipt or unavailable award changed the principal.");
        w.AdvanceTo(330);
        var tail=Closed(w,"justice/"+Credit);
        Check(tail.S("stage")=="executed" && tail.N("executed")==2 && tail.N("known_repaid")==2 &&
              tail.N("real_remaining")==1 && w.State.Credits[Credit].Repaid==2 &&
              w.State.FlowPools.Values.Count(f=>f.Basis==Credit && f.Kind=="court_collection")==1,
              "Closing the narrower petition erased or collected the unsued balance.");
        Console.WriteLine("PASS court receipt, exhausted award, unpaid tail, bounded payment and withheld warrant");
    }

    static void Main(string[] args)
    {
        if(args.Length==0 || args.Contains("award"))Award();
        if(args.Length==0 || args.Contains("prior"))PriorClaim();
        if(args.Length==0 || args.Contains("credit"))CreditAndRent();
        if(args.Length==0 || args.Contains("native"))Native();
    }
}
