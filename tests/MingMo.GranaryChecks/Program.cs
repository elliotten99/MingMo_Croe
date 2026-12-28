using MingMo.Core;

internal static class GranaryChecks
{
    const int Day = World.SecondsPerDay;
    const string A = "songjiang", B = "suzhou", Out = A+">"+B, Back = B+">"+A;
    const string Ticket = "granary/order/"+Out, Journey = "route/granary/"+Out;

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

    // This suite exercises the correspondence, signed return and expiry cuts.
    // GrainMandateChecks covers the funded one-letter alternative.
    static WorldOptions OrdinaryInquiry() => new WorldOptions {
        Parameters = { ["economy"] = new Record { Numbers = { ["grain_mandates_enabled"] = 0 } } }
    };

    static void Opening()
    {
        ObserveOrders(Game.OpenNew(OrdinaryInquiry(), Game.WorldBaseline), true);
        // Same terrain service, but isolate a nearby shortage with a funded buyer.
        ObserveOrders(Pair("mapped"), false);
    }

    static void ObserveOrders(World world, bool unmodified)
    {
        var first = world.Conservation();
        var map = world.ReadWorldMap().Rows;
        Check(map["map"].N("enabled") == 1, "opening requires terrain schedules");
        var answered = new HashSet<string>();
        var expired = new HashSet<string>();
        int paid = 0, signed=0;
        // Follow the first month's inquiries through the second close. A seller's
        // positive quote can still expire before an order could return.
        for (int day=1; day<=60; day++)
        {
            world.AdvanceTo(day);
            Conserved(world, first);
            var rows = world.ReadWorldDay().Rows;
            foreach (var pair in rows.Where(p => p.Key.StartsWith("granary/order/", StringComparison.Ordinal)))
            {
                var o = pair.Value;
                string buyer = o.S("buyer"), seller = o.S("seller");
                if (o.N("inquiry_day") == 0 || o.N("inquiry_day") >= 30) continue;
                if (o.N("heard_day")>0 && (buyer == "shuntian" || buyer == "liaodong")) answered.Add(buyer);
                long outward = map["edge/"+o.S("out")].N("service_days");
                long back = map["edge/"+o.S("back")].N("service_days");
                void After(string field, string previous, long minimum)
                {
                    if (o.N(field) == 0) return;
                    Check(o.N(previous)>0 && o.N(field)>=o.N(previous)+minimum && o.N(field)<=day,
                        pair.Key+" premature "+field);
                }
                After("inquiry_received","inquiry_day",back);
                After("quoted_day","inquiry_received",1);
                After("heard_day","quoted_day",outward);
                After("ordered_day","heard_day",1);
                After("broker_day","ordered_day",back);
                After("dispatched_day","broker_day",1);
                After("delivered_day","dispatched_day",outward);
                After("paid_day","delivered_day",back);
                Check(o.N("held_silver")==o.N("escrow")+(o.N("paid_day")==0 ? o.N("silver") : 0) &&
                    o.N("requested")*o.N("unit_price")==o.N("escrow")+o.N("refund")+o.N("silver"),
                    "grain escrow mismatch "+pair.Key);
                if (o.N("heard_day")==day)
                    Console.WriteLine($"{seller} to {buyer} heard D{day}, offered {o.N("offered")}, expires D{o.N("expires")}");
                if (o.N("offered")>0 && o.N("heard_day")>0 && o.N("heard_day")+back+2>o.N("expires"))
                {
                    Check(o.N("ordered_day")==0 && o.N("held_silver")==0 && o.N("dispatched_day")==0,
                        "unreachable quote funded "+pair.Key);
                    if (o.S("stage")=="expired" && expired.Add(o.S("quote")))
                        Console.WriteLine($"{seller} to {buyer} heard D{o.N("heard_day")}, earliest dispatch D{o.N("heard_day")+back+2}, expires D{o.N("expires")}");
                }
                if(o.N("ordered_day")==day && buyer=="shuntian" && outward+back+2>30)
                {
                    Check(o.N("held_silver")>0 && o.N("expires")>=day+back+1,"uncovered remote grain offer");
                    signed++;
                }
                if (o.N("dispatched_day")==0) continue;
                var pools = world.State.FlowPools;
                var goods = pools[o.S("goods")];
                Check(goods.Kind=="trade" && goods.Authorization==o.S("quote") && goods.Origin==seller && goods.Destination==buyer && goods.Grain>0 &&
                    goods.Grain==o.N("grain") && goods.Silver==goods.Grain*o.N("unit_price") &&
                    goods.Silver==o.N("silver") && (goods.Status=="settled")== (o.N("delivered_day")>0) &&
                    o.N("held_grain")== (goods.Status=="settled" ? 0 : goods.Grain),
                    "unmatched grain cargo "+pair.Key);
                if (o.N("delivered_day")==0) continue;
                var payment = pools[o.S("payment")];
                Check(payment.Basis==goods.Id && payment.Kind=="payment" && payment.Silver==goods.Silver &&
                    payment.UnderlyingGrain==goods.Grain && (payment.Status=="settled")== (o.N("paid_day")>0),
                    "unmatched grain payment "+pair.Key);
                if (o.N("paid_day")==day)
                {
                    paid++;
                    Console.WriteLine($"{seller} to {buyer}, {goods.Grain} grain for {payment.Silver} silver D{o.N("dispatched_day")} / D{o.N("delivered_day")} / D{day}");
                }
            }
        }
        if (!unmodified)
        {
            Check(paid>0,"no settled nearby supply on terrain schedules");
            return;
        }
        Check(answered.SetEquals(new[]{"shuntian","liaodong"}),"opening deficits did not receive replies");
        Check(signed>0,"No reachable funded request for the opening shortage");
    }

