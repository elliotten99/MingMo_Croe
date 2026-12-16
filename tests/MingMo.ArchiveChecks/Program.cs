using System.Diagnostics;
using System.Reflection;
using MingMo.Core;

internal static class ArchiveChecks
{
    const BindingFlags Hidden=BindingFlags.NonPublic|BindingFlags.Instance;
    static readonly FieldInfo StateField=typeof(World).GetField("state",Hidden);
    static readonly FieldInfo PlanField=typeof(World).GetField("reservedDay",Hidden);
    static readonly Action<World,int> Prepare=typeof(World).GetMethod("PrepareMonthlyPost",Hidden)
        .CreateDelegate<Action<World,int>>();
    static readonly Action<World,MonthInput,string> ReadContacts=typeof(World).GetMethod("ReadCommittedContacts",Hidden)
        .CreateDelegate<Action<World,MonthInput,string>>();
    static readonly Action<MonthInput,string> Filter=typeof(World).GetMethod("ProjectPostTerms",BindingFlags.NonPublic|BindingFlags.Static)
        .CreateDelegate<Action<MonthInput,string>>();
    static readonly Func<object[],string> Digest=typeof(WorldSave).GetMethod("Digest",BindingFlags.NonPublic|BindingFlags.Static)
        .CreateDelegate<Func<object[],string>>();
    static WorldState Closed(World w)=>(WorldState)StateField.GetValue(w);
    static World New(string profile=Game.WorldBaseline)=>Game.OpenNew(new WorldOptions{StartYear=1627},profile);

    static void Check(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException(reason);
    }

    // A complete state digest detects changes outside postal records as well as
    // changes to the delivery log, its order and the private knowledge cut.
    static void Capture(string path)
    {
        using var file=new StreamWriter(new FileStream(path,FileMode.CreateNew));
        foreach(var profile in new[]{Game.LegacyBaseline,Game.CurrentBaseline,Game.QualificationBaseline,
            Game.EmploymentBaseline,Game.WorldBaseline})
        {
            var w=New(profile);
            int through=profile==Game.WorldBaseline?120:60;
            for(int day=0;day<=through;day++)
            {
                w.AdvanceTo(day);
                if(profile==Game.WorldBaseline && day==30)
                    w.WithholdStatistic(Closed(w).SignalPools.Values.First(x=>x.Topic=="fiber_offer" && x.Status=="pending").Id,"fiber");
                var s=Closed(w);
                file.WriteLine($"{profile} {day} {s.SignalPools.Count} {s.Known.Count} {w.StateHash()}");
            }
            Console.WriteLine($"captured {profile} D0..{through}");
        }
    }

    // Increase only the historic pool in a detached fixture. Repeated keys,
    // many old versions and an ordinal tie exercise the prior-month projection.
    // Real journeys from D60 and the current arrivals still run through P1/P2.
    static World Padded(int size)
    {
        var w=New();
        w.AdvanceTo(60);
        var cut=w.State;
        for(int i=0;cut.SignalPools.Count<size;i++)
        {
            string key=(i%256).ToString("D3");
            string id="stat/archive/"+i.ToString("D6");
            var o=new Observation{Id=id,SourceMonth=1,ReceivedMonth=2,Status="received",Source="region:songjiang",
                Recipient="region:suzhou",Topic="archive_probe",BatchId=cut.Batches[1].Id,
                Values=new Record{Numbers={["post_sent_day"]=30,["post_received_day"]=32},
                    Text={["observation_key"]=key}}};
            cut.SignalPools.Add(id,o);
            cut.Batches[2].ReachedStatistics.Add(id);
            if(i<256)cut.Known.Add("region%3Asuzhou/archive_probe/region%3Asongjiang/"+key,o);
        }
        StateField.SetValue(w,cut);
        return w;
    }

    static double Median(List<double> samples)=>samples.OrderBy(x=>x).ElementAt(samples.Count/2);

