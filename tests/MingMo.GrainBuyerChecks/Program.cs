using MingMo.Core;

const string Home="shuntian", Edge="shanxi>shuntian";
const string Review="grain_choice/", Book="grain_memory/", Order="granary/order/";
void Need(bool ok,string why) { if(!ok)throw new InvalidOperationException(why); }

World Start(bool whole, int? risk=null, bool off=false)
{
    var options=new WorldOptions {StartYear=1627};
    if(risk!=null)options.Parameters["v5/member/"+Home+"/factor/1"]=new Record {
        Text={["id"]="meal-agent"}, Numbers={["risk"]=risk.Value} };
    if(off)options.Parameters["v5/autonomy"]=new Record {Numbers={["enabled"]=0}};
    return whole?Game.OpenWorld(options):Game.OpenNew(options,Game.WorldBaseline);
}

InquiryWindows.Check();

foreach(bool whole in new[]{true,false})
{
    var w=Start(whole);
    w.AdvanceTo(1);
    Need(w.ReadWorldDay().Rows.ContainsKey(Review+Edge),"a funded mandate had no buyer");
    var sign=Start(whole,1);
    var wait=Start(whole,20);
    long prior=sign.State.Accounts[Home].Silver;
    sign.AdvanceToSecond(35999);
    wait.AdvanceToSecond(35999);
    Need(sign.State.Accounts[Home].Silver==prior && wait.State.Accounts[Home].Silver==prior,"early letter escrow");
    var restart=Game.Restore(sign.Save());
    foreach(var x in new[]{sign,wait})x.AdvanceTo(1);
    var a=sign.ReadWorldDay().Rows;
    var b=wait.ReadWorldDay().Rows;
    var ar=a[Review+Edge];
    var br=b[Review+Edge];
    var first=a[Review+"liaodong>"+Home];
    Need(first.S("actor")==ar.S("actor") && first.S("choice")=="sign" &&
        first.N("budget")-first.N("charge")==ar.N("budget") &&
        first.N("pending")+first.N("requested")==ar.N("pending"),
        "same factor did not account for the earlier purchase in this sitting");
    Need(ar.S("actor")==br.S("actor") && ar.S("choice")=="sign" && br.S("choice")=="wait" &&
         ar.N("requested")==br.N("requested") && a[Order+Edge].N("escrow")>0 && b[Order+Edge].N("escrow")==0 &&
         wait.State.Accounts[Home].Silver==prior && sign.State.Accounts[Home].Silver<prior,"changing just risk did not change a real purchase");
    var off=Start(whole,off:true);
    off.AdvanceTo(1);
    Need(!off.ReadWorldDay().Rows.ContainsKey(Review+Edge) && off.ReadWorldDay().Rows[Order+Edge].N("escrow")>0,"control moved");
    long delivered=0;
    const string refused="liaodong>shuntian";
    var riskFree=Start(whole,0);
    int firstAsk=0;
    for(int d=2;d<=60;d++)
    {
        sign.AdvanceTo(d);
        var f=sign.State.Domains[World.DayFrame].Rows;
        if(firstAsk==0 && f.TryGetValue(Review+refused,out var revisit) && revisit.S("choice")=="ask")
        {
            firstAsk=d;
            var memory=f[Book+refused];
            riskFree.AdvanceTo(d);
            var control=riskFree.ReadWorldDay().Rows;
            var decided=control[Review+refused];
            Need(memory.S("outcome")=="declined" && memory.N("learned")<d && memory.S("cause")==revisit.S("prior") &&
                 revisit.N("unfilled")==memory.N("asked") && revisit.N("unfilled")==decided.N("unfilled") &&
                 revisit.N("budget")==decided.N("budget") && revisit.N("cover")==decided.N("cover") &&
                 decided.S("choice")=="sign" && control[Order+refused].N("escrow")>0,
                 "same local refusal and means failed to distinguish buyers");
            var letter=f[Order+refused];
            Need(letter.S("stage")=="inquiry" && letter.N("inquiry_day")==d && letter.N("escrow")==0 &&
                 letter.N("remaining")>0 && letter.S("inquiry_intent")==revisit.S("intent") && revisit.S("inquiry_result")=="posted",
                 "follow-up skipped the courier, committed money or observed a future offer");
        }
        if(!f.TryGetValue(Order+Edge,out var order))continue;
        if(delivered>0)
        {
            if(order.N("ordered_day")>delivered && order.N("delivered_day")==0 && order.N("refunded_day")==0)
                Need(f[Book+Edge].N("learned")==delivered,"replaced a receipt with an unfinished order");
            continue;
        }
        if(order.N("delivered_day")==0)Need(!f.ContainsKey(Book+Edge),$"the buyer learned the seller's verdict in transit at D{d}");
        else if(order.N("delivered_day")==d)
        {
            delivered=d;
            Need(f[Book+Edge].N("learned")==d && f[Book+Edge].N("received")==order.N("grain") &&
                 f[Book+Edge].N("asked")==order.N("requested") && f[Book+Edge].S("cause")==order.S("goods"),"unauthenticated purchase history");
        }
    }
    Need(firstAsk>0,"no change after a locally received refusal");
    Console.WriteLine($"PASS whole={whole} asked again without locking money D{firstAsk}, risk-free buyer signed");
    restart.AdvanceTo(60);
    Need(delivered>0 && sign.StateHash()==restart.StateHash(),"no actual receipt or step-dependent buyer");
    Console.WriteLine($"PASS whole={whole} first signed at 10h, same factor waited under high risk, landed D{delivered}, replay");
}

