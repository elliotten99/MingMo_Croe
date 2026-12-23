using MingMo.Core;
using System.Reflection;

internal static class ReturnedOrder
{
    private const string Seller="suzhou", Buyer="songjiang", Edge=Seller+">"+Buyer;
    private const string Ticket="granary/order/"+Edge, Crew="outstation/"+Edge, Route="route/granary/"+Edge;
    private const long D=World.SecondsPerDay;
    private static World Open(string save=null,int due=11,long stop=0,long duration=0,
        bool refuse=false,bool poor=false)
    {
        var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        var opening=Geography.Create(options);
        foreach(var region in opening.Regions.Values)region.MarketContacts.Clear();
        var a=opening.Regions[Seller];
        var b=opening.Regions[Buyer];
        a.Grain=350;
        // Two adults can send an inquiry. Hunger then removes the local
        // carrier place before it removes the buyer's ability to sign.
        b.Grain=0;
        b.Numbers["dependent_share_bp"]=10000-2*10000/b.People;
        if(poor)b.Silver=b.NeedPerMonth/3+4;
        a.MarketContacts.Add(Buyer);
        b.MarketContacts.Add(Seller);
        if(due>0)options.Parameters["v5/debt/local"]=new Record {
            Text={["claim"]="local",["from"]=Seller,["to"]=Buyer,["route"]=Edge},
            Numbers={["due_day"]=due,["start_second"]=123,["silver"]=8}
        };
        if(stop>0)options.Parameters["v5/closure/hold"]=new Record {
            Text={["corridor"]=opening.Routes[Edge].Corridor},Numbers={["from"]=stop,["until"]=stop+duration}
        };
        if(refuse)options.Parameters["v5/member/"+Buyer+"/factor/1"]=new Record {
            Text={["id"]="cautious"}, Numbers={["risk"]=100}
        };
        var rules=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.NonPublic|BindingFlags.Static)!
            .Invoke(null,null)!;
        return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
    }

    private static void Need(bool ok,string why)
    {
        if(!ok)throw new InvalidOperationException(why);
    }

    private static void Conserved(World w,Record start)
    {
        var end=w.Conservation();
        Need(end.N("silver")==start.N("silver") &&
            end.N("grain")+end.N("consumed")==start.N("grain")+end.N("produced"),"Unbalanced post or cargo");
    }

    public static void Check()
    {
        var w=Open();
        var start=w.Conservation();
        Record signed=null,crew=null;
        int depart=0;
        while(w.Day<30)
        {
            w.AdvanceTo(w.Day+1);
            var rows=w.ReadWorldDay().Rows;
            if(!rows.TryGetValue(Ticket,out var r) || r.N("ordered_day")==0)continue;
            if(signed==null)
            {
                signed=r;
                Need(r.S("purchase_intent")!="" && r.S("return_authority")!="" &&
                    r.N("return_fee_limit")==1 && r.N("escrow")>0 && r.S("stage")=="await_letter",
                    "No prior separate postage authorization");
            }
            if(!rows.TryGetValue(Crew,out crew) || crew.S("phase")!="returning")
            {
                Need(r.N("order_sent_day")==0 && r.N("return_fee_paid")==0,"Sent before a return");
                continue;
            }
            depart=w.Day;
            Need(rows["carrier/"+Buyer].N("hands")==0 && crew.N("helped")>0 &&
                r.S("stage")=="return_post" && r.N("order_sent_day")==depart &&
                r.N("escrow")==signed.N("escrow") && crew.S("post_order")==Ticket &&
                crew.N("post_held")==1 && crew.S("post_courier")==crew.S("member/0") &&
                crew.S("post_authority")==signed.S("return_authority") &&
                rows[crew.S("post_courier")].N("earned")==0,"No funded, same-route return post");
            break;
        }
        Need(depart>0,"No returning party");
        var control=Open(refuse:true);
        control.AdvanceTo(depart);
        var barred=control.ReadWorldDay().Rows;
        Need(barred[Ticket].S("stage")=="await_letter" && barred[Ticket].S("return_choice")=="wait" &&
            barred[Crew].N("post_held")==0 && barred[Crew].S("phase")=="returning" &&
            control.State.Accounts[Buyer].Silver==w.State.Accounts[Buyer].Silver+1,
            "Refusal ignored or price taken from principal");
        long trip=w.ReadWorldMap().Rows["edge/"+Buyer+">"+Seller].N("model_movement_seconds");
        long arrival=depart*D+trip;
        w.AdvanceToSecond(arrival-1);
        var live=w.ReadWorldTime().Rows;
        Need(live[Route].N("remaining")==1 && live[Crew].N("remaining")==1 &&
            live[Route].S("courier")==crew.S("post_courier") && live[Route].N("escrow")==signed.N("escrow"),
            "Order outran its courier");
        Conserved(w,start);
        var replay=Open(w.Save());
        int home=(int)((arrival+D-1)/D);
        w.AdvanceTo(home);
        var returned=w.ReadWorldDay().Rows;
        Need(returned[Ticket].N("broker_day")==home && returned[Ticket].N("dispatched_day")==0 &&
            returned[Ticket].N("return_received_at")==arrival && returned[Crew].N("home_at")==arrival &&
            returned[Crew].N("post_held")==0 && returned[Crew].N("post_paid")==1 &&
            returned[crew.S("post_courier")].N("earned")==crew.N("wage/0")+1,
            "Premature review or wrong courier pay");
        w.AdvanceTo(home+1);
        var shipment=w.ReadWorldDay().Rows[Ticket];
        Need(shipment.N("dispatched_day")==home+1 && shipment.N("grain")>0 &&
            shipment.N("delivered_day")==0 && shipment.N("order_sent_day")==depart,
            "No physical seller dispatch");
        int received=0;
        long eaten=0;
        while(w.Day<home+24)
        {
            w.AdvanceTo(w.Day+1);
            var rows=w.ReadWorldDay().Rows;
            if(received==0 && rows[Ticket].N("delivered_day")==w.Day)
            {
                received=w.Day;
                Need(rows["local/"+Buyer].N("eaten")==0,"Ate before landing");
            }
            if(received>0)eaten+=rows["local/"+Buyer].N("eaten");
            if(eaten>=shipment.N("grain"))break;
        }
        replay.AdvanceTo(w.Day);
        Need(received>home+1 && eaten>=shipment.N("grain") && w.StateHash()==replay.StateHash(),
            "Missing actual meal or in-transit save diverged");
        Conserved(w,start);
        Console.WriteLine($"PASS signed D{signed.N("ordered_day")}, return D{depart}, review D{home+1}, " +
            $"received D{received}, consumed {eaten} by D{w.Day}, refusal protected and replay exact");
        Boundaries(depart,home,(int)signed.N("expires"),(int)signed.N("last_send_day"));
    }

    private static void Boundaries(int depart,int home,int expiry,int last)
    {
        var poor=Open(poor:true);
        poor.AdvanceTo(depart);
        var rows=poor.ReadWorldDay().Rows;
        Need(rows[Ticket].N("escrow")>0 && rows[Ticket].N("order_sent_day")==0 &&
            rows[Crew].N("post_held")==0 && rows["granary/"+Buyer].N("budget")==0,
            "Spent protected funds on post");
        var shut=Open(stop:depart*D-1,duration:D);
        shut.AdvanceTo(depart);
        rows=shut.ReadWorldDay().Rows;
        Need(rows[Crew].S("phase")=="returning" && rows[Ticket].N("order_sent_day")==0 &&
            rows[Crew].N("post_held")==0,"Posted through a closed entrance");
        var expired=Open(due:11+last+1-depart);
        expired.AdvanceTo(last+1);
        rows=expired.ReadWorldDay().Rows;
        Need(rows[Ticket].N("unsent_expired_day")==last+1 && rows[Ticket].N("escrow")==0 &&
            rows[Crew].S("phase")=="returning" && rows[Crew].N("post_held")==0,
            "Reopened an expired subscription");
        int delay=expiry+1-home;
        var late=Open(stop:depart*D+1,duration:delay*D);
        var start=late.Conservation();
        late.AdvanceTo(home);
        var live=late.ReadWorldTime().Rows;
        Need(live[Route].N("stopped")>0 && live[Route].N("stopped")==live[Crew].N("stopped"),
            "Closure separated post from courier");
        late.AdvanceTo(expiry+2);
        var order=late.ReadWorldDay().Rows[Ticket];
        Need(order.N("broker_day")==home+delay && order.N("return_fee_paid")==1 &&
            order.N("dispatched_day")==0 && order.S("stage")=="decline" &&
            order.N("refunded_day")==0 && order.N("escrow")>0,"Late letter sold or refunded prematurely");
        late.AdvanceTo(expiry+2+home-depart);
        order=late.ReadWorldDay().Rows[Ticket];
        Need(order.N("refund")>0 && order.N("escrow")==0 && order.N("return_fee_paid")==1,
            "No principal back after seller decline");
        Conserved(late,start);
        Console.WriteLine("PASS insufficient budget, closed departure, expired local order, delayed rejection and refund");
    }
}
