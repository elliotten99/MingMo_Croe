using MingMo.Core;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

internal static partial class SegmentChecks
{
    private const string Prefix="MINGMODAY3.";

    private static void Check(bool ok,string why)
    {
        if(!ok)throw new InvalidOperationException(why);
    }

    private static void Reject<T>(Action action,string why) where T:Exception
    {
        try { action(); }
        catch(T) { return; }
        throw new InvalidOperationException("Accepted "+why);
    }

    private static void Main(string[] args)
    {
        var checks=new Dictionary<string,Action> {
            ["versions"]=Versions, ["atomic"]=Atomic, ["limits"]=Limits, ["integrity"]=Integrity, ["month"]=MonthEnd,
            ["large"]=()=>Large(false), ["packed"]=()=>Large(true)
        };
        foreach(var name in args.Length==0 ? checks.Keys.ToArray() : args)
        {
            checks[name]();
            Console.WriteLine("PASS segments "+name);
        }
    }

    private static void Versions()
    {
        foreach(var profile in new[]{Game.LegacyBaseline,Game.CurrentBaseline,Game.QualificationBaseline,Game.EmploymentBaseline})
        {
            var options=new WorldOptions();
            var replay=Game.OpenNew(options,profile).Save();
            Check(replay.StartsWith("MINGMO1.",StringComparison.Ordinal) && Game.Restore(replay).Save()==replay,profile+" replay");
            options.Parameters[World.DailyHouseholdFoodOption]=new Record {Numbers={["enabled"]=1}};
            options.Parameters[World.DailyPhaseCheckpointOption]=new Record {Numbers={["enabled"]=1}};
            var daily=Game.OpenNew(options,profile);
            daily.CommitDayPhase(1,"P1",daily.DayPhaseToken());
            string old=daily.Save();
            Check(old.StartsWith("MINGMODAY2.",StringComparison.Ordinal) && Game.Restore(old).Save()==old,profile+" snapshot");
            Console.WriteLine(profile+" "+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(old))));
            Reject<InvalidDataException>(()=>Game.Restore(Prefix+old["MINGMODAY2.".Length..]),"relabeled legacy snapshot");
        }
        var marked=new WorldOptions();
        marked.Parameters["world_baseline"]=new Record {Text={["version"]=Game.LegacyBaseline}};
        void RejectV5InsideOldFormat()
        {
            var parts=Game.OpenNew(marked,Game.LegacyBaseline).Save().Split('.');
            byte[] body=Convert.FromBase64String(parts[1]);
            int start=body.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Game.LegacyBaseline));
            Check(start>=0 && Game.LegacyBaseline.Length==Game.WorldBaseline.Length,"legacy marker");
            Encoding.UTF8.GetBytes(Game.WorldBaseline).CopyTo(body,start);
            parts[1]=Convert.ToBase64String(body);
            using var buffer=new MemoryStream();
            using(var writer=new BinaryWriter(buffer)) {writer.Write((byte)1);writer.Write(parts[1]);}
            parts[2]=Convert.ToHexString(SHA256.HashData(buffer.ToArray())).ToLowerInvariant();
            Reject<InvalidDataException>(()=>WorldSave.ReadOptions(string.Join(".",parts)),parts[0]+" claiming V5 semantics");
        }
        RejectV5InsideOldFormat();
        marked.Parameters[World.DailyHouseholdFoodOption]=new Record {Numbers={["enabled"]=1}};
        marked.Parameters[World.DailyPhaseCheckpointOption]=new Record {Numbers={["enabled"]=1}};
        RejectV5InsideOldFormat();
        string current=Game.OpenNew(new WorldOptions(),Game.WorldBaseline).Save();
        Check(current.StartsWith(Prefix,StringComparison.Ordinal),"V5 needs a distinct segmented format");
        Reject<InvalidDataException>(()=>Game.Restore("MINGMODAY4."+current[Prefix.Length..]),"unknown release");
        Reject<InvalidDataException>(()=>Game.Restore("MINGMODAY2."+current[Prefix.Length..]),"downgrade");
        Check(Game.Restore(current).Save()==current,"opening replay");
    }

    private static void MonthEnd()
    {
        var world=Game.OpenNew(new WorldOptions(),Game.WorldBaseline);
        world.AdvanceTo(59);
        var before=world.State;
        string pending=before.SignalPools.Values.First(o=>o.Status=="pending").Id;
        world.WithholdStatistic(pending,"segmented-intervention");
        string start=world.DayPhaseToken();
        string token=world.CommitDayPhase(60,"P1",start).ResultToken;
        string saved=world.Save();
        Check(saved.StartsWith(Prefix,StringComparison.Ordinal),"missing segmented checkpoint at cutoff");
        var restored=Game.Restore(saved);
        Check(restored.OpenDayPhase==60 && restored.Day==59 && restored.StateHash()==world.StateHash(),"lost cutoff reservation");
        Check(restored.State.SignalPools[pending].Status=="withheld" && restored.State.Interventions.Single().Key=="segmented-intervention",
            "lost intervention or observation ID");
        Check(restored.CommitDayPhase(60,"P1",start).ResultToken==token && saved==restored.Save(),"duplicate P1");
        string result=restored.CommitDayPhase(60,"P2",token).ResultToken;
        string closed=restored.Save();
        var again=Game.Restore(closed);
        Check(again.OpenDayPhase==0 && again.Day==60 && again.State.Batches.Count==2 && again.CommitDayPhase(60,"P2",token).ResultToken==result &&
            again.Save()==closed,"duplicate P2 posting or cutoff");
        var reference=Game.OpenNew(new WorldOptions(),Game.WorldBaseline);
        reference.AdvanceTo(59);
        reference.WithholdStatistic(pending,"segmented-intervention");
        reference.AdvanceTo(61);
        again.AdvanceTo(61);
        Check(reference.StateHash()==again.StateHash(),"post-cutoff history, receipts or settlement diverged");
    }

    private static void Large(bool highEntropy)
    {
        // Synthetic history in a real domain. Both the old count ceiling and
        // 48 MiB binary payload limit are exceeded by the references alone.
        var history=new Record();
        string stem=new string('x',510);
        var random=new Random(7);
        byte[] bytes=new byte[512];
        for(int i=0;i<100001;i++)
        {
            if(highEntropy)random.NextBytes(bytes);
            history.Refs.Add(highEntropy?Convert.ToBase64String(bytes):stem+i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        var opening=Geography.Create(options);
        // Only the archive is synthetic. Keep every real opening dependency,
        // including resident cohorts, farmland, resource and office ledgers.
        var factory=typeof(Game).GetMethod("Rules",System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.NonPublic) ?? throw new MissingMethodException("Game.Rules");
        var rules=((IEnumerable<DomainRule>)factory.Invoke(null,null)).ToArray();
        var domain=rules.Single(rule=>rule.Id=="history");
        var initialize=domain.Initial;
        domain.Initial=map=>{
            var initial=initialize(map);
            initial.Rows.Add("archive",history);
            return initial;
        };
        domain.ImplementationId="fixture/2";
        var world=new World(opening,options,rules);
        var timer=Stopwatch.StartNew();
        string saved=world.Save();
        long write=timer.ElapsedMilliseconds;
        int blocks=saved.Count(c=>c=='.')-1;
        Check(saved.StartsWith(Prefix,StringComparison.Ordinal) && blocks>100,"history was not segmented");
        Check(highEntropy?saved.Length>64*1024*1024:saved.Length<5_000_000,"fixture missed the intended encoded size");
        timer.Restart();
        var loaded=World.Load(saved,opening,options,rules);
        long read=timer.ElapsedMilliseconds;
        Check(loaded.State.Domains["history"].Rows["archive"].Refs.SequenceEqual(history.Refs),"history lost, reordered or duplicated");
        Console.WriteLine($"Synthetic refs={history.Refs.Count}, refBytes={history.Refs.Sum(s=>s.Length)}, blocks={blocks}, encoded={saved.Length}, "+
            $"writeMs={write}, readMs={read}, processPeak={Process.GetCurrentProcess().PeakWorkingSet64}");
    }
}
