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
            Check(sent.N("max_unit_price")==2 && sent.N("buying_budget")/2<sent.N("food_need") &&
                sent.N("urgent_need")<sent.N("food_need") && sent.N("requested")==4 &&
                rows["grain_choice/"+Edge].N("first_meal_day")==3+outDays+back,
                "A distant deficit overrode the funded lot price or spent the cargo on arrival day");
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
        if (d==52)
        {
            var bid=rows[Ticket];
            var meals=rows["local/"+Buyer];
            Check(bid.N("ordered_day")==d && bid.N("pending_at_bid")==17 &&
                meals.N("emergency_days")==0 && bid.N("covered_days")==0 &&
                rows["granary/"+Buyer].N("pending")==17+bid.N("requested"),
                "Outstanding orders masked a local meal gap or freed a prior commitment");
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



// Retain the actual routes and all seven domains. With a second contact,
// open its service for a new bid on a chosen day of the first order.
static World Pair(string mode, int food=0, int risk=1, int secondDay=1, int delay=0)
{
    var options = Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
    if (food>0) options.Parameters["v5/member/"+Buyer+"/factor/1"]=new Record {
        Text={["id"]="meal-agent"}, Numbers={["risk"]=risk} };
    var opening = Geography.Create(options);
    foreach (var region in opening.Regions.Values) region.MarketContacts.Clear();
    var a = opening.Regions[Seller];
    var b = opening.Regions[Buyer];
    a.MarketContacts.Add(Buyer);
    if (mode!="stranger") b.MarketContacts.Add(Seller);
    if (food>0)
    {
        b.Grain=food;
        b.MarketContacts.Add("liaodong");
        opening.Regions["liaodong"].MarketContacts.Add(Buyer);
        if (secondDay>1) options.Parameters["v5/closure/second"]=new Record {
            Text={ ["corridor"]=opening.Routes["liaodong>"+Buyer].Corridor },
            Numbers={ ["from"]=1, ["until"]=(secondDay-1)*Day+1 }
        };
        if (delay>0) options.Parameters["v5/closure/first"]=new Record {
            Text={ ["corridor"]=opening.Routes[Edge].Corridor },
            Numbers={ ["from"]=10*3600+1, ["until"]=delay*Day+1 }
        };
    }
    if (mode=="rich") a.Grain=350;
    if (mode=="depleted") a.Grain=90;
    if (mode=="reserved") a.Grain=80;
    if (mode=="price") b.Silver=25;
    if (mode=="seasonal" || mode=="unlicensed" || mode=="full")
    {
        b.Grain=mode=="full"?200:115;
        b.Silver=30;
        a.Grain=350;
        if(mode!="unlicensed") opening.Polities["ming"].Seat=Seller;
    }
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
// Both letters take the same route time. After today's reservation,
// a cargo arriving after 33 more meals needs all 33 covered locally.
static void SameDayOrders()
{
    foreach (var (food,risk) in new[]{(60,6),(60,1),(61,1)})
    {
        var w=Pair("two",food,risk);
        var opening=w.Conservation();
        long silver=w.State.Accounts[Buyer].Silver;
        w.AdvanceTo(1);
        var rows=w.ReadWorldDay().Rows;
        var local=rows["local/"+Buyer];
        var first=rows[Prefix+"liaodong>"+Buyer];
        var vote=rows["grain_choice/"+Edge];
        var next=rows[Ticket];
        var book=rows["granary/"+Buyer];
        long cover=local.N("emergency_days");
        Check(first.N("ordered_day")==1 && first.N("requested")==4 && vote.N("days")==33 &&
            cover==(food==60?32:33),$"Expected adjacent meal horizons, got {cover}");
        Check(vote.N("cover")== (cover<33?cover:35) && vote.S("choice")=="sign",
            $"First cargo due after 33 meals, pantry covers {cover}, forecast {vote.N("cover")}, chose {vote.S("choice")}");
        Check(next.N("pending_at_bid")==first.N("requested") &&
            book.N("pending")==first.N("requested")+next.N("requested") &&
            book.N("pending")+book.N("seek")==book.N("need") &&
            silver-w.State.Accounts[Buyer].Silver==first.N("escrow")+next.N("escrow") &&
            book.N("purchased")==0,"Reopened a commitment or counted a cargo twice");
        Conserved(w,opening);
        Console.WriteLine($"PASS {cover} meals, risk {risk}, forecast {vote.N("cover")}, pending {book.N("pending")}");
    }
}

static void PriorOrders()
{
    const string other="liaodong>"+Buyer;
    Record Bid(int day, string mode, int delay, string stage, bool bridge)
    {
        var w=Pair(mode,71,secondDay:day,delay:delay);
        var opening=w.Conservation();
        w.AdvanceTo(day);
        var rows=w.ReadWorldDay().Rows;
        var first=rows[Ticket];
        var next=rows[Prefix+other];
        var vote=rows["grain_choice/"+other];
        long stock=rows["local/"+Buyer].N("emergency_days");
        long posted=first.N("order_sent_day");
        long outstanding=first.N("delivered_day")>0 && first.N("delivered_day")<day?0:first.N("requested");
        Check(first.S("stage")==stage && first.N("ordered_day")==1 && first.N("requested")==4 &&
            posted==(delay>=day?0:1+delay) && next.N("ordered_day")==day &&
            next.N("pending_at_bid")==outstanding &&
            rows["granary/"+Buyer].N("pending")==next.N("requested")+
                (first.N("delivered_day")==day?0:outstanding),
            $"Lost a pending order or counted a remittance twice D{day} {mode}");
        Check(bridge==(posted>0 && posted+33>=day && posted+33<=day+stock) &&
            vote.N("cover")==next.N("covered_days") &&
            (bridge ? vote.N("cover")>stock : vote.N("cover")==stock),
            $"Wrong coverage at D{day} {mode} posted {posted}, pantry {stock}, forecast {vote.N("cover")}");
        Conserved(w,opening);
        Console.WriteLine($"PASS D{day} {stage}, posted {posted}, pantry {stock}, forecast {vote.N("cover")}, held {outstanding}");
        return vote;
    }

    Bid(2,"rich",2,"await_letter",false);
    var shipped=Bid(19,"rich",0,"cargo",true);
    var refused=Bid(19,"depleted",0,"decline",true);
    Check(shipped.Text.SequenceEqual(refused.Text) && shipped.Numbers.SequenceEqual(refused.Numbers) &&
        shipped.Refs.SequenceEqual(refused.Refs),"Unheard seller response changed the second buyer decision");
    Bid(19,"rich",12,"order",false); // Posted too late for an uninterrupted supply.
    Bid(34,"rich",0,"remit",true);   // Due tonight, still pending at signing.
    Bid(35,"rich",0,"remit",false);  // Received, only the payment still travels.
    Bid(35,"late",0,"decline",false); // Overdue. No local receipt or refund yet.
    Bid(35,"rich",5,"cargo",true);   // Later posting, still within the known schedule.
}

// Enough food for two months but insufficient to reach the next harvest.
// Ordinary correspondence would arrive after the first uncovered meal.
static void Seasonal()
{
    var active=Pair("seasonal");
    var opening=active.Conservation();
    var other=Pair("unlicensed");
    var full=Pair("full");
    foreach(var world in new[]{active,other,full})world.AdvanceTo(1);
    var rows=active.ReadWorldDay().Rows;
    var book=rows["granary/"+Buyer];
    var local=rows["local/"+Buyer];
    Check(local.N("grain_after_ration")>=2*active.State.Accounts[Buyer].Need && local.N("harvest_gap")>0 &&
        rows.ContainsKey(Ticket),"Uncovered pre-harvest meals beyond two months did not trigger a bid");
    var bid=rows[Ticket];
    Check(bid.N("requested")==4 && bid.N("max_unit_price")==2 && bid.N("buying_budget")>=8 &&
        bid.N("buying_budget")<2*bid.N("food_need") && bid.N("escrow")==8 &&
        bid.N("covered_days")<bid.N("ordinary_days") && book.N("pending")==4 &&
        bid.N("urgent_need")==0 && book.N("seek")==0 && book.N("bridge_seek")==bid.N("food_need")-4,
        "A distant gap cut the affordable lot price, spent storage twice or became an emergency");
    Check(bid.Numbers.SequenceEqual(Order(other).Numbers) && bid.Text.SequenceEqual(Order(other).Text),
        "Unheard licence changed the seasonal bid");
    Check(!full.ReadWorldDay().Rows.ContainsKey(Ticket),"Overfilled storage committed more stock");
    active.AdvanceTo(18);other.AdvanceTo(18);
    Check(Order(active).N("grain")==4 && Order(active).N("urgent_request")==0 &&
        Order(other).S("mandate_refusal")=="license" && Order(other).N("escrow")==8,
        "Seasonal bid bypassed ordinary stock or licence");
    active.AdvanceTo(34);other.AdvanceTo(34);
    Check(Order(active).N("delivered_day")==34 && Order(other).N("refund")==8 &&
        other.ReadWorldDay().Rows["granary/"+Buyer].N("purchased")==0,
        "Lost delivery or spent a refusal");
    Conserved(active,opening);
    Console.WriteLine($"PASS seasonal gap {local.N("harvest_gap")}, funded 4 at 2, licence refusal and actual delivery");
}

// With one known route, the supplier needs 67 meals for an ordinary
// replacement. A sale from the former two-month margin is no longer safe.
static void SellerProtection()
{
    var supplier=Pair("reserved");
    supplier.AdvanceTo(1);
    var rows=supplier.ReadWorldDay().Rows;
    var store=rows["granary/"+Seller];
    long stock=rows["local/"+Seller].N("grain_after_ration");
    Check(stock>2*supplier.State.Accounts[Seller].Need && store.N("replacement_days")==67 &&
        store.N("replacement_reserve")>stock && store.N("sale")==0,
        "An urgent offer could consume grain before the seller could replenish");

    // Isolate a seller's review of the same delivered letter. A provisional
    // refusal on the reverse service is private until the refund arrives.
    var w=Pair("rich");
    w.AdvanceTo(17);
    var review=typeof(World).GetMethod("ReviewGrainMandate",
        System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
        .CreateDelegate<Action<int,WorldState,DomainState,Record>>(w);
    foreach(int receiptDay in new[]{0,17,18})
    {
        bool refunded=receiptDay!=0;
        var frame=w.ReadWorldDay();
        var bid=frame.Rows[Ticket];
        var reverse=frame.Row(Prefix+Buyer+">"+Seller);
        reverse.Text["buyer"]=Seller;
        reverse.Text["seller"]=Buyer;
        reverse.Text["stage"]=refunded?"refunded":"decline";
        reverse.Numbers["ordered_day"]=2;
        reverse.Numbers["refunded_day"]=receiptDay;
        reverse.Numbers["held_silver"]=refunded?0:8;
        review(18,w.State,frame,bid);
        Check(receiptDay==17 ? bid.N("offered")==4 && bid.S("mandate_refusal")=="" :
            bid.N("offered")==0 && bid.S("mandate_refusal")=="reverse_purchase",
            "An unheard refusal released the opposite claim or a returned escrow froze trade");
    }
    Console.WriteLine("PASS supplier reserve, opposing subscription held until local refund");
}

Presentation.CheckReturn();
if (args.Contains("presentation")) return;
Seasonal();
SellerProtection();
SameDayOrders();
PriorOrders();
Default();
Constraints();
MissedService(true,2);
MissedService(true,18);
MissedService(false,1);
