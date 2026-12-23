using MingMo.Core;

internal static class DutyChecks
{
    const long Day=World.SecondsPerDay;
    const long Open=8*3600,Close=16*3600;
    static void Check(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException(reason);
    }

    static void Conserved(World w,Record initial)
    {
        var total=w.Conservation();
        Check(total.N("silver")==initial.N("silver") &&
              total.N("grain")+total.N("consumed")==initial.N("grain")+total.N("produced") &&
              total.N("people")+total.N("deaths")==initial.N("people")+total.N("births"),
              "Unbalanced service, population or provision ledger.");
    }

    static ServiceAccount Remote(World w) =>
        w.State.ServiceAccounts.Values.Single(s=>s.StartMonth==3 && s.Region=="jianghuai" && s.Target=="shuntian");

    static Record Duty(World w,string id) => w.ReadWorldDay().Rows["duty/"+id];
    static Record Live(World w,string id) => w.ReadWorldTime().Rows["service/"+id];

    static int TravelDays(World w)
    {
        var map=w.ReadWorldMap().Rows;
        int days=checked((int)map["edge/jianghuai>shuntian"].N("service_days"));
        Check(map["map"].N("enabled")==1 && days>0 && days+4<30,
              $"Expected a physical route with time for interrupted service in month four, got {days} days.");
        return days;
    }

    static void ContestedDispatch()
    {
        var w=Provisioned(new WorldOptions(),cautious:false);
        var initial=w.Conservation();
        w.AdvanceTo(89);
        var outbound=w.State.FlowPools.Values.Single(x=>x.Kind=="trade" && x.Origin=="jianghuai" &&
            x.Destination=="central_plains" && x.Status=="in_transit");
        Check(outbound.Load>0 && outbound.Grain>0,"Missing competing grain charter");
        w.AdvanceTo(90);
        var state=w.State;
        var relay=w.ReadWorldMap().Rows["relay/jianghuai"];
        var cargo=state.FlowPools[outbound.Id];
        var payment=state.FlowPools.Values.Single(x=>x.Kind=="payment" && x.Basis==outbound.Id);
        var freight=state.FlowPools.Values.Where(x=>x.Kind=="fiber_trade" && x.Origin=="jianghuai" &&
            x.Status=="in_transit").Sum(x=>x.Load);
        Check(cargo.Status=="settled" && payment.Status=="in_transit" &&
              payment.UnderlyingGrain==cargo.Grain && payment.Silver==cargo.Silver &&
              payment.Load<cargo.Load,"Delivery must leave exactly one return remittance");
        // Payment keeps the original charter. Its smaller packet is not another hire.
        Check(freight>0 && freight+cargo.Load==relay.N("reserved_at_close") &&
              relay.N("booking_limit")==relay.N("reserved_at_close") &&
              relay.N("free_at_close")==0 && relay.N("overhang")==0,"Bad occupancy at the origin relay");
        Check(state.Batches[3].Facts["carrier_requests"].Single(x=>x.Topic=="carrier_refused" &&
              x.Subject=="jianghuai" && x.Basis=="provision/ming/jianghuai/shuntian").N("attempted")>0 &&
              !state.ServiceAccounts.Values.Any(s=>s.StartMonth==3 && s.Region=="jianghuai" && s.Target=="shuntian"),
              "A funded request bypassed the shared relay or disappeared without a refusal");
        // Check this service, since unrelated departures can occupy the relay
        // on the very day this charter returns.
        string edge="edge/"+cargo.Route[0];
        w.AdvanceTo(101);
        Check(w.State.FlowPools[payment.Id].Status=="in_transit" &&
              w.ReadWorldMap().Rows[edge].N("reserved_at_close")==cargo.Load,
              "Home released the charter before the payment arrived");
        w.AdvanceTo(102);
        Check(w.State.FlowPools[payment.Id].Status=="settled" &&
              w.ReadWorldMap().Rows[edge].N("reserved_at_close")==0,
              "Settled grain remittance retained the original charter");
        Conserved(w,initial);
        Console.WriteLine("PASS grain remittance keeps its charter, competing fiber and duty cannot book it again");
    }

