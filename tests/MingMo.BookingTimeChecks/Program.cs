using System.Text.Json;
using MingMo.Core;

internal static class BookingTimeChecks
{
    const long Day=World.SecondsPerDay, Hour=3600;
    const string Site="middle_yangtze", Home="central_plains", Work=Home+">"+Site;
    const int ReleaseDay=27;
    const string Buyer="southeast", House="private:joseon:port_merchants", Sea=Buyer+">joseon";
    static readonly JsonSerializerOptions Fields=new() { IncludeFields=true };

    static void Check(bool ok,string why)
    {
        if(!ok)throw new InvalidOperationException(why);
    }

    static void Equal<T>(T left,T right,string why)
    {
        Check(JsonSerializer.Serialize(left,Fields)==JsonSerializer.Serialize(right,Fields),why);
    }

    // Only the clock's chain identity changes with the input calendar. The
    // detached views retain all quantities, timestamps, text and references.
    static void SameRows(DomainState left,DomainState right,string name,string chain=null)
    {
        if(chain!=null)
        {
            left.Rows["clock"].Text.Remove(chain);
            right.Rows["clock"].Text.Remove(chain);
        }
        Check(left.Rows.Keys.SequenceEqual(right.Rows.Keys),name+" row set");
        foreach(var (key,a) in left.Rows)
        {
            var b=right.Rows[key];
            Check(a.Numbers.SequenceEqual(b.Numbers) && a.Text.SequenceEqual(b.Text) &&
                a.Refs.SequenceEqual(b.Refs),name+" "+key);
        }
    }

    sealed record Cut(WorldState State,Record Custody,DomainState Closed,DomainState Time,DomainState Map);

    static Cut At(World w,long second)
    {
        w.AdvanceToSecond(second);
        return new Cut(w.State,w.Conservation(),w.ReadWorldDay(),w.ReadWorldTime(),w.ReadWorldMap());
    }

    static void Compare(Cut open,Cut future,long initialSilver)
    {
        string label=$"at {open.Time.Rows["clock"].N("now")}s";
        var a=open.State;
        var b=future.State;
        foreach(var (id,account) in a.Accounts)
        {
            long x=account.Silver,y=b.Accounts[id].Silver;
            Check(x==y,$"{label} {id} silver open={x} future={y}");
        }
        Equal(a.Accounts,b.Accounts,label+" accounts");
        Equal(a.FlowPools,b.FlowPools,label+" shipments");
        Equal(a.SignalPools,b.SignalPools,label+" messages");
        Equal(a.Known,b.Known,label+" received news");
        var totals=open.Custody;
        Check(totals.N("silver")==initialSilver,label+" lost silver");
        Equal(totals,future.Custody,label+" custody");
        SameRows(open.Closed,future.Closed,label+" day","chain");
        SameRows(open.Time,future.Time,label+" time","last_close");
        SameRows(open.Map,future.Map,label+" map");
    }

    static World Open(WorldOptions o)=>Game.OpenNew(o,Game.WorldBaseline);

