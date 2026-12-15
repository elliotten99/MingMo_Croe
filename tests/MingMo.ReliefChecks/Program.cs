using MingMo.Core;

internal static class ReliefChecks
{
    const int Day = World.SecondsPerDay;
    const string A = "jianghuai", B = "shuntian", Mid = "north_china";
    const string Cash = "v5/food_relief_silver", Stock = "v5/food_relief_grain";
    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void Conserved(World world, Record initial)
    {
        var now = world.Conservation();
        Check(now.N("silver") == initial.N("silver"), "silver custody diverged at "+world.ElapsedSeconds);
        Check(now.N("grain")+now.N("consumed") == initial.N("grain")+now.N("produced"),
            "food custody diverged at "+world.ElapsedSeconds);
    }

    static DomainRule[] Rules() => new DomainRule[] {
        new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
        new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
        new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
        new("history","history/1",History.Initial,History.Plan),
        new("polities","polities/2",Polities.Initial,Polities.Plan),
        new("economy","economy/1",Economy.Initial,Economy.Plan),
        new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
    };

    static World Corridor(string mode = "", string save = null)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        // This controlled fixture supplies its own travel times.
        options.Parameters["v5/atlas"].Numbers["enabled"]=0;
        var opening = Geography.Create(options);
        foreach (var region in opening.Regions.Values) region.MarketContacts.Clear();
        foreach (var (from,to) in new[]{(A,Mid),(Mid,A),(Mid,B),(B,Mid)})
        {
            opening.Regions[from].MarketContacts.Add(to);
            opening.Routes[from+">"+to].TravelDays = 2;
        }
        opening.Regions[A].Grain = mode=="empty" ? 0 : 800;
        opening.Regions[Mid].Grain = 0;
        opening.Regions[B].Grain = 0;
        opening.Regions[B].Silver = 0;
        options.Parameters["v5/debt/arrears"] = new Record {
            Text = { ["claim"]="arrears", ["route"]=B+">"+Mid, ["from"]=B, ["to"]=Mid },
            Numbers = { ["due_day"]=133, ["silver"]=500 }
        };
        if (mode == "delay") options.Parameters["v5/closure/river"] = new Record {
            Text = { ["corridor"]=opening.Routes[Mid+">"+B].Corridor },
            Numbers = { ["from"]=140L*Day+123, ["until"]=148L*Day+123 }
        };
        if (mode == "narrow") opening.Routes[A+">"+Mid].Capacity = opening.Routes[Mid+">"+A].Capacity = 2;
        return save == null ? new World(opening, options, Rules()) : World.Load(save, opening, options, Rules());
    }

    static bool Aid(FlowPool f) => f.Kind == "trade" && f.Authorization.StartsWith("food_relief_quote/",StringComparison.Ordinal);
    static void Probe()
    {
        var w = Game.OpenNew(new WorldOptions(), Game.WorldBaseline);
        var init = w.Conservation();
        for(int day=120;day<=240;day+=30)
        {
            w.AdvanceTo(day);
            var s = w.State;
            Conserved(w,init);
            var grants = s.FlowPools.Values.Where(f => f.Kind=="relief" && f.Purpose=="food_relief" && f.Status=="settled");
            var goods = s.FlowPools.Values.Where(Aid);
            var arrived = goods.Where(f=>f.Status=="settled");
            var tickets = s.Domains[World.DayFrame].Rows.Where(p=>p.Key.StartsWith("granary/order/",StringComparison.Ordinal)
                && p.Value.S("purpose")=="food_relief").Select(p=>p.Value);
            long escrow = tickets.Sum(t=>t.N("escrow"));
            var stages = tickets.GroupBy(t=>t.S("stage")).Select(g=>$"{g.Key} {g.Count()}");
            var c = w.Conservation();
            long issues = s.Accounts.Values.Sum(a=>a.N("v5/relief_issued_total"));
            Console.WriteLine($"D{day} grants {grants.Sum(p=>p.Silver)}, unspent {c.N("food_relief_silver")}, escrow {escrow}, paid or in freight {goods.Sum(p=>p.Silver)}, arrived {arrived.Sum(p=>p.Grain)}, issued {issues}, stock {c.N("food_relief_grain")}, 2-hop deliveries {arrived.Count(p=>p.Route.Count==2)}");
            Console.WriteLine("  "+string.Join(", ",stages));
            foreach (var site in s.Accounts.Values.Where(a=>a.Numbers.ContainsKey(Cash)))
            {
                long remitted = grants.Where(p=>p.Destination==site.Id).Sum(p=>p.Silver);
                long held = tickets.Where(t=>t.S("buyer")==site.Id).Sum(t=>t.N("escrow"));
                long spent = goods.Where(p=>p.Destination==site.Id).Sum(p=>p.Silver);
                long delivered = arrived.Where(p=>p.Destination==site.Id).Sum(p=>p.Grain);
                Check(remitted==site.N(Cash)+held+spent && delivered==site.N(Stock)+site.N("v5/relief_issued_total"),
                    "misattributed public purchase in "+site.Id);
            }
            Check(grants.Sum(p=>p.Silver)==c.N("food_relief_silver")+escrow+goods.Sum(p=>p.Silver),"grant residual");
            Check(arrived.Sum(p=>p.Grain)==issues+c.N("food_relief_grain"),"aid stock residual");
        }
    }

    static Record Order(World world) => world.ReadWorldDay().Rows
        .Where(p=>p.Key.StartsWith("granary/order/",StringComparison.Ordinal) &&
            p.Value.S("purpose")=="food_relief" && p.Value.S("buyer")==B)
        .Select(p=>p.Value).SingleOrDefault();
    static long Received(WorldState s) => s.FlowPools.Values.Where(f=>f.Kind=="relief" && f.Purpose=="food_relief" &&
        f.Destination==B && f.Status=="settled").Sum(f=>f.Silver);

    static void Relay()
    {
        var w = Corridor();
        var initial = w.Conservation();
        w.AdvanceTo(120);
        var s = w.State;
        long grants = Received(s);
        Console.WriteLine($"D120 {B} food grants {grants}, ordinary {s.Accounts[B].Silver}, reserved {s.Accounts[B].N(Cash)}");
        Check(grants>0, "missing treasury grant");
        Check(s.Accounts[B].N(Cash)==grants, "relief became ordinary cash before a readable local return");
        var blocked = Corridor(save:w.Save());
        foreach (var note in s.SignalPools.Values.Where(n => n.Recipient=="region:"+B &&
            n.Topic=="relief_arrived" && n.Status=="pending" && n.Values.S("purpose")=="food_relief"))
            blocked.WithholdStatistic(note.Id,"withhold/"+note.Id);

        w.AdvanceTo(121);
        Check(Order(w)==null && w.ReadWorldDay().Rows["relief/"+B].N("available")==0,
            "a settlement notice substituted for readable authority");
        w.AdvanceTo(124);
        var direct = Order(w);
        Check(direct.S("stage")=="inbox" && direct.S("seller")==Mid && direct.N("inquiry_day")==122 &&
            direct.N("offered")==0 && direct.S("via")=="", "buyer knew the broker's supplier");
        w.AdvanceTo(132);
        var reply = Order(w);
        Check(reply.N("broker_received")==124 && reply.N("forwarded_day")==125 &&
            reply.N("inquiry_received")==127 && reply.N("quoted_day")==128 && reply.N("heard_day")==132 &&
            reply.S("seller")==A && reply.S("via")==Mid && reply.N("ordered_day")==0,
            "referral, quote or reply skipped its passage");
        long price = reply.N("unit_price");
        long escrow = Math.Min(reply.N("offered"), grants/price)*price;
        long sign = 132L*Day+36000;
        w.AdvanceToSecond(sign-1);
        Conserved(w,initial);
        var before = w.State.Accounts[B];
        w.AdvanceToSecond(sign);
        var buyer = w.State.Accounts[B];
        Check(escrow>0 && before.N(Cash)-buyer.N(Cash)==escrow && buyer.Silver==before.Silver &&
            w.Conservation().N("grain_escrow")==escrow, "signing used general cash or a later grant");
        Conserved(w,initial);
        w = Corridor(save:w.Save());
        w.AdvanceTo(137);
        var market = Order(w);
        Check(market.N("broker_day")==137 && market.N("dispatched_day")==0 &&
            w.ReadWorldDay().Rows["due/arrears"].N("funded")<500, "ordinary creditor drew on the relief account");
        var seller = w.State.Accounts[A];
        var phase = w.CommitDayPhase(138,"P1", w.DayPhaseToken());
        w.CommitDayPhase(138,"P2",phase.ResultToken);
        w.CommitDayPhase(138,"P2",phase.ResultToken);
        var sent = Order(w);
        var cargo = w.State.FlowPools[sent.S("goods")];
        Check(Aid(cargo) && cargo.Silver==escrow && cargo.Route.SequenceEqual(new[]{A+">"+Mid,Mid+">"+B}) &&
            cargo.ReturnRoute.SequenceEqual(new[]{B+">"+Mid,Mid+">"+A}) && sent.N("escrow")==0 &&
            seller.Grain==w.State.Accounts[A].Grain+cargo.Grain+w.ReadDailyHouseholdRation(A).N("consumed"),
            "sale was not backed by one physical dispatch");
        Conserved(w,initial);
        w.AdvanceToSecond(142L*Day-1);
        Check(w.State.Accounts[B].N(Stock)==0 &&
            w.ReadWorldTime().Rows["route/granary/"+sent.S("out")].N("remaining")==1,"food spendable in transit");
        w.AdvanceTo(142);
        buyer = w.State.Accounts[B];
        Check(Order(w).N("delivered_day")==142 && buyer.N(Stock)==cargo.Grain && buyer.Grain==0 &&
            buyer.N("v5/relief_issued_total")==0, "a report or a commercial booking displaced receipt");
        w.AdvanceToSecond(142L*Day+43200-1);
        Check(w.State.Accounts[B].N(Stock)==cargo.Grain,"early meal");
        w.AdvanceToSecond(142L*Day+43200);
        var fed = w.State.Accounts[B];
        long issued = fed.N("v5/relief_issued_today");
        Check(issued>0 && fed.Consumed-buyer.Consumed==issued && fed.N(Stock)+issued==cargo.Grain,
            "noon relief did not match the household debit");
        Conserved(w,initial);
        w.AdvanceTo(145);
        Check(w.ReadDailyHouseholdRation(B).N("relief_grain")==0 && Order(w).N("held_silver")==escrow,
            "ration repeated or seller paid before return");
        long cash = w.State.Accounts[A].Silver;
        w.AdvanceTo(146);
        Check(Order(w).N("paid_day")==146 && w.State.Accounts[A].Silver==cash+escrow, "missing payment");
        w.AdvanceTo(150);
        blocked.AdvanceTo(150);
        Conserved(w,initial);
        Conserved(blocked,initial);
        var denied = blocked.State;
        var paid = w.State;
        Console.WriteLine($"D150 withheld {B} stock {denied.Accounts[B].N(Stock)}, grants {Received(denied)}, reserved {denied.Accounts[B].N(Cash)}, issued {denied.Accounts[B].N("v5/relief_issued_total")}, other trade {denied.FlowPools.Values.Count(Aid)}");
        Check(Order(blocked)==null && denied.Accounts[B].N(Cash)==Received(denied) &&
            denied.Accounts[B].N("v5/relief_issued_total")==0 && !denied.FlowPools.Values.Any(f => f.Destination == B && Aid(f)),
            "without the local return an appropriation was used");
        Check(paid.Accounts[B].Consumed-denied.Accounts[B].Consumed==cargo.Grain &&
            paid.Accounts[B].N(Cash)==Received(paid)-escrow && paid.Accounts[B].N(Stock)==0 &&
            paid.Batches[5].PostedFlows.Count(id=>id==cargo.Id)==1,
            "month end replayed or lost a relief receipt");
        Console.WriteLine($"D122 inquiry → D125 referral → D128 quote → D132 received → D133 escrow {escrow} → D138 cargo {cargo.Grain} → D142 delivered → D143 first meal → D146 paid. D150 extra food consumed {cargo.Grain}, withheld 0");
    }

    static void Delay()
    {
        var w = Corridor("delay");
        var initial = w.Conservation();
        w.AdvanceTo(142);
        var cargo = Order(w);
        var route = "route/granary/"+cargo.S("out");
        var current = w.ReadWorldTime().Rows[route];
        Check(cargo.S("stage")=="cargo" && current.S("state")=="stopped" && current.N("leg")==1 &&
            current.N("leg_elapsed")==123 && w.State.Accounts[B].N(Stock)==0,
            "earlier notice or passed first section bypassed a closure on the second section");
        Conserved(w,initial);
        w = Corridor("delay",w.Save());
        w.AdvanceToSecond(150L*Day-1);
        Check(w.ReadWorldTime().Rows[route].N("remaining")==1 && w.State.Accounts[B].N(Stock)==0,
            "cargo credited before its last second");
        w.AdvanceTo(150);
        Check(Order(w).N("delivered_day")==150 && w.State.Accounts[B].N(Stock)==cargo.N("grain") &&
            w.State.Accounts[B].N("v5/relief_issued_total")==0,
            "month-end delivery retroactively fed residents or entered untagged stock");
        w.AdvanceTo(154);
        Check(Order(w).N("paid_day")==154 && w.State.Accounts[B].N("v5/relief_issued_total")==cargo.N("grain"),
            "late remittance or food issue lost after rollover");
        Conserved(w,initial);
        Console.WriteLine("D140 + 123 s river closure lasting 8 days, food D150, payment D154");
    }

    static void Narrow()
    {
        var w = Corridor("narrow");
        var initial = w.Conservation();
        w.AdvanceTo(132);
        Record cargo;
        do
        {
            w.AdvanceTo(w.Day+1);
            cargo = Order(w);
        } while (w.Day<180 && (cargo==null || cargo.N("dispatched_day")==0));
        Check(cargo!=null, "missing narrow-corridor quote");
        Console.WriteLine($"D{w.Day} stage {cargo.S("stage")} offer {cargo.N("offered")}, wanted {cargo.N("requested")}, shipped {cargo.N("grain")}, unspent {cargo.N("escrow")}");
        Check(cargo.N("requested")>1 && cargo.N("grain")==1 && cargo.N("escrow")>0 &&
            w.ReadWorldDay().Rows["road/"+A+">"+Mid].N("new_load")==1 &&
            w.ReadWorldDay().Rows["road/"+Mid+">"+A].N("new_load")==1,
            "cargo competed incorrectly with the return courier");
        int delivery = w.Day+4;
        w.AdvanceTo(delivery-1);
        var before = w.State.Accounts[B];
        w.AdvanceTo(delivery);
        var receipt = Order(w);
        var state = w.State;
        Check(receipt.N("refund")==cargo.N("escrow") && receipt.N("refunded_day")==delivery &&
            state.Accounts[B].N(Cash)==Received(state)-cargo.N("silver") &&
            state.Accounts[B].N(Cash)-before.N(Cash)==receipt.N("refund") &&
            state.Accounts[B].Silver==before.Silver, "unused escrow became ordinary cash or silently disappeared");
        Conserved(w,initial);
        Console.WriteLine($"Corridor room 2, shipped {cargo.N("grain")}, refunded {receipt.N("refund")} into grant");
    }

    static void NoSupply()
    {
        var w = Corridor("empty");
        var initial = w.Conservation();
        w.AdvanceTo(142);
        var reply = Order(w);
        var s = w.State;
        Check(reply.S("stage")=="unavailable" && reply.N("offered")==0 && !s.FlowPools.Values.Any(f => f.Destination == B && Aid(f)) &&
            s.Accounts[B].N(Cash)==Received(s) && s.Accounts[B].N(Stock)==0,
            "a fiscal commitment manufactured food without a seller");
        Conserved(w,initial);
        Console.WriteLine("No available stock, no sale, received appropriation remains reserved");
    }

    static void Main(string[] args)
    {
        if (args.Contains("probe")) { Probe(); return; }
        if (args.Length==0 || args.Contains("relay")) Relay();
        if (args.Length==0 || args.Contains("delay")) Delay();
        if (args.Length==0 || args.Contains("empty")) NoSupply();
        if (args.Length==0 || args.Contains("narrow")) Narrow();
    }
}
