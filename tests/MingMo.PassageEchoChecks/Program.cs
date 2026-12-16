using MingMo.Core;

const long Day=World.SecondsPerDay;
const string Edge="suzhou>jianghuai";

static void Check(bool ok,string message)
{
    if(!ok)throw new InvalidOperationException(message);
}

static long Count(DomainState frame,string key,string field) =>
    frame.Rows.TryGetValue(key,out var row)?row.N(field):0;

static World Open(int count=1,bool pause=false,bool geographic=true,string withoutHands=null)
{
    var options=new WorldOptions {StartYear=1627};
    options.Parameters["economy"]=new Record {Numbers={["trade_enabled"]=0}};
    if(!geographic)options.Parameters["v5/atlas"]=new Record {Numbers={["enabled"]=0}};
    if(pause)options.Parameters["v5/linkstop/wait"]=new Record
    {
        Text={["segment"]="canal:suzhou:wuxi"},
        Numbers={["from"]=500,["until"]=2*Day+500}
    };
    for(int i=0;i<count;i++)
    {
        string key="claim"+i;
        var debt=new Record
        {
            Text={["from"]="suzhou",["to"]="jianghuai",["route"]=Edge,["claim"]=key},
            Numbers={["silver"]=1,["due_day"]=1,["start_second"]=123}
        };
        options.Parameters.Add("v5/debt/"+key,debt);
        if(i==0)options.Parameters.Add("v5/debt/copy",debt);
    }
    if(withoutHands==null)return Game.OpenWorld(options);
    var terms=Game.PrepareNewOptions(options,Game.WorldBaseline);
    var opening=Geography.Create(terms);
    if(withoutHands!="")opening.Regions[withoutHands].Numbers["dependent_share_bp"]=10000;
    return new World(opening,terms,Rules(Economy.Plan,"landing"));
}

var w=Open(pause:true);
var map=w.ReadWorldMap();
int arrival=checked((int)map.Rows["edge/"+Edge].N("service_days")+3);
w.AdvanceToSecond(700);
Check(!w.ReadWorldDay().Rows.ContainsKey("traffic/suzhou"),"reserved day visible before close");
var replay=Game.Restore(w.Save());
for(int day=1;day<=arrival+1;day++)
{
    w.AdvanceTo(day);
    var frame=w.ReadWorldDay();
    Check(frame.Rows["due/claim0"].N("sent_day")==1,"missing courier");
    // After 41,385 m and two days at anchor, Wuxi is the first Nanjing
    // station. Changzhou and Zhenjiang are in the same region.
    foreach(var (region,field,when) in new[]{("suzhou","outbound",1),("nanjing","through",3),
        ("jianghuai","inbound",arrival)})
    {
        long expected=day==when?1:0;
        Check(Count(frame,"traffic_edge/"+Edge,region)==expected,$"{Edge}/{region} D{day}");
        Check(Count(frame,"traffic/"+region,field)==expected,$"{region}/{field} D{day}");
    }
    Check(frame.Rows["due/claim0"].N("paid_day")== (day>=arrival?arrival:0),"terminal handover");
}
replay.AdvanceTo(arrival+1);
Check(w.StateHash()==replay.StateHash(),"mid-stop resume or observation changed daily outcomes");

static long Limit(World world,string edge)
{
    var rows=world.ReadWorldMap().Rows;
    var route=rows["edge/"+edge];
    Check(rows["map"].N("enabled")==1 && route.N("booking_limit")>0 &&
          route.N("booking_limit")==rows["relay/"+route.S("origin")].N("booking_limit"),"missing local charter");
    return route.N("booking_limit");
}
var saturated=Open(40);
long capacity=Limit(saturated,Edge);
saturated.AdvanceTo(1);
var first=saturated.ReadWorldDay();
long waiting=first.Rows.Count(e=>e.Key.StartsWith("due/") && e.Value.S("state")=="await_carrier");
Check(waiting>0 && waiting==40-capacity && Count(first,"traffic/suzhou","denied")==waiting &&
    Count(first,"traffic_edge/"+Edge,"denied/suzhou")==waiting,"funded queue not counted at source");
