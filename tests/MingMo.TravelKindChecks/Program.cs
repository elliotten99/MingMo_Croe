using MingMo.Core;

const long Day=World.SecondsPerDay;
const string Edge="suzhou>jianghuai";

static void Check(bool ok,string message)
{
    if(!ok)throw new InvalidOperationException(message);
}

static long Visit(DomainState frame,string site,string kind) =>
    frame.Rows.TryGetValue("visit/"+site,out var row)?row.N(kind):0;

static World Courier(int count=1,bool pause=false,bool atlas=true)
{
    var options=new WorldOptions();
    options.Parameters["economy"]=new Record {Numbers={["trade_enabled"]=0}};
    if(!atlas)options.Parameters["v5/atlas"]=new Record {Numbers={["enabled"]=0}};
    if(pause)options.Parameters["v5/linkstop/anchor"]=new Record
    {
        Text={["segment"]="canal:suzhou:wuxi"},
        // The first 41,385 metres finish exactly at the third close.
        Numbers={["from"]=500,["until"]=500+3*Day-123-79460}
    };
    for(int i=0;i<count;i++)
    {
        string key="receipt"+i;
        options.Parameters.Add("v5/debt/"+key,new Record
        {
            Text={["from"]="suzhou",["to"]="jianghuai",["route"]=Edge,["claim"]=key},
            Numbers={["silver"]=count==1?5:1,["due_day"]=1,["start_second"]=123}
        });
    }
    return Game.OpenWorld(options);
}

var courier=Courier(pause:true);
var map=courier.ReadWorldMap().Rows;
var line=map["edge/"+Edge];
Check(map[line.Refs[0]].N("ab_seconds")==79460,"unexpected first reach");
courier.AdvanceToSecond(700);
Check(!courier.ReadWorldDay().Rows.Keys.Any(k=>k.StartsWith("visit/")),"reservation made public");
var restored=Game.Restore(courier.Save());
var arrival=new Dictionary<string,long>{{"suzhou",1},{"huai",line.N("service_days")+3}};
var stations=new[]{"suzhou","wuxi","changzhou","zhenjiang","yangzhou","gaoyou"};
for(int i=1;i<stations.Length;i++)
{
    var id=line.Refs[i].Substring("segment/".Length);
    arrival[stations[i]]=(3*Day-79460+line.N("start/"+id)+Day-1)/Day;
}
int end=(int)arrival["huai"]+1;
for(int day=1;day<=end;day++)
{
    courier.AdvanceTo(day);
    var frame=courier.ReadWorldDay();
    foreach(var (site,when) in arrival)
        Check(Visit(frame,site,"money")==(when==day?1:0),$"D{day} unexpected courier count at {site}");
    Check(Visit(frame,"nanjing","money")==0 && Visit(frame,"jianghuai","money")==0,"invented regional visit");
    Check(frame.Rows["due/receipt0"].N("paid_day")== (day>=arrival["huai"]?arrival["huai"]:0),"early handover");
    var hash=courier.StateHash();
    courier.ReadWorldMap();
    courier.ReadWorldTime();
    Check(courier.StateHash()==hash,"observations wrote to the visit ledger");
}
restored.AdvanceTo(end);
Check(courier.StateHash()==restored.StateHash(),"mid-stop restore changed visits");

var crowded=Courier(count:40);
crowded.AdvanceTo(1);
var first=crowded.ReadWorldDay();
long refused=first.Rows.Count(e=>e.Key.StartsWith("due/") && e.Value.S("state")=="await_carrier");
Check(refused>0 && Visit(first,"suzhou","denied")==refused && Visit(first,"suzhou","money")==40-refused &&
    Visit(first,"wuxi","denied")==0,"refusal was counted as movement");
var legacy=Courier(atlas:false);
legacy.AdvanceTo(1);
Check(!legacy.ReadWorldDay().Rows.Keys.Any(k=>k.StartsWith("visit/")),"legacy world acquired site visits");
Console.WriteLine("PASS adjacent stations, exact close, interruption, restore, refusal, legacy");

