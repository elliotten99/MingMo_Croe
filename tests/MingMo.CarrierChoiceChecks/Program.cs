using System.Reflection;
using MingMo.Core;

const string Home="jianghuai", Destination="songjiang", Edge=Home+">"+Destination;
const string Carrier="carrier/"+Home, Seat="member/"+Home+"/steward/1", Choice="judgment/"+Home+"/relay";
const int Day=World.SecondsPerDay, Hour=3600, Shift=8*Hour;

static void Check(bool ok,string why)
{
    if(!ok)throw new InvalidOperationException(why);
}

static World Open(int risk=1,int care=0,int duty=1,bool whole=false,bool control=false,
                  bool timber=false,int stop=0,string save=null,bool? split=null,
                  int wood=1,int ore=0,int tools=0,int damage=0,int debt=1,int limit=1,int extraGrainMonths=0)
{
    var o=new WorldOptions {StartYear=1627};
    if(control)o.Parameters["v5/autonomy"]=new Record {Numbers={["enabled"]=0}};
    o.Parameters["v5/"+Seat]=new Record {
        Text={["id"]="subscriber"},Numbers={["risk"]=risk,["care"]=care,["duty"]=duty}};
    if(damage>0)o.Parameters["v5/canal/"+Home]=new Record {Numbers={["damage"]=damage,["stock_limit"]=limit}};
    for(int i=0;i<42;i++)
    {
        string claim="bulk"+i.ToString("D2");
        o.Parameters["v5/debt/"+claim]=new Record {
            Text={["route"]=Edge,["from"]=Home,["to"]=Destination,["claim"]=claim},
            Numbers={["due_day"]=debt,["silver"]=1,["start_second"]=123}};
    }
    if(stop>0)o.Parameters["v5/weather/pause"]=new Record {
        Text={["region"]=Home,["kind"]="rain"},
        Numbers={["from"]=6*Day+17*Hour-stop,["until"]=6*Day+17*Hour,["rain_per_hour"]=1}};
    if(split.HasValue)
    {
        Record Gale(int from,int until)=>new Record {Text={["region"]=Home,["kind"]="gale"},
            Numbers={["from"]=from,["until"]=until,["rain_per_hour"]=0}};
        o.Parameters["v5/weather/first"]=Gale(Day+(split.Value?13:8)*Hour,Day+17*Hour);
        if(split.Value)o.Parameters["v5/weather/second"]=Gale(2*Day+8*Hour,2*Day+12*Hour);
    }
    if(!timber)return whole?Game.OpenWorld(o):Game.OpenNew(o,Game.WorldBaseline);
    var options=Game.PrepareNewOptions(o,Game.WorldBaseline);
    var opening=Geography.Create(options);
    var district=opening.Regions[Home];
    district.Grain+=extraGrainMonths*district.NeedPerMonth;
    district.SectorStock["timber"]=wood;
    district.SectorStock["iron_tools"]=tools;
    district.SectorStock["ore"]=ore;
    if(ore>0)district.Numbers["local_iron_skill"]=1;
    var rules=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)!
        .Invoke(null,null)!;
    return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
}

static Record Row(World w,string key=Carrier)=>w.ReadWorldDay().Rows[key];
static long Stock(World w)=>w.State.Accounts[Home].SectorStock.GetValueOrDefault("timber");
static bool Same(Record a,Record b)=>a.Numbers.SequenceEqual(b.Numbers) && a.Text.SequenceEqual(b.Text) &&
    a.Refs.SequenceEqual(b.Refs);