    static void Distance()
    {
        const string lane="shanxi>shuntian", key="granary/order/"+lane;
        var open=Game.OpenNew(OrdinaryInquiry(),Game.WorldBaseline);
        var route=open.ReadWorldMap().Rows["edge/"+lane];
        open.AdvanceTo(18);
        var quote=open.ReadWorldDay().Rows[key];
        Check(quote.N("offered")>0 && quote.N("quoted_day")==18,"missing remote quote");
        long min=quote.N("quoted_day")+route.N("service_days")+2+
            quote.N("inquiry_received")-quote.N("inquiry_day");
        Check(min>quote.N("quoted_day")+30 && quote.N("expires")>=min,"quote unusable when signed");
        open.AdvanceTo(35);
        var order=open.ReadWorldDay().Rows[key];
        Check(order.N("ordered_day")==35 && order.N("escrow")>0 && order.N("dispatched_day")==0,
            "order must remain funded for actual return journey");
        // A later interruption cannot move the seller's deadline.
        var cfg=OrdinaryInquiry();
        cfg.Parameters["v5/closure/outbound"]=new Record {
            Text={["corridor"]=route.S("corridor")},
            Numbers={["from"]=18L*Day+1,["until"]=24L*Day+1}};
        var delayed=Game.OpenNew(cfg,Game.WorldBaseline);
        delayed.AdvanceTo(41);
        var expired=delayed.ReadWorldDay().Rows[key];
        Check(expired.N("expires")==quote.N("expires") && expired.S("stage")=="expired" &&
            expired.N("heard_day")==40 && expired.N("held_silver")==0 && expired.N("ordered_day")==0,
            "closure extended a quote or captured money");
        var resume=Game.Restore(open.Save());
        open.AdvanceTo(52);
        var answer=open.ReadWorldDay().Rows;
        Check(answer["granary/shanxi"].N("sale")==0 && answer[key].N("dispatched_day")==0 &&
            answer[key].S("stage")=="decline","depleted stock was sold after the order arrived");
        // The refusal carries no cargo. Even with no local unloading crew,
        // the courier owes a full return journey before the buyer can spend.
        const string buyer="shuntian";
        long escrow=order.N("escrow");
        var refusal=answer[key];
        Check(refusal.S("buyer")==buyer && refusal.S("seller")=="shanxi" &&
            refusal.S("quote")==quote.S("quote") && quote.S("quote").Length>0 &&
            refusal.N("declined_day")==52 && refusal.N("escrow")==escrow &&
            escrow==order.N("requested")*order.N("unit_price"),"refusal lost the funded quote");
        open.AdvanceTo(67);
        long wallet=open.State.Accounts[buyer].Silver;
        open.AdvanceToSecond(68L*Day-1);
        var letter=open.ReadWorldTime().Rows["route/granary/"+lane];
        Check(letter.S("stage")=="decline" && letter.N("remaining")==1 &&
            letter.N("escrow")==escrow && open.State.Accounts[buyer].Silver==wallet,
            "rejection missed its return schedule or released escrow early");
        open.AdvanceTo(68);
        var refund=open.ReadWorldDay().Rows[key];
        Check(refund.S("stage")=="refunded" && refund.S("quote")==quote.S("quote") &&
            refund.N("leg_arrived_at")==68L*Day && refund.N("refunded_day")==68 &&
            refund.N("refund")==escrow && refund.N("held_silver")==0 && refund.N("escrow")==0 &&
            open.State.Accounts[buyer].Silver==wallet+escrow,"rejection did not return the buyer's escrow");
        open.AdvanceTo(69);
        Check(open.State.Accounts[buyer].Silver==wallet+escrow && refund.N("silver")==0 &&
            refund.N("paid_day")==0 && refund.S("goods")=="" && refund.S("payment")=="",
            "rejection generated a second credit or a sale");
        open.AdvanceTo(100);
        resume.AdvanceTo(100);
        Check(!open.State.FlowPools.Values.Any(f=>f.Authorization==quote.S("quote")),
            "refused quote reused for a transfer");
        Check(open.StateHash()==resume.StateHash(),"long order mismatch after reload");
        Console.WriteLine($"PASS remote quote heard D{order.N("heard_day")}, expiry D{quote.N("expires")}, delayed D{expired.N("heard_day")} refused");
    }

