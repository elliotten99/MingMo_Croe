using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using MingMo.Core;

internal static class SpeedChecks
{
    // Bind once so the probes measure the core operations, not reflection.
    private const BindingFlags Hidden=BindingFlags.Static|BindingFlags.NonPublic;
    private static readonly Func<object[],string> Digest=typeof(WorldSave).GetMethod("Digest",Hidden)
        .CreateDelegate<Func<object[],string>>();
    private static readonly Func<object,object> Copy=typeof(WorldSave).GetMethod("Copy",Hidden)
        .MakeGenericMethod(typeof(object)).CreateDelegate<Func<object,object>>();

    private static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }

    private static void CanonicalBytes()
    {
        var row=new Record {
            Numbers={["山"]=long.MaxValue,["A"]=long.MinValue},
            Refs={"",null,new string('水',5000)},
            Text={["a"]=null,["A"]="🌾"}
        };
        // Explicit bytes for this specific Record in ordinal field and key order.
        using var bytes=new MemoryStream();
        using var w=new BinaryWriter(bytes,Encoding.UTF8,true);
        void Text(string value) { w.Write((byte)1); w.Write(value); }
        w.Write((byte)7); w.Write("Record");
        w.Write("Numbers"); w.Write((byte)5); w.Write(2);
        Text("A"); w.Write((byte)2); w.Write(long.MinValue);
        Text("山"); w.Write((byte)2); w.Write(long.MaxValue);
        w.Write("Refs"); w.Write((byte)6); w.Write(3);
        Text(""); w.Write((byte)0); Text(new string('水',5000));
        w.Write("Text"); w.Write((byte)5); w.Write(2);
        Text("A"); Text("🌾"); Text("a"); w.Write((byte)0);
        w.Flush();
        var expected=Convert.ToHexString(SHA256.HashData(bytes.ToArray())).ToLowerInvariant();
        Check(Digest(new object[]{row})==expected,"canonical record bytes");
        var clone=(Record)Copy(row);
        Check(Digest(new object[]{clone})==expected,"copy changed canonical record");
        Check(clone.Numbers.Comparer==StringComparer.Ordinal && clone.Text.Comparer==StringComparer.Ordinal,"ordinal maps");
        clone.Numbers["A"]++;
        clone.Text["A"]="x";
        clone.Refs.Clear();
        Check(Digest(new object[]{clone})!=expected && Digest(new object[]{row})==expected,"shared record storage or stale digest");

        // Copy has always normalized incoming string maps to ordinal keys.
        var reverse=Comparer<string>.Create((a,b)=>StringComparer.Ordinal.Compare(b,a));
        var source=new SortedDictionary<string,long>(reverse) {["a"]=1,["A"]=2};
        var normalized=(SortedDictionary<string,long>)Copy(source);
        Check(normalized.Comparer==StringComparer.Ordinal && normalized.First().Key=="A" && source.First().Key=="a",
            "copy changed comparer semantics");
    }

    // Optional local capture for cmp across builds on the same runtime and rule identity.
    private static void Checkpoints(string capture)
    {
        using var file=capture==null?null:new FileStream(capture,FileMode.CreateNew);
        using var writer=file==null?null:new BinaryWriter(file,Encoding.ASCII);
        foreach(var profile in new[]{Game.LegacyBaseline,Game.CurrentBaseline,Game.QualificationBaseline,
                                    Game.EmploymentBaseline,Game.WorldBaseline})
        {
            var options=new WorldOptions();
            options.Parameters[World.DailyHouseholdFoodOption]=new Record {Numbers={["enabled"]=1}};
            options.Parameters[World.DailyPhaseCheckpointOption]=new Record {Numbers={["enabled"]=1}};
            var world=Game.OpenNew(options,profile);
            var prefix=profile==Game.WorldBaseline?"MINGMODAY3.":"MINGMODAY2.";
            void RoundTrip()
            {
                var saved=world.Save();
                Check(saved.StartsWith(prefix,StringComparison.Ordinal) && Game.Restore(saved).Save()==saved,profile+" checkpoint");
                writer?.Write(saved);
            }
            RoundTrip();
            var token=world.DayPhaseToken();
            var receipt=world.CommitDayPhase(1,"P1",token);
            RoundTrip();
            Check(world.CommitDayPhase(1,"P1",token).ResultToken==receipt.ResultToken,profile+" repeated P1");
            world.CommitDayPhase(1,"P2",receipt.ResultToken);
            RoundTrip();
            if(profile==Game.WorldBaseline)
            {
                world.AdvanceTo(30);
                RoundTrip();
            }
        }
    }

    private static long Measure(string name,Func<object> operation,int reps=5)
    {
        for(int i=0;i<3;i++)operation();
        var samples=new double[reps];
        long start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<reps;i++)
        {
            long tick=Stopwatch.GetTimestamp();
            GC.KeepAlive(operation());
            samples[i]=Stopwatch.GetElapsedTime(tick).TotalMilliseconds;
        }
        long allocated=(GC.GetAllocatedBytesForCurrentThread()-start)/reps;
        Array.Sort(samples);
        Console.WriteLine($"{name} median={samples[reps/2]:F3} ms allocated={allocated} bytes/op");
        return allocated;
    }

    private static void Probe()
    {
        var inputs=new object[]{"small",23L,true};
        Measure("small digest",()=>Digest(inputs),1001);
        var numbers=new SortedDictionary<string,long>(StringComparer.Ordinal);
        for(int i=0;i<16384;i++)numbers.Add("key/"+i,i);
        var values=new object[]{numbers};
        long hashBytes=Measure("16K numbers digest",()=>Digest(values));
        long copyBytes=Measure("16K numbers copy",()=>Copy(numbers));
        long typedBytes=Measure("16K numbers typed clone",()=>new SortedDictionary<string,long>(numbers,StringComparer.Ordinal));
        var text=new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach(string key in numbers.Keys)text.Add(key,key);
        var labels=new object[]{text};
        long textBytes=Measure("16K strings digest",()=>Digest(labels));
        Measure("16K strings copy",()=>Copy(text));
        var history=new SortedDictionary<int,Batch>();
        var batches=new object[]{history};
        for(int month=1;month<=16;month++)
        {
            var batch=new Batch {Month=month};
            for(int i=0;i<128;i++)
            {
                var row=new Record {Text={["name"]="户/"+i},Refs={"receipt/"+month}};
                for(int j=0;j<12;j++)row.Numbers.Add("amount/"+j,j+i);
                batch.Land.Add("land/"+i,row);
            }
            batch.Facts.Add("history",new List<Fact>{new Fact{Subject="户/"+month,Numbers={["day"]=month*30}}});
            history.Add(month,batch);
            if(month!=1 && month!=16)continue;
            Measure($"digest {month} × 128 rows",()=>Digest(batches));
            Measure($"copy {month} × 128 rows",()=>Copy(history));
            var copy=(SortedDictionary<int,Batch>)Copy(history);
            string before=Digest(batches);
            Check(before==Digest(new object[]{copy}),"batch copy changed digest");
            copy[1].Facts["history"][0].Numbers.Clear();
            copy[1].Land["land/0"].Text.Clear();
            Check(before==Digest(batches) && before!=Digest(new object[]{copy}),"shared batch storage");
        }
        // .NET 8 allocation checks only. Wall-clock samples are diagnostic.
        Check(copyBytes<typedBytes+65536,"copy allocates far more than a typed clone");
        Check(hashBytes<numbers.Count*16 && textBytes<text.Count*16,"digest still allocates per entry");
    }

    public static void Main(string[] args)
    {
        CanonicalBytes();
        Checkpoints(args.Length==0?null:args.Single());
        Probe();
        Console.WriteLine("PASS canonical digest, detached copies and daily checkpoints");
    }
}