    static void RealShift()
    {
        var options=new WorldOptions();
        var w=Provisioned(options);
        var initial=w.Conservation();
        w.AdvanceTo(90);
        var term=Remote(w);
        var access=w.State.FlowPools[term.TransitPool];
        Check(term.FundedSilver==3 && term.FundedGrain==3 && access.Load==3 &&
              access.Status=="in_transit" && access.Basis==term.Id,
              "Full shifts require three paid units in actual transit.");
        string id=term.Id;
        w.AdvanceTo(91);
        var row=w.ReadWorldDay().Rows["local/"+term.Region];
        Check(row.N("service_today")==1,"A dispatched crew must stop contributing labour at home on day 91.");
        Check(row.N("prod_net_days")+row.N("canal_today")+row.N("public_today")+1==row.N("house_work_cap"),
              "The same person cannot work at home during the journey.");
        int days=TravelDays(w), arrivalDay=90+days;
        w.AdvanceTo(arrivalDay);
        var arrival=Duty(w,id);
        Check(arrival.N("arrived_day")==arrivalDay && arrival.N("worked_days")==0 && arrival.N("travel_days")==days &&
              arrival.N("supply_days")==90,"The access handover must close before the first shift.");
        w.AdvanceToSecond(arrivalDay*Day+Open+37);
        var live=Live(w,id);
        Check(live.N("elapsed")==37 && live.N("remaining")==Close-Open-37 && live.N("worked_days")==0 &&
              Duty(w,id).N("worked_days")==0,"Partial shift presented as accepted work.");
        var resumed=Provisioned(options,w.Save());
        resumed.AdvanceToSecond(arrivalDay*Day+Close-1);
        Check(Live(resumed,id).N("worked_days")==0,"A shift finished one second early.");
        resumed.AdvanceToSecond(arrivalDay*Day+Close);
        Check(Live(resumed,id).N("worked_days")==1 && Live(resumed,id).N("supply_days")==89 &&
              resumed.State.Accounts[term.Region].N("service_worked_today")==1 &&
              Duty(resumed,id).N("worked_days")==0,"Shift posting or separation from the prior closed day failed.");
        resumed=Provisioned(options,resumed.Save());
        var p2=resumed.CommitDayPhase(arrivalDay+1,"P2",resumed.DayPhaseToken());
        resumed.CommitDayPhase(arrivalDay+1,"P2",p2.BaseToken);
        Check(Duty(resumed,id).N("worked_days")==1,"Retry posted the duty twice.");
        resumed.AdvanceTo(120);
        w.AdvanceTo(120);
        var batch=w.State.Batches[4];
        var entry=batch.Facts["duty"].Single(x=>x.Basis==id);
        Check(w.StateHash()==resumed.StateHash(),
              "Checkpoint changed the duty ledger or provision was paid twice.");
        Check(entry.N("worked_days")==30-days && entry.N("unfilled_days")==days && entry.N("held_days")==30 &&
              !batch.ServiceWorked.ContainsKey(id),"A partial service month was upgraded to a whole month.");
        w.AdvanceTo(150);
        Check(w.State.Batches[5].ServiceWorked[id]==1 && Duty(w,id).N("worked_days")==60-days &&
              Duty(w,id).N("supply_days")==30+days,"Remainders lost between settlements.");
        Conserved(w,initial);
        Console.WriteLine("PASS duty dispatch, arrival, shift seconds, replay, consumption and monthly reconciliation");
    }

    static WorldOptions Stop(string cause,long from,long until)
    {
        var o=new WorldOptions();
        o.Parameters["v5/duty_stop/check"]=new Record { Text={["region"]="jianghuai",["target"]="shuntian",["cause"]=cause},
            Numbers={["from"]=from,["until"]=until} };
        return o;
    }

