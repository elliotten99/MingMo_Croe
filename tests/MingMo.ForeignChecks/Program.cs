using System;
using MingMo.Core;

internal static class Program
{
    const string House="private:joseon:port_merchants", Buyer="southeast", Inland="middle_yangtze";
    const string Desk="foreign/desk", First="foreign/order/1", Second="foreign/order/2";

    static WorldOptions Fixture(long onboard, long localValue=5)
    {
        var o=Game.PrepareNewOptions(new WorldOptions{StartYear=1627},Game.WorldBaseline);
        // Isolate this synthetic purchase from independent grain mandates.
        // Budget covers two inland orders even when the second one is refused.
        o.Parameters["economy"]=new Record{Numbers={["grain_mandates_enabled"]=0}};
        o.Parameters["v5/foreign"]=new Record{
            Text={["buyer"]=Buyer,["basis"]="synthetic_consignment"},
            Numbers={["units"]=2,["budget"]=24,["first_day"]=31}};
        Record Terms(string site,long stock,long ask,long value)=>new Record{
            Text={["out"]=Buyer+">"+site,["back"]=site+">"+Buyer,["local_use"]="clothing/"+site},
            Numbers={["stock"]=stock,["ask"]=ask,["local_need"]=1,["local_value"]=value}};
        o.Parameters["v5/foreign/"+House]=Terms("joseon",onboard,2,localValue);
        o.Parameters["v5/foreign/"+Inland]=Terms(Inland,1,7,3);
        return o;
    }

    const int Day=World.SecondsPerDay;
    static int checks;
    static void Check(bool value,string message)
    {
        if (!value) throw new InvalidOperationException(message);
        checks++;
    }

    sealed class Run
    {
        public World World;
        readonly Record initial;

        internal Run(WorldOptions options)
        {
            World=Game.Open(options);
            initial=World.Conservation();
        }

        internal void Balance()
        {
            var now=World.Conservation();
            Check(now.N("silver")==initial.N("silver"),"silver plus holds at "+World.ElapsedSeconds);
            Check(now.N("cloth")+now.N("cloth_used")-now.N("cloth_produced")==initial.N("cloth"),
                "all opening, shipped, used and delivered pieces at "+World.ElapsedSeconds);
        }

        internal DomainState At(int day)
        {
            while(World.Day<day)
            {
                World.AdvanceTo(World.Day+1);
                Balance();
            }
            return World.ReadWorldDay();
        }

        internal void Pause(long target)
        {
            World.AdvanceToSecond(target);
            Balance();
            string hash=World.StateHash();
            World=Game.Restore(World.Save());
            Check(World.StateHash()==hash && World.ElapsedSeconds==target,"restore at "+target);
            Balance();
        }
    }

    static WorldOptions FixedService(bool grainMail)
    {
        var options=Fixture(1);
        options.Parameters["v5/atlas"].Numbers["enabled"]=0;
        options.Parameters["v5/foreign"].Numbers["budget"]=20;
        // A fixed sailing shares berths in both directions. Turning off blind
        // bids alone still allows enquiries and the replies to occupy them.
        if(!grainMail)options.Parameters["economy"].Numbers["market_reports_enabled"]=0;
        return options;
    }

    static DomainState FirstIssue(Run run,bool? grainMail,string partner,int cost)
    {
        long issue=30L*Day+9*3600;
        run.World.AdvanceToSecond(issue-1);
        long free=run.World.State.Accounts[Buyer].Silver;
        Check(run.World.Conservation().N("foreign_escrow")==0,"no foreign hold before market issue");
        if(grainMail.HasValue)
        {
            var map=run.World.ReadWorldMap().Rows;
            var outward=map["edge/southeast>joseon"];
            var line=map["corridor/"+outward.S("corridor")];
            Check(outward.S("corridor")==map["edge/joseon>southeast"].S("corridor") &&
                outward.N("closed_at_entry")==0 && line.N("base_capacity")+outward.N("capacity_bonus")==2 &&
                line.N("as_of_day")==30 && line.N("booked_at_close")== (grainMail.Value?2:0),
                "fixed sea service capacity at the previous close");
            if(grainMail.Value)
            {
                var prior=run.World.ReadWorldDay().Rows;
                var quote=prior["granary/order/joseon>southeast"];
                var inquiry=prior["granary/order/southeast>joseon"];
                Check(quote.S("stage")=="quote" && inquiry.S("stage")=="inquiry" &&
                    quote.S("edge")=="joseon>southeast" && inquiry.S("edge")==quote.S("edge") &&
                    quote.N("remaining")>0 && inquiry.N("remaining")>0 &&
                    prior["road/joseon>southeast"].N("load")==2,"two live grain letters occupy the reverse sailing");
            }
        }
        run.Pause(issue);
        long after=run.World.State.Accounts[Buyer].Silver;
        Check(run.World.Conservation().N("foreign_escrow")==cost && after==free-cost,
            "escrow charged once at market issue");
        var frame=run.At(31);
        var desk=frame.Rows[Desk];
        var order=frame.Rows[First];
        Check(desk.N("attempts")==1 && desk.S("pending")==First && desk.S("authority/account")==Buyer &&
            desk.S("authority/purpose")=="foreign_order" && desk.S("authority/other")==partner &&
            desk.S("authority/basis")==First && desk.N("authority/at")==issue && desk.N("authority/amount")==cost &&
            order.S("partner")==partner && order.N("escrow")==cost && order.N("ordered_day")==31 &&
            order.S("authority/actor")=="" && order.S("authority/source")=="","one private approval for the chosen order");
        Console.WriteLine($"D31 09h fixed mail={grainMail} partner={partner} buyer silver {free}->{after}, escrow {cost}");
        return frame;
    }

