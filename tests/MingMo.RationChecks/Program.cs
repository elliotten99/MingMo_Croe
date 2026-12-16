using MingMo.Core;
using MingMo.Core.Continuity;

// Synthetic, explicitly bounded household response. No opening stocks change.
const string Policy="v5/grain/pacing";
const long Day=86400;
void Check(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
World Start(long? cap)
{
    var opt=new WorldOptions {StartYear=1627};
    // Isolate the explicit pacing experiment from voluntary kitchen reviews.
    opt.Parameters["v5/autonomy"]=new Record {Numbers={["enabled"]=0}};
    if(cap.HasValue)opt.Parameters[Policy]=new Record{Numbers={["max_defer_bp"]=cap.Value}};
    return Game.OpenNew(WholeWorld.Prepare(opt), Game.WorldBaseline);
}

void LiveReceipts()
{
    const string region = "suzhou";
    var opt = new WorldOptions {StartYear=1627};
    opt.Parameters["qualification_transport"]=new Record { Numbers={["enabled"]=0} };
    opt.Parameters[World.SyntheticResidentCoveragePrefix+"slot"]=new Record {
        Text={["source"]="synthetic_opening",["household"]="family",["region"]=region,
            ["presence"]="opening",["contact"]="local"}, Numbers={["slot"]=0} };
    var world=Game.OpenNew(opt,Game.WorldBaseline);
    world.AdvanceToSecond(43199);
    Check(world.ReadDailyHouseholdRation(region)==null,"reservation became receipt");
    var first=world.ReadOpenDayRation(region);
    world.AdvanceToSecond(43200);
    var noon=world.ReadDailyHouseholdRation(region);
    Check(noon!=null && noon.Basis==first.Basis && noon.N("day")==1 &&
        noon.N("consumed")==first.N("consumed_on_completion"),"missing live D1 debit");
    world.AdvanceTo(1);
    world.ChangeResidentCoverage("slot","bind",1,0,true);
    world.AdvanceToSecond(Day+43199);
    var second=world.ReadOpenDayRation(region);
    Check(world.ReadDailyHouseholdRation(region).Basis==first.Basis &&
          world.ReadDetailedResidentRation("slot")==null, "forecast leaked into a committed receipt");
    world.AdvanceToSecond(Day+43200);
    foreach(var w in new[]{world,Game.Restore(world.Save())})
    {
        var prior=w.StateHash();
        var receipt=w.ReadDailyHouseholdRation(region);
        Check(receipt.N("day")==2 && receipt.Basis==second.Basis &&
              receipt.N("consumed")==second.N("consumed_on_completion"), "live debit with stale date");
        var share=w.ReadDetailedResidentRation("slot");
        Check(share!=null && share.N("day")==2 && share.Refs.Single()==receipt.Basis &&
              share.N("consumed")<=receipt.N("consumed"),"share detached from live debit");
        Check(prior==w.StateHash() && w.Day==1,"inspection advanced the closed day");
        w.AdvanceTo(2);
        Check(w.ReadDailyHouseholdRation(region).Basis==receipt.Basis &&
              w.ReadDetailedResidentRation("slot").Basis==share.Basis,"debit changed at close");
    }
    Console.WriteLine("PASS live receipts D1 and D2, regional and resident, including noon restore");
}
LiveReceipts();

var trial=Start(3333);
var original=Start(null);
var off=Start(0);
var total=trial.Conservation();
Check(original.Conservation().N("grain")==total.N("grain"), "opening inventory");
var ids=Geography.Create(WholeWorld.Prepare(new WorldOptions{StartYear=1627})).Regions.Keys;
string site="";
int first=0;
for(int day=1;day<=30 && site=="";day++)
{
    trial.AdvanceToSecond((day-1)*Day+43199);
    foreach(var id in ids)
    {
        var pending=trial.ReadOpenDayRation(id);
        if(pending.N("paced_grain")<=0)continue;
        first=day;site=id;
        Check(pending.N("need")>pending.N("consumed_on_completion"),"hidden shortage");
        break;
    }
    if(site=="")trial.AdvanceTo(day);
}
Check(site!="","No local response to a documented shortage before the first harvest");
var scheduled=trial.ReadOpenDayRation(site);
long prior=trial.State.Accounts[site].Consumed;
var replay=Game.Restore(trial.Save());
Check(trial.ReadWorldTime().Rows["region/"+site].N("meal_day")==first-1,"debited before noon");
foreach(World w in new[]{replay,trial})
{
    w.AdvanceToSecond((first-1)*Day+43200);
    var now=w.ReadWorldTime().Rows["region/"+site];
    Check(w.State.Accounts[site].Consumed==prior+scheduled.N("consumed_on_completion") &&
        now.N("meal_day")==first && now.N("paced_grain")==scheduled.N("paced_grain"),"wrong actual meal at noon");
    w.AdvanceTo(first);
}
Check(trial.StateHash()==replay.StateHash(),"split at a partial meal");
Console.WriteLine($"PASS first ration decision D{first} {site} held={scheduled.N("paced_grain")} restored at 11:59:59");

int reduced=0,covered=0,harvest=0;
var held=new Dictionary<string,long>();
for(int day=first;day<=180;day++)
{
    trial.AdvanceTo(day);
    var rows=trial.ReadWorldDay().Rows;
    foreach(var id in ids)
    {
        var n=rows["local/"+id];
        long saved=n.N("paced_grain"),fraction=n.N("pace_carry"),need=n.N("need");
        long gap=n.N("pace_gap"),eligible=n.N("pace_eligible");
        Check(saved>=0 && fraction>=0 && fraction<10000 && saved<=eligible &&
            saved<=n.N("grain_after_ration") && n.N("eaten")+saved<=need,"unbacked meal");
        if(saved>0)
        {
            Check(gap>0 && n.N("eaten")>0 && n.N("pace_until")>day && saved<=need-1,"unjustified restriction");
            reduced++;
        }
        if(gap==0)
        {
            Check(saved==0 && fraction==0,"restriction despite coverage");
            covered++;
        }
        if(n.N("pace_until")==day)
        {
            Check(saved==0 && fraction==0,"unreleased on last pre-harvest meal");
            harvest++;
        }
        held[id]=held.GetValueOrDefault(id)+saved;
        Check(n.N("paced_total")==held[id],"repeated or missing deferral");
    }
}
Check(reduced>0 && covered>0 && harvest>0,"empty exercise");
var end=trial.Conservation();
Check(end.N("grain")+end.N("consumed")-end.N("produced")==total.N("grain") &&
    end.N("silver")==total.N("silver") &&
    end.N("people")+end.N("deaths")-end.N("births")==total.N("people"),"mass balance");
original.AdvanceTo(30);off.AdvanceTo(30);
foreach(var id in ids)
{
    var a=original.State.Accounts[id];var b=off.State.Accounts[id];
    Check(a.Grain==b.Grain && a.Consumed==b.Consumed && a.Silver==b.Silver && a.People==b.People,"inactive changed balances");
}
foreach(long bad in new[]{-1,10001})
{
    try{Start(bad);throw new InvalidDataException("invalid cap");}catch(ArgumentException){}
}
Console.WriteLine($"PASS all districts, reduced meals={reduced} covered={covered} harvest cutoffs={harvest} held={held.Values.Sum()}");
