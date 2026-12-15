using MingMo.Core;

const long Day = World.SecondsPerDay;
const string Buyer = "shuntian", Seller = "shanxi", Edge = Seller+">"+Buyer;
const string Prefix = "granary/order/", Ticket = Prefix+Edge, Journey = "route/granary/"+Edge;

static void Check(bool ok, string why)
{
    if (!ok) throw new InvalidOperationException(why);
}

static Record Order(World world) => world.ReadWorldDay().Rows[Ticket];

static void Conserved(World world, Record opening)
{
    var now = world.Conservation();
    Check(opening.N("silver") == now.N("silver") &&
        opening.N("grain")+now.N("produced") == now.N("grain")+now.N("consumed"),
        "Broken custody at second "+world.ElapsedSeconds);
}

static void Default()
{
    var active = Game.OpenWorld(new WorldOptions());
    var disabled = Game.OpenWorld(new WorldOptions {
        Parameters = { ["economy"] = new Record { Numbers = { ["grain_mandates_enabled"] = 0 } } }
    });
    var opening = active.Conservation();
    long silver = active.State.Accounts[Buyer].Silver;
    var map = active.ReadWorldMap().Rows;
    long back = map["edge/"+Buyer+">"+Seller].N("service_days");
    long outDays = map["edge/"+Edge].N("service_days");
    const long sign = 10*3600;
    active.AdvanceToSecond(sign-1);
    Check(active.State.Accounts[Buyer].Silver == silver && !active.ReadWorldTime().Rows.ContainsKey(Journey),
        "Mandate spent before signing");
    active.AdvanceToSecond(sign);
    var signed = active.ReadWorldTime().Rows[Journey];
    Check(signed.S("stage") == "signed" && signed.N("escrow") > 0 &&
        signed.N("escrow")==signed.N("requested")*signed.N("max_unit_price") &&
        active.Conservation().N("grain_escrow") >= signed.N("escrow"), "Missing signed mandate custody");
    Conserved(active,opening);
    var restart = Game.Restore(active.Save());
    long firstGap = 0, priorGap = 0, delivered = 0, later = 0;
    for (int d=1; d<=60; d++)
    {
        active.AdvanceTo(d);
        disabled.AdvanceTo(d);
        Conserved(active,opening);
        Conserved(disabled,opening);
        var rows = active.ReadWorldDay().Rows;
        var control = disabled.ReadWorldDay().Rows;
        var orders = rows.Where(p=>p.Key.StartsWith(Prefix,StringComparison.Ordinal)).Select(p=>p.Value);
        Check(!control.Any(p=>p.Key.StartsWith(Prefix,StringComparison.Ordinal) && p.Value.N("max_unit_price")>0),
            "Disabled mandates still funded");
        if (d == 1)
        {
            var sent = rows[Ticket];
            var funded = orders.Where(r=>r.S("buyer")==Buyer && r.N("max_unit_price")>0);
            long escrow = funded.Sum(r=>r.N("requested")*r.N("max_unit_price"));
            Check(sent.N("ordered_day")==1 && sent.N("escrow")==signed.N("escrow") && sent.N("max_unit_price")>0 &&
                sent.N("heard_day")==0 && sent.N("offered")==0 && sent.S("channel")=="" &&
                sent.N("ordinary_days")==2*(outDays+back)+3 && sent.N("covered_days")<sent.N("ordinary_days") &&
                sent.N("harvest_gap")>sent.N("pending_at_bid"),"No early funded limit order on the fastest service");
            Check(control[Ticket].S("stage")=="inquiry" && control[Ticket].N("escrow")==0 &&
                orders.Any(r=>r.S("buyer")==Buyer && r.S("stage")=="inquiry") &&
                orders.Any(r=>r.S("buyer")=="liaodong" && r.S("stage")=="inquiry"),
                "Lost ordinary opening inquiries");
            Check(escrow==silver-active.State.Accounts[Buyer].Silver &&
                escrow==control["granary/"+Buyer].N("budget")-rows["granary/"+Buyer].N("budget") &&
                funded.Sum(r=>r.N("requested"))==rows["granary/"+Buyer].N("pending"),
                "Budget or commitments charged more than once");
        }
        foreach (var o in orders.Where(r=>r.N("max_unit_price")>0))
        {
            Check(o.N("escrow")+o.N("refund")+o.N("silver")==o.N("requested")*o.N("max_unit_price") &&
                o.N("held_silver")==o.N("escrow")+(o.N("paid_day")==0?o.N("silver"):0),
                "Unbalanced mandate "+o.S("out"));
            if (o.N("ordered_day")==d && d>30) later++;
        }
        if (d==1+back)
            Check(rows[Ticket].N("broker_day")==d && rows[Ticket].N("mandate_review_day")==0 &&
                rows[Ticket].N("seller_floor")==0 && rows[Ticket].N("dispatched_day")==0,"Same-day decision");
        if (d==2+back)
        {
            var o=rows[Ticket];
            var cargo=active.State.FlowPools[o.S("goods")];
            Check(o.N("mandate_review_day")==d && o.N("dispatched_day")==d &&
                cargo.Grain>0 && cargo.Grain<=o.N("requested") && cargo.Silver==cargo.Grain*o.N("seller_floor") &&
                cargo.Authorization==o.S("quote") && cargo.Status=="in_transit" &&
                rows["granary/"+Buyer].N("purchased")==0,"Missing physical dispatch");
            active=Game.Restore(active.Save());
        }
        if (d==2+back+outDays)
        {
            var o=rows[Ticket];
            delivered=o.N("grain");
            Check(o.N("delivered_day")==d && rows["granary/"+Buyer].N("purchased")==delivered &&
                control["granary/"+Buyer].N("purchased")==0 && o.N("paid_day")==0 &&
                active.State.FlowPools[o.S("payment")].Basis==o.S("goods"),"Early payment or late arrival");
            active=Game.Restore(active.Save());
        }
        if (d==2+2*back+outDays)
        {
            var o=rows[Ticket];
            var receipt=active.State.Batches[1].Facts["settlement"].Single(f=>
                f.Topic=="grain_order_accepted" && f.Basis==o.S("quote"));
            Check(o.N("paid_day")==d && o.N("held_silver")==0 && receipt.N("max_unit_price")==o.N("max_unit_price") &&
                receipt.N("seller_floor")==o.N("unit_price") && receipt.Refs.Contains(o.S("goods")),
                "Payment or dispatch proof lost");
        }
        // A portion voluntarily held at home is not an exhausted store.
        bool Gap(Record r) => r.N("need")>r.N("eaten")+r.N("paced_grain");
        if(firstGap==0 && Gap(rows["local/"+Buyer])) firstGap=d;
        if(priorGap==0 && Gap(control["local/"+Buyer])) priorGap=d;
    }
    restart.AdvanceTo(60);
    Check(restart.StateHash()==active.StateHash(),"Signing / cargo / remittance reload diverged");
    Check(delivered>0 && firstGap>priorGap && priorGap>2+back+outDays &&
        active.State.Accounts[Buyer].Consumed>disabled.State.Accounts[Buyer].Consumed,
        $"No local meal benefit: delivered {delivered} gap {priorGap}->{firstGap} eaten {disabled.State.Accounts[Buyer].Consumed}->{active.State.Accounts[Buyer].Consumed}");
    Check(later>0,"Mandates tied to the opening month");
    Console.WriteLine($"PASS default {Edge} D1 signed, D{1+back} received, D{2+back} dispatched, "+
        $"D{2+back+outDays} delivered {delivered}, D{2+2*back+outDays} paid. First uncovered local gap D{priorGap} -> D{firstGap}. "+
        $"D31-60 new mandates {later}");
}



