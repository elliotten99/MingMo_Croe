using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class ParticipantChecks
{
    static int count;
    static void Verify(bool value,string name)
    {
        if(!value)throw new InvalidOperationException(name);
        count++;
    }

    public static void Run()
    {
        var world=Game.Open(new WorldOptions{StartYear=1644,Seed=0,HistoryEnabled=false});
        world.AdvanceTo(210);
        var departure=world.State;
        Console.WriteLine("M7 migration quantities "+string.Join("; ",departure.FlowPools.Values.Where(f=>f.Kind=="migration").Select(f=>f.Origin+">"+f.Destination+"="+f.People)));
        var flow=departure.FlowPools.Values.Single(f=>f.Kind=="migration" && f.Origin=="southwest" &&
            f.Destination=="sichuan" && f.StartMonth==7);
        Verify(NativeParticipantEvidence.SingleArrival(departure,flow.Id)==null,"departure does not materialize an arrival");
        world.AdvanceTo(240);
        var target=world.State;
        Verify(flow.People==7 && NativeParticipantEvidence.SingleArrival(target,flow.Id)==null,
            "seven actually arrived; no legitimate source for a specific individual");
        var note=target.SignalPools.Values.Single(n=>n.Topic=="migration_arrived" &&
            n.Recipient=="region:sichuan" && n.Values.Refs.Contains(flow.Id));
        string archive=world.Save();
        var cut=Game.Restore(archive);
        Verify(archive==cut.Save(),"one identical pre-intervention checkpoint");
        cut.WithholdStatistic(note.Id,"pm-loc-cut-arrival-report");
        Verify(NativeParticipantEvidence.Read(target,flow.Id,note.Recipient,note.Id)==null,"pending destination report");
        Verify(cut.State.FlowPools[flow.Id].People==7 && cut.State.FlowPools[flow.Id].Status=="settled",
            "withholding a message cannot undo the completed group journey");
        world.AdvanceTo(270);cut.AdvanceTo(270);
        var s=world.State;var t=cut.State;
        Verify(NativeParticipantEvidence.SingleArrival(s,flow.Id)==null,"stale settlement cutoff");
        var link=NativeParticipantEvidence.Read(s,flow.Id,note.Recipient,note.Id);
        Verify(link!=null && link.Action==ParticipantAction.Arrival && link.ReportedPeople==flow.People &&
            link.Flow==flow.Id && link.ReceivedMonth==9,"original destination receives a bounded group action");
        Verify(NativeParticipantEvidence.Read(t,flow.Id,note.Recipient,note.Id)==null,"withheld original report");
        Verify(NativeParticipantEvidence.Read(s,flow.Id,"region:southwest",note.Id)==null &&
            NativeParticipantEvidence.Read(s,flow.Id,"person:traveller",note.Id)==null,"no delivery to origin or the traveller");
        Verify(s.Accounts["sichuan"].MigrationIn==t.Accounts["sichuan"].MigrationIn &&
            s.Accounts["southwest"].MigrationOut==t.Accounts["southwest"].MigrationOut,"unchanged actual migration");

        world.AdvanceTo(540);cut.AdvanceTo(540);
        var normal=world.State;var held=cut.State;
        var quotes=normal.SignalPools.Values.Where(n=>n.Topic=="regional_offer" && n.Source=="region:sichuan" &&
            n.Recipient=="region:southwest" && n.Values.S("arrival_source")==note.Id && n.Values.Refs.Contains(note.Id)).ToArray();
        var heldQuotes=held.SignalPools.Values.Where(n=>n.Topic=="regional_offer" && n.Values.Refs.Contains(note.Id)).ToArray();
        Verify(quotes.Length>0 && heldQuotes.Length==0,"actual subsequent host offers respond to its delivered arrival");

        var trades=normal.FlowPools.Values.Where(f=>f.Kind=="trade" && f.Origin=="sichuan" &&
            f.Destination=="southwest" && f.Purpose=="community_exchange" && f.Status=="settled").ToList();
        var controls=held.FlowPools.Values.Where(f=>f.Kind=="trade" && f.Origin=="sichuan" &&
            f.Destination=="southwest" && f.Purpose=="community_exchange" && f.Status=="settled").ToList();
        var replies=normal.SignalPools.Values.Where(n=>n.Topic=="migration_host_response" && n.Status=="received" &&
            NativeParticipantEvidence.ReadReception(normal,n.Recipient,n.Id)!=null).ToArray();
        Verify(replies.Length>0,"authentic earlier host permission returned to original group district");
        Verify(NativeParticipantEvidence.ReadReception(normal,"person:traveller",replies[0].Id)==null &&
            NativeParticipantEvidence.ReadReception(normal,note.Recipient,note.Id)==null,"arrival cannot certify consent or a host reply");
        var found=CheckBusiness(normal);
        Verify(found.Contains(ParticipantAction.GoodsDelivery) && found.Contains(ParticipantAction.Payment) &&
            found.Contains(ParticipantAction.RentPayment),"real trade and rent with their distinct holders");
        Verify(Game.Restore(cut.Save()).StateHash()==cut.StateHash(),"single withheld report replays");
        Console.WriteLine("native choice "+flow.Id+"; withheld="+note.Id+"; qualifying offers="+quotes.Length+"/"+heldQuotes.Length+
            "; community trades="+trades.Count+"/"+controls.Count+"; quantities="+trades.Sum(f=>f.Grain)+"/"+controls.Sum(f=>f.Grain)+
            "; host replies="+replies.Length+"; observed business="+string.Join(",",found.OrderBy(x=>x)));
        SingleSource(normal);
        Judicial();
        world.AdvanceTo(1080);
        var later=world.State;
        var cases=later.SignalPools.Values.Where(n=>n.Topic=="court_collection_settled" && n.Status=="received").ToList();
        int judicialRead=0;
        foreach(var n in cases)
        foreach(var id in n.Values.Refs)
        {
            var j=NativeParticipantEvidence.Read(later,id,n.Recipient,n.Id);
            if(j?.Action!=ParticipantAction.CourtCollection)continue;
            if(judicialRead==0)Console.WriteLine("native court "+j.Receipt+" flow="+j.Flow+" obligation="+j.Obligation+
                " paid="+j.ReportedSilver+" reported outstanding="+j.ReportedOutstanding);
            judicialRead++;
        }
        Verify(cases.Count==0 || judicialRead>=cases.Count,"ordinary judicial settlements remain distinct from ordinary loans");
        Console.WriteLine("M36 native received court summaries="+cases.Count+", linked flows per addressee="+judicialRead);
        Console.WriteLine("PASS "+count+" native participant source and choice checks");
    }

    static void SingleSource(WorldState old)
    {
        var opts=new WorldOptions{StartYear=1644,Seed=0,HistoryEnabled=false};
        var f=old.FlowPools.Values.Single(p=>p.Kind=="migration" && p.StartMonth==8 && p.SettledMonth==9 &&
            p.Origin=="southwest" && p.Destination=="sichuan" && p.People==1);
        var native=Game.Open(opts);native.AdvanceTo(240);
        Verify(NativeParticipantEvidence.SingleArrival(native.State,f.Id)==null,"single person still on the road");
        native.AdvanceTo(270);
        var s=native.State;
        var anchor=NativeParticipantEvidence.SingleArrival(s,f.Id);
        Verify(anchor!=null && anchor.Flow==f.Id && anchor.Region==f.Destination &&
            anchor.Origin==f.Origin && anchor.CommittedDay==270,"native one-person journey at its actual cutoff");
        Verify(f.PeopleGroups.Count!=0 || anchor.ReportedGroup==null,"no unrecorded occupation assigned");
        var restored=Game.Restore(native.Save());
        Verify(NativeParticipantEvidence.SingleArrival(restored.State,f.Id)?.Flow==f.Id,"identical durable source after restore");
        var other=restored.State;other.FlowPools[f.Id].People=2;
        Verify(NativeParticipantEvidence.SingleArrival(other,f.Id)==null,"multiple participants");
        other=native.State;other.Batches[9].SettledFlows.Remove(f.Id);
        Verify(NativeParticipantEvidence.SingleArrival(other,f.Id)==null,"missing settled batch");
        native.AdvanceTo(271);
        Verify(NativeParticipantEvidence.SingleArrival(native.State,f.Id)==null,"no silent retrospective selection");
        Console.WriteLine("single participant source "+f.Id+"; people=1, region="+anchor.Region+
            ", actual cutoff="+anchor.CommittedDay+", prior household=unknown");
    }

    static HashSet<ParticipantAction> CheckBusiness(WorldState s)
    {
        var found=new HashSet<ParticipantAction>();
        foreach(var n in s.SignalPools.Values.Where(n=>n.Status=="received"))
        foreach(var id in n.Values.Refs)
        {
            var link=NativeParticipantEvidence.Read(s,id,n.Recipient,n.Id);
            if(link==null || !found.Add(link.Action))continue;
            Verify(link.Flow==id && link.SourceMonth<=link.ReceivedMonth && link.Observer==n.Recipient,
                "actual participant receipt "+link.Action);
            Verify(NativeParticipantEvidence.Read(s,id,"person:remote-owner",n.Id)==null,"region receipt is not a personal letter");
            Console.WriteLine("native "+link.Action+" "+link.Receipt+" holders="+link.FromHolder+" -> "+link.ToHolder);
        }
        return found;
    }

    // Small contract fixture for a remote court transfer. Ordinary traffic coverage
    // above is separately counted and never includes this constructed test case.
    static void Judicial()
    {
        var s=new WorldState{Day=180,Month=6};
        s.Accounts.Add("borrower",new Account{Location="north"});
        s.Accounts.Add("lender",new Account{Location="south"});
        s.Credits.Add("debt",new CreditAccount{Id="debt",Lender="lender",Borrower="borrower",Principal=4,Repaid=2});
        var f=new FlowPool{Id="flow-c",Kind="court_collection",Origin="borrower",Destination="lender",
            Basis="debt",Authorization="award",Silver=2,Status="settled",SettledMonth=4};
        s.FlowPools.Add(f.Id,f);
        var n=new Observation{Id="note-c",Source="region:south",Recipient="region:north",Topic="court_collection_settled",
            BatchId="batch4",Status="received",SourceMonth=4,DueMonth=5,ReceivedMonth=6};
        n.Values.Refs.Add(f.Id);n.Values.Text["claim"]="debt";n.Values.Text["creditor"]="lender";
        n.Values.Text["debtor"]="borrower";n.Values.Text["authorization"]="award";
        n.Values.Numbers["principal"]=4;n.Values.Numbers["cumulative_repaid"]=2;n.Values.Numbers["silver"]=2;
        s.SignalPools.Add(n.Id,n);
        var link=NativeParticipantEvidence.Read(s,f.Id,n.Recipient,n.Id);
        Verify(link!=null && link.Obligation=="debt" && link.ReportedOutstanding==2 && link.ReportedSilver==2,
            "remote enforcement scoped to its genuine payable, award, parties and delivered summary");
        n.Values.Text["authorization"]="other-award";
        Verify(NativeParticipantEvidence.Read(s,f.Id,n.Recipient,n.Id)==null,"wrong authority cannot be reused");
    }
}