    // Retain the original short-route opening and its no-trade
    // counterfactual to isolate the food effect under that travel calendar.
    static void ShortRoutes()
    {
        var options = new WorldOptions();
        options.Parameters["v5/atlas"] = new Record { Numbers = { ["enabled"] = 0 } };
        var world = Game.OpenNew(options, Game.WorldBaseline);
        var first = world.Conservation();
        world.AdvanceTo(30);
        var s = world.State;
        var arrivals = s.FlowPools.Values.Where(p => p.Kind == "trade" && p.Status == "settled" &&
            (p.Destination == "liaodong" || p.Destination == "shuntian")).ToArray();
        Check(arrivals.Length > 0, "No autonomous supply arrived at either opening deficit despite available stocks, money and roads.");
        foreach (var trip in arrivals)
        {
            var order = s.Domains[World.DayFrame].Rows["granary/order/"+trip.Route.Single()];
            Check(order.N("inquiry_received") < order.N("quoted_day") && order.N("quoted_day") < order.N("heard_day") &&
                order.N("heard_day") < order.N("ordered_day") && order.N("ordered_day") < order.N("broker_day") &&
                order.N("broker_day") < order.N("dispatched_day") && order.N("dispatched_day") < order.N("delivered_day"),
                "inquiry, quote, order or cargo skipped a journey");
            Console.WriteLine($"Day 30, {trip.Origin} to {trip.Destination}, {trip.Grain} grain for {trip.Silver} silver, {trip.Purpose}");
        }
        Conserved(world, first);
        var restored = Game.Restore(world.Save());
        restored.AdvanceTo(60);
        world.AdvanceTo(60);
        Check(world.StateHash() == restored.StateHash(), "unfinished remittance changed on reload");
        Conserved(world, first);
        options.Parameters["economy"] = new Record { Numbers = { ["trade_enabled"] = 0 } };
        var control = Game.OpenNew(options, Game.WorldBaseline);
        control.AdvanceTo(60);
        Check(!control.State.FlowPools.Values.Any(t => t.Kind == "trade"), "ignored market closure");
        foreach (var id in arrivals.Select(t => t.Destination).Distinct())
        {
            long baseline = control.State.Accounts[id].Consumed, actual = world.State.Accounts[id].Consumed;
            Console.WriteLine($"Day 60 {id} food used with trade {actual}, without {baseline}");
            Check(actual > baseline, "real deliveries did not feed local residents");
        }
    }

