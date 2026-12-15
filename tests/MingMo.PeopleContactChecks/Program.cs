using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class Program
{
    const string Region="jianghuai", Site="east-market", Resident="person:maker", Visitor="person:traveller";
    static int passed;
    static void Check(bool condition,string name)
    {
        if(!condition)throw new InvalidOperationException(name);
        passed++;
    }
    static ContactScope Scope(ContactLevel level,int day=12) => new ContactScope{
        Subject=Resident,Observer=Visitor,Region=Region,Place=Site,IndividualSubject=true,Level=level,
        Day=day,RegionActive=level!=ContactLevel.L0,MergeDelayDays=3,LastConversionDay=5,MergeDependenciesChecked=true
    };
    static ContactEvidence Pos(string name,string person,int day,Presence pos,string site=Site) =>
        ContactEvidence.AtPlace(name,person,Region,site,day,pos);
    static ContactDecision Read(ContactScope scope, params ContactEvidence[] sources) => LocalContactRules.Evaluate(scope,sources);

    static void Persons()
    {
        var scene=Scope(ContactLevel.L1);
        var resident=Pos("host-at",Resident,6,Presence.Present);
        var travelling=Pos("route-accepted-and-departed",Visitor,7,Presence.Travelling);
        var near=Pos("village-approach",Visitor,8,Presence.Near);
        var arrived=Pos("market-arrival",Visitor,9,Presence.Present);
        var away=Pos("left-market",Visitor,10,Presence.Away);
        var interaction=ContactEvidence.Completed("conversation-complete",Resident,Visitor,9,Interaction.Meeting,Region,Site);
        var d=Read(Scope(ContactLevel.L0));
        Check(d.RequestedLevel==ContactLevel.L0 && !d.RequestRegionActivation && !d.PrewarmSite,"a map query does nothing");
        d=Read(Scope(ContactLevel.L0),resident,travelling,interaction);
        Check(d.RequestedLevel==ContactLevel.L0 && d.PrewarmSite && !d.RequestRegionActivation,"on the road only warms a site");
        d=Read(scene,resident,near,interaction);
        Check(d.RequestedLevel==ContactLevel.L2 && d.Activity==ContactActivity.Nearby,"approach may individuate the resident, not create a meeting");
        d=Read(scene,resident,arrived);
        Check(d.RequestedLevel==ContactLevel.L2 && !d.Sources.Contains("conversation-complete"),"co-presence is distinct from interaction");
        d=Read(Scope(ContactLevel.L0),resident,arrived,interaction);
        Check(d.RequestRegionActivation && d.RequestedLevel==ContactLevel.L3 && d.Sources.Contains("conversation-complete"),"real arrival and meeting");
        foreach(var kind in new[]{Interaction.InPersonTrade,Interaction.JointWork,Interaction.PersonalAid,Interaction.DirectDispute})
        {
            var work=ContactEvidence.Completed("joint-result",Visitor,Resident,9,kind,Region,Site);
            Check(Read(scene,resident,arrived,work).RequestedLevel==ContactLevel.L3 &&
                  Read(scene,resident,travelling,work).RequestedLevel==ContactLevel.L1,"actual local "+kind+" requires both participants on site");
        }
        var delayed=Pos("late-arrival",Visitor,10,Presence.Present);
        Check(Read(scene,resident,delayed,interaction).RequestedLevel==ContactLevel.L2,"later arrival cannot validate an earlier meeting");
        var otherSite=Pos("different-market",Visitor,9,Presence.Present,"west-market");
        Check(Read(scene,resident,otherSite,interaction).RequestedLevel==ContactLevel.L1,"two different sites may share a region");
        Check(Read(scene,resident,otherSite,arrived,interaction).RequestedLevel==ContactLevel.L1,"incompatible same-day locations fail closed");
        d=Read(Scope(ContactLevel.L3),resident,arrived,interaction,away);
        Check(d.RequestedLevel==ContactLevel.L3 && d.Activity==ContactActivity.EventDriven && !d.MayRequestMergeAudit,"absence keeps past contact and depth");
        var kin=ContactEvidence.Completed("met-relative","person:relative",Visitor,9,Interaction.Meeting,Region,Site);
        Check(Read(scene,resident,arrived,kin).RequestedLevel==ContactLevel.L2,"meeting another member cannot promote the whole household");
        var key=ContactEvidence.KeyWorldRole("verified-role",Resident,6);
        d=Read(Scope(ContactLevel.L0),key);
        Check(d.RequestedLevel==ContactLevel.L4 && !d.RequestRegionActivation && d.Activity==ContactActivity.Dormant,"remote key identity retains depth without activating a region");
        var letters=ContactEvidence.Completed("documented-exchange",Visitor,Resident,6,Interaction.SustainedCorrespondence);
        Check(Read(scene,letters).RequestedLevel==ContactLevel.L3,"sustained correspondence is a distinct remote path");
        var shared=ContactEvidence.Completed("joint-obligation-history",Resident,Visitor,7,Interaction.SharedLifeOrResponsibility);
        Check(Read(scene,shared).RequestedLevel==ContactLevel.L4,"significant shared responsibility can deepen representation");
        var local=Scope(ContactLevel.L2);
        Check(!Read(local,resident,away).MayRequestMergeAudit,"cooling interval protects local transitions");
        local.Day=13;
        Check(Read(local,resident,away).MayRequestMergeAudit,"elapsed cooldown permits asking World for a merge audit");
        local.MergeDelayDays=0;
        Check(!Read(local,resident,away).MayRequestMergeAudit,"a missing cooling policy cannot authorize merging");
        local.MergeDelayDays=3;
        local.MergeDependenciesChecked=false;
        Check(!Read(local,resident,away).MayRequestMergeAudit,"unknown dependency coverage protects the subject");
        local.MergeDependenciesChecked=true;
        var open=ContactEvidence.OpenDependency("care-promise",Resident,6,12);
        d=Read(local,resident,away,open);
        Check(!d.MayRequestMergeAudit && d.WakeForDeadline && d.Activity==ContactActivity.EventDriven,"remote overdues stay scheduled");
        var other=ContactEvidence.ResolvedDependency("relative-paid","person:relative","care-promise",10);
        var future=ContactEvidence.ResolvedDependency("future-paid",Resident,"care-promise",14);
        Check(Read(local,resident,away,open,other,future).WakeForDeadline,"other person's or future resolution cannot close this obligation");
        var resolved=ContactEvidence.ResolvedDependency("fulfilled",Resident,"care-promise",12);
        d=Read(local,resident,away,open,resolved);
        Check(d.MayRequestMergeAudit && !d.WakeForDeadline && d.Sources.Contains("fulfilled"),"confirmed resolution releases one obligation");
        var trip=Pos("actual-next-trip",Resident,12,Presence.Travelling,"docks");
        Check(!Read(local,resident,away,trip).MayRequestMergeAudit,"an unresolved journey blocks merging even when outbound elsewhere");
        var items=new[]{resident,near,arrived,interaction,away};
        var a=Read(local,items);var b=LocalContactRules.Evaluate(local,items.Concat(items).Reverse());
        Check(a.RequestedLevel==b.RequestedLevel && a.Activity==b.Activity && a.Sources.SequenceEqual(b.Sources),
              "permutations and duplicated facts yield the same recommendation");
        bool invalid=false;
        try {Read(local,open,ContactEvidence.OpenDependency("care-promise",Resident,6,99));}
        catch(ArgumentException) {invalid=true;}
        Check(invalid,"conflicting committed versions must not depend on iteration order");
        Console.WriteLine("PASS named-scene fixtures: representation, activity, actual meeting, identity and merge gate");
    }

    static void Native()
    {
        var world=Game.Open(new WorldOptions{StartYear=1644,Seed=0,HistoryEnabled=false});
        FlowPool first=null;
        for(int m=1; m<=16 && first==null; m++)
        {
            world.AdvanceTo(m*30);
            first=world.State.FlowPools.Values.FirstOrDefault(f=>f.Kind=="migration" && f.Status=="in_transit");
        }
        Check(first!=null,"the native positive case requires an actual migration dispatch");
        int depart=first.StartMonth*30;
        Check(ContactWorldEvidence.MigrationArrival(first,depart)==null,"in transit does not prove arrival");
        string mid=world.Save();
        var replay=Game.Restore(mid);
        int end=first.DueMonth*30;world.AdvanceTo(end);replay.AdvanceTo(end);
        var s=world.State;var settled=s.FlowPools[first.Id];
        Check(settled.Status=="settled" && settled.SettledMonth*30==end && replay.StateHash()==world.StateHash(),"split native journey");
        Check(ContactWorldEvidence.MigrationArrival(settled,end-1)==null,"future arrival cannot leak through the snapshot");
        var arrival=ContactWorldEvidence.MigrationArrival(settled,end);
        var subject=new ContactScope{Region=settled.Destination,Level=ContactLevel.L0,Day=end,Subject="region:"+settled.Destination};
        var result=Read(subject,arrival);
        Check(result.RequestRegionActivation && result.RequestedLevel==ContactLevel.L1 && !result.PrewarmSite,"arrival has regional reach only");
        subject.IndividualSubject=true;subject.Subject=Resident;subject.Place=Site;
        Check(Read(subject,arrival).RequestedLevel==ContactLevel.L1,"an anonymous migration cannot supply a named worker");
        var report=s.SignalPools.Values.Single(o=>o.Topic=="migration_arrived" && o.Recipient=="region:"+settled.Destination && o.Values.Refs.Contains(first.Id));
        Check(ContactWorldEvidence.Received(report,report.Recipient,end)==null,"arrival need not mean the report has arrived");
        world.AdvanceTo(report.DueMonth*30);
        var delivered=world.Recall(report.Recipient,report.DueMonth,report.Topic).Single(o=>o.Id==report.Id);
        string hash=world.StateHash();
        var receipt=ContactWorldEvidence.Received(delivered,delivered.Recipient,delivered.ReceivedMonth*30);
        Check(receipt!=null && ContactWorldEvidence.Received(delivered,Visitor,delivered.ReceivedMonth*30)==null,"actual original addressee only");
        subject.Day=delivered.ReceivedMonth*30;subject.Subject=delivered.Recipient;subject.IndividualSubject=false;
        result=Read(subject,receipt);
        Check(!result.RequestRegionActivation && result.Activity==ContactActivity.EventDriven && result.RequestedLevel==ContactLevel.L0,"delivered message wakes only its holder");
        subject.IndividualSubject=true;
        Check(Read(subject,receipt).Activity==ContactActivity.Dormant,"even the same textual ID does not transfer an institutional receipt to a person");
        Check(hash==world.StateHash(),"read-only projection must leave the entire world unchanged");
        Console.WriteLine("PASS native 1644/0 "+first.Id+" departure day "+depart+", arrival "+end+
            ", reported to "+delivered.Recipient+" day "+subject.Day+", no named meeting");
    }

    static void Debts()
    {
        var c=new CreditAccount{Id="actual-credit",Lender="supplier",Borrower="buyer",OpenedMonth=1,DueMonth=3,Principal=2,InRepayment=2};
        var s=new ContactScope{Subject="buyer",Region=Region,Day=90};
        var f=ContactWorldEvidence.OpenCredit(c,s.Subject,s.Day);
        Check(Read(s,f).WakeForDeadline && ContactWorldEvidence.OpenCredit(c,Resident,s.Day)==null,"the holder's in-flight repayment is still open");
        s.IndividualSubject=true;
        Check(!Read(s,f).WakeForDeadline,"an account balance cannot identify a personal obligation");
        c.InRepayment=0;c.Repaid=2;
        Check(ContactWorldEvidence.OpenCredit(c,"buyer",90)==null,"settled credit does not block the former holder");
    }

    static void Main(string[] args)
    {
        if(args.Length==1 && args[0]=="--arrival-office") { ArrivalOfficeChecks.Run(); return; }
        if(args.Length==1 && args[0]=="--arrival-qualification") { ArrivalQualificationChecks.Run(); return; }
        if(args.Length==1 && args[0]=="--arrival-authority") { ArrivalAuthorityChecks.Run(); return; }
        if(args.Length==2 && args[0]=="--arrival-work") { ArrivalWorkChecks.Run(args[1]); return; }
        if(args.Length==1 && args[0]=="--transfer-rights") { TransferRightsChecks.Run(); return; }
        if(args.Length==1 && args[0]=="--office-duty") { ArrivalDutyChecks.Run(); return; }
        if(args.Length>=1 && args[0]=="--ordinary-rent-receipt")
        {
            if(args.Length>2)throw new ArgumentException("Expected optional evidence directory.");
            OrdinaryRentReceiptChecks.Run(args.Length==2?args[1]:null);
            return;
        }
        if(args.Length>=1 && args[0]=="--daily-title-mail")
        {
            if(args.Length>2)throw new ArgumentException("Expected optional evidence directory.");
            DailyCourtMailWorldChecks.Run(args.Length==2?args[1]:null);
            return;
        }
        if(args.Length>=1 && args[0]=="--daily-title-appearance")
        {
            if(args.Length!=1)throw new ArgumentException("Expected only --daily-title-appearance.");
            DailyCourtAppearanceChecks.Run();
            return;
        }
        if(args.Length>=1 && (args[0]=="--local-court-window" || args[0]=="--controlled-title-appearance"))
        {
            if(args.Length>2)throw new ArgumentException("Expected optional evidence directory.");
            if(args[0]=="--local-court-window")LocalCourtWindowChecks.Run(args.Length==2?args[1]:null);
            else CourtAppearanceChecks.Run(args.Length==2?args[1]:null);
            return;
        }
        if(args.Length>=1 && (args[0]=="--controlled-title-mail" || args[0]=="--title-mail-order"))
        {
            if(args.Length>2)throw new ArgumentException("Expected optional evidence directory.");
            if(args[0]=="--title-mail-order") ControlledTitleMailChecks.OutOfOrder(args.Length==2?args[1]:null);
            else ControlledTitleMailChecks.Run(args.Length==2?args[1]:null);
            return;
        }
        if(args.Length==1 && args[0]=="--title-person-source"){TitlePersonSourceChecks.Run();return;}
        if(args.Length==1 && args[0]=="--title-dispatch"){TitleFilingChecks.RunDispatch();return;}
        if(args.Length==1 && args[0]=="--title-filing"){TitleFilingChecks.Run(); MingMo.Tests.JusticeChecks.Run(); return;}
        if(args.Length==1 && args[0]=="--title-standing"){TitleStandingChecks.Run();return;}
        if(args.Length>=1 && args[0]=="--title-petition")
        {
            if(args.Length>2)throw new ArgumentException("Expected an optional evidence directory.");
            TitlePetitionChecks.Run(args.Length==2 ? args[1] : null); return;
        }
        if(args.Length==2 && args[0]=="--archived-civil-case"){CivilContactArchive.Run(args[1]);return;}
        if(args.Contains("--resident-declaration")){BoundResidentChecks.Run();return;}
        if(args.Contains("--case-contact")){RegisterCaseChecks.Run();return;}
        if(args.Contains("--office")){RegisterRoleChecks.Run();return;}
        if(args.Length==0 || !args.Contains("--native-links"))
        {
            BoundResidentChecks.Run();RegisterCaseChecks.Run();Persons();Native();Debts();Console.WriteLine("PASS "+passed+" contact checks");
        }
        ParticipantChecks.Run();
    }
}
