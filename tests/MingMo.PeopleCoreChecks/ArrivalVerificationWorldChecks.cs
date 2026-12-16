using System.Reflection;
using MingMo.Core;

internal static class ArrivalVerificationWorldChecks
{
    private const string Host="region:middle_yangtze";
    private const string Request="arrival_verification_request";
    private const string Result="arrival_verification_result";
    private const string Encounter="arrival_encounter";
    private const string Performed="arrival_verification_performed";

    internal static void Run(string output)
    {
        var world=Game.OpenNew(new WorldOptions{StartYear=1640,Seed=0});
        world.AdvanceTo(210);
        var atArrival=world.State;
        var flow=atArrival.Batches[7].SettledFlows.Select(id=>atArrival.FlowPools[id]).Single(t=>
            t.Kind=="migration" && t.Origin=="central_plains" && t.Destination=="middle_yangtze" && t.People==10);
        string ticket=flow.Id,address="group:arrival/"+Uri.EscapeDataString(ticket);
        var encounter=Mail(world,ticket,Encounter).Single();
        Check(encounter.Status=="pending" && world.View(address).Count==0 && Mail(world,ticket,Request).Count==0,
            "Arrival was known to the group or eligible to petition before the scoped encounter arrived.");
        world.AdvanceTo(240);
        Check(world.View(address).Single().Id==encounter.Id && Mail(world,ticket,Request).Count==0,
            "The real encounter did not arrive to the exact group in a distinct cutoff.");
        world.AdvanceTo(270);
        var request=Mail(world,ticket,Request).Single();
        Check(request.Source==address && request.Recipient==Host && request.Status=="pending" &&
            request.Values.S("encounter")==encounter.Id && request.Values.S("original_request")==request.Id &&
            request.Values.S("intent").Length>0,
            "No actual scoped intent sent the original request.");
        world.AdvanceTo(300);
        Check(world.Recall(Host,10,Request).Any(r=>r.Id==request.Id) && Reviews(world,ticket).Count==0,
            "The receiver used a request in its delivery cutoff.");
        world.AdvanceTo(330);
        var verification=Reviews(world,ticket).Single();
        var pending=Mail(world,ticket,Result).Single();
        var verifiedState=world.State;
        var exposure=verifiedState.Batches.Values.Where(b=>b.Month>flow.SettledMonth);
        long deaths=exposure.Sum(b=>b.Regions[flow.Destination].Deaths);
        long departures=exposure.SelectMany(b=>b.PostedFlows).Select(id=>verifiedState.FlowPools[id])
            .Where(p=>p.Kind=="migration" && p.Origin==flow.Destination).Sum(p=>p.People);
        long lower=Math.Max(0,flow.People-deaths-departures);
        Check(pending.Status=="pending" && pending.Source==Host && pending.Recipient==address &&
            pending.Values.S("verification")==verification.Basis && pending.Values.S("response")=="verified" &&
            lower>0 && verification.N("people")==lower && verification.Refs.Contains(request.Id) &&
            world.Recall(Host,11,"migration_arrived").Any(r=>verification.Refs.Contains(r.Id)&&r.Values.Refs.Contains(ticket)),
            "The verification lacks the host's own actual arrival evidence and original request.");

        string common=world.Save();
        var cut=Game.Restore(common);
        Check(cut.Save()==common,"The common pending reply was not preserved in native save/load.");
        cut.WithholdStatistic(pending.Id,"one-arrival-verification-result");
        world.AdvanceTo(331);
        Check(world.View(address).Single(o=>o.Id==pending.Id).Values.N("received_day")==331 &&
            !cut.View(address).Any(o=>o.Id==pending.Id),"The local return did not use its own due day.");
        world.AdvanceTo(420);
        cut.AdvanceTo(420);
        var duplicate=Mail(cut,ticket,Request).Single(r=>r.SourceMonth==13);
        Check(Mail(world,ticket,Request).Count==1 && world.View(address).Any(r=>r.Id==pending.Id) &&
            !cut.View(address).Any(r=>r.Id==pending.Id) && duplicate.Values.S("original_request")==request.Id &&
            cut.Recall(Host,14,Request).Any(r=>r.Id==duplicate.Id),
            "Only the actual receipt should stop the next application from reaching the same host.");
        Check(Reviews(cut,ticket).Single().Basis==verification.Basis &&
            world.Conservation().Numbers.SequenceEqual(cut.Conservation().Numbers),
            "The missing reply caused another verification or changed physical custody.");

        world.AdvanceTo(480);
        cut.AdvanceTo(480);
        var restoredReply=cut.View(address).Single(r=>r.Topic==Result);
        Check(restoredReply.Id!=pending.Id && restoredReply.Values.S("verification")==verification.Basis &&
            restoredReply.Values.S("original_request")==request.Id && restoredReply.Values.S("request")==duplicate.Id &&
            Reviews(cut,ticket).Count==1 && Mail(cut,ticket,Request).Count==2,
            "The actual retry did not deliver the original result without repeated verification.");
        var wrongTicket=atArrival.Batches[7].SettledFlows.Select(id=>atArrival.FlowPools[id]).First(t=>
            t.Kind=="migration" && t.Id!=ticket && t.Destination==flow.Destination);
        var other="group:arrival/"+Uri.EscapeDataString(wrongTicket.Id);
        Check(!cut.Recall(other,16,Result).Any(r=>r.Values.S("ticket")==ticket) &&
            !cut.Recall(Host,16,Result).Any(r=>r.Values.S("ticket")==ticket),
            "Another claimant or the host inbox received the group's private result.");
        string closed=cut.Save();
        cut.AdvanceTo(480);
        Check(cut.Save()==closed,"Repeated close changed the case or its delivery.");
        if(output!=null)
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"common-D330.mms"),common);
            File.WriteAllText(Path.Combine(output,"normal-D480.mms"),world.Save());
            File.WriteAllText(Path.Combine(output,"withheld-D480.mms"),closed);
        }
        RejectForgedDomainMessage();
        Console.WriteLine($"Ordinary ticket {ticket}: M7 actual arrival 10; M8 group encounter; M9 request, M10 host receipt, M11 one actual check for {lower}, D331 group result. Withheld: one genuine repeat M13 reaches M14, original verification re-sent and received by M16.");
    }

    private static List<Observation> Mail(World world,string ticket,string topic) => world.State.SignalPools.Values
        .Where(row=>row.Topic==topic && row.Values.S("ticket")==ticket).ToList();

    private static List<Fact> Reviews(World world,string ticket) => world.State.Batches.Values
        .SelectMany(b=>b.Facts.TryGetValue(Performed,out var rows)?rows:Enumerable.Empty<Fact>())
        .Where(row=>row.S("ticket")==ticket).ToList();

    private static void RejectForgedDomainMessage()
    {
        var options=new WorldOptions{StartYear=1640,Seed=0};
        var original=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)!
            .Invoke(null,null)!;
        var forged=original.Select(rule=>rule.Id!="economy"?rule:new DomainRule(rule.Id,rule.Version,rule.Initial,i=>
        {
            var plan=rule.Plan(i);
            plan.Signals.Add(new Signal{Sender=Host,Recipient=Host,Topic=Request});
            return plan;
        }){ImplementationId="arrival-forged-domain"});
        var world=new World(Geography.Create(options),options,forged);
        string start=world.Save();
        try { world.AdvanceTo(30); }
        catch(InvalidOperationException error) when(error.Message.Contains("Only the arrival handover"))
        {
            Check(world.Save()==start,"A forged reserved publication crossed the atomic cutoff.");
            return;
        }
        throw new InvalidOperationException("The domain forged a reserved arrival notification.");
    }

    private static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }
}
