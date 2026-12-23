using MingMo.Core;
using MingMo.Core.Continuity;
using System.Reflection;

static partial class IntroductionChecks
{
    const string Option="v5/market/introductions";
    static readonly FieldInfo Data=typeof(World).GetField("state",BindingFlags.Instance|BindingFlags.NonPublic);
    static void Check(bool ok,string why)
    {
        if(!ok)throw new InvalidDataException(why);
    }
    static World Open(bool enabled=true,bool atlas=true,int? yieldBp=8500)
    {
        var options=new WorldOptions{StartYear=1627};
        if(yieldBp.HasValue)
            options.Parameters["v5/opening/carry"]=new Record{Numbers={["yield_bp"]=yieldBp.Value},
                Text={["basis"]="synthetic_prior_cycle"}};
        options.Parameters[Option]=new Record{Numbers={["enabled"]=enabled?1:0}};
        if (!atlas) options.Parameters["v5/atlas"]=new Record{Numbers={["enabled"]=0}};
        if(yieldBp.HasValue)return Game.OpenWorld(options);

        // Use ordinary opening stocks. Remove just the mutual trading
        // acquaintance. The original mapped services remain available.
        var prepared=WholeWorld.Prepare(options);
        var opening=Geography.Create(prepared);
        Check(opening.Regions["jianghuai"].MarketContacts.Remove("songjiang") &&
            opening.Regions["songjiang"].MarketContacts.Remove("jianghuai"),"missing direct contact control");
        var rules=typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)
            .CreateDelegate<Func<IEnumerable<DomainRule>>>();
        return new World(opening,prepared,rules());
    }

    static void Main(string[] args)
    {
        LocalSignature();
        // Keep the original day-cost acceptance, including the 210-day
        // bound. Physical transit permits the full first agricultural year.
        Exercise(210,false);
        int days=args.Length>0?int.Parse(args[0]):365;
        Exercise(days,true);
        // A poorer prior harvest changes which buyers seek grain. Keep
        // the same roads, market rules and first-year deadline.
        Exercise(days,true,yieldBp:7000);
        Exercise(days,true,yieldBp:null);
    }

    static void Exercise(int duration,bool geographic,int? yieldBp=8500)
    {
        var w=Open(atlas:geographic,yieldBp:yieldBp);
        var routes=w.ReadWorldMap().Rows;
        int stale=0,expiredUnsent=0,unavailable=0,viaSuzhou=0;
        var initial=w.Conservation();
        int prepared=0,sent=0,responses=0,ordered=0,loads=0,received=0,paid=0;
        long shipped=0,delivered=0;
        string proof=null;
        int sentOn=0,firstReview=0;
        for(int d=1; d<=duration; d++)
        {
            w.AdvanceTo(d);
            var state=(WorldState)Data.GetValue(w);
            var rows=state.Domains[World.DayFrame].Rows;
            var balance=w.Conservation();
            Check(initial.N("people")+balance.N("births")-balance.N("deaths")==balance.N("people") &&
                initial.N("grain")+balance.N("produced")-balance.N("consumed")==balance.N("grain") &&
                initial.N("silver")==balance.N("silver"),"regional custody D"+d);
            foreach(var pair in rows.Where(x=>x.Key.StartsWith("introduction/",StringComparison.Ordinal)))
            {
                var r=pair.Value;
                if(r.N("worked_day")!=d)continue;
                string broker=r.S("via");
                Check(r.N("cut")<d&&r.N("input_through")==d-1&&rows["administration/"+broker].N("introduction_today")==1,
                    "additional work without staff");
                Check(r.Refs.Count==2&&r.Refs[0]!=r.Refs[1],"two separate market reports required");
                foreach(var id in r.Refs)
                {
                    var note=state.SignalPools[id];
                    Check(note.Recipient=="region:"+broker&&note.Status=="received"&&note.Values.N("post_readable_day")<=d&&
                      note.Values.N("post_sent_day")>=d-90,"unseen or stale report");
                }
                if(proof==null)
                {
                    proof=r.Refs[0];firstReview=d;sentOn=(int)state.SignalPools[proof].Values.N("post_sent_day");
                    Console.WriteLine($"First review D{d} {r.S("seller")}>{broker}>{r.S("buyer")}");
                }
                prepared++;
            }
            foreach(var pair in rows.Where(x=>x.Key.StartsWith("granary/order/",StringComparison.Ordinal)&&
                x.Value.S("purpose")=="market_introduction"))
            {
                var r=pair.Value;
                if(r.N("inquiry_day")==d)sent++;
                if(r.N("quoted_day")==d)
                {
                    responses++;
                    long durationInDays=routes["edge/"+r.S("broker_leg")].N("service_days");
                    Check(r.N("inquiry_received")>=r.N("inquiry_day")+durationInDays &&
                        r.N("inquiry_received")<d,"seller responded before receiving a dated request");
                    if (d-r.N("inquiry_day")>30)
                    {
                        stale++;
                        Check(r.N("offered")==0,"offered grain against an expired request");
                    }
                }
                if(geographic && r.S("stage")=="visible" && r.N("heard_day")<d &&
                    rows["granary/"+r.S("buyer")].S("stage")=="no_signer")
                {
                    Check(r.N("ordered_day")==0 && r.N("held_silver")==0 && r.N("escrow")==0 &&
                        !rows.ContainsKey("grain_choice/"+r.S("out")),"unavailable buyer authorized a payment");
                    unavailable++;
                }
                if(r.N("ordered_day")==d)
                {
                    ordered++;
                    if(geographic)
                    {
                        var local=rows["local/"+r.S("buyer")];
                        long here=local.N("house_present_light",Math.Max(0,local.N("house_light_fit")-local.N("journey_workers")));
                        Check(Math.Min(here,local.N("house_care_pool"))>local.N("house_care_offered")+local.N("canal_today"),
                            $"D{d} {r.S("buyer")} introduction spent silver without an available local buyer");
                        Check(rows.TryGetValue("grain_choice/"+r.S("out"),out var vote) &&
                            vote.S("choice")=="sign" && vote.S("intent")==r.S("purchase_intent") &&
                            vote.S("actor")==r.S("subscriber") && vote.S("seat")==r.S("purchase_seat") &&
                            vote.S("basis")==r.S("quote") && vote.N("heard")==r.N("heard_day") &&
                            vote.N("blind")==0 && vote.N("charge")==r.N("escrow"),
                            $"D{d} introduced purchase without personal authorization");
                    }
                }
                if(r.N("unsent_expired_day")==d)
                {
                    Check(d==r.N("last_send_day")+1 && r.N("ordered_day")>0 && r.N("order_sent_day")==0 &&
                        r.N("broker_day")==0 && r.N("dispatched_day")==0 && r.N("refunded_day")==d &&
                        r.N("refund")>0 && r.N("refund")==r.N("requested")*r.N("unit_price") &&
                        r.N("held_silver")==0 && r.N("escrow")==0,"unsent order was not fully refunded");
                    expiredUnsent++;
                }
                if(r.N("dispatched_day")==d)
                {
                    var flow=state.FlowPools[r.S("goods")];
                    Check(flow.Route.Count==2&&flow.ReturnRoute.Count==2&&r.N("inquiry_day")>r.N("worked_day")&&
                        r.N("inquiry_received")>r.N("inquiry_day")&&r.N("quoted_day")>r.N("inquiry_received")&&
                        r.N("heard_day")>r.N("quoted_day")&&r.N("ordered_day")>r.N("heard_day")&&r.N("escrow")>=0&&
                        d>r.N("broker_day")&&r.N("broker_day")>r.N("ordered_day")&&r.N("urgent_request")==0,
                        "unauthorized or instantaneous delivery");
                    loads++;shipped+=flow.Grain;
                    if(loads<=3)Console.WriteLine($"D{d} {flow.Origin}>{r.S("via")}>{flow.Destination} {flow.Grain} grain");
                }
                if(r.N("delivered_day")==d){received++;delivered+=r.N("grain");}
                if(r.N("paid_day")==d)
                {
                    var payment=state.FlowPools[r.S("payment")];
                    Check(r.N("delivered_day")>r.N("dispatched_day") && r.N("delivered_day")<d &&
                        payment.Status=="settled" && payment.Basis==r.S("goods") &&
                        payment.Silver==r.N("grain")*r.N("unit_price") && r.N("held_silver")==0,
                        "unmatched or premature remittance");
                    if(r.S("seller")=="jianghuai" && r.S("via")=="suzhou" && r.S("buyer")=="songjiang")
                    {
                        var receipt=rows["grain_memory/"+r.S("out")];
                        Check(receipt.S("intent")==r.S("purchase_intent") && receipt.N("received")==r.N("grain") &&
                            receipt.N("learned")==r.N("delivered_day"),"buyer lacked a local receipt for the introduced cargo");
                        viaSuzhou++;
                    }
                    paid++;
                }
            }
            // Longer runs still audit later orders, without requiring the
            // first year's shortage of outbound carriers to persist.
            if(d==Math.Min(duration,365))
            {
                Check(prepared>0&&sent>0&&responses>0,"missing civilian introduction");
                if(geographic && yieldBp.HasValue)
                    // The actual recipients have lost the ability to sign.
                    // LocalSignature exercises an authorized order without a courier.
                    Check(unavailable>0 && ordered==0 && expiredUnsent==0 && loads==0 && received==0 && paid==0,
                        "expected received terms without authority to spend");
                else
                {
                    Check(ordered>0&&shipped>0&&delivered>0&&paid>0,"missing civilian supply path");
                    if(geographic)Check(viaSuzhou>0,"no settled Jianghuai purchase through Suzhou");
                }
            }
        }
        Console.WriteLine($"geographic={geographic} yield_bp={yieldBp?.ToString()??"ordinary_via_suzhou"} no_signer_days={unavailable} unsent_refunds={expiredUnsent} late={stale} D{duration} reviewed {prepared} sent {sent} replies {responses} signed {ordered} dispatched {loads}/{shipped} delivered {received}/{delivered} remitted {paid}");
        Check(paid<=received&&received<=loads&&delivered<=shipped,"overdelivery");
        if(!geographic)return;
        Check(stale>0,"unexercised long inquiry");
        if(yieldBp!=8500)return;
        var control=Open(false);
        control.AdvanceTo(firstReview);
        Check(control.ReadWorldDay().Rows.Keys.All(k=>!k.StartsWith("introduction/",StringComparison.Ordinal)),"disabled introductions");
        var cut=Open();
        cut.AdvanceTo(sentOn);
        cut.WithholdStatistic(proof,"introduction-hold");
        cut.AdvanceTo(firstReview);
        Check(!cut.ReadWorldDay().Rows.Any(p=>p.Key.StartsWith("introduction/",StringComparison.Ordinal)&&p.Value.Refs.Contains(proof)),
            "withheld evidence was reused");
        var timed=Open();
        timed.AdvanceToSecond((firstReview-1L)*86400+12*3600+9);
        var mid=timed.ReadWorldTime().Rows.Where(p=>p.Key.StartsWith("introduction/",StringComparison.Ordinal))
            .Select(p=>p.Value).First(n=>n.N("worked_day")==firstReview);
        Check(mid.N("seconds")==4*3600 && mid.S("status")=="working","lunch break earned time");
        var copy=Game.Restore(timed.Save());
        timed.AdvanceTo(firstReview+1);
        copy.AdvanceTo(firstReview+1);
        Check(copy.StateHash()==timed.StateHash(),"interrupt changed review");
    }
}