    static void SharedSailing()
    {
        var run=new Run(FixedService(true));
        var frame=FirstIssue(run,true,Inland,8);
        var order=frame.Rows[First];
        Check(frame.Rows["foreign/quote/"+House].N("total")==6 && order.S("transport")=="overland" &&
            order.N("fee")==1 && frame.Rows["road/southeast>middle_yangtze"].N("new_load")>0 &&
            frame.Rows["road/joseon>southeast"].N("load")==2 && !frame.Rows.ContainsKey(Second) &&
            frame.Rows[Desk].N("declined/"+House)==0,"no invented sea refusal or double booking");
        Check(run.At(39).Rows[First].N("cargo")==1 && run.At(46).Rows[First].N("accepted_day")==46,
            "inland consignment reaches the buyer");
        frame=run.At(54);
        Check(frame.Rows[First].N("paid_day")==54 && frame.Rows[First].N("paid")==8 &&
            frame.Rows[Desk].N("spent")==8,"original inland order paid in full");
    }

    static void Refusal(bool atlas)
    {
        var options=atlas?Fixture(1):FixedService(false);
        int sea=atlas?18:24, land=atlas?31:7;
        int firstCost=2+(sea+6)/7, secondCost=7+(land+6)/7;
        int opened=31+sea+1, refund=opened+sea, retry=refund+1;
        int shipped=retry+land+1, delivered=shipped+land, paid=delivered+1+land;
        int end=atlas?delivered+2+2*land:121;
        var run=new Run(options);
        var map=run.World.ReadWorldMap().Rows;
        Check(map["map"].N("enabled")== (atlas?1:0) &&
            map["edge/southeast>joseon"].N("service_days")==sea &&
            map["edge/joseon>southeast"].N("service_days")==sea &&
            map["edge/southeast>middle_yangtze"].N("service_days")==land &&
            map["edge/middle_yangtze>southeast"].N("service_days")==land,"bilateral service days");
        var frame=FirstIssue(run,atlas?(bool?)null:false,House,firstCost);
        Check(frame.Rows[First].S("transport")=="sea" && frame.Rows[First].N("fee")==firstCost-2 &&
            frame.Rows["road/southeast>joseon"].N("new_load")>=1,"outbound order needs a sea slot");
        var sealedOrder=run.At(opened-1).Rows[First];
        Check(sealedOrder.N("order_arrived_at")== (opened-1)*Day && sealedOrder.S("decision")=="",
            "no decision before sealed order is opened");
        long local=run.World.State.Accounts["joseon"].Cloth;
        frame=run.At(opened);
        Check(frame.Rows[First].S("decision")=="local" && frame.Rows[First].N("cargo")==0 &&
            run.World.State.Accounts["joseon"].Cloth==local+1,"local commitment beats the export");
        run.Pause(refund*Day-1);
        var leg=run.World.ReadWorldTime().Rows["route/"+First];
        Check(leg.S("kind")=="boundary_reply" && leg.S("origin")=="joseon" &&
            leg.S("destination")==Buyer && leg.N("remaining")==1,"last second of actual return");
        frame=run.World.ReadWorldDay();
        Check(frame.Rows[Desk].S("last_result")=="" && !frame.Rows.ContainsKey(Second) &&
            run.World.Conservation().N("foreign_escrow")==firstCost,"no advance information or refund");
        long priorRefund=run.World.State.Accounts[Buyer].Silver;
        frame=run.At(refund);
        Check(frame.Rows[First].N("refund")==firstCost && frame.Rows[Desk].N("read_day")==0 &&
            !frame.Rows.ContainsKey(Second) && run.World.State.Accounts[Buyer].Silver==priorRefund+firstCost,
            "receipt closes before the next buyer decision");
        frame=run.At(retry);
        var next=frame.Rows[Second];
        Check(frame.Rows[Desk].N("declined/"+House)==retry && next.S("partner")==Inland &&
            next.S("transport")=="overland" && next.S("previous")==First &&
            next.N("cost_change")==secondCost-firstCost && next.N("escrow")==secondCost,"read refusal, select alternate and pay extra");
        frame=run.At(shipped);
        Check(frame.Rows[Second].S("displaced")=="clothing/"+Inland &&
            frame.Rows["foreign/depot/"+Inland].N("displaced")==1 &&
            frame.Rows[Second].N("cargo")==1,"inland clothing lost a piece to the replacement");
        run.At(delivered-1);
        run.Pause(delivered*Day-1);
        long before=run.World.State.Accounts[Buyer].Cloth;
        frame=run.At(delivered);
        Check(run.World.State.Accounts[Buyer].Cloth==before+1 &&
            frame.Rows["trade/use/"+Second].N("accepted_day")==delivered && frame.Rows[Second].N("cargo")==0,
            "physical receipt and domestic ledger");
        run.Pause((delivered+3)*Day+1067);
        run.At(paid-1);
        run.Pause(paid*Day-1);
        long prior=run.World.State.Accounts[Inland].Silver;
        frame=run.At(paid);
        Check(frame.Rows[Second].N("paid")==secondCost && frame.Rows[Second].N("paid_day")==paid &&
            run.World.State.Accounts[Inland].Silver==prior+secondCost,"goods and freight posted exactly once");
        frame=run.At(end);
        Check(frame.Rows[Desk].N("spent")==secondCost && frame.Rows["foreign/order/3"].S("decision")=="empty" &&
            frame.Rows[Desk].N("received")==1 && run.World.Conservation().N("foreign_escrow")==0,
            "follow-up after replacement exhausted the depot");
        var direct=Game.Open(options);
        direct.AdvanceTo(end);
        Check(direct.StateHash()==run.World.StateHash(),"one uninterrupted clock agrees with segmented restores");
        Console.WriteLine($"atlas {atlas}, refusal 31->{opened-1}->{opened}->{refund}, alternate {retry}->{shipped-1}->{shipped}->{delivered} paid {paid}, extra {secondCost-firstCost}, hash {direct.StateHash()}");
    }