    // Same seven authorities. Isolate one existing two-day corridor and vary
    // finite assets, permitted contacts or the physical travel calendar.
    static DomainRule[] Rules() => new DomainRule[] {
        new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
        new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
        new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
        new("history","history/1",History.Initial,History.Plan),
        new("polities","polities/2",Polities.Initial,Polities.Plan),
        new("economy","economy/1",Economy.Initial,Economy.Plan),
        new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
    };

    static World Pair(string mode = "", string save = null)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        // Timing experiments use the original travel calendar except the terrain control.
        if (mode != "mapped") options.Parameters["v5/atlas"].Numbers["enabled"]=0;
        var opening = Geography.Create(options);
        foreach (var site in opening.Regions.Values) site.MarketContacts.Clear();
        // The fixed surplus here assumes the seller eats grain at every meal.
        opening.Regions[A].SectorStock["fish"] = 0;
        opening.Regions[A].MarketContacts.Add(B);
        opening.Regions[B].MarketContacts.Add(A);
        opening.Regions[B].Grain = mode == "fed" ? 200 : 0;
        if (mode == "compete")
        {
            const string other = "southeast";
            opening.Regions[A].MarketContacts.Add(other);
            opening.Regions[other].MarketContacts.Add(A);
            opening.Regions[other].Grain = 0;
            opening.Regions[A].Grain = 110;
            opening.Routes[A+">"+other].TravelDays = opening.Routes[other+">"+A].TravelDays = 2;
        }
        if (mode == "poor") opening.Regions[B].Silver = 0;
        if (mode == "empty") opening.Regions[A].Grain = 0;
        if (mode == "stale") opening.Regions[A].Grain = 102;
        if (mode == "blocked") options.BlockedRoutes.Add(Out);
        if (mode == "unknown") opening.Regions[B].MarketContacts.Clear();
        if (mode == "narrow") opening.Routes[Out].Capacity = opening.Routes[Back].Capacity = 2;
        if (mode == "unlicensed") options.Parameters["economy"] =
            new Record { Numbers = { ["temporary_markets_enabled"] = 0 } };
        if (mode == "due")
            options.Parameters["v5/debt/first"] = new Record {
                Text = { ["claim"]="prior", ["route"]=Back, ["from"]=B, ["to"]=A },
                Numbers = { ["due_day"]=7, ["silver"]=opening.Regions[B].Silver }
            };
        if (mode == "ship" || mode == "deliver" || mode == "remit")
        {
            opening.Routes[Back].TravelDays = mode == "ship" ? 9 : 6;
            opening.Routes[Out].TravelDays = mode == "ship" ? 8 : mode == "deliver" ? 7 : 4;
        }
        // A licensed seller still needs a real surplus after reserving
        // resident meals through the first crop. The other branch keeps
        // precisely the original stock and should withhold a normal offer.
        // One month of meals covers the closed corridor, not the signing
        // or the return trip. Keep the original empty buyer as a control.
        if (mode == "monthly-stocked") opening.Regions[B].Grain = opening.Regions[B].NeedPerMonth;
        bool surplus = mode == "monthly" || mode == "monthly-stocked";
        if (surplus) opening.Regions[A].Grain = 270;
        bool report = surplus || mode == "monthly-low";
        if (report || mode == "licensed") opening.Polities["ming"].Seat = A;
        if (report || mode == "stopped" || mode == "expired")
        {
            long from = report ? 0 : mode == "stopped" ? 10L*Day+42 : 7L*Day+17;
            long until = report ? 30L*Day : mode == "stopped" ? from+600 : 36L*Day;
            options.Parameters["v5/closure/test"] = new Record {
                Text = { ["corridor"] = opening.Routes[Out].Corridor },
                Numbers = { ["from"] = from, ["until"] = until }
            };
        }
        return save == null ? new World(opening, options, Rules()) : World.Load(save, opening, options, Rules());
    }

    static Record Order(World world) => world.ReadWorldDay().Rows[Ticket];

    static void Handovers()
    {
        var w = Pair();
        var first = w.Conservation();
        var start = w.State.Accounts;
        w.AdvanceTo(6);
        var seen = Order(w);
        Check(seen.N("heard_day") == 6 && seen.N("offered") == 4 && seen.S("channel") == "temporary_market" &&
            seen.N("ordered_day") == 0, "emergency trade must wait for actual notice");
        long at = 6L*Day + 10*3600;
        w.AdvanceToSecond(at-1);
        Check(w.State.Accounts[B].Silver == start[B].Silver && !w.ReadWorldTime().Rows.ContainsKey(Journey),
            "signed order leaked before its time");
        w.AdvanceToSecond(at);
        Check(w.State.Accounts[B].Silver == start[B].Silver-8 && w.Conservation().N("grain_escrow") == 8 &&
            w.ReadWorldTime().Rows[Journey].S("stage") == "signed", "no prior custody");
        Conserved(w, first);
        w = Pair(save:w.Save());
        w.AdvanceTo(9);
        Check(Order(w).N("broker_day") == 9 && w.State.FlowPools.Count == 0, "instant cargo");
        var p1 = w.CommitDayPhase(10, "P1", w.DayPhaseToken());
        var before = w.State;
        w = Pair(save:w.Save());
        w.CommitDayPhase(10, "P2", p1.ResultToken);
        w.CommitDayPhase(10, "P2", p1.ResultToken);
        var sent = Order(w);
        string goods = sent.S("goods");
        var shipment = w.State.FlowPools[goods];
        Check(shipment.Status == "in_transit" && shipment.Load == 4 && sent.N("escrow") == 0 &&
            before.Accounts[A].Grain == w.State.Accounts[A].Grain + shipment.Grain + w.ReadDailyHouseholdRation(A).N("consumed"),
            "ration and dispatch did not debit the same stock once");
        Conserved(w, first);
        w.AdvanceToSecond(12L*Day-1);
        Check(w.ReadWorldTime().Rows[Journey].N("remaining") == 1 && w.State.Accounts[B].Grain == 0,
            "goods spendable early");
        w.AdvanceTo(12);
        var arrival = Order(w);
        string payment = arrival.S("payment");
        Check(w.State.Accounts[B].Grain == 4 && w.ReadDailyHouseholdRation(B).N("consumed") == 0 &&
            w.State.Accounts[A].Silver == start[A].Silver && w.State.FlowPools[payment].Basis == goods,
            "arrival erased hunger or paid seller before money returned");
        w.AdvanceTo(13);
        long eaten = w.ReadDailyHouseholdRation(B).N("consumed");
        Check(eaten > 0 && w.State.Accounts[B].Grain+eaten == 4, "delivery missing from subsequent meal");
        w.AdvanceTo(14);
        Check(w.State.Accounts[A].Silver == start[A].Silver+8 && Order(w).N("paid_day") == 14,
            "seller was not paid after return trip");
        w.AdvanceTo(30);
        var batch = w.State.Batches[1];
        foreach (var ticket in new[]{goods, payment})
            Check(batch.PostedFlows.Count(id => id == ticket) == 1 && batch.SettledFlows.Count(id => id == ticket) == 1 &&
                w.State.FlowPools[ticket].BatchId == batch.Id, "month repeated or lost transfer");
        var signed = batch.Facts["settlement"].Single(f => f.Topic == "grain_order_accepted" && f.Basis == shipment.Authorization);
        Check(signed.Refs.Contains(goods) && signed.N("dispatched_day") == 10 && signed.N("arrived_day") == 0 &&
            signed.N("heard_day") == 6 && signed.N("ordered_day") == 7, "lost signed terms at monthly close");
        Check(batch.Facts["settlement"].Count(f => f.Topic == "sale_inventory_basis" && f.Basis == goods) == 1 &&
            batch.Facts["settlement"].Count(f => f.Topic == "commodity_margin_settled" && f.Basis == payment) == 1 &&
            w.State.Accounts[B].Consumed == 4, "cost or meal duplicated at month close");
        Conserved(w, first);
        var uninterrupted = Pair();
        uninterrupted.AdvanceTo(30);
        Check(uninterrupted.StateHash() == w.StateHash(), "replay changed a purchase");
    }

    static void Constraints()
    {
        foreach (string mode in new[]{"blocked","poor","empty","unknown","due","fed","unlicensed"})
        {
            var w = Pair(mode);
            var first = w.Conservation();
            w.AdvanceTo(18);
            Check(!w.State.FlowPools.Values.Any(t => t.Kind == "trade") && w.Conservation().N("grain_escrow") == 0,
                "unexpected procurement in "+mode);
            Conserved(w, first);
        }
        var narrow = Pair("narrow");
        var totals = narrow.Conservation();
        long wallet = narrow.State.Accounts[B].Silver;
        narrow.AdvanceTo(10);
        var order = Order(narrow);
        Check(order.N("held_grain") == 1 && order.N("escrow") == 6 &&
            narrow.ReadWorldDay().Rows["granary/"+B].N("pending") == 4, "return berth or pending short delivery double counted");
        Conserved(narrow, totals);
        narrow.AdvanceTo(12);
        Check(Order(narrow).N("refund") == 6 && narrow.State.Accounts[B].Silver == wallet-2 &&
            narrow.State.Accounts[B].Grain == 1, "partial shipment refund");
        Conserved(narrow, totals);
        var shared = Pair("compete");
        var sharedOpening = shared.Conservation();
        shared.AdvanceTo(10);
        var sales = shared.State.FlowPools.Values.Where(p => p.Kind == "trade" && p.Origin == A).ToList();
        Check(sales.Count == 2 && sales.Sum(t => t.Grain) == 5 && sales.Min(t => t.Grain) == 2 &&
            shared.State.Accounts[A].Grain == 90, "competing requests overran one physical surplus");
        shared.AdvanceTo(14);
        Conserved(shared, sharedOpening);
        foreach (string mode in new[]{"stale","expired"})
        {
            var w = Pair(mode);
            var opening = w.Conservation();
            w.AdvanceTo(mode == "expired" ? 41 : 12);
            Check(Order(w).N("refund") == 8 && Order(w).N("held_silver") == 0 &&
                !w.State.FlowPools.Values.Any(t => t.Kind == "trade"), "unfunded or expired shipment in "+mode);
            Conserved(w, opening);
        }
    }

    static void Closure()
    {
        var w = Pair("stopped");
        w.AdvanceToSecond(10L*Day+100);
        var stopped = w.ReadWorldTime().Rows[Journey];
        Check(stopped.N("elapsed") == 42 && stopped.N("stopped") == 58 && stopped.S("state") == "stopped",
            "closed seconds credited as travel");
        w = Pair("stopped", w.Save());
        w.AdvanceToSecond(12L*Day+599);
        Check(w.ReadWorldTime().Rows[Journey].N("remaining") == 1 && w.State.Accounts[B].Grain == 0,
            "delay lost on resume");
        w.AdvanceTo(13);
        Check(Order(w).N("delivered_day") == 13 && w.State.Accounts[B].Grain == 4,
            "receipt did not wait for delayed physical handover");
    }

    static void Reports()
    {
        var low = Pair("monthly-low");
        low.AdvanceTo(30);
        var shortBook=low.ReadWorldDay().Rows["granary/"+A];
        Check(shortBook.N("routine_sale")==0 && shortBook.N("sale")>0 &&
            low.State.SignalPools.Values.Single(o=>o.Topic=="regional_offer" && o.Source=="region:"+A &&
                o.Recipient=="region:"+B).Values.N("grain")==0, "advertised pre-harvest reserve as ordinary surplus");
        low.AdvanceTo(33);
        Check(!low.ReadWorldDay().Rows.ContainsKey(Ticket), "created unsecured order");
        RegionalOrder("monthly", false);
        RegionalOrder("monthly-stocked", true);
    }

    static void RegionalOrder(string mode, bool staffed)
    {
        const string signature = "grain_signed/"+Out;
        var w = Pair(mode);
        var first = w.Conservation();
        w.AdvanceTo(30);
        var note = w.State.SignalPools.Values.Single(o => o.Topic == "regional_offer" &&
            o.Source == "region:"+A && o.Recipient == "region:"+B);
        var withheld = Pair(mode, w.Save());
        withheld.WithholdStatistic(note.Id, "block-grain-offer");
        w.AdvanceTo(32);
        var snapshot = w.State;
        var received = snapshot.SignalPools[note.Id];
        long cash = snapshot.Accounts[B].Silver;
        Check(snapshot.Accounts[B].Grain == 0, "the closure reserve removed the buyer's need");
        Check(received.Status == "received" && received.Values.N("post_received_day") == 32 &&
            received.Values.N("post_readable_day") == 33 && received.Values.N("grain") == 15 &&
            received.Values.N("unit_price") == 2 && !w.ReadWorldDay().Rows.ContainsKey(Ticket),
            "missing quote or received quote used the same day");
        long at = 32L*Day+10*3600;
        w.AdvanceToSecond(at-1);
        Check(w.State.Accounts[B].Silver == cash && !w.ReadWorldTime().Rows.ContainsKey(Journey) &&
            w.Conservation().N("grain_escrow") == 0, "regional order signed early");
        w.AdvanceToSecond(at);
        if (staffed)
            Check(w.State.Accounts[B].Silver == cash-30 && w.Conservation().N("grain_escrow") == 30 &&
                w.ReadWorldTime().Rows[Journey].S("stage") == "signed", "unfunded regional signature");
        else
            Check(w.State.Accounts[B].Silver == cash && w.Conservation().N("grain_escrow") == 0 &&
                !w.ReadWorldTime().Rows.ContainsKey(Journey), "unsigned order took cash or carriage");
        Conserved(w, first);
        w.AdvanceTo(33);
        withheld.AdvanceTo(33);
        Check(!withheld.ReadWorldDay().Rows.ContainsKey(Ticket) &&
            withheld.State.Accounts[B].Silver == cash && withheld.Conservation().N("grain_escrow") == 0,
            "withheld letter committed money at signing");
        var rows = w.ReadWorldDay().Rows;
        var book = rows["granary/"+B];
        var local = rows["local/"+B];
        var order = Order(w);
        Check(order.S("quote") == note.Id && order.N("heard_day") == 32, "lost regional letter");
        if (staffed)
        {
            var signed = rows[signature];
            Check(order.N("ordered_day") == 33 && order.N("requested") == 15 && order.N("escrow") == 30 &&
                signed.S("authority/account") == B && signed.S("authority/other") == A &&
                signed.S("authority/actor") == "member/"+B+"/factor/1" &&
                signed.N("authority/at") == at && signed.N("authority/amount") == 30,
                "regional letter not used at the next signing");
            w.AdvanceTo(38);
            var arrival = Order(w);
            var delivered = w.State;
            Check(arrival.N("dispatched_day") == 36 && arrival.N("delivered_day") == 38 &&
                delivered.Accounts[B].Grain == 15 && delivered.FlowPools[arrival.S("payment")].Status == "in_transit",
                "goods and payment reached their destinations together");
            w.AdvanceTo(39);
            long prior = w.State.Accounts[A].Silver;
            w.AdvanceTo(40);
            Check(w.State.Accounts[A].Silver == prior+30 && Order(w).N("paid_day") == 40,
                "seller did not receive the remittance on its return");
        }
        else
        {
            Check(local.N("house_care_pool") == 0 && local.N("house_no_food_streak") == 32 &&
                book.N("budget") >= 30 && book.S("refused/"+Out) == "no_signer" &&
                !rows.ContainsKey(signature) && order.N("ordered_day") == 0 && order.N("escrow") == 0 &&
                book.N("pending") == 0, "empty roster signed a visible quote");
        }
        w.AdvanceTo(60);
        withheld.AdvanceTo(60);
        var flows = w.State.FlowPools.Values;
        Check(!withheld.State.FlowPools.Values.Any(p => p.Kind == "trade") &&
            withheld.Conservation().N("grain_escrow") == 0, "withheld letter funded an order");
        if (staffed)
        {
            var goods = flows.Single(p => p.Kind == "trade" && p.Authorization == note.Id);
            var paid = flows.Single(p => p.Kind == "payment" && p.Basis == goods.Id);
            Check(goods.Status == "settled" && goods.Grain == 15 && paid.Status == "settled" &&
                paid.Silver == 30 && paid.Origin == B && paid.Destination == A, "regional delivery or remittance diverged");
        }
        else Check(!flows.Any(p => p.Kind == "trade") && w.State.Accounts[B].Silver == cash,
            "unsigned letter became a purchase");
        Conserved(w, first);
        Conserved(withheld, first);
    }

    static void Boundaries()
    {
        foreach (var pair in new[]{("ship","dispatched_day"), ("deliver","delivered_day"), ("remit","paid_day")})
        {
            var w = Pair(pair.Item1);
            var first = w.Conservation();
            w.AdvanceTo(29);
            var prepared = w.CommitDayPhase(30, "P1", w.DayPhaseToken());
            var replay = Pair(pair.Item1, w.Save());
            replay.CommitDayPhase(30, "P2", prepared.ResultToken);
            replay.CommitDayPhase(30, "P2", prepared.ResultToken);
            w.AdvanceTo(30);
            Check(Order(w).N(pair.Item2) == 30 && w.StateHash() == replay.StateHash(),
                "boundary "+pair.Item1+" skipped, advanced early or repeated");
            Conserved(w, first);
            var receipts = w.State.Batches[1];
            Check(receipts.PostedFlows.Count(id => id == Order(w).S("goods")) == 1, "duplicate cutoff dispatch");
            if (pair.Item1 == "ship")
            {
                var continued = Pair(pair.Item1, replay.Save());
                continued.AdvanceTo(47);
                Check(Order(continued).N("paid_day") == 47, "cutoff shipment lost its return trip");
                Conserved(continued, first);
            }
        }
    }

    static void Tax()
    {
        var w = Pair("licensed");
        w.AdvanceTo(30);
        var order = Order(w);
        long paid = order.N("silver");
        Check(order.S("channel") == "licensed_market" && paid > 8 && order.N("paid_day") == 14, "licensed trade");
        var notice = w.State.SignalPools.Values.Single(o => o.Topic == "trade_paid" && o.Source == "region:"+B);
        Check(notice.Values.Refs.Contains(order.S("payment")) && notice.Values.N("silver") == paid,
            "untraceable receipt");
        var withheld = Pair("licensed", w.Save());
        withheld.WithholdStatistic(notice.Id, "hold-tax-evidence");
        w.AdvanceTo(90);
        withheld.AdvanceTo(90);
        long Assessed(World world)
        {
            var tax = world.State.Domains["economy"].Rows["tax/"+A];
            return 8*tax.N("sale_assessed")+tax.N("sale_remainder");
        }
        Check(Assessed(w) == paid && Assessed(withheld) == 0, "levy counted a lost or duplicate remittance");
    }

    static void Main(string[] args)
    {
        var cases = new Dictionary<string,Action>{
            ["distance"]=Distance, ["opening"]=Opening, ["short"]=ShortRoutes, ["handovers"]=Handovers, ["constraints"]=Constraints, ["closure"]=Closure, ["reports"]=Reports,
            ["boundaries"]=Boundaries, ["tax"]=Tax
        };
        foreach (var name in args.Length == 0 ? cases.Keys.ToArray() : args)
        {
            cases[name]();
            Console.WriteLine("PASS granary "+name);
        }
    }
}
