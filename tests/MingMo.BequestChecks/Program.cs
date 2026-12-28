using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class BequestChecks
{
    const string Region="lingnan", Owner="private:lingnan:land_title", Heir="private:lingnan:land_heir",
        Last="private:lingnan:land_successor";
    static readonly string Old="credit/"+IssueMonth+"/"+Owner+"/"+Region;
    const long Day=World.SecondsPerDay;
    // At 5 bp the first 106 residents accumulate a loss on day 567.
    // The 105 survivors carry the remainder into the next daily interval.
    const int FirstLoss=567, SecondLoss=1138;
    const int IssueMonth=14, DueDay=(IssueMonth+24)*30;
    static string LifeEvent(string rid,int slot)=>"life_day/"+rid+"/"+(slot==0?FirstLoss:SecondLoss);
    static void Check(bool ok,string why)
    {
        if(!ok)throw new InvalidOperationException(why);
    }

    // Request actual rent-backed credit before either loss. Maturity falls
    // after both deaths, while the second title case is still in custody.
    static DomainPlan Credit(MonthInput i)
    {
        Check(!i.Options.Parameters.Keys.Any(k=>k.StartsWith("v5/bequest/") || k.StartsWith("v5/estate/") ||
            k.StartsWith(World.SyntheticResidentCoveragePrefix) || k.StartsWith(ControlledTitleReview.DeedPrefix)),
            "Private registration reached a market planner.");
        var plan=new DomainPlan{State=i.State};
        if(i.Month==IssueMonth-2)
            plan.Signals.Add(new Signal{Sender="region:"+Region,Recipient="region:"+Region,Topic="credit_request",
                Values={Text={["lender"]=Owner,["borrower"]=Region,["purpose"]="working_capital"},
                    Numbers={["term_months"]=24,["limit"]=1}}});
        if(i.Month==IssueMonth)
        {
            var request=i.Known.Values.Single(o=>o.Topic=="credit_request");
            plan.State.Rows.Add("credit/offer/"+Old,new Record {
                Text={["lender"]=Owner,["borrower"]=Region,["purpose"]="working_capital"},
                Numbers={["issue_month"]=IssueMonth,["term_months"]=24,["limit"]=1},Refs={request.Id}});
            var rent=i.Observations("region:"+Region,"rent_settled").First(o=>
                o.Values.S("payee")==Owner && o.Values.N("paid")>0 && o.Values.Refs.Count>0);
            plan.Facts.Add(new Fact{Topic="private_finance_authorized",Subject=Region,Basis=request.Id,
                Text={["lender"]=Owner,["claim"]=Old,["purpose"]="working_capital"},
                Numbers={["limit"]=1},Refs={rent.Id}});
            plan.Flows.Add(new FlowProposal{Kind="loan",Origin=Owner,Destination=Region,
                Purpose="working_capital",Basis=Old,Silver=1});
        }
        return plan;
    }

    static DomainPlan WithoutApproval(MonthInput i)
    {
        var plan=Credit(i);
        plan.Facts.RemoveAll(f=>f.Topic=="private_finance_authorized");
        return plan;
    }

    static string Person(string rid,int slot)=>rid+"-resident-"+slot;
    static string Holder(string rid,int slot)=>"private:"+rid+":"+
        (slot==0?"land_title":slot==1?"land_heir":"land_successor");
    static string Case(string rid,int slot)=>"estate/"+Holder(rid,slot);
    static readonly (string Region,int Claims)[] Cases=
        {(Region,1),("sichuan",0),("shanxi",2),("southeast",1)};

    static World Fixture(string save=null,bool repeated=false,bool approve=true)
    {
        var opts=new WorldOptions{HistoryEnabled=false,Seed=50};
        opts.Parameters["qualification_transport"]=new Record{Numbers={["enabled"]=0}};
        opts.Parameters["economy"]=new Record{Numbers={["grain_mandates_enabled"]=0}};
        var options=Game.PrepareNewOptions(opts,Game.WorldBaseline);
        var opening=Geography.Create(options);
        opening.NaturePolicy.Numbers["birth_rate_bp"]=0;
        opening.NaturePolicy.Numbers["base_death_rate_bp"]=5;
        opening.NaturePolicy.Numbers["hunger_death_rate_bp"]=0;
        foreach(var (rid,count) in Cases)
        {
            var r=opening.Regions[rid];
            // With the atlas round trip to the capital, the first case needs
            // time for funding and three hearings before the next loss.
            r.People=106;
            r.NeedPerMonth=6;
            r.Numbers["initial_qualified_bp"]=2000;
            r.Numbers["interim_operating_bp"]=0;
            string last=Holder(rid,2);
            opening.PrivateHolders.Add(last,new PrivateHolder{Id=last,Region=rid,Role="land_successor"});
            for(int n=0;n<(rid==Region?3:1+count);n++)
            {
                string person=Person(rid,n),presence="presence-"+person;
                options.Parameters[World.SyntheticResidentCoveragePrefix+person]=new Record{
                    Text={["source"]="synthetic_opening",["region"]=rid,["household"]="house-"+rid,
                        ["presence"]=presence,["contact"]="local-registration",
                        ["obligation"]=n==0?"registered-title":Case(rid,n==1 || rid!=Region?0:1)},Numbers={["slot"]=n}};
                if(n>=2 || n==1 && rid!=Region)continue;
                string deed=ControlledTitleReview.DeedPrefix+person;
                options.Parameters[deed]=new Record{
                    Text={["source"]=ControlledTitleReview.Instrument,["principal"]=person,["presence"]=presence,
                        ["region"]=rid,["holder"]=Holder(rid,n),["parcel_id"]=rid+"/holding",["right_kind"]="title",
                        ["case_id"]="title-review/"+person},
                    Numbers={["right_version"]=n+1,["share"]=r.N("tenure_holding_units"),["from_month"]=1,
                        ["through_month"]=50,["revoked_month"]=0}};
                var b=new Record {
                    Text={["source"]="synthetic_named_vital_slot",["deed"]=deed,["principal"]=person,
                        ["scope"]="title_and_collected_silver",["event"]=LifeEvent(rid,n)},
                    Numbers={["slot"]=n,["ordinary_ordinal"]=1,["through_day"]=1490}};
                if(n==0)b.Text.Add("recipient",Holder(rid,1));
                else for(int k=0;k<count;k++)b.Refs.Add(Person(rid,2+k));
                if(repeated && n==1 && rid==Region)b.Refs.Add(b.Refs[0]);
                options.Parameters[(n==0?"v5/estate/":"v5/bequest/")+rid]=b;
            }
            if(rid!=Region)
            {
                var claims=new Record{Text={["source"]="synthetic_household_claims"}};
                for(int n=1;n<=count;n++)claims.Refs.Add(Person(rid,n));
                options.Parameters["v5/bequest/"+rid]=claims;
            }
        }
        // Supply the capital and the canal/coastal relays for this controlled
        // case. North China, Nanjing and Suzhou handle through traffic too.
        // The court must still obtain and receive an actual appropriation.
        foreach(string stop in new[]{"shuntian","north_china","jianghuai","nanjing","suzhou","songjiang","southeast"})
            opening.Regions[stop].Grain+=49*opening.Regions[stop].NeedPerMonth;
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,PublicWorks.Plan),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,approve?Credit:WithoutApproval)};
        if(save!=null)return World.Load(save,opening,options,rules);
        var w=new World(opening,options,rules);
        w.AdvanceTo(1);
        foreach(var (rid,count) in Cases)
            for(int n=0;n<(rid==Region?3:1+count);n++)
                if(rid!="southeast" || n!=1)
                    w.ChangeResidentCoverage(Person(rid,n),"activate-"+Person(rid,n),1,n,true);
        return w;
    }

    static Record Parcel(WorldState state,string region=Region) =>
        state.Domains["land"].Rows["parcel/"+region+"/holding"];

    static Record Estate(World w,int n) => w.ReadWorldDay().Rows[Case(Region,n)];

    static void Unresolved(WorldState s)
    {
        foreach(var (rid,count) in Cases.Skip(1))
        {
            var row=s.Domains[World.DayFrame].Rows[Case(rid,0)];
            Check(row.S("state")==(count==0?"no_registered_claim":count>1?"competing_claims":"recipient_unverified") &&
                row.N("claims")==count && row.N("held")>0 && row.N("held")==s.Accounts[Holder(rid,0)].Silver &&
                row.N("released")==0 && s.Accounts[Holder(rid,1)].Silver==0 &&
                Parcel(s,rid).N("right_version")==1 && !s.Domains["land"].Rows.ContainsKey("case/"+Case(rid,0)) &&
                !s.SignalPools.Values.Any(o=>o.Values.S("case_id")==Case(rid,0)),
                "Missing, contested or unverified claim conferred title or entered the docket in "+rid);
        }
    }

    static void Main()
    {
        bool rejected=false;
        try { Fixture(repeated:true); }
        catch(ArgumentException e) when(e.Message.Contains("Ambiguous household")) { rejected=true; }
        Check(rejected,"One person was registered twice.");

        var w=Fixture();
        var opening=w.Conservation();
        var denied=Fixture(approve:false);
        denied.AdvanceTo(30*IssueMonth);
        w.AdvanceTo(30*IssueMonth);
        var refused=denied.State;
        var advanced=w.State;
        var request=refused.SignalPools.Values.Single(o=>o.Topic=="credit_request");
        var approval=advanced.Batches[IssueMonth].Facts["economy"].Single(f=>f.Topic=="private_finance_authorized");
        var use=advanced.Batches[IssueMonth].Facts["settlement"].Single(f=>f.Topic=="commitment_used" && f.Subject==Owner);
        Check(request.Status=="received" && refused.Domains["economy"].Rows["credit/offer/"+Old].Refs.Single()==request.Id &&
            !refused.Credits.ContainsKey(Old) && !refused.FlowPools.Values.Any(p=>p.Basis==Old) &&
            refused.Accounts[Owner].Silver==advanced.Accounts[Owner].Silver+1 &&
            denied.Conservation().N("silver")==opening.N("silver"),"Unapproved private advance spent collected rent.");
        Check(advanced.SignalPools[approval.Refs.Single()].Values.S("payee")==Owner &&
            approval.Basis==advanced.Credits[Old].Request && use.S("authority/source")==approval.Basis &&
            use.S("authority/actor")==Owner && use.S("authority/other")==Region &&
            use.N("authority/amount")==1,"The rent holder did not authorize this particular advance.");
        Console.WriteLine("PASS received loan request alone advanced 0, rent holder approved 1");

        w.AdvanceTo(FirstLoss);
        Check(w.ReadWorldDay().Rows["vital/"+Region].N("ordinary_deaths")==1 &&
            Estate(w,0).N("death_day")==FirstLoss && w.ReadResidentCoverage(Person(Region,0)).S("authority")=="death_by_registered_vital_slot" &&
            w.ReadResidentCoverage(Person(Region,1)).N("detailed")==2 &&
            w.ReadResidentCoverage(Person(Region,2)).S("authority")=="resident_detail",
            "A single identified loss also retired a distinct living resident.");
        Unresolved(w.State);
        Console.WriteLine("PASS distinct registered residents, empty, competing and unverified claimant controls");

        w.AdvanceToSecond(SecondLoss*Day-1);
        var grant=w.State.FlowPools.Values.FirstOrDefault(f=>f.Kind=="investment" && f.Purpose=="civil_justice" &&
            f.Origin=="treasury:ming" && f.Destination==Region && f.Status=="settled");
        Check(grant!=null && grant.Route.Count>1 && grant.StartMonth<grant.SettledMonth && grant.Silver==3,
            "No settled interregional appropriation for the three hearings.");
        Console.WriteLine($"PASS court funding {grant.Silver} from M{grant.StartMonth} to M{grant.SettledMonth} via {string.Join(", ",grant.Route)}");
        long received=Estate(w,0).N("released");
        Check(received>0 && Estate(w,0).N("title_day")>FirstLoss &&
            Estate(w,0).N("last_released_day")>Estate(w,0).N("title_day") &&
            !w.ReadWorldTime().Rows.ContainsKey(Case(Region,1)) && Estate(w,0).N("loan_due")==1,
            "First title, separate handover or live prior loan missing.");
        w.AdvanceTo(SecondLoss);
        var second=Estate(w,1);
        Check(second.N("death_day")==SecondLoss && second.N("opening_silver")>=received &&
            second.S("predecessor_case")==Case(Region,0) && second.S("state")=="frozen" &&
            Estate(w,0).S("state")=="recipient_deceased" && Estate(w,0).N("loan_due")==1 &&
            w.ReadResidentCoverage(Person(Region,1)).S("authority")=="death_by_registered_vital_slot" &&
            w.ReadResidentCoverage(Person(Region,2)).N("detailed")==1,
            "Successive registrations overlapped, changed the loan or missed custody.");
        w.AdvanceTo(DueDay+2);
        Check(Estate(w,0).N("credit_in_transit")==1 && Estate(w,0).N("credit_received")==0,
            "Credit paid before physical arrival.");
        w.AdvanceTo(DueDay+3);
        var s=w.State;
        Check(s.Credits[Old].Repaid==1 && s.Credits[Old].Lender==Owner && Estate(w,0).N("credit_received")==1 &&
            Estate(w,0).N("released")==received && Estate(w,0).N("held")>=1 &&
            s.Accounts[Region].Deaths==2 && s.Accounts[Region].People==104,
            "Late repayment lost or paid directly to the deceased successor.");
        foreach(var (month,n) in new[]{((FirstLoss+29)/30,0),((SecondLoss+29)/30,1)})
        {
            var loss=s.Batches[month].Facts["resident_coverage_outcomes"].Single(f=>f.S("region")==Region);
            Check(loss.Subject==Person(Region,n) && loss.N("slot",-1)==n &&
                loss.Refs.Contains(LifeEvent(Region,n)),
                "Vital evidence was attached to the wrong generation.");
        }
        Console.WriteLine($"PASS two physical losses, first cash {received}, original loan repaid once into sealed custody");

        const int orderDay=45*30;
        string id=Case(Region,1);
        w.AdvanceTo(orderDay);
        var issued=w.State;
        var order=issued.SignalPools.Values.Single(o=>o.Topic=="inheritance_warrant" && o.Values.S("case_id")==id);
        var ruling=issued.Domains["public"].Rows["case/"+id];
        Check(order.Status=="pending" && ruling.S("stage")=="authorized" && order.Values.Refs.Contains(ruling.S("petition_id")) &&
            ruling.N("filed_month")<ruling.N("accepted_month") && ruling.N("accepted_month")<ruling.N("decided_month") &&
            ruling.N("decided_month")<order.SourceMonth && issued.Batches[order.SourceMonth].OfficeHoursUsed[Region]>0 &&
            Parcel(issued).S("title_owner")==Heir && Parcel(issued).N("right_version")==2,
            "Second order skipped service, staff or separate hearings.");
        var blocked=Fixture(w.Save());
        blocked.WithholdStatistic(order.Id,"withhold-second-order");
        blocked.AdvanceTo(orderDay+3);
        Check(Parcel(blocked.State).S("title_owner")==Heir && Estate(blocked,1).N("released")==0 &&
            blocked.Conservation().N("silver")==opening.N("silver"),"Withheld warrant transferred title or money.");
        w.AdvanceToSecond((orderDay+2)*Day-1);
        Check(Estate(w,1).N("title_day")==0,"Second warrant executed before service completed.");
        w.AdvanceTo(orderDay+2);
        Check(Estate(w,1).N("title_day")==orderDay+2 && Estate(w,1).N("released")==0 &&
            Parcel(w.State).S("title_owner")==Last,"Second title and money moved together.");
        Console.WriteLine("PASS second court, held warrant and daily title service");

        const int delivery=orderDay+33;
        w.AdvanceToSecond(delivery*Day-1);
        long due=Estate(w,1).N("scheduled"), heldBefore=w.State.Accounts[Last].Silver;
        Check(due>=received && w.ReadWorldTime().Rows[id].N("remaining")==1,
            "No complete interval between acknowledgement and cash release.");
        var resume=Fixture(w.Save());
        var done=resume.CommitDayPhase(delivery,"P2",resume.DayPhaseToken());
        resume.CommitDayPhase(delivery,"P2",done.BaseToken);
        w.AdvanceTo(delivery);
        Check(w.StateHash()==resume.StateHash() && Estate(w,1).N("released_today")==due &&
            w.State.Accounts[Last].Silver==heldBefore+due,"Checkpoint or retry duplicated the second handover.");
        Console.WriteLine($"PASS second handover {due} on day {delivery}, last-second restore and P2 retry");

        w.AdvanceTo(orderDay+110);
        var end=w.State;
        var all=w.Conservation();
        var repayment=end.FlowPools.Values.Single(f=>f.Kind=="repayment" && f.Basis==Old);
        Check(repayment.Silver==1 && TransferContact.Read(end,repayment.Id)?.ReceivedByAccount(Owner)==true,
            "The original lender lacks a settled repayment receipt.");
        var history=end.Batches.Values.Select(b=>b.Land[Region]).ToList();
        long area=Parcel(end).N("land_units");
        Check(history.Any(r=>r.N("case_operating_units")==0) && history.Last().N("case_operating_units")==area &&
            history.All(r=>r.N("case_land_units")==area && r.N("case_operating_units")+r.N("unaffected_land_units")==r.N("operating_units")) &&
            Parcel(end).N("right_version")==3 && Parcel(end).S("title_owner")==Last &&
            end.Domains["land"].Rows["case/"+Case(Region,0)].S("status")=="applied" &&
            end.Domains["land"].Rows["case/"+id].S("status")=="applied" &&
            end.Credits[Old].Repaid==1 && end.Credits[Old].Lender==Owner &&
            end.Accounts[Owner].Silver>=1 && end.RentClaims.Values.Any(r=>r.Payee==Heir && r.Paid>0) &&
            all.N("grain")+all.N("consumed")-all.N("produced")==opening.N("grain")+opening.N("consumed")-opening.N("produced") &&
            all.N("people")+all.N("deaths")==opening.N("people") && all.N("silver")==opening.N("silver"),
            "Operating recovery, title or global custody failed.");
        Unresolved(end);
        Console.WriteLine($"PASS restoration of {area} operating units, preserved original claim and world totals");
    }
}
