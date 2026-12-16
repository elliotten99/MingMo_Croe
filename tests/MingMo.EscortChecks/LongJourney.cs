using MingMo.Core;
using System.Reflection;

internal static class LongJourney
{
    private const string From="sichuan", To="xian", Route=From+">"+To;
    private const long Day=World.SecondsPerDay;
    static World Open(bool legacy=false,bool reluctant=false)
    {
        var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        if(legacy)options.Parameters["v5/autonomy"]=new Record {Numbers={["enabled"]=0}};
        var opening=Geography.Create(options);
        foreach(var region in opening.Regions.Values)region.MarketContacts.Clear();
        opening.Regions[To].Numbers["dependent_share_bp"]=10000;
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

    public static void Check()
    {
        static void Need(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException(message);
        }
        var world=Open();
        var wallet=world.Conservation();
        Record bid=null;
        int ordered=0,arrived=0,read=0;
        var routes=world.ReadWorldMap().Rows;
        long roundTrip=routes["edge/"+Route].N("service_days")+routes["edge/"+To+">"+From].N("service_days");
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
