using MingMo.Core;
using System.Reflection;

internal static class LongJourney
{
    private const string From="sichuan", To="xian", Route=From+">"+To;
    private const long Day=World.SecondsPerDay;
    static World Open(bool legacy=false,bool reluctant=false,bool localCash=false)
    {
        var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        if(legacy)options.Parameters["v5/autonomy"]=new Record {Numbers={["enabled"]=0}};
        var opening=Geography.Create(options);
        foreach(var region in opening.Regions.Values)region.MarketContacts.Clear();
        opening.Regions[To].Numbers["dependent_share_bp"]=10000;
        // A new resident can become available while help is on the road.
        // Isolate the distant charter by ruling out a paid local substitute.
        if(!localCash)opening.Regions[To].Silver=0;
        if(reluctant)options.Parameters["v5/member/"+From+"/household/1"]=new Record
        {
            Text={["id"]="reluctant"},Numbers={["risk"]=100}
        };
        options.Parameters["v5/debt/local"]=new Record {
            Text={["claim"]="local",["from"]=From,["to"]=To,["route"]=Route},
            Numbers={["due_day"]=1,["start_second"]=123,["silver"]=8}
        };
        var rules=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.NonPublic|BindingFlags.Static)!
            .Invoke(null,null)!;
        return new World(opening,options,rules);
    }

    // The original opening leaves the recipient able to buy a local shift.
    // Neither the party already on the road nor its sponsor can cancel on
    // the strength of an event they have yet to observe.
    static void EarlyLocalService(long roundTrip)
    {
        var w=Open(localCash:true);
        var opening=w.Conservation();
        long post=w.ReadWorldMap().Rows["edge/"+To+">"+From].N("model_movement_seconds");
        Record bid=null,local=null;
        long served=0,heard=0,paid=0;
        for(int d=1;d<=2*roundTrip+6;d++)
        {
            w.AdvanceTo(d);
            var rows=w.ReadWorldDay().Rows;
            var debt=rows["due/local"];
            paid+=debt.N("deliver_today");
            if(rows.TryGetValue("work_offer/"+From,out var offer) && offer.S("service")==Route)
            {
                Need(bid==null && offer.N("escrow")==4 && debt.N("held")==8,"duplicate distant charter");
                bid=offer;
            }
            if(rows.TryGetValue("work_offer/"+To,out var hire) && hire.S("service")==Route)
            {
                string key=hire.S("evidence");
                var order=rows["landing_order/"+To];
                Need(local==null && order.N("meal_gap")>order.N("free_silver") &&
                    order.N("displaced/"+key)==1 && hire.N("escrow")==1 &&
                    rows["judgment/"+To+"/carrier"].N("score:"+key)==7,"wrong local reserve");
                local=hire;
            }
            if(!rows.TryGetValue("outstation/"+Route,out var crew))continue;
            var sponsor=rows[bid.S("sponsor_seat")];
            if(rows.TryGetValue("work_shift/"+To,out var shift) && shift.S("service")==Route)
            {
                Need(served==0 && local.N("agreed_day")==d-1 && shift.N("paid")==1 &&
                    shift.N("helped")==1 && rows[local.S("sponsor_seat")].N("spent_wages")==1 &&
                    crew.S("phase")=="outbound" && debt.N("held")==8,"unbacked local service");
                served=d;
            }
            if(served>0 && heard==0)
            {
                var report=rows[bid.S("evidence")];
                long arrival=served*Day+post;
                if(d*Day<arrival)Need(report.S("state")=="stranded","instant remote clearance");
                else
                {
                    Need(report.S("state")=="cleared" && report.N("sent_at")==served*Day &&
                        report.N("delivered_at")==arrival && report.N("read_day")==d+1,"clearance post timing");
                    heard=report.N("read_day");
                }
            }
            if(crew.S("phase")!="home")
            {
                Need(crew.N("held")==4 && sponsor.N("spent_wages")==0,"remote wage settled early");
                continue;
            }
            var end=w.Conservation();
            Need(served>0 && heard>served && heard<d && paid==8 && debt.N("held")==0 &&
                debt.N("paid_day")*Day<crew.N("arrived_at") && crew.N("helped")==0 &&
                crew.N("paid")==4 && crew.N("missed_parts")==0 && crew.N("eaten_parts")>0 &&
                sponsor.N("spent_wages")==4 && sponsor.N("last_receipt_at")==crew.N("home_at") &&
                sponsor.S("last_result")=="no_service" && end.N("silver")==opening.N("silver") &&
                end.N("grain")+end.N("consumed")-end.N("produced")==opening.N("grain"),
                "duplicated principal or missing cost of the returning party");
            Console.WriteLine($"PASS local hire D{served} paid 1, clearance read D{heard}, empty return D{d} paid 4");
            return;
        }
        throw new InvalidOperationException("missing competing local hire or return");
    }

    static void Need(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    public static void Check()
    {
        var world=Open();
        var wallet=world.Conservation();
        Record bid=null;
        int ordered=0,arrived=0,read=0;
        var routes=world.ReadWorldMap().Rows;
        long roundTrip=routes["edge/"+Route].N("service_days")+routes["edge/"+To+">"+From].N("service_days");
        EarlyLocalService(roundTrip);
        // Initial delivery plus report, preparation and a full relief circuit.
        for(int d=1;d<=2*roundTrip+6;d++)
        {
            world.AdvanceTo(d);
            var f=world.ReadWorldDay().Rows;
            if(f.TryGetValue("work_offer/"+From,out var job) && job.S("service")==Route)
            {
                Need(bid==null && f["due/local"].N("held")==8,"principal lost or competing relief");
                bid=job;ordered=d;read=(int)f[job.S("evidence")].N("read_day");
                Need(read==d && roundTrip>30 && bid.N("journey_days")==roundTrip && bid.N("escrow")>1 &&
                    bid.N("escrow")<=8 && bid.N("pack")>0 && bid.N("billable_periods")>=2,
                    "missing time, subsistence or feasible quotation");
            }
            if(f.TryGetValue("outstation/"+Route,out var crew))
            {
                if(crew.S("phase")!="home")continue;
                arrived=d;
                Need(crew.N("paid")==bid.N("escrow") && crew.N("helped")==1 &&
                     crew.N("missed_parts")==0 && f["due/local"].N("paid_day")>ordered &&
                     crew.N("home_at")>crew.N("left_at") && (d-1)*Day<crew.N("home_at"),
                     "return journey, service, pay or meals lost");
                break;
            }
        }
        Need(bid!=null && arrived>ordered,"long route never elicited an affordable response");
        var counter=Open(true);
        counter.AdvanceTo(arrived);
        Need(counter.ReadWorldDay().Rows["due/local"].N("held")==8,"unaffordable control delivered");
        var wary=Open(reluctant:true);
        wary.AdvanceTo(ordered+1);
        Need(wary.ReadWorldDay().Rows["work_shift/"+From].S("result")=="declined","forced long assignment");
        var end=world.Conservation();
        Need(end.N("silver")==wallet.N("silver") &&
            end.N("grain")+end.N("consumed")-end.N("produced")==wallet.N("grain"),"unbalanced paid passage");
        Console.WriteLine($"PASS private notice D{read}, {bid.N("journey_days")} travel days, " +
            $"{bid.N("billable_periods")} service periods, {bid.N("escrow")} silver, returned D{arrived}, control waiting");
    }
}
