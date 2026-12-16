using MingMo.Core;
using MingMo.Core.Continuity;

static class AdministrationChecks
{
    const string District="nanjing", Desk="administration/"+District, Order="civil_levy_order";
    const long Day=86400, Hour=3600;
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    static Observation Notice(WorldState state,string topic,int period=3) =>
        state.SignalPools.Values.Single(o=>o.Topic==topic && o.SourceMonth==period &&
            o.Recipient=="region:"+District && o.Source==(topic==Order?"polity:ming":"region:"+District));

    static Record Ledger(World world) => world.ReadWorldDay().Rows[Desk];

    static void Term(Observation order,Jurisdiction authority)
    {
        Check(!LevyOffice.Authorized(order,authority,105) && LevyOffice.Authorized(order,authority,106) &&
            LevyOffice.Authorized(order,authority,120) && !LevyOffice.Authorized(order,authority,121),
            "commission ignored delivery or term");
        authority.CollectorSince++;
        Check(!LevyOffice.Authorized(order,authority,107),"reappointment reused older authority");
        authority.CollectorSince--;
        authority.ControllerSince++;
        Check(!LevyOffice.Authorized(order,authority,107),"new controller inherited a prior levy");
        authority.ControllerSince--;
        authority.Region="suzhou";
        Check(!LevyOffice.Authorized(order,authority,107),"one district used another district's mandate");
        authority.Region=District;
        authority.Collector="joseon";
        Check(!LevyOffice.Authorized(order,authority,107),"outside collector applied a local levy");
    }

    // Keep the first cabinet return and the subsequent settlement intact.
    // Explicitly reserve six of the seven seats for other public duties.
    static DomainPlan ReducedRoster(MonthInput input)
    {
        var office=PublicWorks.Plan(input);
        if(input.Month==3)
        {
            Check(office.OfficeHoursUsed.GetValueOrDefault(District)==0 &&
                input.Accounts[District].QualifiedServiceWorkers==7,"unexpected initial seat allocation");
            office.OfficeHoursUsed[District]=6;
            office.Facts.Add(new Fact{Topic="other_public_duty",Subject=District,Numbers={["office_hours"]=6}});
        }
        return office;
    }

    // Hold the 15-day route constant for the staffing and settlement controls.
    static WorldOptions FixedTravel() => new WorldOptions {
        Parameters={["v5/atlas"]=new Record{Numbers={["enabled"]=0}}}
    };

    static World Delayed(int delay,bool reduced,bool canal=false)
    {
        var raw=FixedTravel();
        // Interrupt an already dispatched bag so the office cannot reroute it.
        raw.Parameters["v5/closure/outgoing"]=new Record{
            Text={["corridor"]="jianghuai:shuntian"},
            Numbers={["from"]=90*Day+1,["until"]=(90+delay)*Day+1}};
        if(canal)raw.Parameters["v5/canal/"+District]=new Record{
            Numbers={["damage"]=1,["effective_day"]=118,["deadline_day"]=125}};
        if(!reduced)return Game.OpenNew(raw,Game.WorldBaseline);
        var options=Game.PrepareNewOptions(raw,Game.WorldBaseline);
        return Fixture(options,Geography.Create(options),ReducedRoster);
    }