    // Close only after the transaction. By default the obstruction also
    // covers the day-end departure. A short interval isolates a later debt
    // dispatch without changing entry conditions at the day boundary.
    static void Pair(WorldOptions o,string edge,int day,int hour,string payer,
        Action<World,long> control,long until=0,bool segment=false)
    {
        var open=Open(o);
        long initial=open.Conservation().N("silver");
        long at=(day-1)*Day+hour*Hour;
        open.AdvanceTo(day-1);
        var map=open.ReadWorldMap().Rows;
        var route=map["edge/"+edge];
        Check(map["map"].N("enabled")==1 && route.N("free_at_close")>0 &&
            route.N("scheduled_seconds")>0,"need an available physical service "+edge);
        var changed=Game.PrepareNewOptions(o,Game.WorldBaseline);
        changed.Parameters.Add(segment?"v5/linkstop/later":"v5/closure/later",new Record {
            Text={[segment?"segment":"corridor"]=segment?route.Refs.First()["segment/".Length..]:route.S("corridor")},
            Numbers={["from"]=at+1,["until"]=until==0?day*Day+Hour:until}});
        var future=Game.Open(changed);
        var prior=At(open,at-1);
        Compare(prior,At(future,at-1),initial);
        var booked=At(open,at);
        var other=At(future,at);
        long debit=prior.State.Accounts[payer].Silver-booked.State.Accounts[payer].Silver;
        control(open,debit);
        future.AdvanceToSecond(at+1);
        Check(future.ReadWorldMap().Rows["edge/"+edge].N("closed_at_entry")==1 &&
            future.ReadWorldTime().Rows.ContainsKey("closed/"+edge),"closure not effective at +1s");
        Check(open.Conservation().N("silver")==initial && future.Conservation().N("silver")==initial,
            "unbalanced custody after the cut");
        Console.WriteLine($"CONTROL D{day} {hour:D2}:00 {payer} debit={debit} {edge} free={route.N("free_at_close")}");
        Compare(booked,other,initial);
    }

    static void Bond()
    {
        const string seller="nanjing",outward=seller+">jianghuai";
        var o=new WorldOptions{StartYear=1627};
        // Leave the seller one market contact in both branches. The bond
        // is per piece, so suppressing only one of many copies would mask it.
        var map=Open(o).ReadWorldMap().Rows;
        foreach(var id in new[]{"suzhou","middle_yangtze"})
            o.Parameters["v5/closure/"+id]=new Record {
                Text={["corridor"]=map["edge/"+seller+">"+id].S("corridor")},
                Numbers={["from"]=30*Day+1,["until"]=32*Day}};
        Pair(o,outward,31,9,seller,(w,debit)=>{
            w.AdvanceTo(31);
            var rows=w.ReadWorldDay().Rows;
            var offer=rows["trade/offer/"+seller];
            Check(offer.N("bond")==debit && debit>0 && offer.N("cloth")==1 &&
                rows.Single(p=>p.Key.StartsWith("trade/post/"+seller+">",StringComparison.Ordinal)).Key==
                    "trade/post/"+outward,"one locked piece and a single advertised route required");
        });
    }

    static void Cloth()
    {
        const string seller="nanjing",buyer="jianghuai",outward=seller+">"+buyer;
        var o=new WorldOptions{StartYear=1627};
        var route=Open(o).ReadWorldMap().Rows["edge/"+outward];
        int day=checked((int)(31+route.N("service_days")+1));
        Pair(o,buyer+">"+seller,day,9,buyer,(w,debit)=>{
            var key="trade/post/"+outward;
            var offer=w.ReadWorldDay().Rows[key];
            Check(offer.N("heard_day")==day-1 && offer.N("escrow")==0 && debit>0 &&
                debit==offer.N("total"),"missing funded domestic reply");
            w.AdvanceTo(day);
            var order=w.ReadWorldDay().Rows[key];
            Check(order.N("ordered_day")==day && order.N("escrow")==debit &&
                order.S("edge")==buyer+">"+seller,"domestic escrow without a return leg");
        });
    }

    static WorldOptions ForeignOptions()
    {
        var o=new WorldOptions{StartYear=1627};
        o.Parameters["v5/foreign"]=new Record {
            Text={["buyer"]=Buyer,["basis"]="synthetic_consignment"},
            Numbers={["units"]=1,["budget"]=20,["first_day"]=31}};
        o.Parameters["v5/foreign/"+House]=new Record {
            Text={["out"]=Sea,["back"]="joseon>"+Buyer,["local_use"]="clothing/joseon"},
            Numbers={["stock"]=1,["ask"]=2,["local_need"]=1,["local_value"]=1}};
        return o;
    }

