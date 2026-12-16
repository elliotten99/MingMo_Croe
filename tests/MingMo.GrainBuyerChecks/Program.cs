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