// Isolate the steward's alternatives on detached cuts. A work estimate may
// change the ballot, never book or repair anything outside the World.
{
    var world=Open();
    world.AdvanceTo(1);
    var before=world.StateHash();
    var cut=world.State;
    var choose=typeof(World).GetMethod("ChooseRelayWork",BindingFlags.Instance|BindingFlags.NonPublic)!;
    Record Vote(long hands,long teams,long wear,long unavailable=0,long pressure=0)
    {
        var plan=new DomainState();
        plan.Row("local/"+Home).Numbers["house_work_cap"]=hands;
        var relay=new Record {Numbers={
            ["day"]=1,["wear_unit"]=1,["hands"]=hands,["wear"]=wear,
            ["households"]=10,["teams"]=teams,["self_carry"]=hands>=2?1:0,
            ["committed_away"]=unavailable,["investment_memory"]=pressure}};
        choose.Invoke(world,new object[]{plan,cut,Home,2,relay,hands,1L});
        Check(relay.N("wear")==wear && relay.N("workers")==0 && relay.N("teams")==teams,
            "valuation changed the commitment");
        return plan.Rows[Choice];
    }
    var single=Vote(1,1,1);
    var staged=Vote(1,1,2);
    var deep=Vote(1,1,100);
    Check(single.S("choice")=="maintenance" && deep.S("choice")=="keep",
        "a large repair backlog consumed the last hand without a near recovery of service");
    Check(single.N("repair_gain")==1 && single.N("repair_shifts")==1 &&
        staged.N("repair_gain")==0 && staged.N("repair_shifts")==2 &&
        deep.N("repair_gain")==0 && deep.N("repair_shifts")==100 &&
        single.N("score:maintenance")>staged.N("score:maintenance") &&
        staged.N("score:maintenance")>deep.N("score:maintenance"),
        "first usable service and the effort to reach it were conflated");
    var saturated=Vote(1,2,1);
    var absent=Vote(1,1,1,unavailable:1);
    Check(saturated.S("choice")=="keep" && absent.S("choice")=="keep" &&
        saturated.N("repair_shifts")==0 && absent.N("repair_shifts")==0,
        "sold a second place to one hand or ignored an existing commitment");
    var one=Vote(3,1,0,pressure:30);
    var three=Vote(5,1,0,pressure:30);
    Check(one.N("cart_gain")==1 && one.N("team_gain")==1 && one.S("choice")=="organization" &&
        three.N("cart_gain")==3 && three.S("choice")=="equipment",
        "capital investment ignored the operator bottleneck");
    Check(world.StateHash()==before,"the estimate rewrote history");
    Console.WriteLine("PASS one place vs repair distance, locked hands and marginal cart service");
}