    static void Stress(int size)
    {
        var w=Padded(size);
        var start=Closed(w);
        string opening=Digest(new object[]{start.SignalPools,start.Known});
        int detached=0,detachedKnown=0;
        long bytes=0;
        var elapsed=new List<double>();
        using var process=Process.GetCurrentProcess();
        var cpu=process.TotalProcessorTime;
        for(int day=61;day<90;day++)
        {
            var previous=Closed(w);
            long begin=GC.GetAllocatedBytesForCurrentThread();
            long tick=Stopwatch.GetTimestamp();
            w.AdvanceTo(day);
            double ms=Stopwatch.GetElapsedTime(tick).TotalMilliseconds;
            bytes+=GC.GetAllocatedBytesForCurrentThread()-begin;
            elapsed.Add(ms);
            var current=Closed(w);
            if(!ReferenceEquals(previous.SignalPools,current.SignalPools))detached++;
            if(!ReferenceEquals(previous.Known,current.Known))detachedKnown++;
        }
        var ordinaryCpu=(process.TotalProcessorTime-cpu).TotalMilliseconds;
        Check(Digest(new object[]{start.SignalPools,start.Known})==opening,"ordinary days modified the sealed opening");
        Console.WriteLine($"D61..89 pools={start.SignalPools.Count} known={start.Known.Count} detached={detached}/{detachedKnown} "+
            $"total={elapsed.Sum():F2}ms cpu={ordinaryCpu:F0}ms median={Median(elapsed):F2}ms bytes={bytes} archive={opening}");

        var end=Closed(w);
        var inbox=end.Known;
        elapsed.Clear();
        bytes=0;
        for(int i=0;i<7;i++)
        {
            // Run the same prior cut repeatedly in isolated working states.
            var draft=new WorldState{Day=end.Day,Month=end.Month,SignalPools=end.SignalPools,Known=inbox,
                Batches=end.Batches,Domains=end.Domains};
            StateField.SetValue(w,draft);
            long begin=GC.GetAllocatedBytesForCurrentThread();
            long tick=Stopwatch.GetTimestamp();
            Prepare(w,3);
            double ms=Stopwatch.GetElapsedTime(tick).TotalMilliseconds;
            if(i>0)
            {
                bytes+=GC.GetAllocatedBytesForCurrentThread()-begin;
                elapsed.Add(ms);
            }
            Check(!ReferenceEquals(draft.Known,inbox) && draft.Known.Values.All(o=>o.ReceivedMonth!=3 || o.Values.N("post_sent_day")==0),
                "monthly projection was inactive");
        }
        Console.WriteLine($"D90 PrepareMonthlyPost median={Median(elapsed):F3}ms bytes/op={bytes/elapsed.Count} "+
            $"prior={Digest(new object[]{Closed(w).Known})}");
        StateField.SetValue(w,end);
        cpu=process.TotalProcessorTime;
        long allocated=GC.GetAllocatedBytesForCurrentThread();
        long clock=Stopwatch.GetTimestamp();
        w.AdvanceTo(90);
        double rolloverTime=Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        long rolloverBytes=GC.GetAllocatedBytesForCurrentThread()-allocated;
        var rolloverCpu=(process.TotalProcessorTime-cpu).TotalMilliseconds;
        Console.WriteLine($"D90 full rollover={rolloverTime:F2}ms cpu={rolloverCpu:F0}ms "+
            $"bytes={rolloverBytes} state={w.StateHash()}");
        Check(Digest(new object[]{start.SignalPools,start.Known})==opening,"rollover modified the sealed opening");
        if(size>1000)
            Check(w.Recall("region:suzhou",2,"archive_probe").Count==start.SignalPools.Values.Count(x=>x.Topic=="archive_probe"),"historical mail lost");
    }

    static bool WorkerInbox(Observation o)=>o.Recipient.StartsWith("group:wage:",StringComparison.Ordinal);

