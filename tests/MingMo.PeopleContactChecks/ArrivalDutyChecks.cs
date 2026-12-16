using System;
using MingMo.Core;
using MingMo.Core.People.Nature;
using static MingMo.Core.People.LocalContact.ArrivalDutyWindow;

internal static class ArrivalDutyChecks
{
    private static void OrdinaryCut()
    {
        var world=Game.OpenNew(new WorldOptions{StartYear=1640, Seed=0, HistoryEnabled=false});
        world.AdvanceTo(31);
        var state=world.State;
        if(state.Day!=31 || !state.Batches.TryGetValue(1,out var first) || first.CutoffExclusive!=30 ||
            first.Regions.Count==0 || state.Batches.ContainsKey(2))
            throw new InvalidOperationException("Re-audit the actual office staffing source at the first mid-period boundary.");
        Console.WriteLine($"Ordinary 1640 seed 0 D31: {first.Regions.Count} prior D30 regions; no M2 batch.");
    }

    public static void Run()
    {
        OrdinaryCut();
        const string rid="district", ticket="origin/arrival", actor="group:arrival/origin%2Farrival";
        var petition=new OfficeReviewBookingRequest(ticket,rid,"change","proof","request",14,15);
        var authority=new Jurisdiction{Region=rid,Controller="original",ControllerSince=6};
        var offer=new Observation{Id="offer",Topic="arrival_status_review_offer",Source="region:"+rid,Recipient=actor,
            Status="received",SourceMonth=12,ReceivedMonth=13};
        var mail=new Observation{Id="request",Topic="arrival_status_review_request",Source=actor,Recipient="region:"+rid,
            Status="received",SourceMonth=14,ReceivedMonth=14};
        foreach(var data in new[]{offer.Values,mail.Values})
        {
            data.Text["ticket"]=ticket; data.Text["change"]="change"; data.Text["controller"]="original";
            data.Text["region"]=rid; data.Numbers["through_month"]=15; data.Refs.Add("proof");
        }
        mail.Values.Text["offer"]="offer"; mail.Values.Text["received_commit"]="closed/392";
        mail.Values.Numbers["sent_day"]=391; mail.Values.Numbers["due_day"]=392; mail.Values.Numbers["received_day"]=392;
        // Synthetic current-period staffing only. Today's production World has
        // no such mid-month close. An earlier real close cannot take its place.
        var cut=new Batch{Id="controlled",Month=13,CutoffExclusive=390};
        cut.Regions[rid]=new RegionSettlement{QualifiedWorkers=6,QualifiedServiceWorkers=4};
        cut.OfficeHoursUsed[rid]=1; cut.EconomyOfficeHoursUsed[rid]=1;
        int count=0;
        void Expect(Outcome expected,string reason,int day=393,bool held=false,long protectedHours=1,
            bool present=true,bool disposed=false,long capacity=4,int month=14)
        {
            var result=Evaluate(day,month,petition,mail,authority,offer,cut,capacity,protectedHours,held,disposed,present);
            if(result.Action!=expected || result.Hours!=(expected==Outcome.Perform?1:0) || result.Reason!=reason)
                throw new InvalidOperationException($"Unexpected D{day} duty: {result}");
            count++;
        }
        Expect(Outcome.Wait,"no_current_staffing_cut");
        cut.Month=14; cut.CutoffExclusive=393;
        Expect(Outcome.Wait,"request_not_actionable",day:392);
        Expect(Outcome.Reserve,"");
        cut.Regions[rid].QualifiedServiceWorkers=0;
        Expect(Outcome.Wait,"no_uncommitted_shift");
        cut.Regions[rid].QualifiedServiceWorkers=4;
        Expect(Outcome.Wait,"no_uncommitted_shift",protectedHours:2);
        Expect(Outcome.Release,"no_current_staffing_cut",day:394,held:true);
        cut.CutoffExclusive=394;
        Expect(Outcome.Perform,"",day:394,held:true);
        Expect(Outcome.Reused,"already_disposed",day:394,held:true,disposed:true);
        Expect(Outcome.Release,"presence_or_change_unproven",day:394,held:true,present:false);
        Expect(Outcome.Release,"no_uncommitted_shift",day:394,held:true,capacity:3);
        cut.EconomyOfficeHoursUsed[rid]++;
        Expect(Outcome.Release,"no_uncommitted_shift",day:394,held:true);
        cut.EconomyOfficeHoursUsed[rid]--;
        cut.OfficeHoursUsed[rid]++;
        Expect(Outcome.Release,"no_uncommitted_shift",day:394,held:true);
        cut.OfficeHoursUsed[rid]--;
        authority.ControllerSince=13;
        Expect(Outcome.Release,"authority_changed",day:394,held:true);
        authority.ControllerSince=6;
        mail.Values.Text["offer"]="other";
        Expect(Outcome.Release,"authority_changed",day:394,held:true);
        mail.Values.Text["offer"]="offer";
        mail.Values.Text["received_commit"]="";
        Expect(Outcome.Release,"request_not_actionable",day:394,held:true);
        mail.Values.Text["received_commit"]="closed/392";
        Expect(Outcome.Release,"request_not_actionable",day:451,month:16,held:true);
        Console.WriteLine($"PASS {count} controlled duty checks; D393 reserve 0 charged, D394 perform 1; no World posting.");
    }
}