{
    // In the original opening a first-month meal shortfall puts fish and
    // livestock ahead of metalwork in both available sector slots.
    var hungry=Open(timber:true,damage:20,wood:2,ore:1,debt:31);
    hungry.AdvanceTo(34);
    var shop=Row(hungry,"local/"+Home);
    Check(hungry.State.Accounts[Home].Shortfall>0 && shop.N("prod_wip/04/fish")==1 &&
        shop.N("prod_wip/04/livestock")==1 && shop.N("prod_wip/04/iron_tools")==0 &&
        Stock(hungry)==2 && Row(hungry,"canal/"+Home).S("reason")=="ShortStock",
        "food work did not displace the workshop tool");
    hungry.AdvanceTo(35);
    Check(Row(hungry,Choice).N("backed_tools")==0 && Row(hungry,Choice).N("kit_cost")==0 &&
        Row(hungry).S("assignment")=="equipment","priced a repair without a tool in progress");

    // Give both workshops enough opening grain to reach the first harvest.
    // Each kit takes one tool and one *additional* timber. The two workshops
    // see the same prior work, cash and load. Only kit issue is disabled.
    var project=Open(timber:true,damage:20,wood:2,ore:1,debt:31,extraGrainMonths:2);
    var blocked=Open(timber:true,damage:20,wood:2,ore:1,debt:31,extraGrainMonths:2,limit:0);
    foreach(var w in new[]{project,blocked})
    {
        w.AdvanceTo(34);
        Check(w.State.Accounts[Home].Shortfall==0 &&
            Row(w,"local/"+Home).N("prod_wip/04/iron_tools")==1 && Stock(w)==2 &&
            Row(w,"canal/"+Home).S("reason")=="ShortStock","missing live material conflict");
        w.AdvanceTo(35);
        Console.WriteLine($"D35 {Row(w).S("assignment")} cart {Row(w,Choice).N("score:equipment")} crew {Row(w,Choice).N("score:organization")}");
    }
    Check(Row(project).S("assignment")=="organization" && Row(blocked).S("assignment")=="equipment",
        "same cart investment despite a feasible repair competing for the last kit");
    Check(Row(project,Choice).N("kit_cost")==2 && Row(blocked,Choice).N("kit_cost")==0 &&
        Row(project,Choice).N("backed_tools")==1 && Row(project,Choice).N("free_timber")==2 &&
        Row(project,"local/"+Home).N("timber_held")==0,"public interest pre-empted stock");
    foreach(var w in new[]{project,blocked})w.AdvanceTo(38);
    Check(Row(project).N("timber_used")==0 && Row(blocked).N("timber_used")==1 &&
        Row(blocked,Choice).N("work_at_risk_seconds")==7*Shift && Row(blocked).S("assignment")=="organization",
        "second cart ignored the actual loss of seven shifts");
    foreach(var w in new[]{project,blocked})
    {
        w.AdvanceTo(60);
        var metal=w.State.Batches[2].Industry[Home];
        Check(metal.SectorProduced.GetValueOrDefault("iron_tools")==1 &&
            metal.SectorUsed.GetValueOrDefault("ore")==1 && metal.SectorUsed.GetValueOrDefault("timber")==1,
            "saved effort did not produce a paid-for tool");
        Console.WriteLine($"D60 wood {Stock(w)} carts {Row(w).N("timber_used")} departures {Row(w).N("outbound_total")}");
        w.AdvanceTo(63);
        Console.WriteLine($"D63 wood {Stock(w)} canal {Row(w,"canal/"+Home).N("inspected_day")} capacity {Row(w,"local/"+Home).N("canal_capacity")}");
    }
    Check(Row(project,"canal/"+Home).N("inspected_day")==62 && Row(blocked,"canal/"+Home).N("released_day")==0,
        "expected a real inspected repair only in funded case");
    Check(Row(project,"local/"+Home).N("canal_capacity")>Row(blocked,"local/"+Home).N("canal_capacity") &&
        Row(project,"canal/"+Home).N("paid")==1 && Stock(project)==Stock(blocked),
        "failed to charge exactly one kit for restored capacity");

    var empty=Open(timber:true,damage:20);
    var issued=Open(timber:true,tools:1,damage:20);
    foreach(var w in new[]{empty,issued})w.AdvanceTo(7);
    Check(Row(empty,"canal/"+Home).S("reason")=="ShortStock" && Row(empty).N("timber_used")==1 &&
        Row(empty,Choice).N("kit_cost")==0 && Stock(empty)==0,"an unbacked request blocked a cart");
    Check(Row(issued,"canal/"+Home).N("released_day")==3 && Row(issued).N("timber_used")==0 &&
        Stock(issued)==0 && Row(issued,Choice).S("reason:equipment")=="no_timber",
        "a released kit was lent a second time");
    Console.WriteLine("PASS actual toolmaking, approved kit, unfunded material and empty request");
}
var normal=Open();
var prudent=Open(risk:1000);
var carer=Open(care:1000);
var growth=Open(duty:0);
var whole=Open(whole:true);
var control=Open(care:1000,control:true);
foreach(var w in new[]{normal,prudent,carer,growth,whole,control})
{
    w.AdvanceTo(1);
    Check(!w.ReadWorldDay().Rows.ContainsKey(Choice) && Row(w).N("pressure")==42,
        "same-day requests triggered an investment");
    w.AdvanceToSecond(Day+8*Hour-1);
    Check(w.ReadWorldTime().Rows[Carrier].S("task")=="","anticipation before morning");
    w.AdvanceTo(2);
    if(w==control)continue;
    var decision=Row(w,Choice);
    Check(decision.S("actor")==Row(w,Seat).S("id") && decision.N("observed_day")==1 &&
        decision.N("pressure")==42 && decision.N("day")==2 && decision.S("intent")!="" &&
        decision.S("reason:equipment")=="no_team" && !w.ReadWorldDay().Rows.ContainsKey("judgment/nanjing/relay"),
        "missing local evidence or remote knowledge");
}
Check(!control.ReadWorldDay().Rows.ContainsKey(Choice) && Row(control).S("completed")=="maintenance",
    "legacy control used steward preferences");
Check(Row(carer,Choice).S("choice")=="keep" && Row(carer).N("workers")==0 &&
    Row(growth).S("assignment")=="organization" && Row(growth).N("progress/organization")==Shift &&
    Row(normal).S("completed")=="maintenance" && Row(whole).S("completed")=="maintenance",
    "care and responsibility failed to change use of a scarce shift");
Check(Row(normal,Seat).N("relay_completed")==1 && Row(normal,Seat).N("worked_day")==0 &&
    Row(normal,Seat).N("certified_shifts")==0 && Row(normal,Seat).N("earned")==0,
    "steward received a worker's wages or experience");
Check(Same(Row(normal),Row(prudent)),"risk changed risk-free maintenance");
foreach(var w in new[]{normal,prudent})w.AdvanceTo(3);
Check(Row(normal,Choice).N("confidence")==1 && Row(normal,Choice).S("choice")=="organization" &&
    Row(prudent,Choice).S("choice")=="keep" && Row(prudent,Choice).N("score:organization")<0 &&
    Row(normal,"local/"+Home).N("carrier_workers")==1 && Row(prudent,"local/"+Home).N("carrier_workers")==0,
    "risk did not change an identical opportunity");
