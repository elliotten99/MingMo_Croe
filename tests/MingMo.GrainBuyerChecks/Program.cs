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
        refusal.N("food_need")<refusal.N("local_need")/2 && !prior.ContainsKey(retry),
        "expected a non-urgent refusal at the close, no premature reply");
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
        inquiry.N("food_need")>=inquiry.N("local_need")/2 && inquiry.N("escrow")==0 &&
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
