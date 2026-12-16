using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class DailyCourtAppearanceChecks
{
    const string Early="title-review/early", Late="title-review/late", Person="controlled-steppe-holder";
    static int checks;
    static void Check(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException(reason);
        ++checks;
    }

    internal static void Run()
    {
        var options=CourtAppearanceChecks.Controls();
        CourtAppearanceChecks.Add(options,"A",Early,2);
        options.Parameters[ControlledTitleAppearance.SeenPrefix+"A"].Numbers["day"]=271;
        options.Parameters[ControlledTitleAppearance.AttendPrefix+"A"].Numbers["day"]=271;
        var opening=LocalCourtWindowChecks.OpeningForCases(options);
        var world=new World(opening,options,LocalCourtWindowChecks.Rules());
        world.AdvanceTo(1);
        world.ChangeResidentCoverage(Person,"controlled/materialize-steppe-holder",1,0,true);
        world.AdvanceTo(253);
        Check(ControlledTitleAppearance.ProposalsForDay(options,opening,world.State,254).Count==0,"D254 anticipated the D255 appearance.");
        world.AdvanceTo(254);
        var cut=world.State;
        var proposal=ControlledTitleAppearance.ProposalsForDay(options,opening,cut,255).Single();
        Check(proposal.Values.S("case_id")==Late && proposal.Values.N("observed_day")==255,"The dated witness selected another case.");
        Check(ControlledTitleAppearance.CanDispatchOnDay(options,opening,cut,proposal,255),"The original dated proposal failed revalidation.");
        Check(ControlledTitleAppearance.ProposalsForDay(options,opening,cut,256).Count==0,"A caller skipped over the dispatch day.");
        Check(ControlledTitleAppearance.ProposalsForDay(new WorldOptions(),opening,cut,255).Count==0,"An ordinary opening supplied a personal mandate.");
        proposal.Values.Text["case_id"]=Early;
        Check(!ControlledTitleAppearance.CanDispatchOnDay(options,opening,cut,proposal,255),"The other filed case inherited this attestation.");
        proposal.Values.Text["case_id"]=Late;
        var revoked=CourtAppearanceChecks.Controls();
        revoked.Parameters[ControlledTitleAppearance.GrantPrefix+"B"].Numbers["revoked_month"]=9;
        Check(!ControlledTitleAppearance.CanDispatchOnDay(revoked,opening,cut,proposal,255),"A revoked appointment authorized dispatch.");
        var jurisdiction=cut.Jurisdictions["steppe"];
        string controller=jurisdiction.Controller;
        jurisdiction.Controller="ming";
        Check(!ControlledTitleAppearance.CanDispatchOnDay(options,opening,cut,proposal,255),"Another authority accepted the original court's witness.");
        jurisdiction.Controller=controller;
        Check(!cut.SignalPools.Values.Any(x=>x.Topic==ControlledTitleAppearance.Topic),"Computing eligibility issued a letter.");

        world.AdvanceTo(255);
        var sent=world.State;
        Check(ControlledTitleAppearance.ProposalsForDay(options,opening,sent,256).Count==0,"A dated appearance became a new event on the following day.");
        Check(sent.Domains["public"].Rows["case/"+Late].S("stage")=="filed","Dispatch eligibility exercised the hearing.");
        // These are controlled views of the shared queue contract. Only World can publish/receive the envelope.
        var mail=new Observation {Id="fixture/local-delivery-B",Source=proposal.Sender,Recipient=proposal.Recipient,
            Topic=proposal.Topic,SourceMonth=9,Status="pending",Values=proposal.Values};
        mail.Values.Numbers["sent_day"]=255;
        mail.Values.Numbers["due_day"]=256;
        Check(!ControlledTitleAppearance.CanDeliverOnDay(options,opening,sent,mail,256),"An unstored message was accepted for delivery.");
        sent.SignalPools.Add(mail.Id,mail);
        Check(!ControlledTitleAppearance.CanDeliverOnDay(options,opening,sent,mail,255),"Mail was due on its dispatch day.");
        Check(ControlledTitleAppearance.CanDeliverOnDay(options,opening,sent,mail,256),"The due-day receiver rejected matching pending custody.");
        Check(!ControlledTitleAppearance.CanDeliverOnDay(revoked,opening,sent,mail,256),"Delivery ignored a revoked witness mandate.");
        Check(!ControlledTitleAppearance.CanReadOnDay(options,opening,sent,mail,255),"The court learned a pending letter.");
        Check(ControlledTitleAppearance.Proposals(options,opening,sent,9).Count==0,"Monthly dispatch repeated a dated envelope.");
        world.AdvanceTo(256);
        var received=world.State;
        mail.Status="received";mail.ReceivedMonth=9;mail.Values.Numbers["received_day"]=256;
        received.SignalPools.Add(mail.Id,mail);
        Check(!ControlledTitleAppearance.CanReadOnDay(options,opening,received,mail,256),"A storage flag alone gave the court the letter.");
        received.Known.Add("fixture-known-B",mail);
        Check(ControlledTitleAppearance.CanReadOnDay(options,opening,received,mail,256),"The actual recipient view did not authorize a read.");
        Check(!ControlledTitleAppearance.CanReadOnDay(revoked,opening,received,mail,256),"The reader ignored a revoked witness.");
        mail.Values.Text["case_id"]=Early;
        Check(!ControlledTitleAppearance.CanReadOnDay(options,opening,received,mail,256),"Another case borrowed the same delivered observation.");
        mail.Values.Text["case_id"]=Late;
        received.Accounts["steppe"].MigrationOut++;
        Check(!ControlledTitleAppearance.CanReadOnDay(options,opening,received,mail,256),"A later unresolved departure did not invalidate personal presence.");

        world.AdvanceTo(269);
        Check(ControlledTitleAppearance.ProposalsForDay(options,opening,world.State,270).Count==0,"Month close anticipated an appearance on D271.");
        world.AdvanceTo(270);
        var cross=world.State;
        var second=ControlledTitleAppearance.ProposalsForDay(options,opening,cross,271).Single();
        Check(second.Values.S("case_id")==Early && second.Values.N("observed_day")==271,"The following month's first day lost its own case.");
        Check(cross.Domains["public"].Rows["case/"+Early].S("stage")=="filed" && cross.Batches[9].Land["steppe"].N("right_version")==1,
            "A later appearance performed a hearing or a transfer.");
        Console.WriteLine($"PASS {checks} daily appearance checks. Native cuts D253/254/255/256/269/270, independent controlled appearances B D255 and A D271. Delivery statuses in this suite are queue-contract probes.");
    }
}
