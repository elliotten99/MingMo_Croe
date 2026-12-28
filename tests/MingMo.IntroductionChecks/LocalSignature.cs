using MingMo.Core;
using MingMo.Core.Continuity;
using System.Reflection;

static partial class IntroductionChecks
{
    // Authorize one real treasury payment. World moves it into custody
    // and posts the receipt independently of the broker's test offer.
    static DomainPlan Grant(MonthInput i)
    {
        var p=Polities.Plan(i);
        if(i.Month==1)p.Policies.Add(new Policy{Kind="relief",Purpose="food_relief",Region="north_china",
            Polity="ming",Limit=8,Basis="test/appropriation",StartMonth=1,EndMonth=1});
        return p;
    }

    static World GrantWorld(string save=null)
    {
        var options=WholeWorld.Prepare(new WorldOptions{StartYear=1627,Relief=true});
        var opening=Geography.Create(options);
        var rules=typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)
            .CreateDelegate<Func<IEnumerable<DomainRule>>>()()
            .Select(r=>r.Id=="polities"?new DomainRule("polities","1",Polities.Initial,Grant):r);
        return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
    }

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
        T Bind<T>(string name,World site=null) where T:Delegate =>
            typeof(World).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).CreateDelegate<T>(site??world);
        const string fund="relief/"+home, signature="grain_signed/"+ticket, grant="v5/food_relief_silver";
        var room=new SortedDictionary<string,long>{{"north_china>jianghuai",0}};
        DomainState Offer(long hands,long care=0,int heard=1,World site=null,Record aid=null)
        {
            site??=world;
            int day=site.Day+1;
            var plan=new DomainState();
            foreach(var region in state.Accounts.Keys)
            {
                plan.Row("granary/"+region);
                plan.Row("local/"+region);
            }
            var local=plan.Row(here);
            local.Numbers["available_cash"]=25;
            local.Numbers["house_present_light"]=local.Numbers["house_care_pool"]=hands;
            var book=plan.Row(pantry);
            book.Numbers["seek"]=6;
            book.Numbers["budget"]=10;
            var offer=plan.Row(key);
            var t=offer.Text;
            t["purpose"]=aid!=null?"food_relief":"market_introduction";
            t["stage"]="visible"; t["out"]=ticket; t["quote"]="received";
            t["seller"]="nanjing"; t["via"]="jianghuai"; t["buyer"]=home;
            t["local_leg"]="jianghuai>north_china"; t["back"]="north_china>jianghuai";
            t["seller_leg"]="nanjing>jianghuai"; t["broker_leg"]="jianghuai>nanjing";
            offer.Numbers["heard_day"]=aid==null?heard:day-1;
            offer.Numbers["expires"]=day+58;
            offer.Numbers["offered"]=4;
            offer.Numbers["unit_price"]=2;
            if(care>0)
            {
                var buyer=Bind<Func<DomainState,string,string,long,int,string,Record>>("Participant");
                buyer(plan,home,"factor",1,2,"").Numbers["care_basis"]=care;
            }
            if(aid!=null)plan.Rows.Add(fund,aid);
            Bind<Action<int,WorldState,DomainState,SortedDictionary<string,long>>>("SignGranaryDay",site)
                (day,(WorldState)Data.GetValue(site),plan,room);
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
        Record Fund(string share,string receipt=null)
        {
            var money=new Record{Numbers={["available"]=8,[share]=8}};
            if(receipt!=null)money.Refs.Add(receipt);
            return money;
        }
        void Denied(World site,Record money,string reason)
        {
            long available=money.N("available");
            var r=Offer(0,site:site,aid:money).Rows;
            Check(!r.ContainsKey(vote) && !r.ContainsKey(signature) && r[key].N("ordered_day")==0 &&
                r[key].N("escrow")==0 && r[fund].N("available")==available && r[pantry].N("budget")==10 &&
                r[pantry].N("pending")==0 && r[here].N("available_cash")==25,reason);
        }

        const string fake="v5/food_grant/test";
        Denied(world,Fund(fake),"invented grant paid for food");
        var relief=GrantWorld();
        long silver=relief.Conservation().N("silver");
        relief.AdvanceTo(60);
        var paid=relief.State;
        var flow=paid.FlowPools.Values.Single(p=>p.Basis=="test/appropriation");
        var note=paid.SignalPools.Values.Single(n=>n.Topic=="relief_arrived" && n.Recipient=="region:"+home && n.Values.Refs.Contains(flow.Id));
        string share="v5/food_grant/"+flow.Id;
        Check(flow.Status=="settled" && flow.Origin=="treasury:ming" && flow.Destination==home &&
            flow.Silver==8 && paid.Accounts[home].N(grant)==8 && paid.Accounts[home].N(share)==8 &&
            note.Status=="pending" && relief.Conservation().N("silver")==silver,"missing funded relief control");
        Denied(relief,Fund(share,note.Id),"unread relief return authorized spending");
        var withheld=GrantWorld(relief.Save());
        withheld.WithholdStatistic(note.Id,"withhold-grant");
        withheld.AdvanceTo(61);
        relief.AdvanceTo(61);
        Denied(withheld,Fund(share,note.Id),"withheld relief return authorized spending");
        Denied(relief,Fund(share,"unrelated"),"wrong receipt authorized spending");
        Denied(relief,Fund(fake,note.Id),"genuine receipt authorized a different share");
        var excess=Fund(share,note.Id);
        excess.Numbers["available"]=excess.Numbers[share]=9;
        Denied(relief,excess,"overstated grant authorized spending");
        var mixed=Fund(share,note.Id);
        mixed.Numbers[fake]=mixed.Numbers[share]=4;
        Denied(relief,mixed,"partial real grant covered an invented share");
        var authorized=Offer(0,site:relief,aid:Fund(share,note.Id));
        var aid=authorized.Rows;
        var receipt=relief.State.SignalPools[note.Id];
        Check(receipt.Status=="received" && receipt.Values.N("post_readable_day")==62 &&
            !aid.ContainsKey(vote) && aid[signature].Refs.Single()==note.Id &&
            aid[signature].N("authority/part/"+share)==8 &&
            aid[signature].S("authority/actor")==fund && aid[key].N("ordered_day")==62 &&
            aid[key].N("escrow")==8 && aid[key].N(share)==8 && aid[fund].N("available")==0 &&
            aid[pantry].N("budget")==10 && aid[here].N("available_cash")==25 &&
            relief.Conservation().N("silver")==silver && withheld.Conservation().N("silver")==silver,
            "restricted grant drew on ordinary authority");

        // Even a genuine signature cannot be moved to a different grant
        // between reservation and debit, including an equal-value swap.
        var schedule=Bind<Action<int,DomainState,Action<int,int,string,Action>>>("ScheduleGranary",relief);
        var holder=((WorldState)Data.GetValue(relief)).Accounts[home];
        long ordinary=holder.Silver;
        aid[key].Numbers.Remove(share);
        aid[key].Numbers[fake]=8;
        bool rejected=false;
        try { schedule(62,authorized,(_,_,_,act)=>act()); }
        catch(InvalidOperationException ex) when(ex.Message.Contains("Unmatched relief authorization")) { rejected=true; }
        Check(rejected && holder.N(grant)==8 && holder.N(share)==8 && holder.Silver==ordinary,
            "substituted grant consumed cash");
        aid[key].Numbers.Remove(fake);
        aid[key].Numbers[share]=8;
        schedule(62,authorized,(_,_,_,act)=>act());
        Check(holder.N(grant)==0 && holder.N(share)==0 && holder.Silver==ordinary && aid[key].N("escrow")==8,
            "signed relief failed to reach escrow from its own share");
        Console.WriteLine("PASS real grant 8, unread, withheld, mismatched, excessive, mixed and substituted shares refused");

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
