using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class DailyCourtMailWorldChecks
{
    const string Person="controlled-steppe-holder", Region="steppe", A="title-review/early", B="title-review/late";
    static int checks;
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
        checks++;
    }
    static Observation[] Mail(WorldState s) => s.SignalPools.Values.Where(m=>m.Topic==ControlledTitleAppearance.Topic).ToArray();
    static Record Docket(WorldState s,string id) => s.Domains["public"].Rows["case/"+id];

    internal static void Run(string output)
    {
        var options=Game.PrepareNewOptions(CourtAppearanceChecks.Controls());
        CourtAppearanceChecks.Add(options,"A",A,2);
        options.Parameters[ControlledTitleAppearance.SeenPrefix+"A"].Numbers["day"]=300;
        options.Parameters[ControlledTitleAppearance.AttendPrefix+"A"].Numbers["day"]=300;
        options.Parameters[ControlledTitleAppearance.GrantPrefix+"A"].Numbers["through_month"]=10;
        CourtAppearanceChecks.Add(options,"wrong",A,2);
        options.Parameters[ControlledTitleAppearance.SeenPrefix+"wrong"].Text["case_id"]=B;
        var opening=LocalCourtWindowChecks.OpeningForCases(options);
        var rules=LocalCourtWindowChecks.Rules();
        var world=new World(opening,options,rules);
        world.AdvanceTo(1);
        world.ChangeResidentCoverage(Person,"controlled/materialize-steppe-holder",1,0,true);
        world.AdvanceTo(254);
        var before=world.State;
        Require(Mail(before).Length==0 && Docket(before,A).S("stage")=="filed" && Docket(before,B).S("stage")=="filed",
            "Before the observation both original cases must be filed, without appearance mail.");
        Require(world.ReadResidentCoverage(Person).S("authority")=="residence_unresolved","Expected unresolved person coverage.");

        var p1=world.CommitDayPhase(255,"P1",world.DayPhaseToken());
        Require(Mail(world.State).Length==0,"An open P1 published a prospective appearance.");
        var p2=world.CommitDayPhase(255,"P2",p1.ResultToken);
        var sent=world.State;
        var source=Mail(sent).Single();
        Require(source.Status=="pending" && source.Values.S("case_id")==B && source.Values.N("sent_day")==255 &&
            source.Values.N("due_day")==256 && source.Values.N("received_day")==0 && source.Values.N("observed_day")==255 &&
            source.Values.Refs.Contains(Docket(sent,B).S("petition_id")) && !sent.Known.Values.Any(n=>n.Id==source.Id),
            "D255 did not publish only the genuinely observed B appearance.");
        Require(world.CommitDayPhase(255,"P2",p1.ResultToken).ResultToken==p2.ResultToken && Mail(world.State).Length==1,
            "Replaying the same dispatch created an additional letter.");
        string checkpoint=world.Save();
        var withheld=World.Load(checkpoint,opening,options,rules);
        withheld.WithholdStatistic(source.Id,"controlled/withhold-daily-B-appearance");
        var report=new List<string>{"arm\tday\tcase\tstage\tstatus\tsent_day\tdue_day\treceived_day\thearing_month\tfees_spent\thours\ttitle_version"};
        void Log(string arm,WorldState state,Observation n)
        {
            string key=n.Values.S("case_id");
            report.Add(string.Join("\t",arm,state.Day,key,Docket(state,key).S("stage"),n.Status,n.Values.N("sent_day"),
                n.Values.N("due_day"),n.Values.N("received_day"),Docket(state,key).N("accepted_month"),
                state.Domains["public"].Rows[Region].N("justice_spent"),state.Domains["public"].Rows[Region].N("justice_hours"),
                state.Batches[state.Month].Land[Region].N("right_version")));
        }
        Log("shared",sent,source);
        foreach(var arm in new[]{world,withheld})
        {
            bool deliver=arm==world;
            string label=deliver?"delivered":"withheld";
            p1=arm.CommitDayPhase(256,"P1",arm.DayPhaseToken());
            Require(!arm.State.Known.Values.Any(n=>n.Id==source.Id),"P1 exposed unreceived private mail.");
            arm.CommitDayPhase(256,"P2",p1.ResultToken);
            var reached=arm.State;
            var receipt=reached.SignalPools[source.Id];
            Require(receipt.Status==(deliver?"received":"withheld") && receipt.Values.N("received_day")==(deliver?256:0) &&
                reached.Known.Values.Any(n=>n.Id==source.Id)==deliver,"The actual day recipient queue diverged from the single cutoff.");
            Require(ControlledTitleAppearance.CanReadOnDay(options,opening,reached,receipt,256)==deliver &&
                !arm.View("region:steppe").Any(n=>n.Id==source.Id) && !arm.Recall("region:steppe",8,ControlledTitleAppearance.Topic).Any(),
                "The court either lost its receipt or exposed it in regional observations.");
            Require(Docket(reached,B).S("stage")=="filed" && reached.Domains["public"].Rows[Region].N("justice_spent")==0,
                "The mail delivery advanced or paid for a hearing.");
            Log(label,reached,receipt);
            arm.AdvanceTo(270);
            var m9=arm.State;
            Require(Mail(m9).Length==1 && Docket(m9,B).S("stage")=="filed","Month close repeated the letter or conducted an unfunded hearing.");
            Log(label,m9,m9.SignalPools[source.Id]);
            arm.AdvanceTo(300);
            var m10=arm.State;
            var observedA=Mail(m10).Single(n=>n.Values.S("case_id")==A);
            Require(observedA.Status=="pending" && observedA.Values.N("sent_day")==300 && observedA.Values.N("due_day")==301 &&
                observedA.Values.N("received_day")==0 && observedA.Values.Refs.Contains(Docket(m10,A).S("petition_id")),
                "The month boundary lost the lawful dispatch or accelerated its receipt.");
            Log(label,m10,m10.SignalPools[source.Id]);Log(label,m10,observedA);
            arm.AdvanceTo(301);
            var expired=arm.State;
            var a=expired.SignalPools[observedA.Id];
            Require(a.Status=="expired" && a.Values.N("received_day")==0 &&
                !expired.Known.Values.Any(n=>n.Id==a.Id) && !ControlledTitleAppearance.CanReadOnDay(options,opening,expired,a,301),
                "A's prior-month authority survived actual delivery after expiry.");
            Log(label,expired,a);
            arm.AdvanceTo(330);
            var closed=arm.State;
            var b=Docket(closed,B);
            var office=closed.Domains["public"].Rows[Region];
            var hearings=closed.Batches.Values.SelectMany(batch=>batch.Facts["public"])
                .Where(f=>f.Subject==Region && f.Topic=="civil_case_accepted" && (f.Basis==A || f.Basis==B)).ToArray();
            Require(hearings.Length==(deliver?1:0) && hearings.All(f=>f.Basis==B && f.Refs.Contains(b.S("petition_id"))) &&
                b.S("stage")==(deliver?"accepted":"filed") && Docket(closed,A).S("stage")=="filed" &&
                office.N("justice_spent")==(deliver?1:0),"Original court work did not consume the right case, limited money and staff.");
            Require(!deliver || closed.Batches[(int)b.N("accepted_month")].OfficeHoursUsed[Region]>=1,
                "A paid hearing lacked a real allocated office hour.");
            Require(arm.ReadResidentCoverage(Person).S("authority")=="residence_unresolved" &&
                closed.Batches[11].Land[Region].N("right_version")==1 && b.N("awarded")==0 && b.N("executed")==0 &&
                Mail(closed).Length==2,"Hearing restored residency, changed title, duplicated a case or made an award.");
            Log(label,closed,closed.SignalPools[source.Id]);
            arm.AdvanceTo(360);
            var later=arm.State;
            Require(later.Domains["public"].Rows[Region].N("justice_spent")==office.N("justice_spent") &&
                Docket(later,A).S("stage")=="filed" && Docket(later,B).N("accepted_month")==b.N("accepted_month") &&
                !later.Batches[12].Facts["public"].Any(f=>f.Topic=="civil_case_accepted" && (f.Basis==A || f.Basis==B)),
                "Another monthly read repeated the hearing or the charge.");
            Log(label,later,later.SignalPools[source.Id]);
            string final=arm.Save();
            Require(World.Load(final,opening,options,rules).Save()==final,"The daily route or its outcome changed on native reload.");
        }
        if(output!=null)
        {
            Directory.CreateDirectory(output);
            File.WriteAllLines(Path.Combine(output,"timeline.tsv"),report);
            File.WriteAllText(Path.Combine(output,"shared-D255.mms"),checkpoint);
        }
        Console.WriteLine(string.Join("\n",report));
        Console.WriteLine($"PASS {checks} native controlled daily court mail checks.");
    }
}
