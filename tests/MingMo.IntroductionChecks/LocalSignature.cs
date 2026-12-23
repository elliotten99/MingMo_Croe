using MingMo.Core;
using System.Reflection;

static partial class IntroductionChecks
{
    // Isolate the buyer's sitting after a broker's reply. The full runs
    // below exercise the separate report, office, route and price proofs.
    static void LocalSignature()
    {
        const string home="north_china", ticket="market_introduction/jianghuai/1";
        const string key="granary/order/"+ticket, vote="grain_choice/"+ticket;
        const string here="local/"+home, pantry="granary/"+home;
        var world=Open();
        world.AdvanceTo(1);
        var state=(WorldState)Data.GetValue(world);
        T Bind<T>(string name) where T:Delegate =>
            typeof(World).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).CreateDelegate<T>(world);
        var sign=Bind<Action<int,WorldState,DomainState,SortedDictionary<string,long>>>("SignGranaryDay");
        var room=new SortedDictionary<string,long>{{"north_china>jianghuai",0}};
        DomainState Offer(long hands,long care=0,bool relief=false,int heard=1)
        {
            var plan=new DomainState();
            foreach(var site in state.Accounts.Keys)
            {
                plan.Row("granary/"+site);
                plan.Row("local/"+site);
            }
            var local=plan.Row(here);
            local.Numbers["available_cash"]=25;
            local.Numbers["house_present_light"]=local.Numbers["house_care_pool"]=hands;
            var book=plan.Row(pantry);
            book.Numbers["seek"]=6;
            book.Numbers["budget"]=10;
            var offer=plan.Row(key);
            var t=offer.Text;
            t["purpose"]=relief?"food_relief":"market_introduction";
            t["stage"]="visible"; t["out"]=ticket; t["quote"]="received";
            t["seller"]="nanjing"; t["via"]="jianghuai"; t["buyer"]=home;
            t["local_leg"]="jianghuai>north_china"; t["back"]="north_china>jianghuai";
            t["seller_leg"]="nanjing>jianghuai"; t["broker_leg"]="jianghuai>nanjing";
            offer.Numbers["heard_day"]=heard;
            offer.Numbers["expires"]=60;
            offer.Numbers["offered"]=4;
            offer.Numbers["unit_price"]=2;
            if(care>0)
            {
                var buyer=Bind<Func<DomainState,string,string,long,int,string,Record>>("Participant");
                buyer(plan,home,"factor",1,2,"").Numbers["care_basis"]=care;
            }
            if(relief)
            {
                var fund=plan.Row("relief/"+home);
                fund.Numbers["available"]=fund.Numbers["v5/food_grant/test"]=8;
            }
            sign(2,state,plan,room);
            return plan;
        }

        var blocked=Offer(0).Rows;
        var late=Offer(1,heard:2).Rows;
        var wait=Offer(1,care:10).Rows;
        foreach(var f in new[]{blocked,late,wait})
            Check(f[key].S("stage")=="visible" && f[key].N("ordered_day")==0 && f[key].N("escrow")==0 &&
                f[pantry].N("budget")==10 && f[pantry].N("pending")==0 && f[here].N("available_cash")==25,
                "introduction spent ordinary silver without a buyer's decision");
        Check(!blocked.ContainsKey(vote) && blocked[pantry].S("stage")=="no_signer" &&
            !late.ContainsKey(vote) && wait[vote].S("choice")=="wait","unavailable, unread and declined conflated");
        var aid=Offer(0,relief:true).Rows;
        Check(!aid.ContainsKey(vote) && aid[key].N("escrow")==8 && aid[key].N("v5/food_grant/test")==8 &&
            aid["relief/"+home].N("available")==0 && aid[pantry].N("budget")==10 &&
            aid[here].N("available_cash")==25,"restricted grant drew on ordinary authority");

        var signed=Offer(1);
        var rows=signed.Rows;
        var order=rows[key];
        Check(rows[vote].S("choice")=="sign" && rows[vote].S("intent")==order.S("purchase_intent") &&
            rows[vote].S("actor")==order.S("subscriber") && rows[vote].N("heard")==1 &&
            order.N("ordered_day")==2 && order.N("escrow")==8 && rows[here].N("available_cash")==17 &&
            rows[pantry].N("budget")==2 && rows[pantry].N("pending")==4,"unfunded or unsigned introduction");
        var balance=state.Accounts[home];
        long opening=balance.Silver;
        Bind<Action<int,DomainState,Action<int,int,string,Action>>>("ScheduleGranary")(2,signed,(_,_,_,act)=>act());
        var post=Bind<Action<int,DomainState,SortedDictionary<string,long>,Record>>("PostSignedOrder");
        int last=(int)order.N("last_send_day");
        rows[here].Numbers["house_present_light"]=0;
        post(last,signed,room,order);
        Check(last>2 && balance.Silver==opening-8 && order.S("stage")=="await_letter" &&
            order.N("order_sent_day")==0 && !rows.ContainsKey("grain_memory/"+ticket),"premature release");
        post(last+1,signed,room,order);
        Bind<Action<int,DomainState>>("DeliverGranaryDay")(last+1,signed);
        var memory=rows["grain_memory/"+ticket];
        Check(order.N("unsent_expired_day")==last+1 && order.N("refund")==8 && balance.Silver==opening &&
            order.N("escrow")==0 && order.N("held_silver")==0 && rows[pantry].N("pending")==0 &&
            memory.S("outcome")=="unsent" && memory.S("intent")==rows[vote].S("intent") &&
            memory.N("learned")==last+1,"unposted personal order lost its refund after staff left");
        Console.WriteLine("PASS introduction requires a local buyer, restricted grants and unsent refunds remain distinct");
    }
}
