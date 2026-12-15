// Ordinary linked starts only. No prepared save, debt, selected household,
// forced bargain, injected market contact, or pre-recorded expected event.
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.Continuity;

static void Check(bool ok,string why) { if(!ok) throw new InvalidDataException(why); }
const long Day=World.SecondsPerDay;
const int finish=63;
var runs=new[]{(1627,0L),(1633,719L),(1640,47L),(1644,2083L)};
int driven=0;
foreach(var (year,seed) in runs)
{
    var request=new WorldOptions{ StartYear=year,Seed=seed };
    var direct=Game.OpenWorld(request);
    Check(request.Parameters.Count==0,"opening modified the calling host");
    var atStart=direct.ReadWorldMap().Rows;
    Check(atStart["map"].N("enabled")==1,"physical timing was limited to a fixture");
    var changed=atStart.Count(x=>x.Key.StartsWith("edge/") && x.Value.N("service_days")!=x.Value.N("reference_days"));
    Check(changed>=30,"opening still uses constant day values everywhere");
    var minimal = Game.OpenNew(request,Game.WorldBaseline);
    var other = minimal.ReadWorldMap().Rows;
    Check(other["map"].N("enabled")==1 && request.Parameters.Count==0,"bare world profile bypassed the map");
    foreach(var pair in atStart.Where(x=>x.Key.StartsWith("edge/",StringComparison.Ordinal)))
    {
        var row=other[pair.Key];
        Check(pair.Value.N("scheduled_seconds")==row.N("scheduled_seconds") &&
              pair.Value.Refs.SequenceEqual(row.Refs),"entry points use different routes");
    }
    var initial=direct.Conservation();
    var host=Game.OpenNew(WholeWorld.Prepare(request),Game.WorldBaseline);
    Check(direct.StateHash()==host.StateHash(),"native and linked host entry points disagree");
    long end=finish*Day+56789;
    var reference=direct.AdvanceWithReceipts(end);
    int verified=0;
    var distinct=new HashSet<string>(StringComparer.Ordinal);
    void Until(long cut)
    {
        foreach(var row in host.AdvanceWithReceipts(cut))
        {
            var gold=reference[verified++];
            Check(row.N("day")==verified && row.S("day_chain")==gold.S("day_chain") &&
                  row.S("operating")==gold.S("operating"),$"different history {year} D{verified}");
        }
        var before=host.StateHash();
        var map=host.ReadWorldMap().Rows;
        Check(map["map"].N("now")==cut && map["map"].N("closed_day")==verified,"wrong clock");
        foreach(var p in map.Where(x=>x.Key.StartsWith("route/") && x.Value.S("segment")!=""))
        {
            var leg=p.Value;
            string key="segment/"+leg.S("segment");
            var section=map[key];
            string side=leg.S("segment_from")==section.S("a")?"ab":"ba";
            Check(leg.N("segment_duration")==section.N(side+"_seconds") &&
                  leg.N("segment_elapsed")<leg.N("segment_duration") &&
                  leg.N("covered_metres")<=leg.N("leg_metres") &&
                  map["edge/"+leg.S("route")].Refs.Contains(key),"activity outside the actual network");
            distinct.Add(p.Key);
        }
        Check(before==host.StateHash(),"reading geography changed what happened next");
    }
    foreach(long day in new long[]{1,11,29,30,31,32,35,40,46,54,60,62})
    {
        Until(day*Day+127+day*13);
        if(day==11 || day==32)
        {
            string before=host.StateHash();
            host=Game.Restore(host.Save(),out var restored);
            Check(before==host.StateHash() && restored.StartYear==year && restored.Seed==seed &&
                  restored.Parameters["v5/atlas"].N("enabled")==1,"save lost the active world profile");
        }
    }
    Until(end);
    var after=host.Conservation();
    Check(host.StateHash()==direct.StateHash() && verified==finish,"branch mismatch");
    Check(initial.N("people")==after.N("people")-after.N("births")+after.N("deaths")
        && initial.N("grain")==after.N("grain")+after.N("consumed")-after.N("produced")
        && initial.N("silver")==after.N("silver"),"world ledger drift");
    driven+=distinct.Count;
    Console.WriteLine(JsonSerializer.Serialize(new {year,seed,changed,days=verified,restores=2,
        actual_in_transit=distinct.Count,hash=host.StateHash()}));
}
Check(driven>0,"no autonomous actor actually travelled");