    static void Contacts(World w,bool checkEarly=false)
    {
        var cut=Closed(w);
        int known=cut.Known.Count;
        string history=Digest(new object[]{cut.SignalPools,cut.Known});
        var domains=new[]{"public","economy","polities"};
        var inputs=new MonthInput[domains.Length];
        var elapsed=new List<double>();
        long bytes=0;
        for(int pass=0;pass<(checkEarly?1:7);pass++)
        {
            long begin=GC.GetAllocatedBytesForCurrentThread();
            long tick=Stopwatch.GetTimestamp();
            for(int i=0;i<domains.Length;i++)
            {
                var input=new MonthInput {Day=(cut.Month+1)*30,Month=cut.Month+1};
                inputs[i]=input;
                ReadContacts(w,input,domains[i]);
                if(checkEarly)Check(!input.Known.Values.Any(WorkerInbox),"copied a private wage envelope into a public projection");
                Filter(input,domains[i]);
            }
            double ms=Stopwatch.GetElapsedTime(tick).TotalMilliseconds;
            if(pass>0)
            {
                bytes+=GC.GetAllocatedBytesForCurrentThread()-begin;
                elapsed.Add(ms);
            }
        }
        foreach(var input in inputs)
        {
            Check(input.Known.Count>0 && !input.Known.Values.Any(WorkerInbox),"worker confidentiality or empty contact cut");
            var knownCopy=input.Known.Values.First();
            Check(!ReferenceEquals(knownCopy,cut.SignalPools[knownCopy.Id]) &&
                !ReferenceEquals(knownCopy.Values,cut.SignalPools[knownCopy.Id].Values),"live contact alias");
        }
        int workers=cut.Known.Values.Count(WorkerInbox);
        Check(workers>0 && history==Digest(new object[]{cut.SignalPools,cut.Known}),"contact projection altered group mail");
        if(!checkEarly)Console.WriteLine($"contacts known={known} wage_inbox={workers} median={Median(elapsed):F3}ms "+
            $"bytes/op={bytes/elapsed.Count} history={history} cut={Digest(inputs.Select(i=>(object)i.Known).ToArray())}");
    }

    static void ContactStress()
    {
        var w=New();
        w.AdvanceTo(180);
        Contacts(w);
        // A synthetic capacity test, not a history of earnings. Give one actual
        // wage inbox a long series of differently keyed archived envelopes.
        var cut=w.State;
        var copy=typeof(WorldSave).GetMethod("Copy",BindingFlags.NonPublic|BindingFlags.Static)
            .MakeGenericMethod(typeof(Observation)).CreateDelegate<Func<Observation,Observation>>();
        var sample=cut.Known.Values.FirstOrDefault(o=>o.Topic=="wage_group_pay_received" && WorkerInbox(o)) ??
            cut.Known.Values.First(WorkerInbox);
        for(int i=0;i<2048;i++)
        {
            var note=copy(sample);
            note.Id="probe/wages/"+i;
            note.Values.Text["observation_key"]=note.Id;
            cut.SignalPools.Add(note.Id,note);
            cut.Known.Add(note.Id,note);
        }
        StateField.SetValue(w,cut);
        Contacts(w);
    }

    static void Projection()
    {
        // A detached, already delivered archive. Two equally recent versions
        // tie on source month. Earlier receipt must not override ordinal id.
        var w=New();
        var cut=new WorldState { Day=89,Month=2,Domains={[World.DayFrame]=new DomainState()} };
        const string slot="region%3Asuzhou/investment_settled/region%3Asongjiang/a%2Fb";
        Observation Add(string id,int source,int reached,string status="received")
        {
            var o=new Observation{Id="stat/"+id,SourceMonth=source,ReceivedMonth=reached,Status=status,
                Source="region:songjiang",Recipient="region:suzhou",Topic="investment_settled",
                Values=new Record{Numbers={["post_sent_day"]=source*30,["post_received_day"]=reached*30},
                    Text={["purpose"]="a/b",["observation_key"]=id}}};
            cut.SignalPools.Add(o.Id,o);
            return o;
        }
        Add("Z",1,1);
        var winner=Add("A",1,2);
        Add("hidden",2,2,"withheld");
        var next=Add("next",2,3);
        cut.Known.Add(slot,next);
        var before=cut.Known;
        StateField.SetValue(w,cut);
        Prepare(w,3);
        Check(cut.Known[slot].Id==winner.Id && before[slot].Id==next.Id && cut.SignalPools.Count==4,
            "wrong prior source tie, escaped purpose, or month cutoff");
    }