// A refusal can become obsolete before its quote expires. Waiting remains
// possible even when the buyer has both money and a serious shortage.
foreach(bool whole in new[]{false,true})
{
    const string edge="later_jin>liaodong", retry="grain_reconsider/"+edge;
    World Open(int risk, string closed=null)
    {
        var o=new WorldOptions { StartYear=1627,Seed=0 };
        o.Parameters["v5/member/liaodong/factor/1"]=new Record {
            Text={["id"]="resupply"},Numbers={["risk"]=risk}};
        if(closed!=null)o.Parameters["v5/closure/no_post"]=new Record {
            Text={["corridor"]=closed},Numbers={["from"]=18*World.SecondsPerDay+1,["until"]=19*World.SecondsPerDay+1}};
        return whole?Game.OpenWorld(o):Game.OpenNew(o,Game.WorldBaseline);
    }
    var buyer=Open(1);
    var cautious=Open(20);
    buyer.AdvanceTo(18);
    var prior=buyer.ReadWorldDay().Rows;
    var refusal=prior[Order+edge];
    Need(refusal.S("stage")=="unavailable" && refusal.N("heard_day")==18 &&
        refusal.N("urgent_need")<refusal.N("local_need")/2 && !prior.ContainsKey(retry),
        "expected a non-urgent refusal at the close, no premature reply");
    InquiryWindows.Letters(buyer,edge);
    buyer.AdvanceToSecond(19*World.SecondsPerDay-1);
    var copy=Game.Restore(buyer.Save());
    buyer.AdvanceTo(19);copy.AdvanceTo(19);cautious.AdvanceTo(19);
    var f=buyer.ReadWorldDay().Rows;
    Need(f.ContainsKey(retry),"a received refusal blocked a changed local need");
    var ballot=f[retry];
    var inquiry=f[Order+edge];
    Need(ballot.S("choice")=="ask" && ballot.S("basis")==refusal.S("quote") &&
        ballot.N("heard")==18 && ballot.S("result")=="posted" && inquiry.S("stage")=="inquiry" &&
        inquiry.N("inquiry_day")==19 && inquiry.N("remaining")>0 &&
        inquiry.N("urgent_need")>=inquiry.N("local_need")/2 && inquiry.N("escrow")==0 &&
        inquiry.S("inquiry_intent")==ballot.S("intent"),"new inquiry bypassed delivery, urgency or custody");
    var alt=cautious.ReadWorldDay().Rows;
    Need(alt[retry].S("choice")=="wait" && alt[retry].N("need")==ballot.N("need") &&
        alt[Order+edge].S("quote")==refusal.S("quote"),"local risk could not preserve the old reply");
    Need(buyer.StateHash()==copy.StateHash(),"the in-day save changed a real departure");
    if(whole)
    {
        var stopped=Open(1,buyer.ReadWorldMap().Rows["edge/"+inquiry.S("back")].S("corridor"));
        stopped.AdvanceTo(19);
        var noPost=stopped.ReadWorldDay().Rows;
        Need(noPost[retry].S("result")=="no_service" &&
             noPost[Order+edge].S("quote")==refusal.S("quote") && noPost[Order+edge].N("escrow")==0,
             "failure to obtain a courier erased the receipt or locked funds");
        stopped.AdvanceTo(20);
        Need(stopped.ReadWorldDay().Rows[Order+edge].N("inquiry_day")==20,
             "a failed booking consumed the right to reconsider");

        // One changed preference, identical underlying opening. Check both
        // sides of the shipment, the following meal, and actual farm work.
        var initial=buyer.Conservation();
        buyer.AdvanceTo(46);cautious.AdvanceTo(46);
        var cargo=buyer.ReadWorldDay().Rows[Order+edge];
        long sent=cargo.N("grain");
        Need(cargo.S("stage")=="cargo" && sent>0 && sent<cargo.N("requested") &&
             cargo.N("heard_day")<cargo.N("ordered_day") && cargo.N("broker_day")<cargo.N("dispatched_day") &&
             cautious.State.Accounts["later_jin"].Grain-buyer.State.Accounts["later_jin"].Grain==sent,
             "partial purchase did not debit the seller at dispatch");
        buyer.AdvanceTo(54);cautious.AdvanceTo(54);
        var receipt=buyer.ReadWorldDay().Rows;
        var goods=receipt[Order+edge];
        Need(goods.N("delivered_day")==54 && goods.N("paid_day")==0 &&
             receipt[Book+edge].N("received")==sent && receipt[Book+edge].S("cause")==goods.S("goods") &&
             receipt["local/liaodong"].N("eaten")==cautious.ReadWorldDay().Rows["local/liaodong"].N("eaten") &&
             buyer.State.Accounts["liaodong"].Grain-cautious.State.Accounts["liaodong"].Grain==sent,
             "arrival bypassed local receipt or changed an earlier meal");
        buyer.AdvanceTo(55);cautious.AdvanceTo(55);
        Need(buyer.ReadWorldDay().Rows["local/liaodong"].N("eaten")>
             cautious.ReadWorldDay().Rows["local/liaodong"].N("eaten"),"no later meal used the purchase");
        buyer.AdvanceTo(62);
        var settled=buyer.ReadWorldDay().Rows[Order+edge];
        Need(settled.N("paid_day")==62 && settled.N("silver")==sent*settled.N("unit_price") &&
             buyer.Conservation().N("silver")==initial.N("silver"),"deferred payment did not reconcile");
        buyer.AdvanceTo(73);cautious.AdvanceTo(73);
        Need(buyer.ReadWorldDay().Rows["local/liaodong"].N("prod_farm")>
             cautious.ReadWorldDay().Rows["local/liaodong"].N("prod_farm"),"no later field work changed");
        Console.WriteLine($"PASS whole, shipped {sent}, subsequent meal and farm work, closed service held receipt");
    }
    Console.WriteLine($"PASS reconsider whole={whole}, refusal received D18, new dispatch D19");
}