Check(Count(first,"traffic/jianghuai","denied")==0,"queue leaked to the destination");
var legacy=Open(geographic:false);
legacy.AdvanceTo(1);
Check(!legacy.ReadWorldDay().Rows.Keys.Any(k=>k.StartsWith("traffic/") || k.StartsWith("traffic_edge/")),
    "non-atlas world acquired traffic");
Console.WriteLine($"PASS {Edge} Wuxi D3, delivery D{arrival}, restore, queue {waiting} and legacy");

// Change only the fit hands at a transfer or at the destination. Neither
// can be observed at dispatch. Check the first physical contact in seconds.
foreach(var (region,site,offset) in new[]{
    ("nanjing","wuxi",map.Rows["edge/"+Edge].N("start/canal:changzhou:wuxi")),
    ("jianghuai","huai",map.Rows["edge/"+Edge].N("model_movement_seconds"))})
{
    var staffed=Open(withoutHands:"");
    var empty=Open(withoutHands:region);
    long total=staffed.Conservation().N("silver"),contact=123+offset;
    Check(offset>0 && Limit(staffed,Edge)==Limit(empty,Edge) &&
        empty.ReadWorldMap().Rows["relay/"+region].N("booking_limit")==0,"remote roster affected hire");
    const string journey="journey/due/claim0";
    foreach(var x in new[]{staffed,empty})
    {
        x.AdvanceToSecond(123);
        var departure=x.ReadWorldTime().Rows[journey];
        Check(departure.N("started")==123 && departure.S("state")=="moving","dispatch read distant hands");
        x.AdvanceToSecond(contact-1);
        var before=x.ReadWorldTime().Rows[journey];
        Check(before.S("state")=="moving" && before.N("elapsed")==offset-1 &&
            before.N("stopped")==0 && before.S("waiting_site")=="","premature wait at "+site);
        x.AdvanceToSecond(contact);
    }
    var stopped=empty.ReadWorldMap().Rows[journey];
    Check(stopped.S("map_stage")=="await_handlers" && stopped.S("waiting_site")==site &&
        stopped.N("at_site_since")==contact && stopped.N("handling_wait")==0 &&
        staffed.ReadWorldTime().Rows[journey].S("state")=="moving","contact at "+site);
    empty.AdvanceToSecond(contact+1);
    var hold=empty.ReadWorldTime().Rows[journey];
    Check(hold.N("elapsed")==offset && hold.N("handling_wait")==1 && hold.N("spendable")==0,"first waiting second");
    int day=checked((int)(contact/Day+1));
    foreach(var x in new[]{staffed,empty})
    {
        x.AdvanceTo(day);
        var frame=x.ReadWorldDay();
        var desk=frame.Rows["handling/"+region];
        bool wait=x==empty;
        var ticket=frame.Rows["due/claim0"];
        Check(desk.N("arrived")==1 && desk.N("ordinary")== (wait?0:1) && desk.N("unserved")== (wait?1:0) &&
            ticket.N("sent_day")==1 && ticket.N("held")==1 && ticket.N("paid_day")==0 &&
            Count(frame,"traffic_edge/"+Edge,"denied/suzhou")==0 && x.Conservation().N("silver")==total,
            "receipt or custody at "+site);
    }
    Console.WriteLine($"PASS {site} contact {contact}, dispatched at 123 in both arms, waited only without hands");
}

// A two-person move starts at the month cut. Only the first leg is
// chartered on day 30. The connecting leg closes when travellers reach it.
const string Next="jianghuai>songjiang";
static World Move(bool send)
{
    var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
    var opening=Geography.Create(options);
    long connect=Day*(30+opening.Routes[Edge].TravelDays);
    options.Parameters["v5/closure/change"]=new Record
    {
        Text={["corridor"]=opening.Routes[Next].Corridor},
        Numbers={["from"]=connect,["until"]=connect+Day}
    };
    DomainPlan Orders(MonthInput input)
    {
        var plan=new DomainPlan {State=input.State};
        if(send && input.Month==1)
            plan.Flows.Add(new FlowProposal {Kind="migration",Origin="suzhou",Destination="songjiang",
                Purpose="household_move",Basis="two_person_trip",People=2,Route={Edge,Next}});
        return plan;
    }
    return new World(opening,options,Rules(Orders,"move/"+send));
}