    static void Reopening()
    {
        const long issue=30*Day+9*Hour;
        string corridor=Open(ForeignOptions()).ReadWorldMap().Rows["edge/"+Sea].S("corridor");
        World Blocked(long until)
        {
            var o=ForeignOptions();
            o.Parameters["v5/closure/tide"]=new Record {
                Text={["corridor"]=corridor},Numbers={["from"]=issue-1,["until"]=until}};
            return Open(o);
        }
        var closed=Blocked(31*Day+Hour);
        var reopening=Blocked(issue+1);
        long initial=closed.Conservation().N("silver");
        var prior=At(closed,issue-1);
        Compare(prior,At(reopening,issue-1),initial);
        var now=At(closed,issue);
        Check(now.Map.Rows["edge/"+Sea].N("closed_at_entry")==1 && now.Custody.N("foreign_escrow")==0 &&
            now.State.Accounts[Buyer].Silver==prior.State.Accounts[Buyer].Silver,"closed route funded a foreign order");
        var other=At(reopening,issue);
        reopening.AdvanceToSecond(issue+1);
        Check(reopening.ReadWorldMap().Rows["edge/"+Sea].N("closed_at_entry")==0,"route did not reopen");
        Compare(now,other,initial);
    }

    static void Foreign()
    {
        Pair(ForeignOptions(),Sea,31,9,Buyer,(w,debit)=>{
            var quote=w.ReadWorldDay().Rows["foreign/quote/"+House];
            Check(debit>0 && debit==quote.N("total") && debit==w.Conservation().N("foreign_escrow"),
                "missing funded foreign order");
            w.AdvanceTo(31);
            var bill=w.ReadWorldDay().Rows["foreign/order/1"];
            Check(bill.S("partner")==House && bill.S("edge")==Sea && bill.N("escrow")==debit,
                "foreign escrow without its order");
        },segment:true);
    }

    static WorldOptions CanalOptions()
    {
        var o=new WorldOptions{StartYear=1627};
        o.Parameters["v5/canal/"+Site]=new Record {Text={["origin"]=Home},
            Numbers={["damage"]=30,["deadline_day"]=40,["effective_day"]=ReleaseDay}};
        return o;
    }

    static void Canal()
    {
        Pair(CanalOptions(),Work,ReleaseDay,7,Site,(w,debit)=>{
            var totals=w.Conservation();
            Check(debit==1 && totals.N("canal/wages_held")==1 && totals.N("canal/kits_held")==1,
                "unfunded crew or missing kit");
            w.AdvanceTo(ReleaseDay);
            var job=w.ReadWorldDay().Rows["canal/"+Site];
            Check(job.N("released_day")==ReleaseDay && job.S("work_edge")==Work &&
                job.N("worked_day")==0,"crew has no journey");
        });
    }

    static void AddDebt(WorldOptions o,string id,int day,int hour=18)
    {
        o.Parameters["v5/debt/"+id]=new Record {
            Text={["claim"]=id,["from"]=Home,["to"]=Site,["route"]=Work},
            Numbers={["silver"]=1,["due_day"]=day,["start_second"]=hour*Hour}};
    }

    static void Debt()
    {
        var o=new WorldOptions{StartYear=1627};
        AddDebt(o,"ordinary",1);
        Pair(o,Work,1,18,Home,(w,debit)=>{
            var journey=w.ReadWorldTime().Rows["journey/due/ordinary"];
            Check(debit==1 && w.Conservation().N("old_debt_custody")==1 &&
                journey.N("started")==18*Hour && journey.N("elapsed")==0 &&
                journey.S("route")==Work,"missing on-time debt dispatch");
        });
    }

