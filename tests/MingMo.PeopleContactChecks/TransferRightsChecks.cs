using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Nature;

internal static class TransferRightsChecks
{
    static int passed;
    static void Check(bool yes,string reason)
    {
        if(!yes)throw new InvalidOperationException(reason);
        passed++;
    }

    internal static void Run()
    {
        var world=Game.OpenNew(new WorldOptions{StartYear=1644,Seed=0,HistoryEnabled=false});
        FlowPool trip=null;
        for(int month=1;month<=12 && trip==null;month++)
        {
            world.AdvanceTo(month*30);
            trip=world.State.FlowPools.Values.FirstOrDefault(p=>p.Kind=="migration" && p.Status=="in_transit");
        }
        Check(trip!=null,"ordinary migration missing");
        var transit=TransferContact.Read(world.State,trip.Id);
        Check(transit?.Transit?.People==trip.People && transit.Outstanding && transit.Arrival==null,"on road");
        world.AdvanceTo(trip.DueMonth*30);
        var closed=world.State;
        var arrival=TransferContact.Read(closed,trip.Id);
        Check(arrival?.Arrival?.People==trip.People && arrival.Transit==null && arrival.Settled &&
            arrival.Origin==transit.Origin && arrival.Destination==transit.Destination &&
            arrival.Flow==transit.Flow && !arrival.ReceivedByAccount(trip.Destination),"exclusive custody");
        Check(transit.Transit.Slices.Select(s=>(s.Key,s.People)).SequenceEqual(
            arrival.Arrival.Slices.Select(s=>(s.Key,s.People))),"qualification changed at regional boundary");
        var source=transit.Transit;
        var original=source.Slices.First(row=>row.People>1);
        var split=PeopleNatureGroups.Refine(source,source.Revision,original.Key,"controlled/difference","temporary","queued",1);
        var changed=split.Projection.Slices.Single(row=>row.Labels.ContainsKey("temporary"));
        var rest=PeopleNatureGroups.Refine(split.Projection,split.Projection.Revision,original.Key,
            "controlled/expired-rest","temporary","expired",original.People-1);
        var joined=PeopleNatureGroups.Refine(rest.Projection,rest.Projection.Revision,changed.Key,
            "controlled/expired","temporary","expired",1);
        Check(joined.Reason=="coalesced_equal_labels" && joined.Projection.People==trip.People &&
            joined.Projection.CensusOrFlow==arrival.Flow && joined.Projection.Slices.Sum(x=>x.People)==trip.People,
            "temporary label expiry must not mint a second migration");
        Console.WriteLine($"Ordinary 1644/0 {trip.Origin}->{trip.Destination} {trip.People} M{trip.StartMonth}->M{trip.DueMonth}, composition preserved.");
        // Controlled account links only. Neither a migration nor relabelling creates these.
        var s=new WorldState{Day=90,Month=3};
        s.Accounts.Add("payer",new Account{Id="payer"});
        s.Accounts.Add("payee",new Account{Id="payee"});
        var f=new FlowPool{Id="ticket",Kind="repayment",BatchId="sent",Basis="debt",Origin="payer",
            Destination="payee",StartMonth=2,DueMonth=3,Silver=2};
        s.FlowPools.Add(f.Id,f);
        s.Batches.Add(2,new Batch{Id="sent",Month=2,CutoffExclusive=60,PostedFlows={"ticket"}});
        s.Batches.Add(3,new Batch{Id="received",Month=3,CutoffExclusive=90});
        var c=new CreditAccount{Id="debt",Borrower="payer",Lender="payee",Principal=3,InRepayment=2,OpenedMonth=1,DueMonth=2};
        s.Credits.Add(c.Id,c);
        var scope=new ContactScope{Region="R",Place="P",Day=90,Level=ContactLevel.L2,Subject="person",Observer="visitor",
            MergeDelayDays=2,IndividualSubject=true,MergeDependenciesChecked=true,RegionActive=true};
        var here=ContactEvidence.AtPlace("here","person","R","P",1,Presence.Present);
        var away=ContactEvidence.AtPlace("away","visitor","R","P",5,Presence.Away);
        var pending=ContactEvidence.OpenDependency("prior-duty","person",6,8);
        bool Audit(params ContactEvidence[] more)=>TransferContact.CanRequestMergeAudit(s,scope,
            new[]{here,away}.Concat(more),new[]{f.Id});
        Check(LocalContactRules.Evaluate(scope,new[]{here,away}).MayRequestMergeAudit && !Audit(),"cooldown overrides transit");
        Check(!TransferContact.Read(s,f.Id).ReceivedByAccount("payee"),"in transit recognition");
        f.Status="settled"; f.SettledMonth=3; c.InRepayment=0; c.Repaid=2;
        Check(TransferContact.Read(s,f.Id)==null && !Audit(),"unattested settlement");
        s.Batches[3].SettledFlows.Add(f.Id);
        var cash=TransferContact.Read(s,f.Id);
        Check(cash.ReceivedByAccount("payee") && !cash.ReceivedByAccount("person") && !Audit(),"unpaid residual or wrong beneficiary");
        c.Repaid=3;
        Check(!TransferContact.CanRequestMergeAudit(s,scope,new[]{here,away},null),"unknown prior links");
        Check(!cash.ReceivedByAccount(joined.Projection.CensusOrFlow) &&
            !cash.ReceivedByAccount(joined.Projection.Slices[0].Key),"coalescence cannot supply account authority");
        Check(Audit() && !Audit(pending),"another duty survives the end of this debt");
        Check(Audit(pending,ContactEvidence.ResolvedDependency("fulfilled","person","prior-duty",89)),"matching closure");
        c.Lender="person";
        Check(!Audit(),"new lender cannot rewrite old payment");
        f.Kind="rent"; f.Basis="rent";
        s.RentClaims.Add("rent",new RentAccount{Id="rent",Payer="payer",Payee="payee",Assessed=4,Paid=2});
        Check(!Audit() && TransferContact.Read(s,f.Id).ReceivedByAccount("payee"),"rent residual");
        f.Kind="court_collection";f.Basis="debt"; c.Lender="payee";
        Check(!Audit(),"missing court authority");
        f.Authorization="award";
        s.AwardDebits[f.Authorization]=2;
        var award=new Observation{Id=f.Authorization,Topic="justice_award",Status="received",
            Source="region:payer",Recipient="region:payer",ReceivedMonth=1};
        award.Values.Text["claim"]="debt";
        award.Values.Numbers["limit"]=2;
        s.SignalPools.Add(f.Authorization,award);
        Check(Audit() && TransferContact.Read(s,f.Id).Authorization==award.Id,"original exercised authority retained");
        award.Values.Text["claim"]="another";
        Check(!Audit(),"a different award cannot substitute");
        Console.WriteLine($"PASS {passed} checks; no new beneficiary, obligation or ledger.");
    }
}