// One local review remains to get a fresh price and return with grain
// before the first uncovered meal. Both regions still decide for themselves.
{
    const string home="nanjing", edge="jianghuai>nanjing", ask="grain_outreach/"+edge;
    World Open(int risk,string closed=null)
    {
        var options=new WorldOptions {StartYear=1627};
        options.Parameters["v5/member/"+home+"/factor/1"]=new Record {
            Text={["id"]="price-clerk"},Numbers={["risk"]=risk}};
        if(closed!=null)options.Parameters["v5/closure/no_post"]=new Record {
            Text={["corridor"]=closed},Numbers={["from"]=86*World.SecondsPerDay,["until"]=86*World.SecondsPerDay+1}};
        return Game.OpenWorld(options);
    }
    var buyer=Open(1);
    // The earlier distant inquiry occupies its own service without escrow.
    // Only the funded order can offset the gap in either buying window.
    buyer.AdvanceTo(67);
    var first=buyer.ReadWorldDay().Rows;
    const string other="liaodong>later_jin";
    var books=first["granary/later_jin"];
    var claims=first.Where(p=>p.Key.StartsWith(Order) && p.Value.S("buyer")=="later_jin" &&
        p.Value.S("stage")=="order").Select(p=>p.Value).ToArray();
    var earlier=first[Order+"joseon>later_jin"];
    Need(earlier.S("stage")=="inquiry" && earlier.N("inquiry_day")<67 &&
        earlier.N("ordered_day")==0 && earlier.N("escrow")==0 &&
        claims.Length==1 && claims[0].N("ordered_day")<67 && claims[0].N("escrow")>0 &&
        claims[0].N("requested")==books.N("pending") &&
        books.N("bridge_need")==books.N("pending")+books.N("bridge_seek") &&
        first["grain_outreach/"+other].N("need")==Math.Max(books.N("seek"),books.N("bridge_seek")) &&
        first[Order+other].N("inquiry_day")==67 && first[Order+other].N("escrow")==0,
        "a new inquiry lost or doubled outstanding purchases");
    buyer.AdvanceTo(76);
    var early=buyer.ReadWorldDay().Rows;
    Need(early["local/"+home].N("emergency_days")==36 && !early.ContainsKey(ask) &&
        !early.ContainsKey(Order+edge),"asked while another review could still precede supply");
    buyer.AdvanceTo(83);
    var light=buyer.ReadWorldDay().Rows;
    Need(light["local/"+Home].N("house_work_cap")==0 &&
        light[Review+"steppe>"+Home].S("choice")=="ask","lost a light-duty inquiry without a full shift");
    buyer.AdvanceTo(84);
    var held=buyer.ReadWorldDay().Rows;
    var roster=held["local/"+Home];
    // A separate refund arrives at the close, after morning signatures.
    var settled=held[Order+"north_china>"+Home];
    Need(roster.N("house_care_pool")>0 && roster.N("house_care_offered")==roster.N("house_care_pool") &&
        !held.ContainsKey(Review+"liaodong>"+Home) && !held.ContainsKey(Order+"liaodong>"+Home) &&
        settled.N("refunded_day")==84 && settled.N("refund")>0 && settled.N("escrow")==0,
        "care did not block a new mandate or prevented an earlier refund");
    Console.WriteLine("PASS D83 light inquiry and D84 care reservation blocked a new mandate");
    buyer.AdvanceToSecond(86*World.SecondsPerDay-1);
    Need(!buyer.ReadWorldTime().Rows.ContainsKey("route/granary/"+edge),"inquiry left before booking");
    var copy=Game.Restore(buyer.Save());
    buyer.AdvanceTo(86);
    InquiryWindows.Outstanding(buyer);
    var f=buyer.ReadWorldDay().Rows;
    var local=f["local/"+home];
    var book=f["granary/"+home];
    Need(local.N("advance_warning")==1 && local.N("emergency_days")==30 &&
        book.N("pending")==0 && book.N("seek")>0 && book.N("budget")>0 &&
        f["review/"+home].N("starts")==86,"lost the ordinary short-route opportunity");
    Need(f.ContainsKey(ask),"a known short service could not be asked before the local meal gap");
    var vote=f[ask];
    var letter=f[Order+edge];
    var map=buyer.ReadWorldMap().Rows;
    long trip=map["edge/"+edge].N("service_days")+1+map["edge/"+letter.S("back")].N("service_days");
    Need(vote.S("choice")=="ask" && vote.S("basis")=="review/"+home &&
        vote.N("cover")==30 && vote.N("ordinary_days")==2*trip+1 && vote.N("turnaround")==trip &&
        vote.N("next_decision")==96 && vote.S("result")=="posted" &&
        letter.S("stage")=="inquiry" && letter.N("inquiry_day")==86 && letter.N("remaining")==5 &&
        letter.N("escrow")==0 && letter.S("inquiry_intent")==vote.S("intent") &&
        letter.S("quote")=="" && letter.N("offered")==0 && letter.N("unit_price")==0 &&
        f.Keys.Count(k=>k.StartsWith("grain_outreach/") && k.EndsWith(">"+home))==1,
        "inquiry skipped a route, decision or escrow boundary");
    copy.AdvanceTo(86);
    Need(copy.StateHash()==buyer.StateHash(),"restoring just before the inquiry changed the posting");
    string road="road/"+letter.S("back");
    var cautious=Open(20);
    cautious.AdvanceTo(86);
    var waited=cautious.ReadWorldDay().Rows;
    Need(waited[ask].S("actor")==vote.S("actor") && waited[ask].S("choice")=="wait" &&
        waited[ask].N("cover")==vote.N("cover") && !waited.ContainsKey(Order+edge) &&
        f[road].N("new_load")==1 && !waited.ContainsKey(road) &&
        cautious.State.Accounts[home].Silver==buyer.State.Accounts[home].Silver,
        "waiting did not preserve a courier slot with the same purchasing power");

    var stopped=Open(1,map["edge/"+letter.S("back")].S("corridor"));
    stopped.AdvanceTo(86);
    var delayed=stopped.ReadWorldDay().Rows;
    Need(delayed[ask].S("choice")=="ask" && delayed[ask].S("result")=="no_service" &&
        !delayed.ContainsKey(Order+edge) && delayed["granary/"+home].N("budget")==book.N("budget") &&
        delayed[ask].S("intent")==vote.S("intent"),
        "a blocked posting spent money or created a claim");
    stopped.AdvanceTo(87);
    Need(!stopped.ReadWorldDay().Rows.ContainsKey(ask),"retried without a new local review");
    stopped.AdvanceTo(96);
    var late=stopped.ReadWorldDay().Rows;
    Need(late["local/"+home].N("emergency_days")<2*trip+1 && !late.ContainsKey(ask) &&
        !late.ContainsKey(Order+edge),"booked a round trip after the timely window closed");

    // A return courier is unavailable at the nominal answer cut. The
    // next review cannot replace the unanswered inquiry or see the verdict.
    buyer.AdvanceTo(93);
    Need(buyer.ReadWorldDay().Rows[Order+edge].S("stage")=="inbox","answer travelled before booking");
    buyer.AdvanceTo(96);
    var pending=buyer.ReadWorldDay().Rows;
    Need(pending[Order+edge].S("stage")=="quote" && pending[Order+edge].N("heard_day")==0 &&
        !pending.ContainsKey(Review+edge) && !pending.ContainsKey(Book+edge) &&
        !pending.Keys.Any(k=>k.StartsWith("grain_outreach/") && k.EndsWith(">"+home)),
        "unheard reply changed local decisions or memory");
    // The published return is still possible through D98. On D99
    // neither the seller's verdict nor the actual arrival is known.
    const string alternative="suzhou>"+home;
    buyer.AdvanceTo(98);
    var due=buyer.ReadWorldDay().Rows;
    Need(86+trip==98 && due[Order+edge].N("heard_day")==0 &&
        !due.ContainsKey(Order+alternative),"treated a reply due tonight as late");
    long signature=98*World.SecondsPerDay+10*3600;
    buyer.AdvanceToSecond(signature-1);
    long cash=buyer.State.Accounts[home].Silver;
    var before=buyer.Conservation();
    buyer.AdvanceToSecond(signature);
    long charge=buyer.ReadWorldTime().Rows["route/granary/"+alternative].N("escrow");
    Need(charge>0 && cash-buyer.State.Accounts[home].Silver==charge,
        "the overdue letter did not lead to a funded alternative at signing");
    buyer.AdvanceTo(99);
    var after=buyer.ReadWorldDay().Rows;
    var reroute=after[Review+alternative];
    var bid=after[Order+alternative];
    Need(reroute.S("alternative_to")==letter.S("basis") && reroute.S("choice")=="sign" &&
        reroute.N("days")<=reroute.N("cover") && reroute.N("cover")<bid.N("ordinary_days") &&
        after[Order+edge].N("inquiry_day")==86 && after[Order+edge].N("heard_day")==0 &&
        bid.N("order_sent_day")==99 && bid.N("requested")*bid.N("max_unit_price")==charge &&
        bid.N("pending_at_bid")==0 && after["granary/"+home].N("pending")==bid.N("requested") &&
        after["granary/"+home].N("purchased")==0,"used an unseen reply or spent the inquiry as food");
    buyer.AdvanceTo(101);
    copy.AdvanceTo(101);
    Need(copy.StateHash()==buyer.StateHash(),"reply diverged after replaying the inquiry");
    var refusal=buyer.ReadWorldDay().Rows[Order+edge];
    Need(refusal.N("inquiry_received")==91 && refusal.N("quoted_day")==94 &&
        refusal.N("heard_day")==94+map["edge/"+edge].N("service_days") && refusal.S("stage")=="unavailable" &&
        refusal.N("ordered_day")==0 && refusal.N("escrow")==0,"unheard or negative reply became a purchase");
    buyer.AdvanceTo(108);
    var rejected=buyer.ReadWorldDay().Rows;
    Need(rejected[Order+alternative].S("mandate_refusal")=="stock" &&
        rejected[Order+alternative].N("escrow")==charge && !rejected.ContainsKey(Book+alternative),
        "the distant refusal prematurely released the second order");
    buyer.AdvanceTo(116);
    var returned=buyer.ReadWorldDay().Rows;
    Need(returned[Order+alternative].N("refunded_day")==116 &&
        returned[Order+alternative].N("refund")==charge && returned[Book+alternative].N("learned")==116 &&
        returned["granary/"+home].N("pending")==0 && buyer.Conservation().N("silver")==before.N("silver"),
        "failed to reconcile the alternative on receipt");
    Console.WriteLine($"PASS D86 inquiry, D99 funded alternative {charge}, D100 first refusal, D116 refund");
}