    static void Capacity()
    {
        var o=CanalOptions();
        var reference=Open(o);
        reference.AdvanceTo(ReleaseDay-1);
        long slots=reference.ReadWorldMap().Rows["edge/"+Work].N("free_at_close");
        Check(slots>0 && reference.State.Accounts[Home].Silver>=slots,"unfunded capacity probe");
        for(int i=0;i<slots;i++)AddDebt(o,"late"+i,ReleaseDay);
        // Debt principal and crew wages come from different accounts. Only
        // carrier capacity is shared. No debt has posted at 07:00.
        Pair(o,Work,ReleaseDay,7,Site,(w,debit)=>{
            Check(w.Conservation().N("old_debt_custody")==0 &&
                !w.ReadWorldTime().Rows.Keys.Any(k=>k.StartsWith("journey/due/late",StringComparison.Ordinal)),
                "evening debt posted early");
            w.AdvanceTo(ReleaseDay);
            var rows=w.ReadWorldDay().Rows;
            var debts=rows.Where(p=>p.Key.StartsWith("due/late",StringComparison.Ordinal))
                .Select(p=>p.Value).ToArray();
            long crew=rows["canal/"+Site].N("released_day")==ReleaseDay?1:0;
            Check(debit==crew && debts.Length==slots && debts.All(r=>r.N("held")==1) &&
                debts.Count(r=>r.N("sent_day")==ReleaseDay)+crew==slots &&
                rows["road/"+Work].N("new_load")==slots,"the open control must fill the service exactly");
        },(ReleaseDay-1)*Day+18*Hour+1);
    }

    static void Release()
    {
        var o=CanalOptions();
        var reference=Open(o);
        reference.AdvanceTo(ReleaseDay-1);
        var edge=reference.ReadWorldMap().Rows["edge/"+Work];
        long slots=edge.N("free_at_close"), dawn=(ReleaseDay-1)*Day;
        Check(slots>1 && reference.State.Accounts[Home].Silver>=slots,"need two funded dispatch cuts");
        // The first slot is returned at 06:00. All later reservations
        // survive until 18:00 even though the second closure is scheduled.
        for(int i=0;i<slots;i++)AddDebt(o,"reserved"+i,ReleaseDay,i==0?6:18);
        foreach(int hour in new[]{6,18})
            o.Parameters["v5/closure/cancel"+hour]=new Record {
                Text={["corridor"]=edge.S("corridor")},
                Numbers={["from"]=dawn+hour*Hour,["until"]=dawn+hour*Hour+1}};
        var w=Open(o);
        long initial=w.Conservation().N("silver");
        w.AdvanceToSecond(dawn+7*Hour);
        var custody=w.Conservation();
        Check(custody.N("old_debt_custody")==1 && custody.N("canal/wages_held")==1 &&
            !w.ReadWorldTime().Rows.ContainsKey("journey/due/reserved0"),"unreleased early cancellation");
        var resumed=Game.Restore(w.Save());
        w.AdvanceTo(ReleaseDay);
        resumed.AdvanceTo(ReleaseDay);
        var rows=w.ReadWorldDay().Rows;
        Check(w.StateHash()==resumed.StateHash() && w.Conservation().N("silver")==initial &&
            rows["canal/"+Site].N("released_day")==ReleaseDay && rows["road/"+Work].N("new_load")==1 &&
            rows.Where(p=>p.Key.StartsWith("due/reserved",StringComparison.Ordinal))
                .Count(p=>p.Value.N("held")==1 && p.Value.N("sent_day")==0 && p.Value.S("state")=="await_reopening")==slots,
            "cancelled reservations became trips, lost custody or changed on reload");
    }

    static int Main(string[] args)
    {
        var checks=new Dictionary<string,Action> {
            ["debt"]=Debt,["bond"]=Bond,["cloth"]=Cloth,["foreign"]=Foreign,["canal"]=Canal,
            ["capacity"]=Capacity,["release"]=Release,["reopening"]=Reopening};
        int failures=0;
        foreach(var name in args.Length==0?checks.Keys.ToArray():args)
        {
            try { checks[name](); Console.WriteLine("PASS "+name); }
            catch(Exception ex) { failures++; Console.Error.WriteLine($"FAIL {name} {ex}"); }
        }
        return failures==0?0:1;
    }
}