// Retain the actual route and all seven domains. Isolate one trading pair
// and vary one unknown seller fact, buyer wallet or calendar at a time.
static World Pair(string mode)
{
    var options = Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
    var opening = Geography.Create(options);
    foreach (var region in opening.Regions.Values) region.MarketContacts.Clear();
    var a = opening.Regions[Seller];
    var b = opening.Regions[Buyer];
    a.MarketContacts.Add(Buyer);
    if (mode!="stranger") b.MarketContacts.Add(Seller);
    if (mode=="rich") a.Grain=350;
    if (mode=="depleted") a.Grain=80;
    if (mode=="price") b.Silver=30;
    if (mode=="poor") b.Silver=0;
    if (mode=="fed") b.Grain=500;
    if (mode=="license") options.Parameters["economy"]=new Record { Numbers={ ["temporary_markets_enabled"]=0 } };
    if (mode=="late") options.Parameters["v5/closure/late"]=new Record {
        Text={ ["corridor"]=opening.Routes[Edge].Corridor },
        Numbers={ ["from"]=Day+1, ["until"]=17*Day+1 }
    };
    return new World(opening,options,new DomainRule[] {
        new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
        new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
        new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
        new("history","history/1",History.Initial,History.Plan),
        new("polities","polities/2",Polities.Initial,Polities.Plan),
        new("economy","economy/1",Economy.Initial,Economy.Plan),
        new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
    });
}

