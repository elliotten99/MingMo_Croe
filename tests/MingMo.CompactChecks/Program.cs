using MingMo.Core;

internal static class CompactChecks
{
    const int Day=World.SecondsPerDay;
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    static void Baseline()
    {
        var options=Game.PrepareNewOptions(new WorldOptions { StartYear=1627 },Game.WorldBaseline);
        // The bilateral recognition cuts below assume seven days per letter.
        options.Parameters["v5/atlas"]=new Record{Numbers={["enabled"]=0}};
        var w=Game.OpenNew(options,Game.WorldBaseline);
        w.AdvanceTo(120);
        var s=w.State;
        var mail=s.SignalPools.Values.Where(x=>x.Topic.StartsWith("diplomatic_")).ToArray();
        foreach(var n in mail)
            Console.WriteLine($"{n.Topic} {n.Values.S("proposal")} {n.Values.S("decision")} D{n.Values.N("post_sent_day")}->D{n.Values.N("post_received_day")} through month {n.Values.N("until")}");
        Check(mail.Any(n=>n.Topic=="diplomatic_offer"),"no offer");
        Check(mail.Any(n=>n.Topic=="diplomatic_reply" && n.Values.N("post_sent_day")%30!=0),
            "every reply waited for a later monthly cabinet despite free office shifts");
        Check(mail.Any(n=>n.Topic=="diplomatic_reply" && n.Values.S("decision")=="decline"),
            "recipient can no longer decline");
        Check(Terms(w).S("stage")=="active" && Terms(w).N("issuer_recognized")==106 &&
            Terms(w).N("partner_recognized")==114,"no bilateral recognition in the ordinary opening");
        var invalid=w.ReadWorldDay().Rows["compact/khorchin/later_jin/3"];
        Check(invalid.S("stage")=="authority_lapsed" && invalid.S("reply")=="" &&
            invalid.N("issuer_recognized")==0,"a shared seat conveyed authority to another government");
        foreach(var n in mail.Where(n=>n.Topic!="diplomatic_offer"))
        {
            var prior=s.SignalPools[n.Values.Refs.Single()];
            Check(n.BatchId==s.Batches[n.SourceMonth].Id && prior.Recipient==n.Source &&
                prior.Source==n.Recipient && prior.Values.N("post_received_day")<n.Values.N("post_sent_day") &&
                n.Values.N("post_received_day")>n.Values.N("post_sent_day"),"broken mail chain");
        }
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

    const string A="joseon",B="later_jin";
    const string Proposal=B+"/"+A+"/3", Ticket="granary/order/"+A+">"+B;
    // Controlled supply, working capital and market contacts are fixtures,
    // never a claim about the historical value of a civil agreement.
    static World Pair(string mode="",string save=null)
    {
        var options=Game.PrepareNewOptions(new WorldOptions { StartYear=1627, Relief=false },Game.WorldBaseline);
        // Keep the same seven-day correspondence as the recognition control.
        options.Parameters["v5/atlas"]=new Record{Numbers={["enabled"]=0}};
        var opening=Geography.Create(options);
        foreach(var site in opening.Regions.Values) site.MarketContacts.Clear();
        var a=opening.Regions[A];
        var b=opening.Regions[B];
        a.MarketContacts.Add(B);
        b.MarketContacts.Add(A);
        a.Grain=900;
        b.Grain=4*b.NeedPerMonth;
        b.Silver=400;
        var road=opening.Routes[A+">"+B];
        options.Parameters["v5/closure/opening"]=new Record {
            Text={["corridor"]=road.Corridor}, Numbers={["from"]=0,["until"]=30L*Day} };
        if(mode=="late")
            options.Parameters["v5/closure/return"]=new Record {
                Text={["corridor"]=road.Corridor},
                Numbers={["from"]=98L*Day+17,["until"]=388L*Day+17} };
        return save==null ? new World(opening,options,Rules()) : World.Load(save,opening,options,Rules());
    }

    static void Suppress(World w)
    {
        foreach(var n in w.State.SignalPools.Values.Where(n=>n.Status=="pending" &&
            (n.Topic=="regional_offer" && n.Source=="region:"+A && n.Recipient=="region:"+B ||
             n.Topic=="diplomatic_offer" && n.Values.S("proposal")!=Proposal)))
            w.WithholdStatistic(n.Id,"isolate/"+n.Id);
    }

    static Record Terms(World w) => w.ReadWorldDay().Rows["compact/"+Proposal];

    static void Primary()
    {
        const int Hour=3600;
        var w=Pair();
        var opening=w.Conservation();
        Begin(w);
        var proposal=Terms(w);
        Check(proposal.N("offer_day")==90 && proposal.N("until")==390,"original proposal term");
        w.AdvanceTo(96);
        Check(!w.View("polity:"+A).Any(o=>o.Id==proposal.S("offer")),"unreceived proposal leaked");
        w.AdvanceTo(97);
        Check(Terms(w).N("offer_received")==97 && Terms(w).S("reply")=="","premature reply");
        w.AdvanceToSecond(97L*Day+12*Hour);
        var atNoon=w.ReadWorldTime().Rows["compact/"+Proposal];
        Check(atNoon.S("work")=="recess" && atNoon.N("elapsed")==4*Hour &&
            atNoon.N("remaining")==4*Hour && atNoon.S("decision")=="","unearned decision at noon");
        w=Pair(save:w.Save());
        w.AdvanceToSecond(97L*Day+17*Hour-1);
        var unsigned=w.ReadWorldTime().Rows["compact/"+Proposal];
        Check(unsigned.N("remaining")==1 && unsigned.S("decision")=="","premature signature");
        w.AdvanceToSecond(97L*Day+17*Hour);
        var signed=w.ReadWorldTime().Rows["compact/"+Proposal];
        Check(signed.N("remaining")==0 && signed.S("decision")=="agree" && signed.S("reply")=="",
            "signature bypassed outgoing post");
        w.AdvanceTo(98);
        var r=Terms(w);
        var office=w.ReadWorldDay().Rows["administration/"+A];
        Check(r.N("offer_read_day")==98 && r.N("reply_day")==98 && r.N("issuer_recognized")==0 &&
            r.N("partner_recognized")==0 && office.N("compact_today")==1 && office.N("extra_today")>=1 &&
            office.N("extra_today")+office.N("service_today")+office.N("review_today")<=office.N("free"),
            "office double booking or assent granted by sender alone");
        var pending=Pair(save:w.Save());
        pending.WithholdStatistic(r.S("reply"),"intercept-reply");
        pending.AdvanceTo(114);
        Check(!pending.View("polity:"+B).Any(o=>o.Id==r.S("reply")) &&
            Terms(pending).N("issuer_recognized")==0 && Terms(pending).S("confirmation")=="" &&
            !pending.ReadWorldDay().Rows.ContainsKey(Ticket),"intercepted reply granted buyer access");

        w.AdvanceTo(105);
        Check(Terms(w).N("reply_received")==105 && Terms(w).N("issuer_recognized")==0,
            "issuer learned before next available shift");
        w.AdvanceTo(106);
        r=Terms(w);
        Check(r.N("issuer_recognized")==106 && r.N("partner_recognized")==0 &&
            r.N("confirmation_day")==106 && !w.ReadWorldDay().Rows.ContainsKey(Ticket),
            "answering government treated a remote signature as local receipt");
        var oneSided=Pair(save:w.Save());
        oneSided.WithholdStatistic(r.S("confirmation"),"intercept-confirmation");
        oneSided.AdvanceTo(114);
        Check(oneSided.ReadWorldDay().Rows[Ticket].S("stage")=="inbox" &&
            Terms(oneSided).N("partner_recognized")==0,"buyer read remote confirmation status");
        oneSided.AdvanceTo(120);
        Suppress(oneSided);
        oneSided.AdvanceTo(132);
        var refused=oneSided.ReadWorldDay().Rows[Ticket];
        Check(refused.N("offered")==0 && refused.N("ordered_day")==0 && refused.N("held_silver")==0 &&
            !oneSided.State.FlowPools.Values.Any(f=>f.Authorization.StartsWith("compact_grain/")),
            "one-sided recognition unlocked a sale");
        Console.WriteLine("D98 reply withheld: no inquiry. D106 confirmation withheld: inquiry received, no award or charge.");

        w.AdvanceTo(113);
        Check(Terms(w).N("confirmation_received")==113 && Terms(w).N("partner_recognized")==0 &&
            !w.State.Domains["polities"].Rows["relation/"+A+"/"+B].Text.ContainsKey("civil_receipt"),
            "recognition preceded the recipient's shift");
        w.AdvanceTo(114);
        Check(Terms(w).N("partner_recognized")==114 && w.ReadWorldDay().Rows[Ticket].N("quoted_day")==0,
            "seller processed the request before seeing confirmation");
        w.AdvanceTo(120);
        Suppress(w);
        var facts=w.State.Batches[4].Facts["civil_compact"].Where(f=>f.S("proposal")==Proposal).ToList();
        Check(facts.Count==3 && facts.Select(f=>f.Basis).Distinct().Count()==3,"missing or duplicate reviews");
        w.AdvanceTo(123);
        var order=w.ReadWorldDay().Rows[Ticket];
        Check(order.S("compact_proposal")==Proposal && order.S("compact_buyer_receipt")==r.S("reply") &&
            order.S("compact_seller_receipt")==r.S("confirmation") &&
            order.N("inquiry_day")==107 && order.N("inquiry_received")==114 &&
            order.N("quoted_day")==115 && order.N("heard_day")==122 &&
            order.N("ordered_day")==123 && order.N("held_silver")==order.N("requested")*order.N("unit_price") &&
            order.N("escrow")>0 && order.N("dispatched_day")==0,
            "old market data, premature sale, skipped price, or unpaid trade");
        w.AdvanceTo(131);
        order=w.ReadWorldDay().Rows[Ticket];
        Check(order.N("broker_day")==130 && order.N("dispatched_day")==131 &&
            order.N("grain")>0 && order.N("held_grain")==order.N("grain") && order.N("delivered_day")==0,
            "shipment bypassed actual transport");
        w.AdvanceTo(138);
        order=w.ReadWorldDay().Rows[Ticket];
        Check(order.N("delivered_day")==138 && order.N("held_grain")==0 &&
            order.N("paid_day")==0 && order.N("held_silver")>0,"settlement skipped return journey");
        w.AdvanceTo(145);
        order=w.ReadWorldDay().Rows[Ticket];
        Check(order.N("paid_day")==145 && order.N("held_silver")==0,"payment not received");
        w.AdvanceTo(150);
        var receipt=w.State.Batches[5].Facts["settlement"].Single(f=>f.Topic=="grain_order_accepted" &&
            f.Basis==order.S("quote"));
        Check(receipt.Refs.Contains(r.S("reply")) && receipt.Refs.Contains(r.S("confirmation")) &&
            receipt.S("compact_proposal")==Proposal,"missing bilateral proof");
        var now=w.Conservation();
        Check(now.N("silver")==opening.N("silver") && now.N("grain")+now.N("consumed")==
            opening.N("grain")+now.N("produced"),"trade created resources");
        Console.WriteLine($"Controlled original market: D107 inquiry, D115 quote, D123 escrow, D131 dispatch {order.N("grain")} grain, D138 delivery, D145 payment {order.N("silver")} silver.");
    }
    static void Begin(World w)
    {
        for(int d=30;d<=90;d+=30)
        {
            w.AdvanceTo(d);
            Suppress(w);
        }
    }
    static void Deadline()
    {
        var w=Pair("late");
        Begin(w);
        w.AdvanceTo(98);
        string reply=Terms(w).S("reply");
        Check(reply.Length!=0,"late-reply control must issue a genuine response");
        w.AdvanceTo(390);
        Check(w.State.SignalPools[reply].Status=="pending","closure ended too early");
        w.AdvanceTo(396);
        var n=w.State.SignalPools[reply];
        var t=Terms(w);
        Console.WriteLine($"Delayed D{n.Values.N("post_sent_day")} through D{n.Values.N("post_received_day")}, last valid D{n.Values.N("post_expires_day")}, stage {t.S("stage")}");
        Check(n.Status=="received" && n.Values.N("post_received_day")==395 &&
            n.Values.N("post_stopped_seconds")==290L*Day && n.Values.N("post_expires_day")==390 &&
            !w.View("polity:"+B).Any(o=>o.Id==reply) && t.S("stage")=="expired" &&
            t.N("issuer_recognized")==0 && t.S("confirmation")=="" && t.N("reply_read_day")==0,
            "expired mail granted rights or was discarded without archival receipt");
    }
    static void Main(string[] args)
    {
        if(args.Contains("expiry")) { Deadline(); return; }
        Baseline();
        Primary();
        Console.WriteLine("PASS bilateral civil correspondence and ordinary-market access");
    }
}
