using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class EstateChecks
{
    const string Region="lingnan", Owner="private:lingnan:land_title", Heir="private:lingnan:land_heir";
    const string Person="registered-owner", Deed=ControlledTitleReview.DeedPrefix+"whole";
    const string Case="estate/"+Owner, Old="credit/6/"+Owner+"/"+Region;
    const long Day=World.SecondsPerDay;
    // M23 authorization, two days for local service, then a month-end
    // receipt with the same service interval and one full handover day.
    const int OrderDay=23*30, TitleDay=OrderDay+2, ReceiptDay=OrderDay+30, Delivery=ReceiptDay+3;
    const long Collected=10, LateRent=2;

    static void Check(bool ok,string why)
    {
        if(!ok)throw new InvalidOperationException(why);
    }

    // Two identical requests straddle the loss. World validates both bids
    // against actual paid rent, silver and authority at disbursement.
    static DomainPlan Credit(MonthInput i)
    {
        Check(!i.Options.Parameters.Keys.Any(k=>k.StartsWith("v5/estate/") ||
                k.StartsWith(World.SyntheticResidentCoveragePrefix) || k.StartsWith(ControlledTitleReview.DeedPrefix)) &&
              !i.Known.Values.Any(o=>o.Topic=="estate_notice" && o.Values.Text.Values.Contains(Person)),
              "Private census or personal instrument escaped to a market planner.");
        var plan=new DomainPlan{State=i.State};
        if(i.Month==4 || i.Month==6)
            CreditIntents.Petition(plan,i.Month,Region,Owner,1,1);
        if(i.Month==6 || i.Month==8)
        {
            string claim="credit/"+i.Month+"/"+Owner+"/"+Region;
            string source=FormattableString.Invariant($"petition/{i.Month-2}/{Region}/{Owner}/working_capital");
            var request=i.Known.Values.Single(o=>o.Topic=="credit_request" && o.SourceMonth==i.Month-2 &&
                o.Values.S("lender")==Owner && o.Values.S("petition")==source);
            plan.State.Rows.Add("credit/offer/"+claim,new Record {
                Text={["lender"]=Owner,["borrower"]=Region,["purpose"]="working_capital"},
                Numbers={["issue_month"]=i.Month,["term_months"]=1,["limit"]=1},Refs={request.Id}});
            // At M6 the private holder already has the money. The rent
            // report is still unpublished and cannot inform that proposal.
            var rents=i.Observations("region:"+Region,"rent_settled").Where(o=>
                o.Values.S("payee")==Owner && o.Values.N("paid")>0 && o.Values.Refs.Count>0);
            if(i.Month==6)
            {
                Check(i.Accounts[Owner].Silver==2 && !rents.Any(),"Expected cash before the first rent report.");
                CreditIntents.Approve(plan,Region,Owner,request.Id,claim,1);
            }
            else CreditIntents.Approve(plan,Region,Owner,request.Id,claim,1,rent:rents.First().Id);
            plan.Flows.Add(new FlowProposal{Kind="loan",Origin=Owner,Destination=Region,
                Purpose="working_capital",Basis=claim,Silver=1});
        }
        return plan;
    }

    static World Fixture(string save=null,int death=181,int revoked=0,int through=850)
    {
        var opts=new WorldOptions{HistoryEnabled=false,Seed=0};
        opts.Parameters["qualification_transport"]=new Record{Numbers={["enabled"]=0}};
        opts.Parameters["economy"]=new Record{Numbers={["grain_mandates_enabled"]=0}};
        var options=Game.PrepareNewOptions(opts,Game.WorldBaseline);
        var opening=Geography.Create(options);
        var region=opening.Regions[Region];
        // Explicit sensitivity fixture. The 166 actual residents lose one
        // ordinary adult on day 181 under existing daily risk accumulation.
        // No death, income, completed hearing or receipt is injected.
        region.People=166;
        region.NeedPerMonth=6;
        region.Numbers["initial_qualified_bp"]=2000;
        opening.NaturePolicy.Numbers["birth_rate_bp"]=0;
        opening.NaturePolicy.Numbers["base_death_rate_bp"]=10;
        opening.NaturePolicy.Numbers["hunger_death_rate_bp"]=0;
        options.Parameters[World.SyntheticResidentCoveragePrefix+Person]=new Record{
            Text={["source"]="synthetic_opening",["region"]=Region,["household"]="house-a",["presence"]="register-a",
                ["contact"]="local-registration",["obligation"]="registered-title"},Numbers={["slot"]=0}};
        options.Parameters[Deed]=new Record{
            Text={["source"]=ControlledTitleReview.Instrument,["principal"]=Person,["presence"]="register-a",
                ["region"]=Region,["holder"]=Owner,["parcel_id"]=Region+"/holding",["right_kind"]="title",
                ["case_id"]="title-review/whole"},
            Numbers={["right_version"]=1,["share"]=region.N("tenure_holding_units"),["from_month"]=1,
                ["through_month"]=40,["revoked_month"]=revoked}};
        options.Parameters[ControlledTitleReview.RequestPrefix+"late"]=new Record{
            Text={["actor"]=Person,["deed"]=Deed,["case_id"]="title-review/whole"},
            Numbers={["send_month"]=8,["share"]=1}};
        options.Parameters["v5/estate/"+Region]=new Record {
            Text={["source"]="synthetic_named_vital_slot",["deed"]=Deed,["principal"]=Person,["recipient"]=Heir,
                ["scope"]="title_and_collected_silver",["event"]="life_day/"+Region+"/"+death},
            Numbers={["slot"]=0,["ordinary_ordinal"]=1,["through_day"]=through}};
        // Supply the capital and the canal/coastal relays for this controlled
        // case. North China, Nanjing and Suzhou handle through traffic too.
        // The court must still obtain and receive an actual appropriation.
        foreach(string stop in new[]{"shuntian","north_china","jianghuai","nanjing","suzhou","songjiang","southeast"})
            opening.Regions[stop].Grain+=30*opening.Regions[stop].NeedPerMonth;
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,PublicWorks.Plan),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Credit)};
        if(save!=null)return World.Load(save,opening,options,rules);
        var w=new World(opening,options,rules);
        w.AdvanceTo(1);
        w.ChangeResidentCoverage(Person,"activate-existing-slot",1,0,true);
        return w;
    }

    static Record Entry(World w)=>w.ReadWorldDay().Rows[Case];
    static Record Parcel(WorldState s)=>s.Domains["land"].Rows["parcel/"+Region+"/holding"];
    static Observation Post(World w,string topic)=>w.State.SignalPools.Values.Single(n=>n.Topic==topic &&
        n.Values.S("case_id")==Case);

    static void Identity()
    {
        bool rejected=false;
        try
        {
            var opts=new WorldOptions();
            opts.Parameters["land"]=new Record{Numbers={ [LandTenure.SyntheticRegionalDeathInheritance]=1 }};
            Game.OpenNew(opts,Game.WorldBaseline);
        }
        catch(ArgumentException e) when(e.Message.Contains("regional threshold")){rejected=true;}
        Check(rejected,"A bare regional death threshold remained a V5 inheritance trigger.");
        var anonymous=Fixture(death:182);
        var revoked=Fixture(revoked:7);
        foreach(var w in new[]{anonymous,revoked})
        {
            w.AdvanceTo(210);
            Check(w.State.Accounts[Region].Deaths==1 && !w.ReadWorldDay().Rows.ContainsKey(Case) &&
                w.ReadResidentCoverage(Person).S("authority")=="residence_unresolved" &&
                !w.State.SignalPools.Values.Any(o=>o.Topic=="estate_notice") && Parcel(w.State).N("right_version")==1,
                "An unrelated death or expired title instrument named the title holder.");
        }
        Console.WriteLine("PASS estate exact ordinary slot, revoked deed and anonymous regional control");
    }

    static void Custody()
    {
        var w=Fixture();
        var opening=w.Conservation();
        long silver=opening.N("silver");
        w.AdvanceTo(179);
        var paid=w.State;
        var rent=paid.FlowPools.Values.Single(p=>p.Kind=="rent" && p.Destination==Owner);
        var report=paid.SignalPools.Values.Single(o=>o.Topic=="rent_settled" && o.Values.Refs.Contains(rent.Id));
        Check(rent.Status=="settled" && rent.Origin==Region && rent.Silver==2 &&
            paid.RentClaims[rent.Basis].Paid==2 && paid.Accounts[Owner].Silver==2 &&
            report.Status=="unpublished" && !paid.Known.Values.Any(o=>o.Id==report.Id) &&
            !paid.Credits.ContainsKey(Old) && w.Conservation().N("silver")==silver,
            "The first advance requires actual rent before publication.");
        w.AdvanceToSecond(181*Day-1);
        var before=w.State;
        Check(before.Credits.ContainsKey(Old) && before.Credits[Old].Principal==0 &&
            before.Accounts[Owner].Silver==1 && !w.ReadWorldTime().Rows.ContainsKey(Case),
            "The account must be funded only by real rent, with the loan still travelling.");
        w=Fixture(w.Save());
        w.AdvanceTo(181);
        var c=w.State;
        var vital=w.ReadWorldDay().Rows["vital/"+Region];
        Check(vital.N("ordinary_deaths")==1 && c.Accounts[Region].Deaths==1 &&
            c.Accounts[Region].People==before.Accounts[Region].People-1 && c.Credits[Old].Principal==1,
            "The fixture requires a single actual ordinary adult loss and the prior loan's handover.");
        Check(w.ReadWorldDay().Rows.TryGetValue(Case,out var row) && row.N("death_day")==181 &&
            row.N("held")==1 && row.S("state")=="frozen" && row.Refs.Contains("life_day/"+Region+"/181") &&
            w.ReadResidentCoverage(Person).S("authority")=="death_by_registered_vital_slot",
            "Missing same-day freeze after verified owner death.");
        w.AdvanceTo(210);
        var blocked=Fixture(w.Save());
        var certificate=Post(w,"estate_notice");
        blocked.WithholdStatistic(certificate.Id,"stop-at-registration");
        var loss=w.State.Batches[7].Facts["resident_coverage_outcomes"].Single(f=>f.Subject==Person);
        Check(loss.N("slot")==0 && loss.N("ordinary_ordinal")==1 && loss.Refs.Contains("life_day/"+Region+"/181") &&
            !certificate.Values.Text.Values.Contains(Person) && !certificate.Values.Refs.Contains(Deed),
            "Private identity was not bounded to the original casualty and sanitized register evidence.");
        w.AdvanceTo(212);
        Check(Entry(w).N("credit_in_transit")==1 && Entry(w).N("held")==1,"Claim credited before arrival.");
        w.AdvanceTo(213);
        Check(Entry(w).N("credit_received")==1 && Entry(w).N("held")==2 &&
            w.State.Credits[Old].Repaid==1,"An old debt was lost, netted early or repaid twice.");
        w.AdvanceTo(270);
        blocked.AdvanceTo(270);
        var b=blocked.State;
        Check(!b.Domains["land"].Rows.ContainsKey("case/"+Case) && Entry(blocked).N("held")==4 &&
            b.Credits.Count==1 && b.Credits[Old].Repaid==1 && blocked.Conservation().N("silver")==silver,
            "A withheld notice transferred title or disabled custody of an earlier claim.");
        var petition=Post(w,"inheritance_petition");
        Check(w.State.Credits.Count==1 && Entry(w).N("held")==4 && petition.Values.Refs.Contains(certificate.Id) &&
            !w.State.SignalPools.Values.Any(o=>o.Source=="person:"+Person) &&
            w.Conservation().N("silver")==silver,"Frozen estate spent, filed personally, or missed old rent.");
        Console.WriteLine("PASS one death, original principal and rent, frozen second advance and withheld registration");

        // While the justice request travels to the capital, the docket
        // alone cannot convey the parcel or release collected rent.
        w.AdvanceTo(540);
        var waiting=w.State;
        Check(waiting.Domains["public"].Rows["case/"+Case].S("stage")=="filed" &&
            !waiting.SignalPools.Values.Any(o=>o.Topic=="inheritance_warrant" && o.Values.S("case_id")==Case) &&
            Parcel(waiting).S("title_owner")==Owner && Entry(w).N("held")==8 &&
            waiting.Accounts[Heir].Silver==0,"Pending funding conferred title or released rent.");
        w.AdvanceTo(OrderDay);
        var grant=w.State.FlowPools.Values.FirstOrDefault(f=>f.Kind=="investment" && f.Purpose=="civil_justice" &&
            f.Origin=="treasury:ming" && f.Destination==Region && f.Status=="settled");
        Check(grant!=null && grant.Route.Count>1 && grant.StartMonth<grant.SettledMonth && grant.Silver==3,
            "No settled interregional appropriation for the three hearings.");
        Console.WriteLine($"PASS court funding {grant.Silver} from M{grant.StartMonth} to M{grant.SettledMonth} via {string.Join(", ",grant.Route)}");
        var order=Post(w,"inheritance_warrant");
        var paused=Fixture(w.Save());
        paused.WithholdStatistic(order.Id,"stop-warrant");
        var verdict=w.State.Domains["public"].Rows["case/"+Case];
        Check(verdict.S("stage")=="authorized" && verdict.N("filed_month")<verdict.N("accepted_month") &&
            verdict.N("accepted_month")<verdict.N("decided_month") && verdict.N("decided_month")<order.SourceMonth &&
            order.Values.Refs.Contains(petition.Id) && w.State.Batches[order.SourceMonth].OfficeHoursUsed[Region]>0 &&
            Entry(w).N("held")==Collected && w.State.Accounts[Heir].Silver==0,
            "An unserved order or unfunded hearing was treated as execution.");
        paused.AdvanceTo(ReceiptDay);
        Check(Parcel(paused.State).S("title_owner")==Owner && Entry(paused).N("held")==Collected &&
            paused.State.Accounts[Heir].Silver==0 && !paused.State.SignalPools.Values.Any(n=>
                n.Topic=="inheritance_execution_receipt" && n.Values.S("case_id")==Case),
            "A withheld warrant took effect in the daily or monthly registrar.");
        w.AdvanceToSecond(TitleDay*Day-1);
        Check(Post(w,"inheritance_warrant").Values.N("post_readable_day")==TitleDay &&
            Parcel(w.State).S("title_owner")==Owner,"Registry applied an uncompleted service interval.");
        w=Fixture(w.Save());
        w.AdvanceTo(TitleDay);
        Check(Parcel(w.State).S("title_owner")==Heir && Parcel(w.State).N("right_version")==2 &&
            Entry(w).N("title_day")==TitleDay && Entry(w).N("held")==Collected && w.State.Accounts[Heir].Silver==0,
            "Title and old cash were conflated or the registrar replayed its warrant.");
        Console.WriteLine("PASS funded hearing, withheld warrant, daily title transfer and separate balances");

        w.AdvanceTo(ReceiptDay);
        // The previous harvest belongs to the owner who held title in
        // M23. Its rent arrives on the scheduling day, after the opening cut.
        var harvest=w.State.RentClaims.Values.Single(r=>r.Region==Region && r.DueMonth==ReceiptDay/30 && r.Payee==Owner);
        Check(harvest.Assessed==LateRent && harvest.Paid==0,"Prior harvest reassigned or paid before shipment.");
        var noReturn=Fixture(w.Save());
        noReturn.WithholdStatistic(Post(w,"inheritance_execution_receipt").Id,"stop-return");
        noReturn.AdvanceTo(Delivery+1);
        Check(Entry(noReturn).N("held")==Collected+LateRent && Entry(noReturn).N("released")==0 && noReturn.State.Accounts[Heir].Silver==0 &&
            Parcel(noReturn.State).S("title_owner")==Heir,"An undelivered execution receipt released cash.");
        w.AdvanceToSecond(Delivery*Day-1);
        Check(w.ReadWorldTime().Rows[Case].N("remaining")==1 && Entry(w).N("scheduled")==Collected &&
            w.State.Accounts[Owner].Silver==Collected+LateRent && w.State.Accounts[Heir].Silver==0,
            "A handover did not occupy its full local interval.");
        var resume=Fixture(w.Save());
        var done=resume.CommitDayPhase(Delivery,"P2",resume.DayPhaseToken());
        resume.CommitDayPhase(Delivery,"P2",done.BaseToken);
        w.AdvanceTo(Delivery);
        Check(w.StateHash()==resume.StateHash() && Entry(w).N("released_today")==Collected &&
            w.State.Accounts[Owner].Silver==LateRent && w.State.Accounts[Heir].Silver==Collected &&
            w.Conservation().N("silver")==silver,"Interrupted or retried estate handed over money twice.");
        Check(Entry(w).N("scheduled")==LateRent && Entry(w).N("held")==LateRent &&
            Entry(w).N("released")==Collected,"Newly collected rent skipped its own handover interval.");
        w.AdvanceTo(Delivery+1);
        Check(Entry(w).N("released_today")==LateRent && w.State.Accounts[Owner].Silver==0 &&
            w.State.Accounts[Heir].Silver==Collected+LateRent,"Prior harvest was lost or handed over twice.");
        w.AdvanceTo(ReceiptDay+180);
        var s=w.State;
        var end=w.Conservation();
        var repayment=s.FlowPools.Values.Single(f=>f.Kind=="repayment" && f.Basis==Old);
        Check(repayment.Silver==1 && TransferContact.Read(s,repayment.Id)?.ReceivedByAccount(Owner)==true,
            "The original lender lacks a settled repayment receipt.");
        Check(end.N("grain")+end.N("consumed")-end.N("produced")==
            opening.N("grain")+opening.N("consumed")-opening.N("produced"),"Unbalanced grain after succession.");
        Check(s.Domains["public"].Rows["case/"+Case].S("stage")=="executed" &&
            s.RentClaims.Values.Any(r=>r.Region==Region && r.Payee==Heir && r.Paid>0) &&
            s.RentClaims.Values.Where(r=>r.Region==Region && r.DueMonth<=ReceiptDay/30).All(r=>r.Payee==Owner) &&
            s.Credits[Old].Lender==Owner && s.Credits[Old].Repaid==1 && Entry(w).N("released")==Collected+LateRent &&
            s.Accounts[Owner].Silver==0 && w.Conservation().N("silver")==silver,
            "An old claim was rewritten, the return went missing or new rent went to a dead holder.");
        Console.WriteLine("PASS acknowledged succession, local handover, P2 retry and new rent under new title");
    }

    static void Expiry()
    {
        var w=Fixture(through:Delivery-1);
        long silver=w.Conservation().N("silver");
        w.AdvanceTo(Delivery-1);
        Check(Entry(w).N("scheduled")==Collected && Entry(w).N("held")==Collected+LateRent,"No genuine scheduled handover before expiry.");
        w.AdvanceTo(Delivery+1);
        Check(Entry(w).S("state")=="restricted" && Entry(w).N("held")==Collected+LateRent && Entry(w).N("released")==0 &&
            Entry(w).N("scheduled")==0 && Parcel(w.State).S("title_owner")==Heir &&
            w.State.Accounts[Heir].Silver==0 && w.State.Credits[Old].Repaid==1 &&
            w.Conservation().N("silver")==silver,"Expired authority released money or erased title and prior debt.");
        Console.WriteLine("PASS cash authority lapses during custody without cancelling the existing title or debt");
    }

    static void Main(string[] args)
    {
        if(args.Length==0 || args.Contains("custody"))Custody();
        if(args.Length==0 || args.Contains("identity"))Identity();
        if(args.Length==0 || args.Contains("expiry"))Expiry();
    }
}
