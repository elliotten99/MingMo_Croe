using System;
using System.Linq;
using System.Reflection;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;
using MingMo.Core;

internal static class TitlePersonSourceChecks
{
    static int checks;
    static void Check(bool ok,string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
        checks++;
    }

    // Only existing options and real committed records are used here. No injected
    // person, permission, delivery, registry row, opening money or judicial service.
    internal static void Run()
    {
        var options=new WorldOptions { StartYear=1644, Seed=0, HistoryEnabled=false };
        var ordinary=Game.OpenNew(options);
        ordinary.AdvanceTo(30);
        var ordinaryState=ordinary.State;
        Check(ordinary.ReadControlledResidentStart()==null && ordinaryState.Batches[1].Land.Count==19 &&
            !ordinaryState.SignalPools.Values.Any(n=>n.Source.StartsWith("person:",StringComparison.Ordinal)) &&
            !ordinaryState.Batches[1].Facts.ContainsKey("title_filing_authority"),
            "Ordinary registered holdings did not establish personal ownership or mail.");
        Console.WriteLine("Ordinary 1644/0 M1: 19 regional holdings, no personal registration or originating mail.");
        options.Parameters[World.DailyHouseholdFoodOption]=new Record { Numbers={["enabled"]=1} };
        options.Parameters[World.DailyPhaseCheckpointOption]=new Record { Numbers={["enabled"]=1} };
        options.Parameters[World.LiveResidentCoverageOption]=new Record {
            Numbers={["enabled"]=1,["settled_month"]=13},
            Text={["origin"]="later_jin",["destination"]="joseon",["purpose"]="hosted_migration",["scope"]="representation_proof_only"}
        };
        options.Parameters["land"]=new Record { Numbers={ [LandTenure.SyntheticRegionalDeathInheritance]=1 } };
        var opening=Geography.Create(options);
        var world=Game.Open(options);
        world.AdvanceTo(390);
        var before=world.State;
        var person=world.ReadControlledResidentStart();
        Check(person!=null && person.S("scope")=="representation_proof_only" && person.S("region")=="joseon" &&
            person.S("name")=="unknown", "Expected a native, representation-only resident.");
        var arrival=before.FlowPools[person.Refs.Single()];
        Check(arrival.Kind=="migration" && arrival.People==1 && arrival.Status=="settled" &&
            arrival.Destination==person.S("region") && arrival.Origin=="later_jin" && arrival.SettledMonth==13 &&
            world.ReadResidentArrivalOrigin(arrival.Id).Basis==person.Basis, "Person must reference the actual ticket.");
        var p0=before.Batches[13].Land[arrival.Destination];
        var changed=world.ChangePlayerResidentCoverage("check-title-source/representation",390,0,true);
        var represented=world.ReadResidentCoverage(person.Subject);
        var p1=world.State.Batches[13].Land[arrival.Destination];
        Check(changed.N("version")==1 && represented.N("detailed")==1 && represented.S("household")=="unknown" &&
            p0.S("title_owner")==p1.S("title_owner") && p0.N("right_version")==p1.N("right_version"),
            "Using the existing representation permission changed a title or assigned a household.");
        string address="person:"+person.Subject;
        bool acceptedAddress=true;
        string saved=world.Save();
        try {world.Recall(address,13,"inheritance_petition");}
        catch(ArgumentException){acceptedAddress=false;}
        CheckNoDispatch(world,opening,person);
        Check(!acceptedAddress && world.Save()==saved,"Existing controlled representation opened a personal title address.");
        Console.WriteLine($"M13 controlled region={arrival.Destination} person={person.Subject} ticket={arrival.Id} scope={person.S("scope")} local_title={p1.S("title_owner")} local_version={p1.N("right_version")} personal_address=unregistered");

        world.AdvanceTo(570);
        var closed=world.State;
        var applied=closed.Batches.Values.SelectMany(b=>b.Facts["land"]
            .Where(f=>f.Topic=="inheritance_executed" && f.S("result")=="applied")
            .Select(f=>(batch:b, fact:f))).ToArray();
        Check(applied.Length>0,"No real title transfer in the controlled window.");
        int samePlace=0;
        foreach(var x in applied)
        {
            var f=x.fact;var region=f.S("region");
            var prior=closed.Batches[x.batch.Month-1].Land[region];var current=x.batch.Land[region];
            var from=opening.PrivateHolders[f.S("from")];var to=opening.PrivateHolders[f.S("to")];
            Check(prior.S("title_owner")==from.Id && current.S("title_owner")==to.Id &&
                current.N("right_version")==1+prior.N("right_version") && prior.N("right_version")==f.N("expected_version") &&
                current.N("case_land_units")==f.N("area") && f.N("area")>0 &&
                from.Role=="land_title" && to.Role=="land_heir" && from.Region==region && to.Region==region,
                "A regional notice alone cannot demonstrate a registry transfer.");
            var warrant=closed.SignalPools[f.Basis];var local="region:"+region;
            var petition=closed.SignalPools.Values.Single(n=>n.Topic=="inheritance_petition" && n.Values.S("case_id")==f.S("case_id"));
            Check(warrant.Topic=="inheritance_warrant" && warrant.Source==local && warrant.Recipient==local &&
                petition.Source==local && petition.Recipient==local && warrant.Values.Refs.Contains(petition.Id) &&
                DeliveredBeforeWarrant(petition,warrant) && warrant.ReceivedMonth<x.batch.Month,
                "Completed transfer lacks its prior delivered district petition and warrant.");
            var receipt=closed.SignalPools.Values.Single(n=>n.Topic=="inheritance_execution_receipt" &&
                n.Values.S("case_id")==f.S("case_id") && n.SourceMonth==x.batch.Month);
            Check(receipt.Source==local && receipt.Recipient==local && receipt.Status=="received" &&
                receipt.ReceivedMonth>receipt.SourceMonth && receipt.Values.Refs.Contains(warrant.Id) &&
                world.Recall(local,receipt.ReceivedMonth,receipt.Topic).Any(n=>n.Id==receipt.Id) &&
                !receipt.Values.Refs.Contains(person.Basis) && !warrant.Values.Refs.Contains(arrival.Id) &&
                receipt.Values.S("actor")=="" && receipt.Values.S("principal")=="" &&
                from.Id!=person.Subject && to.Id!=person.Subject,"A regional title transfer assigned the controlled person.");
            if (region==arrival.Destination) samePlace++;
            Console.WriteLine($"M{x.batch.Month} transfer region={region} parcel={f.S("parcel_id")} share={f.N("area")} v{prior.N("right_version")}->{current.N("right_version")} holder={from.Id}->{to.Id} petition={petition.Id} receipt={receipt.Id} received={receipt.ReceivedMonth}");
        }
        Check(samePlace==1,"Expected one actual transfer in the already-bound participant's district.");
        var localTransfer=applied.Single(x=>x.fact.S("region")==arrival.Destination);
        var localReceipt=world.Recall("region:"+arrival.Destination,closed.Month,"inheritance_execution_receipt")
            .Single(n=>n.Values.S("case_id")==localTransfer.fact.S("case_id"));
        bool personalTitleAddress=true;
        try {world.Recall(address,localReceipt.ReceivedMonth,localReceipt.Topic);}
        catch(ArgumentException){personalTitleAddress=false;}
        Check(localTransfer.batch.Month>arrival.SettledMonth && localReceipt.ReceivedMonth>localTransfer.batch.Month &&
            !personalTitleAddress && !localReceipt.Values.Refs.Contains(arrival.Id) &&
            world.ReadControlledResidentStart().Subject==person.Subject,
            "The actual regional recipient was conflated with the earlier arriving participant.");
        Console.WriteLine($"Same-district controlled comparison: arrival M{arrival.SettledMonth}, " +
            $"land acted M{localTransfer.batch.Month}, received M{localReceipt.ReceivedMonth} by {localReceipt.Recipient}; " +
            $"origin receipt grants {person.S("scope")}; personal land address rejected.");
        Check(!closed.Batches.Values.SelectMany(b=>b.Facts.Values).SelectMany(rows=>rows).Any(f=>
            f.Topic=="title_holder_person" || f.Topic=="title_filing_mandate") &&
            !closed.SignalPools.Values.Any(n=>n.Topic=="inheritance_petition" &&
                (n.Source==address || n.Values.S("operation")=="file_title_review")) &&
            !closed.Domains["public"].Rows.Any(r=>r.Key.StartsWith("case/",StringComparison.Ordinal) && r.Value.S("kind")=="title_review"),
            "Two independent records produced a personal filing or grant.");
        Console.WriteLine($"PASS {checks} native participant/title checks; applied={applied.Length} transfers_in_participant_region={samePlace}, personal_filings=0");
    }