    static void Accepted()
    {
        var run=new Run(Fixture(1,1));
        var frame=run.At(67);
        Check(frame.Rows[First].N("cargo")==1 && frame.Rows[First].N("accepted_day")==0 &&
            frame.Rows[Desk].N("read_day")==0,"same opening except competing value, no premature delivery");
        Check(run.At(68).Rows[First].N("accepted_day")==68,"physical sea delivery");
        frame=run.At(69);
        Check(frame.Rows[First].N("remit_sent_day")==69 && frame.Rows[Desk].N("spent")==5 &&
            frame.Rows[Desk].N("declined/"+House)==0,"settle original instead of rejecting");
        run.At(86);
        run.Pause(87L*Day-1);
        long seller=run.World.State.Accounts[House].Silver;
        long carrier=run.World.State.Accounts["joseon"].Silver;
        frame=run.At(87);
        var paid=frame.Rows[First];
        Check(paid.N("paid")==5 && paid.N("paid_day")==87 &&
            run.World.State.Accounts[House].Silver==seller+2 &&
            run.World.State.Accounts["joseon"].Silver==carrier+3,"existing port merchant and freight accounts");
        Console.WriteLine("competing value 5->1, first sale received 68, paid 87 to port merchant 2 and station 3");
    }

    static void Empty()
    {
        var options=Fixture(0);
        options.Parameters["v5/closure/tide"]=new Record {Text={["corridor"]="joseon:southeast"},
            Numbers={["from"]=60L*Day,["until"]=60L*Day+7200}};
        var run=new Run(options);
        var frame=run.At(50);
        Check(frame.Rows[First].S("decision")=="empty" && frame.Rows[First].N("cargo")==0,
            "zero stock cannot issue even one piece");
        run.Pause(60L*Day+3600);
        var stopped=run.World.ReadWorldTime().Rows["route/"+First];
        Check(stopped.S("state")=="stopped" && stopped.N("stopped")==3600,"shared physical closure at sea");
        frame=run.At(68);
        Check(frame.Rows[Desk].N("read_day")==0 && frame.Rows[First].N("reply_received_day")==0 &&
            !frame.Rows.ContainsKey(Second),"closed corridor delays news");
        frame=run.At(69);
        Check(frame.Rows[First].N("reply_received_day")==69 && frame.Rows[First].N("refund")==5 &&
            !frame.Rows.ContainsKey(Second),"delayed refund precedes new purchase");
        frame=run.At(70);
        Check(frame.Rows[First].N("reply_arrived_at")==68L*Day+7200 &&
            frame.Rows[First].N("read_day")==70 && frame.Rows[Second].N("ordered_day")==70 &&
            frame.Rows[First].N("accepted_day")==0 && frame.Rows[First].N("paid")==0,"delayed substitute only");
        Console.WriteLine("zero-stock refusal, 7200s interruption, received day 69, alternate ordered day 70");
    }

    static void Main()
    {
        var plain=Game.OpenNew(new WorldOptions{StartYear=1627},Game.WorldBaseline);
        Check(!plain.ReadWorldDay().Rows.ContainsKey(Desk),"opt-in only");
        var invalid=Fixture(1);
        invalid.Parameters["v5/foreign/"+House].Text["back"]="middle_yangtze>southeast";
        try { Game.Open(invalid); throw new Exception("unmatched station accepted"); }
        catch (ArgumentException) { checks++; }
        SharedSailing();
        Refusal(false);
        Refusal(true);
        Accepted();
        Empty();
        Console.WriteLine($"PASS {checks} synthetic boundary trade checks");
    }
}
