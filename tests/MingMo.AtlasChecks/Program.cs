using MingMo.Core;
using MingMo.Core.Continuity;
using MingMo.Core.Spatial;

const long day=World.SecondsPerDay;
static void Assert(bool value,string name)
{
    if(!value)throw new InvalidOperationException(name);
}
static void Reject(Action run)
{
    try { run(); }
    catch(ArgumentException){return;}
    throw new InvalidOperationException("Accepted invalid map request");
}
static WorldOptions Options(bool geo=true)
{
    var x=new WorldOptions{ StartYear=1627 };
    if(!geo)x.Parameters.Add("v5/atlas",new Record { Numbers={["enabled"]=0} });
    return WholeWorld.Prepare(x);
}
static World New(WorldOptions x) => Game.OpenNew(x,Game.WorldBaseline);
static void Debt(WorldOptions o,string from,string to,string claim="letter")
{
    o.Parameters.Add("v5/debt/"+claim,new Record
    {
        Text={ ["from"]=from,["to"]=to,["claim"]=claim,["route"]=from+">"+to },
        Numbers={["due_day"]=1,["start_second"]=100,["silver"]=3}
    });
}
static void Stop(WorldOptions o,string link,long from,long until,string key="ferry")
{
    o.Parameters.Add("v5/linkstop/"+key,new Record
        { Text={["segment"]=link}, Numbers={["from"]=from,["until"]=until} });
}