static void Constraints()
{
    foreach (var mode in new[]{"poor","stranger","fed"})
    {
        var w=Pair(mode);
        w.AdvanceTo(1);
        Check(!w.ReadWorldDay().Rows.ContainsKey(Ticket),"Invalid buyer or contact "+mode);
    }
    Record first=null;
    foreach(var (mode,why) in new[]{("rich",""),("depleted","stock"),("license","license"),("late","late"),("price","price")})
    {
        var w=Pair(mode);
        var total=w.Conservation();
        w.AdvanceTo(1);
        var sent=Order(w);
        first??=sent;
        if (mode!="price")
            Check(first.Text.SequenceEqual(sent.Text) && first.Numbers.SequenceEqual(sent.Numbers),
                "Unknown seller or future closure changed buyer order "+mode);
        else Check(sent.N("max_unit_price")==1,"Poor buyer accepted a scarcity premium");
        if (mode=="depleted") Check(w.ReadWorldDay().Rows["granary/"+Seller].N("sale")>0,"Missing initial surplus");
        int received=mode=="late"?33:17;
        w.AdvanceTo(received);
        Check(Order(w).N("broker_day")==received && Order(w).N("mandate_review_day")==0,"Early review "+mode);
        w.AdvanceTo(received+1);
        var reviewed=Order(w);
        Check(reviewed.N("mandate_review_day")==received+1 && reviewed.S("mandate_refusal")==why,
            $"Wrong response {mode}, got {reviewed.S("mandate_refusal")} stage={reviewed.S("stage")}");
        if (why!="") Check(reviewed.S("stage")=="decline" && reviewed.N("dispatched_day")==0 &&
            reviewed.N("escrow")==sent.N("escrow"),"Refusal paid out early "+mode);
        else Check(reviewed.N("seller_floor")==1 && reviewed.N("max_unit_price")==2 &&
            reviewed.N("grain")>0 && reviewed.N("escrow")>0,"Cheaper sale failed");
        int arrival=received+17;
        w.AdvanceTo(arrival-1);
        Check(Order(w).N("refund")==0 && Order(w).N("escrow")>0,"Early refund "+mode);
        w.AdvanceTo(arrival);
        var result=Order(w);
        Check(result.N("refunded_day")==arrival && result.N("escrow")==0 &&
            result.N("refund")==sent.N("escrow")-result.N("silver") &&
            (why=="" ? result.N("silver")==result.N("grain") : result.N("held_silver")==0 && result.N("silver")==0),
            "Lost escrow "+mode);
        Conserved(w,total);
        Console.WriteLine($"PASS {mode} review D{received+1} refund {result.N("refund")} D{arrival}");
    }
}


// A closure imposed after the morning signing can prevent dispatch at
// close. It cannot reach backwards and alter the morning's authorisation.
static void MissedService(bool mandate, int closedDays)
{
    var cfg = new WorldOptions();
    if (!mandate) cfg.Parameters["economy"]=new Record { Numbers={ ["grain_mandates_enabled"]=0 } };
    int signing=mandate ? 1 : 35;
    long at=(signing-1)*Day+10*3600;
    var ordinary=Game.OpenWorld(cfg);
    var lane=ordinary.ReadWorldMap().Rows["edge/"+Edge];
    cfg.Parameters["v5/closure/after_signing"]=new Record {
        Text={ ["corridor"]=lane.S("corridor") },
        Numbers={ ["from"]=at+1, ["until"]=at+1+closedDays*Day }
    };
    var closed=Game.OpenWorld(cfg);
    var opening=closed.Conservation();
    ordinary.AdvanceToSecond(at);
    closed.AdvanceToSecond(at);
    var sent=ordinary.ReadWorldTime().Rows[Journey];
    Check(closed.ReadWorldTime().Rows.TryGetValue(Journey,out var reserved) &&
        reserved.S("stage")=="signed" && reserved.N("escrow")==sent.N("escrow") &&
        closed.State.Accounts[Buyer].Silver==ordinary.State.Accounts[Buyer].Silver,
        "Foreknowledge of a same-day closure at signing D"+signing);
    closed.AdvanceTo(signing);
    var awaiting=Order(closed);
    Check(awaiting.S("stage")=="await_letter" && awaiting.N("remaining")==0 &&
        awaiting.N("escrow")==sent.N("escrow"),"No physical carrier available at close");
    var replay=Game.Restore(closed.Save());
    int last=(int)awaiting.N("last_send_day");
    int through=signing+closedDays>last ? last+1 : signing+closedDays+16;
    closed.AdvanceTo(through);
    replay.AdvanceTo(through);
    Check(closed.StateHash()==replay.StateHash(),"Awaiting courier reload changed outcome");
    if (signing+closedDays>last)
        Check(Order(closed).N("refunded_day")==last+1 && Order(closed).N("refund")==sent.N("escrow") &&
            Order(closed).N("broker_day")==0,"Lost or sent an unpostable order");
    else
        Check(Order(closed).N("order_sent_day")==signing+closedDays && Order(closed).N("broker_day")==through &&
            Order(closed).N("escrow")==sent.N("escrow"),
            "Late letter failed to leave when service resumed");
    Conserved(closed,opening);
    Console.WriteLine($"PASS signed D{signing}, closed after signing {closedDays} days, {Order(closed).S("stage")} D{through}");
}
Default();
Constraints();
MissedService(true,2);
MissedService(true,18);
MissedService(false,1);
