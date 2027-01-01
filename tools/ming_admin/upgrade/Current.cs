#if !LEGACY
using MingMo.Core;
using static Check;
using System.Text.Json;
Directory.SetCurrentDirectory(args.Single());

static void Reject(Action change, string why)
{
    try { change(); }
    catch (InvalidDataException) { return; }
    throw new Exception("Accepted "+why);
}

static void Conflict(World w, int day, string phase, string token)
{
    string before=w.StateHash();
    try { w.CommitDayPhase(day,phase,token); }
    catch (InvalidOperationException) { Require(w.StateHash()==before,"conflict posted"); return; }
    throw new Exception("Stale token accepted");
}

static void Retry(World w, WorldDayPhase r)
{
    string before=w.StateHash();
    var retry=w.CommitDayPhase(r.Day,r.Phase,r.BaseToken);
    Require(w.StateHash()==before && Hash(retry)==Hash(r),"non-idempotent "+r.Phase);
    Conflict(w,r.Day,r.Phase,r.BaseToken+"-conflict");
}

static void CheckCustody(World w)
{
    var state=w.State;
    string before=w.StateHash();
    var view=w.ReadDistrictCustody().Rows;
    var time=w.ReadWorldTime().Rows;
    var active=state.FlowPools.Values.Where(p=>p.Status=="in_transit").ToArray();
    var index=view["custody/index"];
    Require(index.N("transit")==active.Length && index.N("asset")==state.Assets.Count &&
        index.N("rent")==state.RentClaims.Count && index.N("credit")==state.Credits.Count &&
        index.N("account")==state.Accounts.Count-state.Jurisdictions.Count,"missing custody");
    foreach(var flow in active)
    {
        var r=view["custody/transit/"+flow.Id];
        var pos=time["route/freight/"+flow.Id];
        Require(r.S("ticket")=="freight/"+flow.Id && r.S("batch_id")==flow.BatchId &&
            r.S("route")==string.Join(",",flow.Route) && r.S("origin")==flow.Origin &&
            r.S("destination")==flow.Destination && r.N("remaining")==pos.N("remaining") &&
            r.N("elapsed")==pos.N("elapsed") && r.N("passage_eaten_total")==pos.N("passage_eaten_total"),"lost ticket "+flow.Id);
        foreach(var side in new[]{"origin","destination"})
            Require(view[r.S(side+"_group")].Refs.Count(k=>k=="custody/transit/"+flow.Id)==1,"wrong district reference");
    }
    Require(before==w.StateHash(),"custody projection wrote state");
}

static World Import(string name)
{
    string old=File.ReadAllText(name+".sav");
    string[] prior=File.ReadAllLines(name+".ref");
    Reject(()=>Game.Restore(old),"source archive in normal Restore");
    var w=Game.UpgradeGeography(old,out var options,out var audit);
    Require(audit.S("source_core")==Source && audit.S("source_state")==prior[0] &&
        audit.S("source_token")==prior[1] && audit.S("target_core")==SourceIdentity.Sha256 &&
        audit.S("target_state")==w.StateHash() && audit.S("target_token")==w.DayPhaseToken() &&
        audit.N("source_seconds")==w.ElapsedSeconds && audit.N("closed_day")==w.Day &&
        audit.N("open_day")==w.OpenDayPhase && audit.S("target_configuration")!=audit.S("source_configuration"),
        "bad receipt "+name);
    Require(Snapshot(w,options)==prior[2],"snapshot changed "+name);
    CheckCustody(w);
    string current=w.Save();
    Require(Game.Restore(current).Save()==current,"reload "+name);
    Reject(()=>Game.UpgradeGeography(current,out _),"second import");
    Require(File.ReadAllText(name+".sav")==old,"source overwritten");
    File.WriteAllText(name+".expected",current);
    File.WriteAllText(name+".receipt",JsonSerializer.Serialize(audit,Fields));
    Console.WriteLine($"PASS {name} at {w.ElapsedSeconds} target {w.StateHash()}");
    return w;
}

foreach (string name in new[]{"label","rule","district","subpolicy"})
{
    string old=File.ReadAllText(name+".sav");
    Reject(()=>Game.UpgradeGeography(old,out _),name);
    Console.WriteLine("PASS reject "+name);
}
var closed=Import("1636");
var open=Import("1636-P1");
var done=Import("1636-P2");
Conflict(closed,2,"P1",File.ReadAllLines("1636.ref")[1]);
var first=closed.CommitDayPhase(2,"P1",closed.DayPhaseToken());
Require(open.Save()==closed.Save(),"wrong pending 1636 reservation");
Retry(open,first);
Conflict(open,2,"P2",File.ReadAllLines("1636-P1.ref")[1]);
var second=open.CommitDayPhase(2,"P2",first.ResultToken);
Retry(open,first);
Retry(open,second);
var reload=Game.Restore(open.Save());
Retry(reload,first);
Retry(reload,second);
Require(Hash(done.State)==Hash(reload.State) && done.DayPhaseToken()==reload.DayPhaseToken(),"different posted day");
reload.AdvanceTo(3);
done.AdvanceTo(3);
Require(done.Save()==reload.Save(),"next day diverged");
Import("1636-open");
var debt=Import("obligation");
Require(debt.Conservation().N("old_debt_custody")==3,"obligation released early");
Import("whole-2592000");
Import("whole-2635217");
Import("whole-10368000");
var w=Import("whole-10411217");
var oldState=w.State;
var migrant=oldState.FlowPools.Values.Single(p=>p.Status=="in_transit" && p.Kind=="migration" && p.People>0);
Require(migrant.People==1 && migrant.Route.SequenceEqual(new[]{"southeast>lingnan"}),"wrong test population");
var opt=WorldSave.ReadOptions(w.Save());
w.AdvanceToSecond(12441599);
Require(Snapshot(w,opt)==File.ReadAllLines("whole-12441599.ref")[2],"different ledgers one second before arrival");
Require(w.ReadDistrictCustody().Rows["custody/transit/"+migrant.Id].N("remaining")==1,"early arrival");
long prev=w.State.Accounts[migrant.Destination].MigrationIn;
w=Game.Restore(w.Save());
w.AdvanceToSecond(12441600);
Require(Snapshot(w,opt)==File.ReadAllLines("whole-12441600.ref")[2],"different D144 ledgers");
Require(w.State.Accounts[migrant.Destination].MigrationIn==prev+1 &&
        w.State.FlowPools[migrant.Id].Status=="settled" &&
        !w.ReadDistrictCustody().Rows.ContainsKey("custody/transit/"+migrant.Id),"duplicate or missing arrival");
Console.WriteLine("PASS D144 entire native ledger and time at 12441599/12441600, one arrival");
w.AdvanceTo(150);
var after=Game.Restore(w.Save());
var fresh=after.State;
foreach(var batch in oldState.Batches)
    Require(Hash(batch.Value)==Hash(fresh.Batches[batch.Key]) && !batch.Value.Facts.ContainsKey("districts"),
        "history changed");
var entries=fresh.Batches[5].Facts["districts"];
Require(entries.Count(f=>f.Topic=="district_intake" && f.Subject==migrant.Id)==1,"wrong district receipt");
CheckCustody(after);
Console.WriteLine("PASS D150 historical batches immutable, one intake on new cut");
#endif