    static World Fixture(WorldOptions options,Opening opening,Func<MonthInput,DomainPlan> publicPlan)
    {
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,publicPlan),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Economy.Plan)};
        return new World(opening,options,rules);
    }

    static void Late(int delay,bool reduced,int reviewed,int served)
    {
        var world=Delayed(delay,reduced);
        world.AdvanceTo(119);
        var order=Notice(world.State,Order);
        var work=Ledger(world);
        Console.WriteLine($"delay {delay}, arrived {order.Values.N("post_received_day")}, free {work.N("free")}, reviewed {work.N("verified")}, served {work.N("served")}");
        Check(order.Values.N("post_received_day")==105+delay && order.Values.N("limit")==3 &&
            work.N("verified")==reviewed && work.N("served")==served &&
            work.N("worked_seconds")==8*Hour*(reviewed+served) && work.N("free")>=work.N("service_today")+work.N("review_today"),
            "delay, staffing or review timing ignored");
        world.AdvanceTo(120);
        var receipt=Ledger(world);
        Check(receipt.N("debited")==served && receipt.N("unserved")==3-served &&
            world.State.Accounts[District].TaxRemitted==served && receipt.N("outstanding")==28-served,
            "monthly assignments, future work or an earlier limit bypassed completed service");
    }

    static void CanalSeat()
    {
        var world=Delayed(12,true,true);
        world.AdvanceTo(118);
        var frame=world.ReadWorldDay();
        var desk=frame.Rows[Desk];
        Check(desk.N("limit")==3 && desk.N("present")==7 && desk.N("civic")==6 &&
            frame.Rows["local/"+District].N("canal_office")==1 && desk.N("canal")==1 &&
            desk.N("free")==0 && desk.N("verified")==0,"canal and levy reused the last office seat");
        world.AdvanceTo(120);
        Check(Ledger(world).N("served")==0 && world.State.Accounts[District].TaxRemitted==0,
            "newly available staff recovered an earlier missed shift");
        Console.WriteLine("six public seats, one canal review -> no same-day verification, remitted 0");
    }

    static void CashHeld()
    {
        var options=FixedTravel();
        options.Parameters["v5/debt/old"]=new Record{
            Text={["claim"]="older",["from"]=District,["to"]="jianghuai",["route"]="nanjing>jianghuai"},
            Numbers={["due_day"]=119,["silver"]=1000}};
        var world=Game.OpenNew(options,Game.WorldBaseline);
        world.AdvanceTo(107);
        long before=world.Conservation().N("silver");
        Check(Ledger(world).N("served")==3,"failed to reach the same pre-debit order");
        world.AdvanceTo(120);
        var claim=Ledger(world);
        Check(claim.N("debited")==0 && claim.N("unpaid")==3 && claim.N("unserved")==0 &&
            claim.N("outstanding")==28 && world.State.Accounts[District].TaxRemitted==0 &&
            world.ReadWorldDay().Rows["due/older"].N("held")>0 && world.Conservation().N("silver")==before,
            "an outstanding levy spent money already in another person's custody");
        Console.WriteLine("prior cash hold after service -> unpaid 3, remitted 0");
    }

    static void AtlasDelivery()
    {
        var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        // Control for local attendance and competing recovery calls.
        options.Parameters["v5/autonomy"]=new Record{Numbers={["enabled"]=0}};
        var opening=Geography.Create(options);
        // Supply the canal relays and capital through the fourth close.
        // Leave Nanjing's stocks, office seats and all cash balances unchanged.
        foreach(string stop in new[]{"shuntian","north_china","jianghuai"})
            opening.Regions[stop].Grain+=6*opening.Regions[stop].NeedPerMonth;
        var world=Fixture(options,opening,PublicWorks.Plan);
        var start=world.Conservation();
        world.AdvanceTo(116);
        Check(Notice(world.State,Order).Status=="pending" && Ledger(world).S("order")=="",
            "Nanjing used an order still in transit");
        world.AdvanceTo(117);
        var order=Notice(world.State,Order);
        var v=order.Values;
        Check(order.Status=="received" && v.N("post_sent_day")==90 && v.N("post_received_day")==117 &&
            v.S("post_edge/0")=="shuntian>jianghuai" && v.S("post_edge/1")=="jianghuai>nanjing" &&
            Ledger(world).N("verified")==0,"unexpected route or same-day review");
        world.AdvanceTo(120);
        var close=world.State;
        var bill=Ledger(world);
        Check(bill.S("order")==order.Id && bill.N("review_day")==118 && bill.N("service_day")==119 &&
            bill.N("worked_seconds")==48*Hour && bill.N("debited")==3 && close.Accounts[District].TaxRemitted==3,
            "timely mandate failed to fund three completed services");

        var remittance=close.FlowPools.Values.Single(f=>f.Kind=="tax" && f.Origin==District);
        var end=world.Conservation();
        Check(remittance.Destination=="treasury:ming" && remittance.Basis==order.Id &&
            remittance.StartMonth==4 && remittance.Status=="in_transit" && remittance.Silver==3 &&
            remittance.Route.Count>1 && bill.Refs.Contains(remittance.Id) && bill.N("outstanding")==25 &&
            end.N("silver")==start.N("silver") &&
            end.N("grain")+end.N("consumed")-end.N("produced")==start.N("grain") &&
            end.N("people")+end.N("deaths")-end.N("births")==start.N("people"),
            "atlas remittance, arrears or world totals did not reconcile");

        // The same dispatch reaches Songjiang at expiry. No readable day remains.
        var late=close.SignalPools.Values.Single(o=>o.Topic==Order && o.SourceMonth==3 &&
            o.Source=="polity:ming" && o.Recipient=="region:songjiang");
        var desk=world.ReadWorldDay().Rows["administration/songjiang"];
        Check(late.Status=="received" && late.Values.N("post_sent_day")==90 &&
            late.Values.N("post_received_day")==120 && late.Values.N("post_expires_day")==120 &&
            late.Values.N("post_readable_day")==121 && late.Values.N("limit")==2 &&
            !LevyOffice.Authorized(late,close.Jurisdictions["songjiang"],121) &&
            desk.N("free")>0 && desk.N("served")==0 && desk.N("debited")==0 &&
            close.Accounts["songjiang"].TaxRemitted==0 &&
            !close.FlowPools.Values.Any(f=>f.Kind=="tax" && f.Origin=="songjiang"),
            "expired order created service or remittance");
        Console.WriteLine("Atlas D90 dispatch -> Nanjing D117, remitted 3; Songjiang D120, expired before use");
    }

    static void Main()
    {
        AtlasDelivery();
        var world=Game.OpenNew(FixedTravel(),Game.WorldBaseline);
        world.AdvanceTo(90);
        var opening=world.State;
        Check(opening.Accounts.Values.Sum(a=>a.TaxRemitted)==0,"issuance cannot debit the district");
        var decision=Notice(opening,Order);
        Check(decision.Status=="pending" && decision.Values.N("limit")==3 &&
            decision.Values.N("valid_until")==4 && decision.Values.N("effective_from")==4 &&
            !opening.Batches[3].Policies.Any(p=>p.Kind=="tax"),"tax order must travel to the next period");
        var fork=world.Save();
        long silver=world.Conservation().N("silver");
        world.AdvanceTo(105);
        var order=Notice(world.State,Order);
        Check(order.Values.N("post_received_day")==105 && order.Status=="received" &&
            Ledger(world).N("verified")==0 && Ledger(world).S("order")=="","document read on its delivery cut");
        Term(order,world.State.Jurisdictions[District]);
        string token=world.CommitDayPhase(106,"P1",world.DayPhaseToken()).ResultToken;
        Check(world.ReadWorldTime().Rows[Desk].N("verified")==0,"future review exposed by P1");
        var first=Game.Restore(world.Save());
        first.AdvanceToSecond(105*Day+12*Hour);
        var half=first.ReadWorldTime().Rows[Desk];
        Check(half.N("elapsed")==4*Hour && half.N("remaining")==4*Hour && half.N("verified")==0 &&
            half.N("reserved_review")==3 && half.N("review_today")==0 && half.N("signed_at")==0 &&
            half.N("served")==0 && half.S("order")==order.Id,"wrong morning review or missing authority");
        first.AdvanceToSecond(105*Day+13*Hour);
        Check(first.ReadWorldTime().Rows[Desk].N("elapsed")==4*Hour,"worked through recess");
        var resumed=Game.Restore(first.Save());
        resumed.AdvanceToSecond(105*Day+17*Hour-1);
        Check(resumed.ReadWorldTime().Rows[Desk].N("verified")==0,"early review");
        resumed.AdvanceToSecond(105*Day+17*Hour);
        var review=resumed.ReadWorldTime().Rows[Desk];
        Check(review.N("verified")==3 && review.N("served")==0 && review.N("worked_seconds")==24*Hour &&
            review.N("signed_at")==105*Day+17*Hour && review.N("review_today")==3 &&
            review.S("return")==Notice(opening,"regional_return").Id,"unearned or unreceipted roll review");
        resumed=Game.Restore(resumed.Save());
        resumed.CommitDayPhase(106,"P2",token);
        resumed.CommitDayPhase(106,"P2",token);
        world.AdvanceTo(106);
        Check(resumed.StateHash()==world.StateHash(),"resume or duplicate close changed the office");
        world.AdvanceTo(107);
        Check(Ledger(world).N("served")==3 && world.State.Accounts[District].TaxRemitted==0,
            "service did not follow review or skipped fiscal settlement");
        world.AdvanceTo(120);
        var close=world.State;
        var bill=Ledger(world);
        var pool=close.FlowPools.Values.Single(f=>f.Kind=="tax" && f.Origin==District);
        Check(pool.Status=="in_transit" && pool.StartMonth==4 && pool.Silver==3 &&
            close.Accounts[District].TaxRemitted==3 && bill.N("debited")==3 &&
            bill.N("outstanding")==close.Domains["economy"].Rows["tax/"+District].N("assessed")-3 &&
            bill.Refs.Contains(pool.Id) && world.Conservation().N("silver")==silver,
            "cash, arrears or custody failed to reconcile");
        Check(close.Batches[4].Facts["administration"].Single(f=>f.Subject==District).N("served")==3,
            "missing monthly archive");
        world.AdvanceTo(135);
        Check(world.State.FlowPools[pool.Id].Status=="settled" && world.State.Accounts[District].TaxRemitted==3,
            "dispatch did not complete once on the ordinary route");
        Console.WriteLine("D90 signed, D105 received, D106 verified, D107 served, D120 remitted 3, D135 settled");
        foreach(string topic in new[]{Order,"regional_return"})
        {
            var held=Game.Restore(fork);
            held.WithholdStatistic(Notice(opening,topic).Id,"hold-"+topic);
            held.AdvanceTo(120);
            var receipt=Ledger(held);
            Check(receipt.N("served")==0 && receipt.N("verified")==0 && receipt.N("debited")==0 &&
                held.State.Accounts[District].TaxRemitted==0 && receipt.N("outstanding")==bill.N("outstanding")+3 &&
                !held.State.FlowPools.Values.Any(f=>f.Kind=="tax" && f.Origin==District),
                "withheld "+topic+" was replaced by an unreached or outdated copy");
            var docket=held.State.Batches[4].Facts["administration"].SingleOrDefault(f=>f.Subject==District);
            Check(docket?.N("unserved")==3 && docket.Basis==decision.Id && docket.N("unpaid")==0 &&
                docket.N("debited")==0 && (topic!=Order || receipt.S("order")==""),
                "unserved authority disappeared or leaked from the cabinet into the local desk");
            Console.WriteLine($"withheld {topic} -> arrears {receipt.N("outstanding")}, remitted 0");
        }
        Late(12,false,3,3);
        Late(12,true,1,1);
        Late(13,false,3,0);
        CashHeld();
        CanalSeat();
    }
}