var x=Options();
var untouched=Geography.Create(Options(false));
var measured=Geography.Create(x);
var w=New(x);
var hash=w.StateHash();
var data=w.ReadWorldMap().Rows;
int Count(string prefix)=>data.Keys.Count(k=>k.StartsWith(prefix+"/",StringComparison.Ordinal));
var oldMap=New(Options(false)).ReadWorldMap().Rows;
void Inventory(string prefix,IEnumerable<string> ids)
{
    var expected=ids.Select(id=>prefix+"/"+id).ToHashSet(StringComparer.Ordinal);
    Assert(expected.SetEquals(data.Keys.Where(k=>k.StartsWith(prefix+"/",StringComparison.Ordinal))),
        "wrong map inventory: "+prefix);
}
Inventory("region",measured.Regions.Keys);
Inventory("basin",measured.Basins.Keys);
Inventory("drain",measured.Basins.Where(p=>p.Value.Downstream!="").Select(p=>p.Key+">"+p.Value.Downstream));
Inventory("edge",measured.Routes.Keys);
Inventory("corridor",measured.Routes.Values.Select(r=>r.Corridor));
foreach(var prefix in new[]{"site/","segment/"})
    Assert(oldMap.Keys.Where(k=>k.StartsWith(prefix,StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal)
        .SetEquals(data.Keys.Where(k=>k.StartsWith(prefix,StringComparison.Ordinal))),"changed reference inventory "+prefix);
var endpoints=data.Where(p=>p.Key.StartsWith("segment/",StringComparison.Ordinal))
    .SelectMany(p=>new[]{p.Value.S("a"),p.Value.S("b")});
Inventory("site",endpoints);
Assert(Count("site")>Count("region") && Count("segment")>=Count("site")-1 && Count("edge")>0 &&
       data["map"].N("enabled")==1,"incomplete reference network");
foreach(var region in measured.Regions.Keys)
    Assert(data["site/"+data["region/"+region].S("access_site")].S("group")==region,"wrong access site "+region);
Assert(data["site/suzhou"].N("geonames")==1886760 && data["site/suzhou"].S("cell")==
    TerrainGrid.Read(12059538,3130408).S("cell"),"wrong Suzhou");
Assert(data["site/jiading"].S("group")=="suzhou" && data["site/qingpu"].S("group")=="songjiang",
       "modern town reassignment");
Assert(data.Where(p=>p.Key.StartsWith("site/")).All(p=>!p.Value.Numbers.ContainsKey("people")),
    "copied regional population into reference sites");
Assert(measured.Regions.All(p=>data["region/"+p.Key].N("people",-1)==p.Value.People) &&
       measured.Regions.Values.Sum(r=>r.People)==w.Conservation().N("people"),"duplicated population");
foreach(var r in measured.Routes.Values)
{
    var e=data["edge/"+r.Id];
    var reverse=data["edge/"+r.Destination+">"+r.Origin];
    Assert(e.N("service_days")==r.TravelDays && e.N("metres")>0 && e.S("corridor")==r.Corridor &&
           e.N("scheduled_seconds")==r.TravelDays*day,"unapplied transport schedule");
    Assert(e.Refs.SequenceEqual(reverse.Refs.AsEnumerable().Reverse()) &&
        reverse.N("metres")==e.N("metres"),"opposite legs do not share geometry");
    Assert(e.Refs.Sum(k=>data[k].N("metres"))==e.N("metres") && e.Refs.Distinct().Count()==e.Refs.Count,
        "incomplete edge");
    var old=untouched.Routes[r.Id];
    Assert(old.Capacity==r.Capacity && old.TravelDays==e.N("reference_days"),"created extra capacity");
    var p=w.ReadMapRoute(r.Origin,r.Destination);
    Assert(p.N("reachable")==1 && p.N("service_days")<=r.TravelDays &&
        p.Refs.Sum(k=>data[k].N("metres"))==p.N("metres"),"unconnected or suboptimal regional itinerary");
}
Assert(measured.Routes["nanjing>middle_yangtze"].TravelDays>measured.Routes["middle_yangtze>nanjing"].TravelDays,
    "lost river direction");
Assert(w.ReadSiteRoute("changshu","qingpu").N("seconds")>0,"unreachable local market");
Assert(w.ReadSiteRoute("changshu","changshu").Refs.Count==0,"invented internal trip");
Assert(w.ReadMapRoute("nanjing","nanjing").N("service_days")==0,"invented regional trip");
Reject(()=>w.ReadMapRoute("unknown","suzhou"));
Reject(()=>w.ReadSiteRoute("jianghuai","suzhou"));
data["site/suzhou"].Text.Clear();
data["edge/suzhou>songjiang"].Refs.Clear();
Assert(w.StateHash()==hash && w.ReadWorldMap().Rows["site/suzhou"].S("label")=="苏州",
    "observer altered the atlas");
Assert(oldMap["map"].N("enabled")==0 && oldMap["edge/suzhou>songjiang"].N("service_days")==2,
       "legacy route time changed");
Console.WriteLine($"PASS {Count("site")} sites, {Count("segment")} segments, all regional endpoints, direction, custody, topology and isolated reads");

var invalid=Options();invalid.Parameters["v5/atlas"].Numbers["enabled"]=8;
Reject(()=>New(invalid));
invalid=Options(false);Stop(invalid,"ferry:yangzhou:zhenjiang",20,30);
Reject(()=>New(invalid));
invalid=Options();Stop(invalid,"missing",20,30);
Reject(()=>New(invalid));
invalid=Options();Stop(invalid,"ferry:yangzhou:zhenjiang",31,31);
Reject(()=>New(invalid));

// Local interruption intersects three corridors, in both directions.
// Freight already across it or on a different road keeps moving.
var controls=Options();
Debt(controls,"suzhou","jianghuai");
var run=New(controls);
const string trip="journey/due/letter";
const string crossing="ferry:yangzhou:zhenjiang";
var e0=run.ReadWorldMap().Rows["edge/suzhou>jianghuai"];
long t=100+e0.N("start/"+crossing);
long due=100+e0.N("scheduled_seconds");
Assert(t>100 && t+3601<due,"interior crossing");
Stop(controls,crossing,t,t+2700);
Stop(controls,crossing,t+1200,t+3600,"overlap");
var stopped=New(controls);
Assert(stopped.ReadWorldDay().Rows["clock"].S("chain")==run.ReadWorldDay().Rows["clock"].S("chain"),
    "future stop altered preceding history");
foreach(var target in new[]{100,t-1})
{
    stopped.AdvanceToSecond(target);run.AdvanceToSecond(target);
    Assert(stopped.ReadWorldDay().Rows["clock"].S("chain")==run.ReadWorldDay().Rows["clock"].S("chain"),"early effect");
    Assert(stopped.ReadWorldTime().Rows[trip].N("remaining")==run.ReadWorldTime().Rows[trip].N("remaining"),
        "future suspension changed prior travel");
    Assert(stopped.ReadWorldMap().Rows["segment/"+crossing].N("closed")==0,"leaked future closure");
}
stopped.AdvanceToSecond(t);
var now=stopped.ReadWorldMap().Rows;
Assert(now["segment/"+crossing].N("closed")==1 && now["edge/jianghuai>nanjing"].N("disrupted")==1 &&
       now["edge/songjiang>jianghuai"].N("disrupted")==1 && now["edge/shuntian>liaodong"].N("disrupted")==0,
       "wrong impact set");
var alternate=stopped.ReadMapRoute("suzhou","jianghuai");
Assert(alternate.N("reachable")==1 && !alternate.Refs.Contains("edge/suzhou>jianghuai"),
        "chosen path still depends on the closed crossing");
var parked=stopped.ReadWorldTime().Rows[trip];
Assert(parked.S("state")=="stopped" && parked.S("segment")==crossing &&
       parked.N("segment_elapsed")==0,"no interruption exactly at the landing");
stopped.AdvanceToSecond(t+3400);
var resume=Game.Restore(stopped.Save());
Assert(resume.StateHash()==stopped.StateHash(),"mid-crossing restore diverged");
var held=resume.ReadWorldTime().Rows[trip];
Assert(held.N("remaining")==parked.N("remaining") && held.N("stopped")==3400,"overlapping holds double counted");
resume.AdvanceToSecond(t+3600);
Assert(resume.ReadWorldTime().Rows[trip].S("state")=="moving" &&
       resume.ReadWorldMap().Rows["segment/"+crossing].N("closed")==0,"right endpoint still closed");
resume.AdvanceToSecond(due+3599);
Assert(resume.ReadWorldTime().Rows[trip].N("remaining")==1,"arrival moved");
resume.AdvanceToSecond(due+3600);
stopped.AdvanceToSecond(due+3600);
Assert(resume.ReadWorldTime().Rows[trip].N("delivered_at")==due+3600 && resume.StateHash()==stopped.StateHash(),
    "unstable delivery after restart");
Console.WriteLine($"PASS {crossing} entered {t} held 3600s, arrival {due+3600}, alternate {alternate.N("service_days")}d");

var indirect=Options();
Debt(indirect,"suzhou","jianghuai");
Stop(indirect,crossing,102,110);
Stop(indirect,crossing,due-20,due+600,"past");
var through=New(indirect);
through.AdvanceToSecond(due);
Assert(through.ReadWorldTime().Rows[trip].N("delivered_at")==due,"a distant closure stopped unrelated travel");
Console.WriteLine("PASS closures before or after crossing, timed restore and stale crossing");