    static void Interruptions()
    {
        int days=TravelDays(Provisioned(new WorldOptions()));
        long firstOpen=(90+days)*Day+Open;
        long cut=firstOpen+123;
        var o=Stop("supply",cut,firstOpen+3*Day);
        o.Parameters.Add("v5/duty_stop/second",Stop("absence",firstOpen+3*Day,firstOpen+4*Day).Parameters.Values.Single());
        var w=Provisioned(o);
        var initial=w.Conservation();
        w.AdvanceTo(90);
        string id=Remote(w).Id;
        w.AdvanceToSecond(cut-1);
        Check(Live(w,id).S("state")=="active","A future suspension leaked into the current shift.");
        w.AdvanceToSecond(cut+1);
        var stopped=Live(w,id);
        Check(stopped.S("state")=="stopped" && stopped.N("elapsed")==123 && stopped.N("stopped")==1,
              "A mid-shift supply interruption did not stop work.");
        w=Provisioned(o,w.Save());
        w.AdvanceTo(120);
        var entry=Duty(w,id);
        Check(entry.N("supply_gap_days")==3 && entry.N("absence_days")==1 && entry.N("worked_days")==30-days-4 &&
              entry.N("supply_days")==60+days+4 && entry.N("held_days")==30,"Absence, supply and foreign posting were conflated.");
        Conserved(w,initial);
        Console.WriteLine("PASS duty real-time supply interruption, absence and resumption");
    }

    // Only the cabinet's choice of request is fixed. Actual authority, reports,
    // workers, funding, passage and approval remain under World control.
    static DomainPlan Cabinet(MonthInput input)
    {
        var plan=Polities.Plan(input);
        if(input.Month!=3 && input.Month!=6)return plan;
        plan.Provisions.RemoveAll(x=>x.Polity=="ming");
        var basis=input.Observations("polity:ming","regional_return").Single(n=>n.Source=="region:jianghuai");
        string prior=input.Month==6?input.Observations("polity:ming","muster_ready")
            .Single(n=>n.Values.S("source_region")=="jianghuai").Values.S("service_id"):"";
        long amount=input.Month==3 && input.Options.Parameters.ContainsKey("duties/partial")?1:3;
        plan.Provisions.Add(new ProvisionOrder{Region="jianghuai",Polity="ming",
            Target=input.Options.Parameters.ContainsKey("duties/check_long")?"southwest":"shuntian",
            Grain=amount,Silver=amount,TermMonths=3,PledgeRenewal=true,Posture="stand_guard",Basis=basis.Id,RenewalOf=prior});
        return plan;
    }

