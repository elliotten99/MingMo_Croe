using System.Reflection;
using MingMo.Core;

const string From="suzhou",To="songjiang",Edge=From+">"+To, Support="outstation/"+Edge;
const long D=World.SecondsPerDay;
static void Check(bool ok,string why)
{
    if(!ok)throw new InvalidOperationException(why);
}

static World Open(bool demand=true,bool stop=false,string save=null,bool ferry=false,bool noOrigin=false,long dependents=10000)
{
    var o=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
    string dest=ferry?"jianghuai":To, key=From+">"+dest;
    var opening=Geography.Create(o);
    // No full resident team at the destination. Do not seed a workforce
    // or position the source's equipment there in the test constructor.
    opening.Regions[dest].Numbers["dependent_share_bp"]=dependents;
    if(noOrigin)opening.Regions[From].Numbers["dependent_share_bp"]=10000;
    foreach(var r in opening.Regions.Values)r.MarketContacts.Clear();
    if(demand)for(int i=0;i<10;i++)o.Parameters["v5/debt/t"+i]=new Record {
        Text={["claim"]="t"+i,["route"]=key,["from"]=From,["to"]=dest},
        Numbers={["silver"]=1,["due_day"]=1,["start_second"]=123}
    };
    if(stop)o.Parameters["v5/closure/position"]=new Record {
        Text={["corridor"]=opening.Routes[key].Corridor},Numbers={["from"]=3*D+1,["until"]=5*D+1}
    };
    var rules=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)!
        .Invoke(null,null)!;
    return save==null?new World(opening,o,rules):World.Load(save,opening,o,rules);
}
static int Sent(World w)=>w.ReadWorldDay().Rows.Count(p=>p.Key.StartsWith("due/t")&&p.Value.N("sent_day")>0);
static int Paid(World w)=>w.ReadWorldDay().Rows.Count(p=>p.Key.StartsWith("due/t")&&p.Value.N("paid_day")>0);
static long Waiting(World w)=>w.ReadWorldDay().Rows.Where(p=>p.Key.StartsWith("waiting/")).Sum(p=>p.Value.N("waiting"));
static long Free(World w)=>w.ReadWorldMap().Rows["edge/"+Edge].N("free_at_close");
static void SameHome(World a,World b,string why)
{
    var ra=a.ReadWorldDay().Rows["carrier/"+From];
    var rb=b.ReadWorldDay().Rows["carrier/"+From];
    Check(Free(a)==Free(b) && Sent(a)==Sent(b) && ra.Numbers.SequenceEqual(rb.Numbers) &&
        ra.Text.SequenceEqual(rb.Text) && a.ReadWorldMap().Rows["region/"+From].N("silver")==
        b.ReadWorldMap().Rows["region/"+From].N("silver"),why);
}

var w=Open();
var normal=Open(dependents:0);
long total=w.Conservation().N("silver");
long contact=123+w.ReadWorldMap().Rows["edge/"+Edge].N("model_movement_seconds");
long delivery=123+w.ReadWorldMap().Rows["edge/"+Edge].N("scheduled_seconds");
Check(Free(w)>0 && Free(w)==Free(normal),"distant workers constrained a local hire");
foreach(var x in new[]{w,normal})x.AdvanceTo(1);
SameHome(w,normal,"foreknowledge of distant staffing");
Check(Sent(w)==10 && Waiting(w)==0 && !w.ReadWorldDay().Rows.ContainsKey(Support),"unsupported refusal or instant team");
foreach(var x in new[]{w,normal})x.AdvanceToSecond(contact-1);
var leg=w.ReadWorldTime().Rows["journey/due/t0"];
Check(leg.S("state")=="moving" && leg.S("map_stage")=="line" && Waiting(w)==0,"early discovery");
var replay=Open(save:w.Save());
w.AdvanceToSecond(contact);
normal.AdvanceToSecond(contact);
leg=w.ReadWorldTime().Rows["journey/due/t0"];
Check(leg.S("map_stage")=="await_handlers" && leg.S("waiting_site")=="songjiang" &&
    leg.N("at_site_since")==contact && leg.N("stopped")==0 && leg.N("spendable")==0,"did not wait on site");
