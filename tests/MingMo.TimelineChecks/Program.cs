// Verify that an entire world has a single daily history, independent
// of how a caller consumes time, requests views or reloads mid-schedule.
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.Continuity;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
int through=args.Length==0 ? 61 : int.Parse(args[0]);
long seed=args.Length<2 ? 0 : long.Parse(args[1]);
if(through<2)throw new ArgumentException("Need at least two days");
const long Day=World.SecondsPerDay;
if(args.Length>3 || (args.Length==3 && args[2]!="--plain"))
    throw new ArgumentException("Usage: [days [seed [--plain]]]");
bool whole=args.Length<3;
var input=new WorldOptions{StartYear=1627,Seed=seed};
var options=whole ? WholeWorld.Prepare(input) : Game.PrepareNewOptions(input,Game.WorldBaseline);
var opening=Geography.Create(options);
World Create()=>Game.OpenNew(options,Game.WorldBaseline);
void Check(bool pass,string why){if(!pass)throw new InvalidDataException(why);}
var format=new JsonSerializerOptions{IncludeFields=true};
string Digest(Record row)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(row,format))).ToLowerInvariant();
string targetHash=null;
var digests=new List<string>();
long target=Day*through+17*3600+19;
int restores=0;
foreach(string mode in new[]{"single","xun","daily","interrupt"})
{
    var w=Create();
    var before=w.Conservation();
    int verified=0;
    long steps=0;
    using var running=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    void Advance(long at)
    {
        steps++;
        var log=w.AdvanceWithReceipts(at);
        Check(w.ElapsedSeconds==at && log.Count==w.Day-verified,mode+" incomplete or future receipts");
        foreach(var row in log)
        {
            int d=++verified;
            string tag=mode+" D"+d;
            Check(row.N("day")==d && row.N("at")==Day*d && row.N("period")==d/30,tag+" wrong date");
            Check(row.N("people")+row.N("deaths")-row.N("births")==before.N("people") &&
                  row.N("grain")+row.N("consumed")-row.N("produced")==before.N("grain") &&
                  row.N("silver")==before.N("silver"),tag+" conservation");
            Check(row.S("day_chain").Length==64 && row.S("operating").Length==64 &&
                row.S("batch").Length==(d%30==0?64:0),tag+" missing evidence");
            Check(row.Refs.Count>1 && row.Refs[^1]=="86400/close" &&
                row.Refs.Distinct().Count()==row.Refs.Count && row.Refs.Zip(row.Refs.Skip(1)).All(p=>
                    int.Parse(p.First.AsSpan(0,5))<=int.Parse(p.Second.AsSpan(0,5))),tag+" posting order");
            foreach(var id in opening.Regions.Keys) Check(row.S("region/"+id).Length==64,tag+" "+id);
            string digest=Digest(row);
            if(mode=="single")digests.Add(digest);
            else Check(digests[d-1]==digest,tag+" first daily divergence, expected "+digests[d-1]+" got "+digest);
            running.AppendData(Convert.FromHexString(digest));
            row.Numbers.Clear();row.Text.Clear();row.Refs.Clear();
        }
    }
    if(mode=="single")Advance(target);
    else if(mode=="xun")
    {
        while(w.ElapsedSeconds<target)
        {
            long next=w.ReadWorldTime().Rows["clock"].N("next_review");
            Check(next>w.ElapsedSeconds,"xun did not advance");
            Advance(Math.Min(next,target));
        }
    }
    else
    {
        for(int d=1;d<=through;d++)
        {
            if(mode=="interrupt")
            {
                int offset=(int)((7919L*d+31)%86399+1);
                Advance(Day*(d-1)+offset);
                if(d is 1 or 2 or 45 or 180 || d==through || d%365==0)
                {
                    var h=w.StateHash();
                    var snapshot=w.ReadWorldTime().Rows;
                    Check(snapshot["clock"].N("now")==w.ElapsedSeconds,"wrong instant");
                    var restored=Game.Restore(w.Save());
                    Check(restored.StateHash()==h && w.StateHash()==h && restored.ElapsedSeconds==w.ElapsedSeconds,
                        "checkpoint changed time or state on day "+d);
                    w=restored;
                    restores++;
                    Advance(w.ElapsedSeconds);
                }
            }
            Advance(Day*d);
        }
        Advance(target);
    }
    Check(verified==through && w.ElapsedSeconds==target,mode+" omitted close");
    string hash=w.StateHash();
    targetHash??=hash;
    Check(hash==targetHash,mode+" terminal state changed");
    Console.WriteLine(JsonSerializer.Serialize(new {mode,through,steps,verified,seed,whole,source=SourceIdentity.Sha256,
        restores=mode=="interrupt"?restores:0,at=target,state=hash,
        days=Convert.ToHexString(running.GetHashAndReset()).ToLowerInvariant()}));
}
var ordinary=Create();
ordinary.AdvanceToSecond(target);
Check(ordinary.StateHash()==targetHash,"recording changed simulation");
bool rejected=false;
try{ordinary.AdvanceWithReceipts(target-1);}catch(ArgumentOutOfRangeException){rejected=true;}
Check(rejected && ordinary.StateHash()==targetHash,"backward cursor");
Console.WriteLine($"PASS {through} common daily histories across 19 regions and 5 execution modes");
