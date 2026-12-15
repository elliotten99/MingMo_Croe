using System.IO.Compression;
using MingMo.Core;

internal static class ArrivalStatusFollowupWorldChecks
{
    private const string Host="middle_yangtze";
    private const string Review="arrival_status_review_performed";
    private const string Outcome="arrival_status_review_result";
    private const string Inquiry="arrival_status_receipt_copy_request";
    private const string Handover="arrival_status_receipt_copy_handover";

    internal static void Run(string output)
    {
        var options=new WorldOptions{StartYear=1640,Seed=0};
        options.Parameters[World.DailyPhaseCheckpointOption]=new Record {Numbers={["enabled"]=1}};
        var normal=Game.OpenNew(options);
        normal.AdvanceTo(7*30);
        var landed=normal.State;
        string ticket=landed.Batches[7].SettledFlows.Single(id=>landed.FlowPools[id].Kind=="migration" &&
            landed.FlowPools[id].Origin=="central_plains" && landed.FlowPools[id].Destination==Host);
        Fact target=null;
        WorldState before=null;
        for(int month=8;month<=16 && target==null;month++)
        {
            normal.AdvanceTo(month*30);
            before=normal.State;
            if(before.Batches[month].Facts.TryGetValue(Review,out var work))
                target=work.SingleOrDefault(f=>f.S("ticket")==ticket);
        }
        Check(target!=null,"The original natural group must have actual completed work.");
        int performedDay=normal.Day;
        string address="group:arrival/"+Uri.EscapeDataString(ticket);
        var original=before.SignalPools.Values.Single(n=>n.Topic==Outcome && n.Recipient==address);
        Check(original.Status=="pending" && original.Values.S("performed")==target.Basis,
            "Need an actual receipt already issued by the original case.");
        string sourceCheckpoint=normal.Save();
        var received=Game.Restore(sourceCheckpoint);
        received.WithholdStatistic(original.Id,"p13-original-result-only");
        Check(original.Values.N("sent_day")==performedDay && original.Values.N("due_day")==performedDay+1,
            "The original signed result must leave its true work batch for an actual one-day local handover.");
        normal.AdvanceTo(performedDay+1);
        var ordinaryReceived=normal.View(address).Single(n=>n.Id==original.Id);
        Check(ordinaryReceived.Values.N("received_day")==performedDay+1 &&
            ordinaryReceived.BatchId==before.Batches[performedDay/30].Id,
            "Actual cross-month delivery must preserve the source of the original work.");
        int receiptLag=checked((int)(original.Values.N("due_day")-original.Values.N("sent_day")));
        int firstDay=checked((int)original.Values.N("through_month")*30+receiptLag+1);
        normal.AdvanceTo(firstDay);
        received.AdvanceTo(firstDay-1);
        Check(normal.View(address).Any(n=>n.Id==original.Id) && Messages(normal,address,Inquiry).Length==0 &&
            Messages(received,address,Inquiry).Length==0,"Actual original receipts must suppress the inquiry.");

        var open=received.CommitDayPhase(firstDay,"P1",received.DayPhaseToken());
        string pending=received.Save();
        received=Game.Restore(pending);
        Check(received.Save()==pending && received.Day==firstDay-1 && Messages(received,address,Inquiry).Length==0,
            "Opening or restoring P1 must not publish the inquiry.");
        var closed=received.CommitDayPhase(firstDay,"P2",open.ResultToken);
        var first=Messages(received,address,Inquiry).Single();
        string sent=received.Save();
        received=Game.Restore(sent);
        Check(received.Save()==sent && received.CommitDayPhase(firstDay,"P2",open.ResultToken).ResultToken==closed.ResultToken &&
            first.Status=="pending" && first.Values.N("sent_day")==firstDay && first.Values.N("due_day")==firstDay+1,
            "P2 and replay must send exactly one actual daily inquiry.");
        received.AdvanceTo(firstDay+1);
        var firstArrived=Messages(received,address,Inquiry).Single();
        var ownReceipt=Messages(received,address,Handover).Single();
        Check(firstArrived.Status=="received" && firstArrived.Values.N("received_day")==firstDay+1 &&
            ownReceipt.Status=="pending" && !received.View(address).Any(n=>n.Id==ownReceipt.Id),
            "The handover and actor's own copy of the handover must be distinct in time and status.");
        var noHandover=Game.Restore(received.Save());
        noHandover.WithholdStatistic(ownReceipt.Id,"p13-only-handover-proof");

        received.AdvanceTo(firstDay+2);
        noHandover.AdvanceTo(firstDay+2);
        var response=Messages(received,address,Outcome).Single(n=>n.Values.S("copy_request")!="");
        Check(response.Status=="pending" && response.Values.N("fulfilled_day")==firstDay+2 &&
            received.View(address).Any(n=>n.Id==ownReceipt.Id) &&
            !received.View(address).Any(n=>n.Id==response.Id),
            "An asynchronously issued result cannot be known before its own delivery.");
        var loss=Game.Restore(received.Save());
        loss.WithholdStatistic(response.Id,"p13-only-new-copy");
        noHandover.WithholdStatistic(response.Id,"p13-hide-copy-in-negative");

        int replyDue=firstDay+3;
        var receiving=received.CommitDayPhase(replyDue,"P1",received.DayPhaseToken());
        string receiveP1=received.Save();
        received=Game.Restore(receiveP1);
        Check(!received.View(address).Any(n=>n.Id==response.Id),
            "An open receipt P1 cannot make the copy known.");
        received.CommitDayPhase(replyDue,"P2",receiving.ResultToken);
        Check(received.View(address).Single(n=>n.Id==response.Id).Values.N("received_day")==replyDue,
            "The real confirmed copy must be available at its own closed day.");
        loss.AdvanceTo(replyDue);
        Check(Messages(loss,address,Inquiry).Length==1 && !loss.View(address).Any(n=>n.Id==response.Id),
            "An unreceived copy cannot provoke an early retry.");
        int retryDay=replyDue+1;
        loss.AdvanceTo(retryDay);
        received.AdvanceTo(retryDay);
        noHandover.AdvanceTo(retryDay+4);
        var retry=Messages(loss,address,Inquiry).Single(n=>n.Id!=first.Id);
        Check(retry.Values.N("sent_day")==retryDay && retry.Values.Refs.Contains(first.Id) &&
            retry.Values.S("change")==first.Values.S("change") &&
            Messages(received,address,Inquiry).Length==1 && Messages(noHandover,address,Inquiry).Length==1 &&
            !noHandover.View(address).Any(n=>n.Id==ownReceipt.Id),
            "Only the group with its own handover and no result may send the same-matter retry.");
        loss.AdvanceTo(retryDay+3);
        var fetched=loss.View(address).Single(n=>n.Topic==Outcome);
        Check(fetched.Values.S("fulfillment")==response.Values.S("fulfillment") &&
            fetched.Values.N("fulfilled_day")==response.Values.N("fulfilled_day") &&
            fetched.Values.S("performed")==target.Basis && fetched.Values.S("copy_request")==first.Id &&
            fetched.Values.N("received_day")==retryDay+3 && !fetched.Values.Refs.Contains(original.Id) &&
            !fetched.Values.Refs.Contains(response.Id),
            "A retry can redeliver the original scoped fulfillment, without leaking suppressed envelopes or redoing work.");

        int monthClose=(firstDay+29)/30*30;
        foreach(var world in new[]{normal,received,loss,noHandover})world.AdvanceTo(monthClose);
        Check(Messages(received,address,Inquiry).Length==1 && Messages(loss,address,Inquiry).Length==2 &&
            Messages(noHandover,address,Inquiry).Length==1, "The month close must not run an old dispatch or repeat a retry.");
        var reference=normal.State;
        foreach(var world in new[]{received,loss,noHandover})
        {
            var result=world.State;
            Check(result.Batches.Values.SelectMany(b=>b.Facts.GetValueOrDefault(Review) ?? new List<Fact>())
                    .Count(f=>f.S("ticket")==ticket)==1 &&
                result.Batches.Values.Zip(reference.Batches.Values).All(pair=>
                    pair.First.OfficeHoursUsed.SequenceEqual(pair.Second.OfficeHoursUsed) &&
                    pair.First.EconomyOfficeHoursUsed.SequenceEqual(pair.Second.EconomyOfficeHoursUsed)) &&
                world.Conservation().Numbers.SequenceEqual(normal.Conservation().Numbers),
                "Collecting a copy cannot repeat the original review or alter the physical and office ledgers.");
        }
        if(output!=null)
        {
            Directory.CreateDirectory(output);
            Write(output,"common-before-original",sourceCheckpoint);
            Write(output,"inquiry-P1",pending);
            Write(output,"inquiry-P2",sent);
            Write(output,"copy-arrival-P1",receiveP1);
            Write(output,"received-end",received.Save());
            Write(output,"retry-end",loss.Save());
        }
        Console.WriteLine($"Ordinary from D{performedDay}: inquiry send D{firstDay}, arrive D{firstDay+1}; copy fulfilled and sent D{firstDay+2}, received D{replyDue}; single withheld copy yields retry D{retryDay}, received D{retryDay+3}. Missing sender handover blocks retry. Monthly close did not replay daily work.");
    }

    private static Observation[] Messages(World world,string address,string topic) => world.State.SignalPools.Values
        .Where(n=>n.Topic==topic && (n.Source==address || n.Recipient==address)).ToArray();

    private static void Write(string output,string name,string bytes)
    {
        using var compressed=new GZipStream(File.Create(Path.Combine(output,name+".mms.gz")),CompressionLevel.Fastest);
        using var writer=new StreamWriter(compressed);
        writer.Write(bytes);
    }
    private static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }
}