    private static void CheckNoDispatch(World world, Opening opening, Fact represented)
    {
        var state=world.State;
        var batch=state.Batches[state.Month];
        // Diagnostic only: give the gate even the actual closed holding that public ordinarily
        // lacks. The actor receives no registry row or permission. The configuration stamp is
        // the same read-only value World uses in its own decision cut.
        var field=typeof(World).GetField("configHash",BindingFlags.Instance|BindingFlags.NonPublic);
        string configuration=(string)field.GetValue(world);
        var cut=new DecisionReadPoint(configuration,batch.Id,batch.Month,batch.CutoffExclusive,DecisionReadPhase.DayClosed);
        var actor=new PersonDecisionContext { ActorId=represented.Subject,Address="person:"+represented.Subject,
            ActorKind=DecisionActorKind.Person,Day=cut.Day,Resolution=represented.S("scope"),PlayerControlled=true };
        var context=DecisionCutoff.Bind(actor,cut,cut,Array.Empty<DecisionReadPoint>(),Array.Empty<CommittedDecisionNotice>());
        var authority=new MonthInput {Opening=opening,Land=batch.Land,Jurisdictions=state.Jurisdictions,Month=batch.Month+1};
        var stamp=new Fact {Topic="world_cut",Basis=batch.Id};stamp.Text["world_key"]=configuration;
        stamp.Numbers["version"]=cut.Version;stamp.Numbers["day"]=cut.Day;
        authority.PreviousFacts["world_cut"]=new System.Collections.Generic.List<Fact>{stamp};
        if(batch.Facts.TryGetValue("title_filing_authority",out var actual))
            authority.PreviousFacts["title_filing_authority"]=actual;
        var holder=batch.Land[represented.S("region")].S("title_owner");
        Check(TitleReviewDispatch.Opportunity(authority,context,"title-review/source-check",holder,1)==null,
            "Existing real personal representation and an actual same-place title produced a filing opportunity.");
    }

    private static bool DeliveredBeforeWarrant(Observation petition, Observation warrant) =>
        petition.Status=="received" && warrant.Status=="received" &&
        petition.ReceivedMonth>petition.SourceMonth && petition.ReceivedMonth<=warrant.SourceMonth;
}