    static World Provisioned(WorldOptions request,string saved=null,bool cautious=true)
    {
        // Control a buyer's risk preference, never the outcome of a dispatch.
        // The same corridor must also be tested with the competing purchase.
        request.Parameters["v5/member/central_plains/factor/1"]=new Record {
            Text={["id"]="meal-agent"}, Numbers={["risk"]=cautious?20:1} };
        var options=Game.PrepareNewOptions(request,Game.WorldBaseline);
        var opening=Geography.Create(options);
        // Keep the home region and capital corridor supplied. The full
        // northern duty also needs room for three loads despite competing
        // migration. Keep that extra food out of the western journey.
        void Supply(string region) => opening.Regions[region].Grain+=7*opening.Regions[region].NeedPerMonth;
        foreach(var stop in new[]{"jianghuai","shuntian","north_china"})Supply(stop);
        if(!request.Parameters.ContainsKey("duties/check_long"))
            foreach(var stop in new[]{"nanjing","songjiang","shanxi","steppe"})Supply(stop);
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,PublicWorks.Plan),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Cabinet),
            new DomainRule("economy","1",Economy.Initial,Economy.Plan)};
        return saved==null?new World(opening,options,rules):World.Load(saved,opening,options,rules);
    }

    static void LongTrip()
    {
        var options=new WorldOptions();
        options.Parameters.Add("duties/check_long",new Record());
        var w=Provisioned(options);
        var initial=w.Conservation();
        w.AdvanceTo(90);
        var term=w.State.ServiceAccounts.Values.Single(x=>x.Region=="jianghuai" && x.Target=="southwest");
        Check(w.ReadMapRoute(term.Region,term.Target).N("service_days")>30 && term.ThroughMonth==6,
              "Rounding journey length up to months extended the legal service term.");
        w.AdvanceTo(120);
        Check(Duty(w,term.Id).N("travel_days")==30 && Duty(w,term.Id).N("worked_days")==0,
              "Long-distance workers were neither travelling nor waiting.");
        Conserved(w,initial);
        Console.WriteLine("PASS duty legal expiry independent of estimated delivery month");
    }

    static void Renewal()
    {
        var options=new WorldOptions();
        options.Parameters.Add("duties/partial",new Record());
        var open=Provisioned(options);
        var initial=open.Conservation();
        open.AdvanceTo(120);
        string id=Remote(open).Id;
        var pending=open.State.SignalPools.Values.Single(o=>o.Topic=="service_support_arrived" &&
            o.Recipient=="polity:ming" && o.Values.S("service_id")==id);
        var blocked=Provisioned(options,open.Save());
        blocked.WithholdStatistic(pending.Id,"hold-service-receipt");
        open.AdvanceTo(180);
        blocked.AdvanceTo(180);
        var valid=Remote(open);
        int travel=TravelDays(open);
        Check(valid.FundedGrain==1 && valid.FundedSilver==1 &&
              Duty(open,id).N("supply_days")==0 && Duty(open,id).N("worked_days")==30 &&
              Duty(open,id).N("supply_gap_days")==60-travel && Duty(open,id).N("travel_days")==travel,
              "Exhausted stores cannot sustain another shift or erase travel losses.");
        Check(pending.Values.N("arrived_workers")==1 && valid.RenewedBy!="" &&
              Duty(open,valid.RenewedBy).Refs.Contains(pending.Id),
              "A renewed period needs a traceable received attendance or arrival receipt.");
        Check(valid.Status=="renewed" && valid.RenewedBy!="" &&
              open.State.ServiceAccounts.Values.Count(x=>x.RenewalOf==id)==1 &&
              Duty(open,id).N("retained")==1 && Duty(open,id).N("returning")==0,
              "One posted renewal must supersede exactly one return.");
        Check(Remote(blocked).RenewedBy=="" && Duty(blocked,id).N("returning")==1 &&
              blocked.State.SignalPools[pending.Id].Status=="withheld",
              "A prepaid request renewed without an arrival report on the decision cut.");
        open.AdvanceTo(181);
        Check(Duty(open,valid.RenewedBy).N("worked_today")==0 &&
              open.ReadWorldDay().Rows["local/jianghuai"].N("service_today")==1,
              "Replacement supplies not yet delivered or worker occupied twice.");
        Conserved(open,initial);
        Conserved(blocked,initial);
        Console.WriteLine("PASS duty unique continuation with and without the received arrival notice");
    }

    static void LateAndReturn()
    {
        var o=new WorldOptions();
        const string edge="shuntian>jianghuai";
        // Competing payments charter the ten places left by ordinary traffic
        // at expiry. Each must actually leave before the crew requests passage.
        const int payments=10;
        for(int i=0;i<payments;i++)
            o.Parameters["v5/debt/competitor"+i]=new Record {
                Text={["claim"]="competitor"+i,["from"]="shuntian",["to"]="jianghuai",["route"]=edge},
                Numbers={["due_day"]=180,["silver"]=1}};
        // Allow booking and one second of movement before a full 30-day closure.
        o.Parameters["v5/closure/blocked"]=new Record {Text={["corridor"]="jianghuai:shuntian"},
            Numbers={["from"]=90*Day+1,["until"]=120*Day+1}};
        var w=Provisioned(o);
        var initial=w.Conservation();
        w.AdvanceTo(90);
        string id=Remote(w).Id;
        w.AdvanceTo(120);
        Check(Duty(w,id).N("held_days")==30 && Duty(w,id).N("worked_days")==0 && Remote(w).ThroughMonth==6,
              "Closure created employment or automatically extended an unapproved term.");
        int days=TravelDays(w);
        int travel=checked((int)w.ReadWorldMap().Rows["edge/"+edge].N("service_days"));
        w.AdvanceTo(120+days);
        Check(Duty(w,id).N("arrived_day")==120+days && Duty(w,id).N("worked_days")==0,"Partial route triggered attendance.");
        w.AdvanceTo(180);
        var s=Remote(w);
        Check(s.Worked==1 && s.Unstaffed==2 && s.ScheduledWork==3 && s.Status=="renewal_declined" &&
              Duty(w,id).N("worked_days")==60-days && Duty(w,id).N("unfilled_days")==30+days,
              "Month close rewrote the final shortfall or invented a renewal.");
        Check(w.ReadWorldDay().Rows.Count(p=>p.Key.StartsWith("due/competitor",StringComparison.Ordinal) &&
              p.Value.N("sent_day")==180)==payments,"Competing payments failed to charter the relay.");
        // The origin relay can remain fully chartered after legal expiry.
        // Use its first available place as the independent departure clock.
        Check(w.ReadWorldMap().Rows["relay/shuntian"].N("free_at_close")==0,
              "The congested return fixture no longer exercises a wait.");
        while(w.ReadWorldMap().Rows["relay/shuntian"].N("free_at_close")==0)
        {
            Check(w.Day<240,"No carrier became available within two months of expiry.");
            w.AdvanceTo(w.Day+1);
            var waiting=Duty(w,id);
            Check(waiting.S("state")=="await_return" && waiting.N("return_at")==0 &&
                  waiting.N("home_at")==0 && waiting.N("held_today")==1 && waiting.N("worked_today")==0,
                  $"A worker travelled, worked or was released without a carrier on day {w.Day}.");
        }
        int start=w.Day,home=start+travel;
        void CheckDeparture(World world)
        {
            world.AdvanceTo(start+1);
            var ticket=Duty(world,id);
            Check(ticket.N("return_at")==start*Day && ticket.N("home_at")==0 && ticket.N("held_today")==1 &&
                  ticket.N("return_legs")==1 && ticket.S("return_edge/0")==edge,
                  "No direct return on the first available charter or missing origin labour hold.");
            var road=world.ReadWorldDay().Rows["road/"+edge];
            Check(road.N("new_load")>=1 && road.N("load")>=1 &&
                  world.ReadWorldMap().Rows["edge/"+edge].N("reserved_at_close")>=1,
                  "No shared road reservation for the return.");
        }
        CheckDeparture(w);
        w.AdvanceTo(home);
        Check(Duty(w,id).N("home_at")==home*Day && Duty(w,id).N("return_stopped")==0,
              "The uninterrupted return missed its scheduled arrival.");
        Conserved(w,initial);

        // Replay with only a short closure during the same journey.
        long cut=(start+5)*Day+100;
        Check(cut+37<home*Day,"Return too short for the interruption.");
        o.Parameters["v5/closure/return"]=new Record {Text={["corridor"]="jianghuai:shuntian"},
            Numbers={["from"]=cut,["until"]=cut+37}};
        w=Provisioned(o);
        CheckDeparture(w);
        w=Provisioned(o,w.Save());
        w.AdvanceToSecond(home*Day+36);
        var trip=w.ReadWorldTime().Rows["route/duty_return/"+id];
        Check(Live(w,id).N("home_at")==0 && trip.N("remaining")==1 && trip.N("stopped")==37 &&
              Duty(w,id).N("held_days")==home-90,
              "A non-integral return delay was rounded down.");
        w=Provisioned(o,w.Save());
        w.AdvanceToSecond(home*Day+37);
        Check(Live(w,id).N("home_at")==home*Day+37,"The interrupted return did not reach home at the right second.");
        w.AdvanceTo(home+1);
        Check(Duty(w,id).N("home_at")==home*Day+37 && Duty(w,id).N("held_today")==1,"The last return day was reused at home.");
        w.AdvanceTo(home+2);
        Check(Duty(w,id).N("held_today")==0 && Duty(w,id).N("worked_days")==60-days,
              "Release was late or the return counted as service.");
        Conserved(w,initial);
        Console.WriteLine("PASS duty blocked access, expiry without extension, shared road return and release");
    }

    static void Main(string[] args)
    {
        var tests=new Dictionary<string,Action>{{"contested",ContestedDispatch},{"shift",RealShift},{"stop",Interruptions},{"return",LateAndReturn},{"renewal",Renewal},{"long",LongTrip}};
        foreach(string key in args.Length>0?args:tests.Keys.ToArray())tests[key]();
    }
}