    static void Isolation()
    {
        var w=New();
        var empty=Closed(w);
        w.AdvanceTo(1);
        Check(ReferenceEquals(empty.SignalPools,Closed(w).SignalPools) && ReferenceEquals(empty.Known,Closed(w).Known),
            "detached archives on a day with no writes");
        w.AdvanceTo(30);
        var first=Closed(w);
        string closed=Digest(new object[]{first.SignalPools,first.Known});
        w.AdvanceTo(31);
        Check(!ReferenceEquals(first.SignalPools,Closed(w).SignalPools) && !ReferenceEquals(first.Known,Closed(w).Known) &&
            Digest(new object[]{first.SignalPools,first.Known})==closed,"first delivery changed a sealed map");
        w.AdvanceTo(50);
        var before=Closed(w).SignalPools;
        string id=before.Values.First(o=>o.Status=="pending" && o.Values.N("post_sent_day")>0).Id;
        w.WithholdStatistic(id,"hold");
        Check(!ReferenceEquals(before,Closed(w).SignalPools) && before[id].Status=="pending" &&
            Closed(w).SignalPools[id].Status=="withheld","external intervention changed an earlier pool");
        w.WithholdStatistic(id,"hold");
        w.AdvanceTo(90);
        Check(Closed(w).SignalPools[id].Status=="withheld" &&
            Closed(w).Batches.Values.All(b=>!b.ReachedStatistics.Contains(id)),"withheld letter was delivered");
        Contacts(w,true);
        var past=w.Recall("region:suzhou",2,"regional_offer");
        Check(past.Count>0,"no receipted offer");
        var item=past.First();
        item.Values.Text.Clear();
        item.Status="forged";
        Check(Closed(w).SignalPools[item.Id].Status=="received" &&
            w.Recall("region:suzhou",2,item.Topic).First().Values.Text.Count>0,"mutable archive escaped a query");
    }

    static void Retry()
    {
        var w=New();
        var copy=typeof(WorldSave).GetMethod("Copy",BindingFlags.NonPublic|BindingFlags.Static)
            .MakeGenericMethod(typeof(DomainState)).CreateDelegate<Func<DomainState,DomainState>>();
        foreach(int day in new[]{32,60,90})
        {
            w.AdvanceTo(day-1);
            var opening=Closed(w);
            string history=Digest(new object[]{opening.SignalPools,opening.Known});
            string token=w.DayPhaseToken();
            var first=w.CommitDayPhase(day,"P1",token);
            Check(w.CommitDayPhase(day,"P1",token).ResultToken==first.ResultToken,"repeated P1");
            w.AdvanceToSecond((long)(day-1)*World.SecondsPerDay+43217);
            string checkpoint=w.Save();
            var restored=Game.Restore(checkpoint);
            Check(restored.Save()==checkpoint,"interrupted save changed");
            var original=(DomainState)PlanField.GetValue(w);
            var fault=copy(original);
            // Invalidate only a detached proposal. The debit check fails after
            // delivery and the monthly summary, exercising rollback at the end.
            fault.Rows["local/songjiang"].Numbers["need"]++;
            PlanField.SetValue(w,fault);
            bool failed=false;
            try { w.CommitDayPhase(day,"P2",first.ResultToken); }
            catch(InvalidOperationException e) when(e.Message=="Actual household debit differs from P1") { failed=true; }
            finally { PlanField.SetValue(w,original); }
            Check(failed && w.Save()==checkpoint && history==Digest(new object[]{opening.SignalPools,opening.Known}),
                "failed P2 mutated the opening or the paused cut");
            var receipt=w.CommitDayPhase(day,"P2",first.ResultToken);
            Check(w.CommitDayPhase(day,"P2",first.ResultToken).ResultToken==receipt.ResultToken,"repeated P2");
            restored.AdvanceTo(day);
            Check(restored.StateHash()==w.StateHash() && history==Digest(new object[]{opening.SignalPools,opening.Known}),
                "retry and cold restore disagree");
        }
        var reference=New();
        reference.AdvanceTo(120);
        w.AdvanceTo(120);
        Check(reference.StateHash()==w.StateHash(),"warm and interrupted receipt chains diverged");
    }

    static void Main(string[] args)
    {
        if(args.Length==2 && args[0]=="capture")Capture(args[1]);
        else if(args.Length==1 && args[0]=="contacts")ContactStress();
        else if(args.Length==1 && args[0]=="stress")
        {
            Stress(0);
            Stress(67398);
        }
        else if(args.Length==0)
        {
            Projection();
            Isolation();
            Retry();
            Console.WriteLine("Archive checks passed (write isolation, historical recall, interrupted retry, cold restore).");
        }
        else throw new ArgumentException("Use capture <new-file>, stress or contacts");
    }
}
