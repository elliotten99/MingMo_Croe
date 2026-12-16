using MingMo.Core;

const string Source="jianghuai", Destination="songjiang", Edge=Source+">"+Destination;
const int D=World.SecondsPerDay;
static void Check(bool ok,string why)
{
    if(!ok)throw new InvalidOperationException(why);
}

static WorldOptions Profile(bool traffic,int year=1627)
{
    var o=new WorldOptions {StartYear=year};
    if(traffic)for(int i=0;i<42;i++)
    {
        string claim="bulk"+i.ToString("D2");
        o.Parameters["v5/debt/"+claim]=new Record {
            Text={["route"]=Edge,["from"]=Source,["to"]=Destination,["claim"]=claim},
            Numbers={["due_day"]=1,["silver"]=1,["start_second"]=123}};
    }
    return o;
}

static World WithReference(long reference,bool timber=true,bool able=true)
{
    var options=Game.PrepareNewOptions(Profile(true),Game.WorldBaseline);
    var opening=Geography.Create(options);
    foreach(var route in opening.Routes.Values)route.Capacity=reference;
    if(timber)opening.Regions[Source].SectorStock["timber"]=2;
    if(!able)opening.Regions[Source].Numbers["dependent_share_bp"]=10000;
    return new World(opening,options,new DomainRule[]{
        new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
        new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
        new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
        new("history","history/1",History.Initial,History.Plan),
        new("polities","polities/2",Polities.Initial,Polities.Plan),
        new("economy","economy/1",Economy.Initial,Economy.Plan),
        new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)});
}

static long Capacity(World w) => w.ReadWorldMap().Rows["edge/"+Edge].N("booking_limit",-1);
static Record Local(World w,string region=Source)=>w.ReadWorldDay().Rows["carrier/"+region];
static int Departed(World w)=>w.ReadWorldDay().Rows.Count(p=>p.Key.StartsWith("due/bulk") && p.Value.N("sent_day")>0);
var zero=WithReference(0);
var small=WithReference(1);
var large=WithReference(9000);
long limit=Capacity(small);
Check(limit==Capacity(zero) && limit==Capacity(large) && limit>1 && limit<42,"operating limit must come from living relays");
var absent=WithReference(9000,false,false);
Check(Capacity(absent)==0,"an unstaffed relay sold places");
var baseline=Game.OpenNew(Profile(false),Game.WorldBaseline);
var normal=Game.OpenNew(Profile(true),Game.WorldBaseline);
var whole=Game.OpenWorld(Profile(true));
foreach(var w in new[]{normal,whole})
{
    var r=Local(w);
    Check(r.N("equipment")==0 && r.N("teams")==0 && r.N("pressure")==0 && Capacity(w)==limit,
        "inherited a predetermined transport industry");
}
foreach(var w in new[]{zero,small,large,normal,whole})w.AdvanceTo(1);
Check(Departed(zero)==limit && Departed(small)==limit && Departed(large)==limit && Departed(normal)==limit && Departed(whole)==limit,
    "different reservations from the same physical inputs");
Check(Local(normal).N("denied")==42-limit && Local(normal).N("outbound")==limit &&
    Local(normal).N("work_seconds")==0,"an application either vanished or trained its own carriers immediately");
Check(Local(normal,Destination).N("pressure")==0,"future deliveries created a remote enterprise");
var replay=Game.Restore(normal.Save());
for(int day=2;day<=32;day++)
{
    foreach(var w in new[]{zero,small,large,normal,whole,baseline})w.AdvanceTo(day);
    Check(Capacity(zero)==Capacity(small) && Departed(zero)==Departed(small) &&
        Capacity(small)==Capacity(large) && Departed(small)==Departed(large),
        "reference value leaked back at D"+day);
    var r=Local(normal);
    Check(r.N("equipment")==0 || r.N("timber_used")>=r.N("equipment"),"equipment without material");
}
Check(Local(small).N("timber_used")>0 && Local(small).N("equipment")>0,"no investment from sustained requests");
Check(Local(normal).N("teams")>Local(baseline).N("teams"),"paid demand did not change local activity");
Check(Local(normal,"nanjing").N("through_total")>Local(baseline,"nanjing").N("through_total") &&
    Local(normal,"nanjing").N("work_seconds")>Local(baseline,"nanjing").N("work_seconds"),"a relay ignored actual passage");
Check(Departed(normal)==42,"the waiting queue did not clear");
replay.AdvanceToSecond(D+11*3600);
replay=Game.Restore(replay.Save());
replay.AdvanceTo(32);
Check(normal.StateHash()==replay.StateHash(),"partial shift or stock posted twice");
Console.WriteLine($"PASS reference 0 vs 1 vs 9000, D1 {limit}/42, D32 {Capacity(normal)}, material {Local(small).N("timber_used")}, relay work {Local(normal,"nanjing").N("work_seconds")}");