foreach(var w in new[]{normal,prudent})w.AdvanceTo(10);
Check(Row(normal).N("teams")>Row(prudent).N("teams") && Row(normal).N("outbound_total")>Row(prudent).N("outbound_total"),
    "organization failed to affect actual departures");
Console.WriteLine($"PASS D2 prior pressure 42, maintenance vs organize vs keep. D10 departures {Row(normal).N("outbound_total")} vs {Row(prudent).N("outbound_total")}");

var fair=Open(timber:true);
var rain=Open(timber:true,stop:1);
var halted=Open(timber:true,stop:9*Hour);
foreach(var w in new[]{fair,rain,halted})
{
    w.AdvanceTo(6);
    Check(Row(w).N("progress/equipment")==2*Shift && Row(w,"local/"+Home).N("timber_held")==0 &&
        Row(w,Choice).S("reason:organization")=="lower_score","premature hold or missing alternative");
    w.AdvanceToSecond(6*Day+8*Hour);
    var live=w.ReadWorldTime().Rows[Carrier];
    Check(live.S("task")=="equipment" && live.S("manager")==Row(w,Seat).S("id") &&
        live.N("reserved_timber")==1 && !live.Numbers.ContainsKey("issued_timber") &&
        live.S("decision")!="" && Stock(w)==1,"material, actor or decision missing at start");
    w.AdvanceToSecond(6*Day+17*Hour-2);
}
Check(Same(fair.ReadWorldTime().Rows[Carrier],rain.ReadWorldTime().Rows[Carrier]) &&
    Same(fair.ReadWorldTime().Rows["labour/"+Home],rain.ReadWorldTime().Rows["labour/"+Home]),
    "a later stop altered the pre-storm roster or material hold");
rain.AdvanceToSecond(6*Day+17*Hour-1);
Check(rain.ReadWorldTime().Rows["labour/"+Home].S("farm_state")=="stopped" && Stock(rain)==1,
    "lost exact interruption boundary");
var replay=Open(timber:true,stop:1,save:rain.Save());
foreach(var w in new[]{fair,rain,halted,replay})
{
    w.AdvanceToSecond(6*Day+17*Hour);
    Check(Stock(w)==(w==fair?0:1) && w.ReadWorldTime().Rows[Carrier].N("issued_timber")==1-Stock(w),
        "wrong debit at shift close");
    w.AdvanceTo(7);
    Check(Row(w,"local/"+Home).N("timber_held")==1 && Row(w).N("timber_used")==1-Stock(w) &&
        Row(w).N("workers")==1 && Row(w).N("worked_today")+Row(w).N("stopped_today")==Shift,
        "stopped or incomplete shift lost the reservation");
}
Check(Row(halted,Seat).N("relay_stalled")==1 && Row(rain,Seat).N("relay_stalled")==0 &&
    Row(rain).N("progress/equipment")==3*Shift-1,"incorrect personal or physical history");
foreach(var w in new[]{rain,halted,replay})w.AdvanceTo(8);
Check(rain.StateHash()==replay.StateHash() && Row(rain).N("equipment")==1 && Stock(rain)==0 &&
    Row(rain,Choice).N("confidence")>Row(halted,Choice).N("confidence"),
    "reload changed the result or weather never reached the steward");
Console.WriteLine("PASS D7 hold before interruption, zero or partial work, D8 resumption, exact mid-shift replay");

// The same eight hours of maintenance over two days. Only one manager
// experienced a wholly lost shift. Hold current options and risk constant.
var interrupted=Open(risk:7,split:false);
var partial=Open(risk:7,split:true);
foreach(var w in new[]{interrupted,partial})w.AdvanceTo(3);
foreach(string key in new[]{"wear","pressure","denied","teams","work_seconds","maintained","hands"})
    Check(Row(interrupted).N(key)==Row(partial).N(key),"different prior "+key);
foreach(var w in new[]{interrupted,partial})w.AdvanceTo(4);
var first=Row(interrupted,Choice);
var second=Row(partial,Choice);
foreach(string key in new[]{"free_shifts","free_timber","shortage","risk","duty","care","score:keep"})
    Check(first.N(key)==second.N(key),"different current "+key);
Check(first.N("confidence")==0 && second.N("confidence")==1 &&
    first.S("choice")=="keep" && second.S("choice")=="organization" &&
    Row(interrupted).N("workers")==0 && Row(partial).N("workers")==1,
    "prior stoppage failed to change the next choice");
Console.WriteLine("PASS equal maintenance, local pressure and alternatives, prior full stoppage changes D4 choice");
