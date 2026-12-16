using MingMo.Core;

internal static class EmploymentInstitutionsChecks
{
    const string R = "lingnan";

    static void Require(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    static MonthInput Open(int month)
    {
        var i = new MonthInput { Year = 1640, Month = month, Options = new WorldOptions { StartYear = 1640 } };
        i.Options.Parameters["world_baseline"] = new Record { Text = { ["version"] = Game.EmploymentBaseline } };
        i.Opening = Geography.Create(i.Options);
        foreach (var r in i.Opening.Regions.Values)
        {
            i.Accounts[r.Id] = new Account { Id = r.Id, Location = r.Id, People = r.People, AbleWorkers = 50, QualifiedServiceWorkers = 3 };
            i.Jurisdictions[r.Id] = new Jurisdiction { Region = r.Id, Controller = r.Controller, Collector = r.Controller, LegalPolity = r.LegalPolity };
        }
        foreach (var p in i.Opening.Polities.Keys) i.Accounts["treasury:" + p] = new Account();
        foreach (var h in i.Opening.PrivateHolders.Values) i.Accounts[h.Id] = new Account { Id=h.Id, Location=h.Region };
        return i;
    }

    static Record Notice(MonthInput i, string id, string topic, string source, int month)
    {
        var o = new Observation { Id = id, BatchId = "batch/" + id, Topic = topic, Source = source, Recipient = "region:" + R,
            Status = "received", SourceMonth = month, ReceivedMonth = month + 1 };
        i.Known[id] = o;
        o.Values.Text["region"] = R;
        o.Values.Numbers["as_of"] = month;
        return o.Values;
    }

    static void Quote()
    {
        var i = Open(3);
        var seller = "southeast";
        i.Opening.Metadata.Text.Remove("market_registration_model");
        i.Opening.Regions[R].MarketContacts.Add(seller);
        foreach (var (from,to) in new[] { (seller,R), (R,seller) })
        {
            var edge = new RouteSpec { Origin=from, Destination=to, Id=from+to, TravelDays=1, Capacity=10 };
            edge.Text["route_transport_class"]="sea";
            i.Opening.Routes[edge.Id]=edge;
            i.RouteRoom[edge.Id]=10;
        }
        var h = new PrivateHolder { Id="private:"+R+":port_merchants", Region=R, Role="port_merchants", OpeningSilver=10 };
        i.Opening.PrivateHolders[h.Id]=h;
        i.Accounts[h.Id]=new Account { Id=h.Id, Location=R, Silver=10 };
        i.Accounts[R].Need=1;
        i.Accounts[R].Silver=10;
        i.Accounts[seller].Grain=2;
        var q = Notice(i,"quote","regional_offer","region:"+seller,1);
        q.Text["region"]=seller;
        q.Numbers["grain"]=q.Numbers["unit_price"]=q.Numbers["food_need"]=q.Numbers["buying_budget"]=1;
        FlowProposal[] Bids() => Economy.Plan(i).Flows.Where(f=>f.Kind=="trade" && f.Origin==seller).ToArray();
        i.Options.Parameters.Remove("world_baseline");
        var old=Bids();
        Require(old.Length==2 && old.All(f=>f.Grain==1), "F1 fixture must reach two competing bids");
        i.Options.Parameters["world_baseline"]=new Record { Text={ ["version"]=Game.EmploymentBaseline } };
        var bids=Bids();
        Require(bids.Sum(f=>f.Grain)==1 && bids.Single().Authorization=="quote","F1 shared quote exceeded");
    }

    static void Road()
    {
        var i = Open(2);
        i.State=PublicWorks.Initial(i.Opening);
        i.State.Row(R).Numbers["works"]=1;
        var p=i.Jurisdictions[R].Controller;
        var v=Notice(i,"investment","investment_settled","treasury:"+p,1);
        v.Text["purpose"]="route_upkeep";
        v.Text["polity"]=p;
        v.Numbers["amount"]=2;
        var request=PublicWorks.Plan(i);
        Require(request.State.Row(R).N("public_labor")==2 && request.State.Row(R).N("works")==1,"F1 unworked road credited");
        i.State=request.State;
        i.Month++;
        i.State=PublicWorks.Plan(i).State;
        i.Month++;
        var empty=PublicWorks.Plan(i);
        Require(empty.State.Row(R).N("works")==1 && empty.CapacityBonus.Values.Sum()==1,
            "F1 missing crew should leave only existing works");
        i.PreviousFacts["environment"]=new List<Fact> { new Fact { Subject=R, Topic="region_social_settled",
            Numbers={ ["month"]=3, ["public_labor_used"]=1 } } };
        var done=PublicWorks.Plan(i);
        Require(done.State.Row(R).N("works")==2 && done.CapacityBonus.Values.Sum()==2,"F1 actual crew mismatch");
    }

    static void Credit()
    {
        foreach (string lender in new[]{"southeast","private:"+R+":land_title"})
        {
            var i=Open(5);
            var place=i.Accounts[lender].Location;
            var loan=Notice(i,"loan","loan_settled","region:"+R,1);
            loan.Text["claim"]="debt";
            loan.Text["creditor"]=lender;
            loan.Text["debtor"]=R;
            loan.Numbers["principal"]=5;
            loan.Numbers["due_month"]=3;
            loan.Refs.Add("paid");
            i.Known["loan"].Recipient="region:"+place;
            var petition=Economy.Plan(i).Signals.SingleOrDefault(s=>s.Topic=="credit_dispute");
            Require(petition!=null && petition.Sender=="region:"+place && petition.Values.S("creditor")==lender,"F2 creditor cannot file "+lender);
            i.Month=7;
            i.State=PublicWorks.Initial(i.Opening);
            Notice(i,"petition",petition.Topic,petition.Sender,5);
            i.Known["petition"].Values=petition.Values;
            Require(PublicWorks.Plan(i).State.Row("case/debt").S("stage")=="filed","F2 creditor petition rejected");
        }
    }

    static void Referral()
    {
        var i=Open(8);
        i.State=PublicWorks.Initial(i.Opening);
        i.State.Row(R).Numbers["justice_credits"]=3;
        var c=i.State.Row("case/debt");
        c.Text["region"]=R;
        c.Text["kind"]="debt";
        c.Text["claimant"]="southeast";
        c.Text["respondent"]=R;
        c.Text["stage"]="partially_executed";
        c.Text["authorized_controller"]=c.Text["decided_controller"]="steppe";
        c.Text["petition_id"]="petition";
        c.Text["loan_observation"]="loan";
        c.Numbers["decided_month"]=3;
        c.Numbers["authorized_month"]=4;
        c.Numbers["awarded"]=c.Numbers["claimed"]=c.Numbers["confirmed_principal"]=5;
        c.Numbers["executed"]=c.Numbers["known_repaid"]=2;
        i.Jurisdictions[R].ControllerSince=7;
        var review=PublicWorks.Plan(i);
        for(int m=9;m<=10 && !review.Signals.Any(s=>s.Topic=="justice_award");++m)
        {
            i.State=review.State;
            i.Month=m;
            review=PublicWorks.Plan(i);
        }
        var award=review.Signals.SingleOrDefault(s=>s.Topic=="justice_award");
        Require(award!=null && award.Values.N("limit")==3 && award.Values.S("jurisdiction")==i.Jurisdictions[R].Controller,
            "F2 partial judgment stranded or reissued at face value");
        i.State=review.State;
        int issued=i.Month;
        Notice(i,"new","justice_award","region:"+R,issued);
        i.Known["new"].Values=award.Values;
        var receipt=Notice(i,"receipt","court_collection_settled","region:southeast",issued+2);
        receipt.Text["claim"]="debt";
        receipt.Text["authorization"]="new";
        receipt.Text["creditor"]="southeast";
        receipt.Text["debtor"]=R;
        receipt.Numbers["amount"]=receipt.Numbers["cumulative_collected"]=3;
        receipt.Numbers["principal"]=receipt.Numbers["cumulative_repaid"]=5;
        receipt.Refs.Add("flow");
        i.Month=issued+4;
        var paid=PublicWorks.Plan(i).State.Row("case/debt");
        Require(paid.N("executed")==5 && paid.S("stage")=="executed","F2 lost prior execution across warrants");
    }

    static void Land()
    {
        var i=Open(1);
        i.State=LandTenure.Initial(i.Opening);
        var controls=i.Options.Parameters["land"]=new Record();
        controls.Numbers[LandTenure.SyntheticRegionalDeathInheritance]=1;
        controls.Numbers["inheritance_confirm_enabled"]=0;
        i.Accounts[R].Deaths=i.Opening.Regions[R].N("succession_death_threshold");
        var plan=LandTenure.Plan(i);
        var petition=plan.Signals.Single(s=>s.Topic=="inheritance_petition" && s.Sender=="region:"+R);
        Notice(i,"petition",petition.Topic,petition.Sender,1);
        i.Known["petition"].Values=petition.Values;
        var order=Notice(i,"warrant","inheritance_warrant","region:"+R,4);
        foreach(var t in petition.Values.Text)order.Text[t.Key]=t.Value;
        order.Text["jurisdiction"]=i.Jurisdictions[R].Controller;
        order.Numbers["area"]=order.Numbers["limit"]=petition.Values.N("area");
        order.Numbers["expected_version"]=petition.Values.N("expected_version");
        order.Numbers["decided_month"]=3;
        order.Refs.Add("petition");
        for(i.Month=2;i.Month<=7;++i.Month)
        {
            i.State=plan.State;
            if(i.Month==7)controls.Numbers["inheritance_confirm_enabled"]=1;
            plan=LandTenure.Plan(i);
            var parcel=plan.State.Row("parcel/"+R+"/holding");
            Require(parcel.S("title_owner")==petition.Values.S(i.Month==7?"to":"from"),"F2 title blocked after rights restored");
        }
    }

    static void Term()
    {
        var i=Open(7);
        i.Opening.Metadata.Text["strategic_scope"]="macro-regions/1";
        i.Opening.Regions[R].Claimants.Add("steppe");
        i.State=Polities.Initial(i.Opening);
        i.State.Row("district/"+R).Numbers["assumed_month"]=5;
        var grant=Notice(i,"grant","muster_ready","polity:steppe",3);
        grant.Refs.Add("service");
        grant.Text["posture"]="press_claim";
        var labor=Notice(i,"work","service_performed","region:"+R,4);
        foreach(var v in new[]{grant,labor})
        {
            v.Text["polity"]="steppe";
            v.Text["service_id"]="service";
            v.Text["target"]=R;
            v.Numbers["units"]=4;
            v.Numbers["cost"]=4;
        }
        var second=Notice(i,"grant2","muster_ready","polity:steppe",4);
        foreach(var field in grant.Text)second.Text[field.Key]=field.Value;
        second.Text["service_id"]="second";
        second.Refs.Add("second");
        second.Numbers["units"]=second.Numbers["cost"]=4;
        var stale=Polities.Plan(i);
        var returns=stale.Facts.Where(f=>f.Topic=="mandate_returned" && f.N("term_start")==5);
        Require(stale.Jurisdictions[R].Controller!="steppe" && returns.Select(f=>f.Basis).OrderBy(id=>id,StringComparer.Ordinal)
            .SequenceEqual(new[]{"grant","grant2"}),"F3 stale mandates changed controller or lacked a return");
        i.State.Row("district/"+R).Numbers["assumed_month"]=3;
        Require(Polities.Plan(i).Jurisdictions[R].Controller=="steppe","F3 current mandate rejected");
        i.State=stale.State;
        i.Month++;
        Require(!Polities.Plan(i).Facts.Any(f=>f.Topic=="mandate_returned"),"F3 two expired mandates returned twice");
    }

    static void Corridor()
    {
        var o=new Opening {StartYear=1640};
        o.Polities["p"]=new PolitySpec {Id="p",Seat="a",TreasurySilver=4};
        foreach(var id in new[]{"a","b"})
        {
            o.Regions[id]=new RegionSpec {Id=id,Polity="p",Controller="p",LegalPolity="p",People=40,Grain=2,Silver=10};
            string to=id=="a"?"b":"a";
            o.Routes[id+to]=new RouteSpec {Id=id+to,Origin=id,Destination=to,Corridor="river",TravelDays=10,Capacity=12};
        }
        const string merchant="private:b:port_merchants";
        o.PrivateHolders[merchant]=new PrivateHolder {Id=merchant,Region="b",Role="port_merchants",OpeningSilver=4};
        var options=new WorldOptions {StartYear=1640};
        options.Parameters["world_baseline"]=new Record {Text={ ["version"]=Game.EmploymentBaseline }};
        options.Parameters["corridor_closure/river"]=new Record {Numbers={ ["first_month"]=3,["last_month"]=4 }};
        DomainState Start(Opening _) => new DomainState();
        DomainPlan Idle(MonthInput _) => new DomainPlan();
        DomainPlan Environment(MonthInput i)
        {
            var p=new DomainPlan();
            foreach(string r in i.Opening.Regions.Keys)p.Regions[r]=new RegionSettlement();
            return p;
        }
        DomainPlan Cabinet(MonthInput i)
        {
            var p=new DomainPlan();
            foreach(string r in i.Opening.Regions.Keys)
                p.Jurisdictions[r]=new Jurisdiction {Region=r,Controller="p",Collector="p",LegalPolity="p"};
            return p;
        }
        DomainPlan Office(MonthInput i)
        {
            var p=new DomainPlan();
            if(i.Month==3 || i.Month==5)
                p.Flows.Add(new FlowProposal {Kind="investment",Origin="treasury:p",Destination="b",Silver=2,
                    Purpose="route_upkeep",Basis="grant",Route=new List<string>{"ab"}});
            return p;
        }
        DomainPlan Market(MonthInput i)
        {
            var p=new DomainPlan();
            if(i.Month==5)
                p.Signals.Add(new Signal {Sender="region:a",Recipient="region:b",Topic="regional_offer",
                    Values=new Record {Text={ ["region"]="a" },Numbers={ ["as_of"]=5,["grain"]=1,["unit_price"]=1 }}});
            var quote=i.Observations("region:b","regional_offer").SingleOrDefault();
            if(quote!=null)
                foreach(string buyer in new[]{"b",merchant})
                    p.Flows.Add(new FlowProposal {Kind="trade",Origin="a",Destination=buyer,Grain=1,Silver=1,
                        Purpose="grain_market",Basis="sale",Authorization=quote.Id,Route=new List<string>{"ab"}});
            return p;
        }
        var rules=new[]{new DomainRule("environment","fixture",Start,Environment),new DomainRule("polities","fixture",Start,Cabinet),
            new DomainRule("economy","fixture",Start,Market),new DomainRule("public","fixture",Start,Office),
            new DomainRule("history","fixture",Start,Idle)};
        var w=new World(o,options,rules);
        w.AdvanceTo(120);
        var closed=w.State;
        Require(closed.Accounts["treasury:p"].Silver==4 && closed.FlowPools.Count==0,"F3 blocked grant dispatched");
        var resume=World.Load(w.Save(),o,options,rules);
        w.AdvanceTo(150);
        var pool=w.State.FlowPools.Values.Single(f=>f.Kind=="investment");
        Require(pool.Status=="in_transit" && pool.Silver==2 && w.State.Accounts["treasury:p"].Silver==2,"F3 reopening did not debit");
        w.AdvanceTo(180);
        var arrived=w.State;
        Require(arrived.FlowPools[pool.Id].SettledMonth==6 && arrived.Accounts["b"].Silver==8 &&
            !arrived.Known.Values.Any(n=>n.Topic=="investment_settled"),"F3 arrival conflated with knowledge");
        w.AdvanceTo(270);
        resume.AdvanceTo(270);
        var end=w.State;
        Require(w.Save()==resume.Save() && end.Known.Values.Any(n=>n.Topic=="investment_settled" && n.Recipient=="polity:p" &&
            n.ReceivedMonth>6 && n.Values.Refs.Contains(pool.Id)),"F3 missing acknowledged grant or replay drift");
        Require(end.FlowPools.Values.Where(f=>f.Kind=="trade").Sum(f=>f.Grain)==1,"F1 duplicate quote spent in clearing");
        Require(end.Batches[5].Facts["public"].Any(f=>f.Topic=="appropriation_disposition" && f.N("dispatched")==2 &&
            f.N("returned")==0 && f.Refs.Contains(pool.Id)),"F3 posted grant not traced");
        Require(closed.Batches[3].Facts["public"].Any(f=>f.Topic=="appropriation_disposition" && f.N("returned")==2 &&
            f.S("reason")=="route_closed"),"F3 rejected appropriation vanished");
    }

    public static void Run()
    {
        var cases=new (string Name,Action Run)[] { ("F1.quote",Quote), ("F1.road",Road), ("F2.credit",Credit), ("F2.referral",Referral), ("F2.land",Land), ("F3.term",Term), ("F3.corridor",Corridor) };
        int failed=0;
        foreach(var test in cases)
        {
            try { test.Run(); Console.WriteLine(test.Name+" passed"); }
            catch(Exception e) { Console.WriteLine(test.Name+" "+e); ++failed; }
        }
        Require(failed==0,"employment-institutions failures "+failed);
        Console.WriteLine("PASS employment-institutions cases="+cases.Length+
            " stock=2 quote=1 shipped=1 road_requested=2 crew=1 debt=5 paid_before_review=2 balance=3 grant_returned=2 arrived_month=6");
    }
}