Check(normal.ReadWorldTime().Rows["journey/due/t0"].S("map_stage")=="terminal_handover","staffed comparison");
w.AdvanceToSecond(contact+1);
Check(w.ReadWorldMap().Rows["journey/due/t0"].N("handling_wait")==1,"silent waiting or lost second");
long end=(delivery+D-1)/D;
foreach(var x in new[]{w,normal})x.AdvanceTo((int)end);
Check(Waiting(w)==10 && Paid(w)==0 && Paid(normal)==10,"custody or comparison");
SameHome(w,normal,"remote handover released the origin before a physical return");
Check(!w.ReadWorldDay().Rows.ContainsKey(Support),"home learned without a report");
Check(w.ReadWorldDay().Rows["due/t0"].N("held")==1,"abandoned principal");
replay.AdvanceTo((int)end);
Check(replay.StateHash()==w.StateHash() && w.Conservation().N("silver")==total,"save or custody");
foreach(var control in new[]{Open(false),Open(noOrigin:true)})
{
    control.AdvanceTo(12);
    Check(Sent(control)==0 && !control.ReadWorldDay().Rows.Keys.Any(k=>k.StartsWith("outstation/")),
        "unsupported origin or demand");
}
Console.WriteLine($"PASS contact at {contact}, physical hold before unloading, no remote signal, replay, no demand or staff");

static KeyValuePair<string,Record> Single(World w,string prefix)=>w.ReadWorldDay().Rows.Single(p=>p.Key.StartsWith(prefix));
var notice=Single(w,"landing_mail/");
long written=notice.Value.N("sent_at");
Check(written>=contact && notice.Value.N("observed_at")==contact && notice.Value.N("waiting")==10,
    "report changed the observation");
long back=w.ReadWorldMap().Rows["edge/"+To+">"+From].N("model_movement_seconds");
long heard=written+back;
w.AdvanceToSecond(heard-1);
Check(!w.ReadWorldTime().Rows.Keys.Any(k=>k.StartsWith("heard_at_home/")) &&
      !w.ReadWorldTime().Rows.ContainsKey(Support) && w.ReadWorldTime().Rows[notice.Key].N("remaining")==1,
      "report used before arrival");
var courierReplay=Open(save:w.Save());
w.AdvanceToSecond(heard);
Check(w.ReadWorldTime().Rows[notice.Key].S("state")=="await_receipt","instant authority from a letter");
long read=(heard+D-1)/D;
w.AdvanceTo((int)read);
Check(Single(w,"heard_at_home/").Value.N("delivered_at")==heard &&
    !w.ReadWorldDay().Rows.ContainsKey(Support),"support anticipated message");
var blocked=Open(stop:true);
blocked.AdvanceTo((int)read);
Check(!blocked.ReadWorldDay().Rows.Keys.Any(k=>k.StartsWith("heard_at_home/")) &&
    blocked.ReadWorldTime().Rows[notice.Key].N("stopped")>0 &&
    !blocked.ReadWorldDay().Rows.ContainsKey(Support),"message ignored a closed road");
blocked.AdvanceTo((int)read+2);
Check(Single(blocked,"heard_at_home/").Value.N("delivered_at")==heard+2*D,"message delay lost");
courierReplay.AdvanceTo((int)read);
Check(w.StateHash()==courierReplay.StateHash(),"message delivery replay");
Console.WriteLine($"PASS shortage written {written}, delivered {heard}, read D{read+1}, actual closure +2 days");

// Departure is after the home meal. The return day still belongs to the
// pack. The next morning is the first time the home issue covers them again.
bool awayMeal=false, backHome=false;
var replayMeals=Open(save:w.Save());
for(int day=(int)read+1;day<=35;day++)
{
    long away=w.ReadWorldDay().Rows["local/"+From].N("crew_away");
    w.AdvanceTo(day);
    var rows=w.ReadWorldDay().Rows;
    var local=rows["local/"+From];
    Check(local.N("ration_away")==away,"home attribution ignored a physical absence");
    if(away>0)
    {
        var trip=rows[Support];
        long due=trip.N("need_parts_today"),taken=trip.N("served_parts_today");
        Check(due>0 && local.N("ration_away_need")==due && local.N("ration_away_served")==taken &&
            local.N("nutrition_away_covered")==away*taken/due &&
            local.N("nutrition_covered")==(local.N("opened_people")-away)*local.N("eaten")/Math.Max(1,local.N("need")),
            "one resident claimed two meals or missed a paid meal");
        if(!awayMeal) replayMeals=Open(save:w.Save());
        awayMeal=true;
        backHome |= trip.S("phase")=="home";
    }
    else if(backHome)
    {
        replayMeals.AdvanceTo(day);
        Check(replayMeals.StateHash()==w.StateHash(),"traveller meal replay");
        break;
    }
}
Check(awayMeal && backHome,"no complete physical meal transfer");
Console.WriteLine("PASS home, pack, returning and resumption on one census");