static DomainRule[] Rules(Func<MonthInput,DomainPlan> market,string key) => new DomainRule[]{
        new("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
        new("public","1",PublicWorks.Initial,PublicWorks.Plan),
        new("land","1",LandTenure.Initial,LandTenure.Plan),
        new("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
        new("history","1",History.Initial,History.Plan),
        new("polities","1",Polities.Initial,Polities.Plan),
        new("economy","1",Economy.Initial,market) { ImplementationId=SourceIdentity.Sha256+"/"+key }};

var weather=new WorldOptions();
weather.Parameters["economy"]=new Record {Numbers={["trade_enabled"]=0}};
weather.Parameters["v5/weather/flood"]=new Record {
    Text={["region"]="sichuan",["kind"]="rain"},
    Numbers={["from"]=18*3600,["until"]=19*3600,["rain_per_hour"]=3600}};
var warning=Game.OpenWorld(weather);
warning.AdvanceTo(1);
var flood=warning.ReadWorldDay();
const string warningEdge="sichuan>middle_yangtze";
long bags=flood.Rows.Count(e=>e.Key.StartsWith("warning/post/") && e.Value.S("post_edge/0")==warningEdge);
Check(bags>0 && Count(flood,"traffic_edge/"+warningEdge,"sichuan")==0,"warning not issued at day end");
warning.AdvanceTo(2);
Check(Count(warning.ReadWorldDay(),"traffic_edge/"+warningEdge,"sichuan")==bags,"warning dispatch");

var move=Move(true);
var control=Move(false);
int connection=30+(int)map.Rows["edge/"+Edge].N("service_days");
foreach(int day in new[]{30,31,connection,connection+1,connection+2})
{
    move.AdvanceTo(day);
    control.AdvanceTo(day);
    var trip=move.ReadWorldDay();
    var prior=control.ReadWorldDay();
    long Extra(string edge,string region)=>Count(trip,"traffic_edge/"+edge,region)-Count(prior,"traffic_edge/"+edge,region);
    if(day==30)Check(move.State.FlowPools.Values.Any(f=>f.Purpose=="household_move" && f.People==2),"missing passenger load");
    if(day==31)
    {
        var bagsOnRoad=prior.Rows.Where(p=>p.Key.StartsWith("post/bag/") && p.Value.S("post_edge/0")!="").ToArray();
        Check(bagsOnRoad.Any(p=>p.Value.Refs.Count>1),"missing combined post");
        foreach(var group in bagsOnRoad.GroupBy(p=>p.Value.S("post_edge/0")))
        {
            long demand=prior.Rows.Where(p=>p.Key.StartsWith("freight/") && p.Value.S("day_edge")==group.Key)
                .Sum(p=>p.Value.N("load"));
            Check(Count(prior,"traffic_edge/"+group.Key,group.Key.Split('>')[0])==group.Count()+demand,
                "D31 bags and freight on "+group.Key);
        }
    }
    var manifest=trip.Rows.Single(e=>e.Key.StartsWith("freight/") && e.Value.S("kind")=="migration").Value;
    long openingLoad=manifest.N("load")+manifest.N("passage_used")+manifest.N("passage_private_used");
    Check(Extra(Edge,"suzhou")==(day==31?openingLoad:0),"first leg departure D"+day);
    Check(Extra(Edge,"jianghuai")==(day==connection?openingLoad:0),"first leg arrival D"+day);
    Check(Extra(Next,"jianghuai")==(day==connection+2?openingLoad:0),"connection counted early or twice D"+day);
}
Console.WriteLine($"PASS D30 reservation, D31 departure, D{connection} transfer and delayed departure");

// A second service out of the seller consumes all but one local place.
// The payment comes back on the seller's charter after handover.
const string sale="songjiang>suzhou",remit="suzhou>songjiang";
var terms=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
var ports=Geography.Create(terms);
foreach(var site in ports.Regions.Values)site.MarketContacts.Clear();
ports.Regions["songjiang"].SectorStock["fish"]=0;
ports.Regions["songjiang"].MarketContacts.Add("suzhou");
ports.Regions["suzhou"].MarketContacts.Add("songjiang");
ports.Regions["suzhou"].Grain=0;
var idle=new World(ports,terms,Rules(Economy.Plan,"grain"));
idle.AdvanceTo(9);
var space=idle.ReadWorldMap().Rows["edge/"+sale].N("free_at_close");
Check(space>=2,"seller has no competing places");
const string priorEdge="songjiang>jianghuai";
for(int i=0;i<space-1;i++)
    terms.Parameters["v5/debt/prior"+i]=new Record {
        Text={["claim"]="prior"+i,["from"]="songjiang",["to"]="jianghuai",["route"]=priorEdge},
        Numbers={["due_day"]=10,["silver"]=1,["start_second"]=100}};

var grain=new World(ports,terms,Rules(Economy.Plan,"grain"));
grain.AdvanceTo(2);
Check(Count(grain.ReadWorldDay(),"traffic_edge/"+remit,"suzhou")==1,"missing grain inquiry");
grain.AdvanceTo(10);
var signed=grain.ReadWorldDay();
var order=signed.Rows["granary/order/"+sale];
long load=order.N("grain"), unmet=order.N("requested")-load;
Check(load==1 && unmet>0 && order.N("broker_day")==9,$"expected an oversubscribed signed grain order, space={space} load={load} unmet={unmet} escrow={order.N("escrow")}");
var booked=grain.ReadWorldMap().Rows;
// The buyer's original order letter is still on its way home on D10.
// It releases its own place on D11, before the remittance starts.
var letter=booked.Single(p=>p.Key.StartsWith("homeward/") && p.Value.S("ticket")=="granary/order/"+sale).Value;
Check(Count(signed,"traffic_edge/"+priorEdge,"songjiang")==space-1 &&
      booked["edge/"+sale].N("reserved_at_close")==load && booked["relay/songjiang"].N("free_at_close")==0 &&
      letter.S("charter")==remit && letter.N("left_at")==9*Day && letter.N("places")==1 &&
      booked["edge/"+remit].N("reserved_at_close")==1,"incorrect origin or reverse charter");
Check(Count(signed,"traffic_edge/"+sale,"denied/songjiang")==unmet &&
    Count(signed,"traffic/songjiang","denied")==unmet,"missing funded grain demand at seller");
Check(Count(signed,"traffic_edge/"+sale,"songjiang")==0,"same-close grain movement");
grain.AdvanceTo(11);
Check(Count(grain.ReadWorldDay(),"traffic_edge/"+sale,"songjiang")==load &&
      grain.ReadWorldMap().Rows["edge/"+remit].N("reserved_at_close")==0,"cargo units or order letter release");
grain.AdvanceTo(12);
var handover=grain.ReadWorldDay();
Check(Count(handover,"traffic_edge/"+sale,"suzhou")==load &&
    Count(handover,"traffic_edge/"+remit,"suzhou")==0,"early remittance");
grain.AdvanceTo(13);
Check(Count(grain.ReadWorldDay(),"traffic_edge/"+remit,"suzhou")==1,"missing remittance");
var returning=grain.ReadWorldMap().Rows;
Check(returning["edge/"+sale].N("reserved_at_close")==load && returning["edge/"+remit].N("reserved_at_close")==0,
    "payment did not retain outbound charter");
grain.AdvanceTo(14);
Check(Count(grain.ReadWorldDay(),"traffic_edge/"+remit,"songjiang")==1 &&
    grain.ReadWorldMap().Rows["edge/"+sale].N("reserved_at_close")==0 &&
    grain.Conservation().N("silver")==idle.Conservation().N("silver"),"payment failed to return and release charter");
Console.WriteLine($"PASS funded grain demand, loaded {load}, denied {unmet}, physical return D14");