static DomainRule[] Rules(Func<MonthInput,DomainPlan> market,Func<MonthInput,DomainPlan> policy=null) => new DomainRule[]{
    new("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
    new("public","1",PublicWorks.Initial,PublicWorks.Plan),
    new("land","1",LandTenure.Initial,LandTenure.Plan),
    new("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
    new("history","1",History.Initial,History.Plan),
    new("polities","1",Polities.Initial,policy??Polities.Plan),
    new("economy","1",Economy.Initial,market){ImplementationId=SourceIdentity.Sha256+"/visit"}};

static DomainState At(World world,int day)
{
    world.AdvanceTo(day);
    return world.ReadWorldDay();
}

var terms=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
var ports=Geography.Create(terms);
foreach(var region in ports.Regions.Values)region.MarketContacts.Clear();
ports.Regions["songjiang"].SectorStock["fish"]=0;
ports.Regions["songjiang"].MarketContacts.Add("suzhou");
ports.Regions["suzhou"].MarketContacts.Add("songjiang");
ports.Regions["suzhou"].Grain=0;
var grain=new World(ports,terms,Rules(Economy.Plan));
var query=At(grain,2);
Check(Visit(query,"tongli","post")==1 && Visit(query,"tongli","food")==0,"inquiry became cargo");
var signed=At(grain,10);
var order=signed.Rows["granary/order/songjiang>suzhou"];
long load=order.N("grain");
Check(load>0 && Visit(signed,"songjiang","food")==0,"dispatch credited before movement");
var loaded=At(grain,11);
Check(Visit(loaded,"songjiang","food")==load && Visit(loaded,"qingpu","food")==load &&
    Visit(loaded,"tongli","food")==0 && Visit(loaded,"songjiang","money")==0,"wrong load or escrow");
var delivered=At(grain,12);
Check(Visit(delivered,"tongli","food")==load && Visit(delivered,"suzhou","food")==load &&
    Visit(delivered,"suzhou","money")==0,"premature remittance");
Check(Visit(At(grain,13),"tongli","money")==1,"return payment missing");
Console.WriteLine($"PASS inquiry, {load} units of grain, remittance");

const string Next="jianghuai>songjiang";
static DomainPlan Orders(MonthInput input)
{
    var plan=new DomainPlan {State=input.State};
    if(input.Month==1)
        plan.Flows.Add(new FlowProposal {Kind="migration",Origin="suzhou",Destination="songjiang",
            Purpose="household_move",Basis="household",People=2,Route={Edge,Next}});
    return plan;
}

var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
var opening=Geography.Create(options);
int connect=30+opening.Routes[Edge].TravelDays;
options.Parameters["v5/closure/change"]=new Record {
    Text={["corridor"]=opening.Routes[Next].Corridor},
    Numbers={["from"]=connect*Day,["until"]=(connect+1)*Day}};
options.Parameters["v5/foreign"]=new Record {
    Text={["buyer"]="suzhou",["basis"]="synthetic_consignment"},
    Numbers={["units"]=1,["budget"]=20,["first_day"]=31}};
options.Parameters["v5/foreign/songjiang"]=new Record {
    Text={["out"]="suzhou>songjiang",["back"]="songjiang>suzhou",["local_use"]="clothing/songjiang"},
    Numbers={["stock"]=1,["ask"]=2,["local_need"]=0,["local_value"]=1}};
foreach(var region in opening.Regions.Values)region.MarketContacts.Clear();
var home=opening.Regions["suzhou"];
home.People=150;
home.NeedPerMonth=2250;
home.Grain=7000;
var travellers=new World(opening,options,Rules(Orders));
Check(Visit(At(travellers,30),"suzhou","people")==0,"reserved passengers moved");
var sent=At(travellers,31);
var trip=sent.Rows.Single(p=>p.Key.StartsWith("freight/") && p.Value.S("kind")=="migration").Value;
long packed=trip.N("passage_packed");
Check(packed>0 && trip.N("passage_used")==1,$"expected a documented noon meal, packed={packed}, used={trip.N("passage_used")}, load={trip.N("load")}");
Check(Visit(sent,"suzhou","people")==2 && Visit(sent,"suzhou","food")==packed &&
    Visit(sent,"wuxi","people")==2 && Visit(sent,"wuxi","food")==packed-1,"passenger and food manifest");
Check(Visit(sent,"changzhou","people")==0 && Visit(sent,"huai","people")==0,"visits appeared downstream");
// Dispatch needs both local cash and a booking. Check movement against
// the actual close of dispatch, including every day spent waiting.
const string Bill="foreign/order/1";
int outward=opening.Routes["suzhou>songjiang"].TravelDays;
int back=opening.Routes["songjiang>suzhou"].TravelDays;
int issued=0;
int paidOn=0;
for(int day=31;day<=Math.Max(connect+2,paidOn==0?60:paidOn);day++)
{
    var frame=day==31?sent:At(travellers,day);
    if(day==connect)Check(Visit(frame,"huai","people")==2,"first leg incomplete");
    if(day==connect+1)Check(Visit(frame,"huai","people")==0,"transfer still closed");
    if(day==connect+2)Check(Visit(frame,"huai","people")==2,"missed delayed departure");
    if(frame.Rows.TryGetValue(Bill,out var bill) && issued==0)
    {
        issued=day;
        Check(bill.N("order_sent_day")==day && bill.N("escrow")==3,"unfunded or backdated order");
    }
    int reply=issued+outward+1;
    int remit=reply+back+1;
    Check(Visit(frame,"qingpu","goods")==((issued>0 && day==reply+1)?1:0) &&
        Visit(frame,"tongli","goods")==((issued>0 && day==reply+back)?1:0),$"D{day} misplaced cloth");
    Check(Visit(frame,"tongli","money")==((issued>0 && day==remit+1)?1:0) &&
        Visit(frame,"qingpu","money")==((issued>0 && day==remit+outward)?1:0),$"D{day} misplaced remittance");
    if(issued==0)
    {
        Check(frame.Rows["local/suzhou"].N("available_cash")>=3,"buyer cannot afford the quote");
        continue;
    }
    Check(bill!=null && bill.N("reply_sent_day")==(day>=reply?reply:0) &&
        bill.N("remit_sent_day")==(day>=remit?remit:0),$"D{day} unexpected dispatch");
    if(day==issued+1)Check(Visit(frame,"tongli","post")==1,"missing order letter");
    if(day==reply+1)Check(bill.N("cargo")==1 && bill.N("order_arrived_at")==Day*(reply-1),
        "missing cloth cargo or mistimed letter");
    if(day<remit+outward)Check(bill.N("paid")==0,"premature payment");
    if(day==remit+outward)
    {
        Check(bill.N("reply_arrived_at")==Day*(remit-1) && bill.N("remit_arrived_at")==Day*day &&
            bill.N("paid_day")==day && bill.N("paid")==3 && bill.N("escrow")==0 &&
            frame.Rows["foreign/depot/songjiang"].N("received")==2,"cloth payment missing");
        paidOn=day;
    }
}
Check(paidOn>0 && paidOn<=60,"no settled cloth order by D60");
Console.WriteLine($"PASS people, onboard food, transfer at closure, cloth ordered D{issued}, paid D{paidOn}");

var work=new WorldOptions();
work.Parameters["economy"]=new Record {Numbers={["trade_enabled"]=0}};
work.Parameters["v5/canal/middle_yangtze"]=new Record {
    Text={["origin"]="central_plains"},Numbers={["damage"]=30,["deadline_day"]=40}};
work.Parameters["v5/debt/sea"]=new Record {
    Text={["from"]="songjiang",["to"]="southeast",["route"]="songjiang>southeast",["claim"]="sea"},
    Numbers={["silver"]=1,["due_day"]=1,["start_second"]=123}};
work.Parameters["v5/weather/flood"]=new Record {
    Text={["region"]="sichuan",["kind"]="rain"},
    Numbers={["from"]=18*3600,["until"]=19*3600,["rain_per_hour"]=3600}};
var canal=Game.OpenWorld(work);
var flood=At(canal,1);
long bags=flood.Rows.Count(p=>p.Key.StartsWith("warning/post/") && p.Value.S("from")=="sichuan");
Check(bags>0 && Visit(flood,"chengdu","post")==0 && Visit(At(canal,2),"chengdu","post")==bags,
    "flood warning posted on the wrong day");
Check(Visit(flood,"shanghai","money")==1 && Visit(flood,"shanghai","people")==0,"invented sea crew");
long calls=0;
for(int day=3;day<=10;day++)
{
    var frame=At(canal,day);
    Check(!frame.Rows.ContainsKey("visit/delta") && !frame.Rows.ContainsKey("visit/hang_bay"),"sea point credited");
    calls+=Visit(frame,"ningbo","money");
    if(day==3)Check(Visit(frame,"wuchang","post")==1 && Visit(frame,"wuchang","people")==0,"offer moved a worker");
}
Check(calls==1,"missing or repeated port handling");
int released=3+opening.Routes["middle_yangtze>central_plains"].TravelDays;
int arrived=released+opening.Routes["central_plains>middle_yangtze"].TravelDays;
Check(Visit(At(canal,released+1),"kaifeng","people")==1,"canal worker never left home");
Check(Visit(At(canal,arrived),"wuchang","people")==1,"canal worker never reached office");
Check(Visit(At(canal,arrived+3),"wuchang","people")==1,"canal worker never left for home");
Console.WriteLine("PASS ports, sea, warning, canal offer, worker outbound and return");

// A three-month assignment consumes three funding units but sends one
// worker. The cabinet has to wait for the actual prior regional return.
static DomainPlan Cabinet(MonthInput input)
{
    var plan=Polities.Plan(input);
    plan.Provisions.RemoveAll(p=>p.Polity=="ming");
    if(input.Month==3)
    {
        var report=input.Observations("polity:ming","regional_return").Single(o=>o.Source=="region:jianghuai");
        plan.Provisions.Add(new ProvisionOrder {Region="jianghuai",Target="suzhou",Polity="ming",
            Grain=3,Silver=3,TermMonths=3,Posture="stand_guard",Basis=report.Id});
    }
    return plan;
}

var dutyOptions=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
dutyOptions.Parameters["economy"]=new Record{Numbers={["trade_enabled"]=0}};
var province=Geography.Create(dutyOptions);
foreach(var region in province.Regions.Values)region.MarketContacts.Clear();
foreach(string region in new[]{"jianghuai","nanjing","suzhou"})
    province.Regions[region].Grain*=5;
var duties=new World(province,dutyOptions,Rules(Economy.Plan,Cabinet));
var roster=At(duties,91);
var duty=roster.Rows.Single(p=>p.Key.StartsWith("duty/") && p.Value.S("region")=="jianghuai" &&
    p.Value.S("target")=="suzhou");
Check(duty.Value.N("enrolled")==1 && Visit(roster,"huai","people")==1 &&
    roster.Rows["freight/"+duty.Value.Refs[1]].N("load")==3,"provisions counted as passengers");
var returning=At(duties,181);
while(returning.Rows[duty.Key].N("return_at")==0 && duties.Day<195)
{
    Check(Visit(returning,"suzhou","people")==0,"waiting worker already on the road");
    returning=At(duties,duties.Day+1);
}
Check(returning.Rows[duty.Key].N("return_at")==((long)duties.Day-1)*Day &&
    Visit(returning,"suzhou","people")==1,
    $"returning duty worker missing on D{duties.Day}, start={returning.Rows[duty.Key].N("return_at")}, visits={Visit(returning,"suzhou","people")}");
Console.WriteLine("PASS enrolled duty headcount and return");
