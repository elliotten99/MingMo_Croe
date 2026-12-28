using MingMo.Core;

internal static class CreditTimeChecks
{
    const string Lender="jianghuai", Site="songjiang", Other="suzhou";
    const string Claim="credit/7/"+Lender+"/"+Site, Contract="contract/credit/"+Claim;
    // World identifies the proposed letter before deciding whether to send it.
    // The loan issued two months later has its own claim number.
    const string Application="stat/5/region%3A"+Site+"/region%3A"+Lender+"/credit_request/working_capital";
    const string Terms="stat/3/region%3A"+Lender+"/region%3A"+Site+"/credit_terms/";
    const string Need="stat/3/region%3A"+Site+"/region%3A"+Site+"/working_capital_request/";
    const long Day=World.SecondsPerDay;
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    static Record OldDebt(string from,string to,string id,long amount,int day) => new Record {
        Text={["from"]=from,["to"]=to,["claim"]=id,["route"]=from+">"+to},
        Numbers={["silver"]=amount,["due_day"]=day} };

    // All seven native planners. Two old cross-region obligations make
    // cash scarce first and plentiful later, if the return actually arrives.
    // Give the positive control one extra month of food to leave a signer.
    // The refusal retains the original endowment and the same debt calendar.
    static World Open(int start=0,int end=0,bool stock=true,string save=null,int foodMonths=1)
    {
        var o=Game.PrepareNewOptions(new WorldOptions{StartYear=1627},Game.WorldBaseline);
        // Keep the synthetic debt and credit holds on their original travel calendar.
        o.Parameters["v5/atlas"].Numbers["enabled"]=0;
        o.Parameters["v5/debt/old"]=OldDebt(Site,Other,"old",105,1);
        o.Parameters["v5/debt/return"]=OldDebt(Other,Site,"return",85,310);
        if(start!=0)o.Parameters["v5/working_credit_hold"]=new Record {
            Text={["lender"]=Lender,["borrower"]=Site},
            Numbers={["issue_month"]=7,["from_day"]=start,["through_day"]=end} };
        var opening=Geography.Create(o);
        opening.Regions[Site].Grain+=foodMonths*opening.Regions[Site].NeedPerMonth;
        if(stock)opening.Regions[Lender].Fiber+=50;
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,PublicWorks.Plan),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Economy.Plan)};
        return save==null?new World(opening,o,rules):World.Load(save,opening,o,rules);
    }

    static Record Entry(World w)=>w.ReadWorldDay().Rows[Contract];

    static CreditAccount CheckLedger(World w,long total)
    {
        var s=w.State;
        var c=s.Credits[Claim];
        var a=s.Accounts[Site];
        Check(w.Conservation().N("silver")==total && a.Silver>=a.WorkingCapital &&
            a.WorkingCapital==s.Credits.Values.Where(x=>x.Borrower==Site).Sum(x=>x.WorkingBalance) &&
            c.WorkingBalance+c.WorkingReleased+c.WorkingSpent==c.Principal &&
            c.Repaid+c.InRepayment<=c.Principal &&
            c.WorkingSpent==s.FlowPools.Values.Where(p=>p.WorkingCapitalUses.ContainsKey(Claim))
                .Sum(p=>p.WorkingCapitalUses[Claim]),"cash or loan uses diverged on day "+w.Day);
        return c;
    }

    static void Tender()
    {
        const string owner="lingnan", merchant="private:lingnan:port_merchants", lot="tender/lot/old";
        var o=Game.PrepareNewOptions(new WorldOptions{StartYear=1627},Game.WorldBaseline);
        var initial=Game.Open(o);
        var total=initial.Conservation().N("silver");
        long cash=initial.State.Accounts[owner].Silver;
        o.Parameters["v5/debt/old"]=OldDebt(owner,"southeast","old",cash-3,1);
        o.Parameters["v5/"+lot]=new Record {
            Text={["owner"]=owner,["medium"]="bullion"},
            Numbers={["face"]=10,["units"]=10,["minimum"]=5,["fineness"]=800} };
        var counter=o.Parameters["v5/tender/counter/"+owner]=new Record {
            Text={["merchant"]=merchant,["medium"]="bullion"},
            Numbers={["from"]=1,["until"]=20,["rate_num"]=1,["rate_den"]=1,["min_fineness"]=600,["fee"]=1} };
        foreach(long minimum in new[]{600,900})
        {
            counter.Numbers["min_fineness"]=minimum;
            var w=Game.Open(o);
            w.AdvanceTo(5);
            var r=w.ReadWorldDay().Rows;
            var a=w.State.Accounts;
            var paid=minimum==600;
            var t=w.Conservation();
            Check(t.N("silver")==total-10 && t.N("tender_face")==10 &&
                t.N("tender_bullion")==10 && t.N("tender_fine_milli")==8000 &&
                a[paid?merchant:owner].N(lot)==10 && a[paid?owner:merchant].N(lot)==0 &&
                a[merchant].Silver==(paid?3:10) && r[lot].N("paid_silver")== (paid?7:0) &&
                r[lot].S("state")== (paid?"exchanged":"rejected_assay") &&
                r["due/old"].N("sent_day")== (paid?5:0),"same face became spendable without acceptance");
        }
        Console.WriteLine("PASS same 10 face, 800 fine. Minimum 600 paid 7, minimum 900 paid 0.");
    }

    // The original opening still has readable terms but both light-duty
    // residents are providing care. A failed request cannot start a cooldown.
    static void NoSigner()
    {
        var w=Open(220,340,foodMonths:0);
        long total=w.Conservation().N("silver");
        w.AdvanceTo(150);
        var s=w.State;
        var local=w.ReadWorldDay().Rows["local/"+Site];
        var decision=s.Batches[5].Facts["economy"].Single(f=>f.Subject==Site && f.Topic=="credit_request_refused");
        Check(local.N("house_light_fit")==2 && local.N("house_care_pool")==2 &&
            local.N("house_care_hold")==2 && decision.S("reason")=="no_signer" &&
            decision.Basis==Application && !decision.Text.ContainsKey("authority/actor") &&
            !s.Batches[5].Facts["economy"].Any(f=>f.Subject==Site && f.Topic=="credit_request_signed") &&
            s.SignalPools.Values.Any(o=>o.Id==Terms && o.Topic=="credit_terms" && o.Source=="region:"+Lender &&
                o.Recipient=="region:"+Site && o.Status=="received" && o.ReceivedMonth==4 && o.Values.N("limit")==8) &&
            !s.SignalPools.ContainsKey(Application) &&
            !s.SignalPools.Values.Any(o=>o.Topic=="credit_request" && o.Source=="region:"+Site) &&
            !s.Domains["economy"].Rows.ContainsKey("credit/solicitation/"+Site) &&
            !s.Credits.ContainsKey(Claim) && s.Accounts[Site].Silver==0 && s.Accounts[Site].WorkingCapital==0 &&
            w.Conservation().N("silver")==total,
            "No available borrower should mean no letter, cooldown or loan");
        Console.WriteLine("PASS D150 both light-duty residents providing care, no request sent, cash 0.");
    }

    static void Lifecycle()
    {
        var w=Open(220,340);
        var total=w.Conservation().N("silver");
        w.AdvanceTo(149);
        var prior=w.State.Accounts[Site];
        Check(prior.Silver==0 && prior.WorkingCapital==0 && w.ReadWorldDay().Rows["due/old"].N("paid_day")==3,
            "old debt had not cleared before the request");
        w.AdvanceTo(150);
        var asked=w.State;
        var request=asked.SignalPools.Values.Single(x=>x.Topic=="credit_request" && x.Source=="region:"+Site);
        var signed=asked.Batches[5].Facts["economy"].Single(f=>f.Subject==Site && f.Topic=="credit_request_signed");
        var mark=asked.Domains["economy"].Rows["credit/solicitation/"+Site];
        Check(request.Id==Application && request.Recipient=="region:"+Lender && request.Status=="pending" &&
            request.BatchId==asked.Batches[5].Id && request.SourceMonth==5 && request.Values.N("term_months")==4 &&
            request.Values.S("purpose")=="working_capital" && request.Values.Refs.SequenceEqual(new[]{Need,Terms}) &&
            mark.S("request")==Application && mark.S("lender")==Lender && mark.N("month")==5 && mark.N("limit")==8,
            "outgoing letter, terms and solicitation disagree");
        Check(signed.Basis==Application && signed.S("authority/basis")==Application &&
            signed.S("authority/source")==Terms && signed.Refs.SequenceEqual(new[]{Need}) &&
            signed.S("authority/purpose")=="credit_request/working_capital" && signed.N("authority/limit")==8 &&
            signed.S("authority/account")==Site && signed.S("authority/other")==Lender &&
            signed.S("authority/actor")=="member/"+Site+"/factor/1" && signed.N("authority/amount")==8 &&
            signed.N("authority/at")==150*Day && request.Values.Refs.Contains(signed.S("authority/source")) &&
            asked.SignalPools[signed.S("authority/source")].Topic=="credit_terms" && w.Conservation().N("silver")==total,
            "application not signed against the borrower's terms");
        Check(request.Values.N("limit")==8 && request.Values.Refs.Any(id=>asked.SignalPools[id].Topic=="credit_terms") &&
            request.Values.Refs.Any(id=>asked.SignalPools[id].Topic=="working_capital_request") &&
            asked.Accounts[Site].Silver==0 && asked.Accounts[Site].WorkingCapital==0 &&
            !asked.Credits.ContainsKey(Claim),"request was spendable or had no basis");
        w.AdvanceTo(210);
        var issued=w.State;
        var advance=issued.FlowPools.Values.Single(p=>p.Basis==Claim && p.Kind=="loan");
        var approved=issued.Batches[7].Facts["economy"].Single(f=>f.Topic=="private_finance_authorized" && f.Text["claim"]==Claim);
        Check(approved.Basis==request.Id && approved.N("limit")==8 && issued.SignalPools[request.Id].Status=="received" &&
            issued.Credits[Claim].Request==request.Id && advance.Status=="in_transit" && advance.Silver==8 &&
            issued.Accounts[Site].Silver==0 && CheckLedger(w,total).Principal==0,"approval, debit and arrival confused");
        Console.WriteLine("PASS D150 applied 8. D210 authorized 8, in transit 8, borrower cash 0.");

        w.AdvanceToSecond(215*Day-1);
        Check(CheckLedger(w,total).Principal==0,"cash appeared before physical handover");
        w.AdvanceTo(219);
        Check(CheckLedger(w,total).WorkingBalance==8 && Entry(w).N("opened_day")==215 &&
            Entry(w).N("due_day")==335 && Entry(w).N("hold_started")==0,"handover or first hold date");
        var identity=w.State.Batches[7].Id;
        w.AdvanceToSecond(219*Day+1);
        Check(w.ReadWorldTime().Rows[Contract].N("held_working")==8 && Entry(w).N("held_working")==0,
            "live freeze leaked into previous close or was delayed");
        w.AdvanceTo(240);
        var held=CheckLedger(w,total);
        var frozen=w.State;
        var sale=frozen.FlowPools.Values.Single(p=>p.Kind=="trade" && p.Origin==Site &&
            p.Destination=="southeast" && p.StartMonth==7);
        var payment=frozen.FlowPools.Values.Single(p=>p.Kind=="payment" && p.Basis==sale.Id);
        var rent=frozen.FlowPools.Values.Single(p=>p.Kind=="rent" && p.Origin==Site && p.StartMonth==8);
        Check(sale.Status=="settled" && sale.Silver==4 && payment.Origin==sale.Destination &&
            payment.Destination==Site && payment.Status=="settled" && payment.Silver==sale.Silver &&
            rent.Status=="settled" && rent.Silver==2 && rent.WorkingCapitalUses.Count==0 &&
            frozen.Accounts[Site].Silver==held.WorkingBalance+payment.Silver-rent.Silver &&
            held.WorkingBalance==8 && held.WorkingSpent==0 &&
            frozen.Domains["nonfarm"].Rows[Site].N("working_capital_shortfall")==10,
            "frozen proceeds used for raw materials");
        w.AdvanceTo(340);
        var mature=CheckLedger(w,total);
        var s=w.State;
        Check(mature.WorkingBalance==8 && mature.InRepayment==0 && mature.Repaid==0 &&
            Entry(w).S("state")=="credit_hold" && Entry(w).N("arrears_days")==5 &&
            s.Domains[World.DayFrame].Rows["due/return"].N("paid_day")==312 &&
            s.FlowPools.Values.Any(p=>p.StartMonth==11 && p.Destination==Site && p.Kind=="fiber_trade" &&
                p.WorkingCapitalUses.Count==0),"hold released on maturity or blocked ordinary purchases");

        w.AdvanceToSecond(340*Day+14*3600-1);
        Check(CheckLedger(w,total).InRepayment==0,"premature collection");
        var resumed=Open(220,340,save:w.Save());
        resumed.AdvanceToSecond(340*Day+14*3600);
        Check(CheckLedger(resumed,total).InRepayment==8 && resumed.State.Credits[Claim].Repaid==0 &&
            resumed.Conservation().N("contract_custody")>=8,"reserved cash spent twice or already credited");
        resumed.AdvanceTo(341);
        Check(CheckLedger(resumed,total).WorkingReleased==8 && Entry(resumed).N("hold_ended")==341,
            "held balance not released once");
        resumed.AdvanceTo(355);
        w.AdvanceTo(355);
        var paid=CheckLedger(resumed,total);
        Check(paid.Repaid==8 && paid.InRepayment==0 && resumed.StateHash()==w.StateHash() &&
            resumed.State.FlowPools.Values.Count(p=>p.Basis==Claim && p.Kind=="repayment" && p.Status=="settled")==1,
            "payment, save or resumption diverged");
        Console.WriteLine($"PASS D215 received 8. Frozen D220–340 across D335 maturity, D341 reserved 8, D{Entry(w).N("paid_day")} received once. Reload equal.");

        // Same opening until the first order, then a hold starting after maturity.
        var late=Open(336,340);
        late.AdvanceTo(240);
        var spent=CheckLedger(late,total);
        Check(late.State.Batches[7].Id==identity && spent.WorkingSpent==8 && spent.WorkingBalance==0 &&
            late.State.FlowPools.Values.Single(p=>p.WorkingCapitalUses.ContainsKey(Claim)).Fiber==8,
            "future order changed the application or purchase did not clear");
        late.AdvanceTo(340);
        var old=CheckLedger(late,total);
        Check(old.WorkingSpent==8 && old.InRepayment==0 && old.Repaid==0 &&
            Entry(late).N("hold_started")==336 && Entry(late).N("held_working")==0 &&
            late.State.FlowPools.Values.Single(p=>p.WorkingCapitalUses.ContainsKey(Claim)).Status=="settled",
            "late order clawed back prior purchase or collected while held");
        late.AdvanceTo(355);
        Check(CheckLedger(late,total).Repaid==8,"post-maturity freeze failed to clear");
        Console.WriteLine("PASS D240 bought 8 vs frozen 0. D336 late hold preserves delivered fibre and delays collection.");
        Denial(issued,total);
    }

    static void Denial(WorldState issued,long total)
    {
        var w=Open(210,250);
        w.AdvanceTo(210);
        var s=w.State;
        Check(s.Batches[7].Facts["settlement"].Single(f=>f.Topic=="working_advance_held" && f.Basis==Claim).N("proposed")==8 &&
            !s.Credits.ContainsKey(Claim) && !s.FlowPools.Values.Any(p=>p.Basis==Claim) &&
            s.Accounts[Lender].Silver==issued.Accounts[Lender].Silver+8 &&
            s.Accounts[Site].Silver==0 && w.Conservation().N("silver")==total,
            "refused advance debited cash or created a receivable");
        w.AdvanceTo(240);
        var after=w.State;
        string application=issued.Credits[Claim].Request;
        Check(!after.Credits.Values.Any(c=>c.Request==application) &&
            w.Conservation().N("silver")==total,"same application redrawn with a fresh issue date");
        int refused=after.Batches.Values.SelectMany(b=>b.Facts.Values).SelectMany(rows=>rows)
            .Count(f=>f.Topic=="working_advance_held" && f.Refs.Contains(application));
        Check(refused>0,"no traceable cash refusal");
        Console.WriteLine($"PASS D210–240 refused {refused} advance proposal(s) on one signed application.");
        w=Open(stock:false);
        w.AdvanceTo(240);
        var c=CheckLedger(w,total);
        Check(c.Principal>0 && c.WorkingSpent==0 && c.WorkingBalance==c.Principal &&
            !w.State.FlowPools.Values.Any(p=>p.Kind=="fiber_trade" && p.Destination==Site),
            "credit alone supplied missing cotton");
        Console.WriteLine($"PASS refusal leaves lender +8. Ordinary supplier stock, {c.Principal} received, 0 spent.");
    }

    static void Main()
    {
        try { Open(12,11); throw new InvalidOperationException("accepted reversed dates"); }
        catch(ArgumentException) {}
        Tender();
        NoSigner();
        Lifecycle();
    }
}
