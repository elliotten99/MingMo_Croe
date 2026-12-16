using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class CourtAppearanceChecks
{
    const string Person="controlled-steppe-holder", Region="steppe", A="title-review/early", B="title-review/late";
    const string Witness="controlled-district-witness", Tag="B", Holder="private:steppe:land_title";
    const string Deed=ControlledTitleReview.DeedPrefix+B;
    static int checks;
    static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);checks++;}
    static string Grant(string tag)=>ControlledTitleAppearance.GrantPrefix+tag;
    static string Attend(string tag)=>ControlledTitleAppearance.AttendPrefix+tag;
    static string Seen(string tag)=>ControlledTitleAppearance.SeenPrefix+tag;

    internal static void Add(WorldOptions o,string tag,string caseId,int sent)
    {
        string deed=ControlledTitleReview.DeedPrefix+caseId;
        string petition="stat/"+sent+"/person%3A"+Person+"/region%3Asteppe/inheritance_petition/"+Uri.EscapeDataString(caseId);
        o.Parameters[Grant(tag)]=new Record {Text={["source"]="controlled_local_court_witness_v1",
            ["scope"]=ControlledTitleAppearance.Scope,["witness"]=Witness,["controller"]="steppe",["region"]=Region,["case_id"]=caseId},
            Numbers={["from_month"]=9,["through_month"]=11,["revoked_month"]=0}};
        o.Parameters[Attend(tag)]=new Record {Text={["source"]="controlled_voluntary_appearance_v1",["actor"]=Person,
            ["case_id"]=caseId,["deed"]=deed,["region"]=Region},Numbers={["day"]=255}};
        o.Parameters[Seen(tag)]=new Record {Text={["source"]="controlled_observed_attendance_v1",["grant"]=Grant(tag),
            ["attendance"]=Attend(tag),["witness"]=Witness,["deed"]=deed,["case_id"]=caseId,["person"]=Person,
            ["region"]=Region,["petition"]=petition},Numbers={["day"]=255}};
    }

    internal static WorldOptions Controls()
    {
        var o=LocalCourtWindowChecks.Options();
        Add(o,Tag,B,3);
        return o;
    }

    static void NegativeSources(World world,Opening opening)
    {
        var cut=world.State;
        List<Signal> Read(WorldOptions o,WorldState state)=>ControlledTitleAppearance.Proposals(o,opening,state,9);
        void Reject(Action<WorldOptions> mutate,string description)
        {
            var o=Controls();mutate(o);Check(Read(o,cut).Count==0,description);
        }
        Check(Read(Controls(),cut).Single().Values.S("case_id")==B,"Expected the controlled single-case observation.");
        Reject(o=>o.Parameters.Remove(Seen(Tag)),"A future or unobserved appearance was inferred.");
        Reject(o=>o.Parameters.Remove(Grant(Tag)),"A self-declared witness replaced the independent mandate.");
        Reject(o=>o.Parameters.Remove(Attend(Tag)),"The witness supplied consent for the applicant.");
        Reject(o=>o.Parameters.Remove(Deed),"Attendance created a property instrument.");
        Reject(o=>o.Parameters[Seen(Tag)].Text["person"]="unrelated-person","Wrong applicant accepted.");
        Reject(o=>o.Parameters[Seen(Tag)].Text["region"]="nanjing","Wrong site accepted.");
        Reject(o=>o.Parameters[Seen(Tag)].Text["case_id"]=A,"A court observation was used for a different pending case.");
        Reject(o=>o.Parameters[Grant(Tag)].Text["controller"]="ming","Another jurisdiction granted authority.");
        Reject(o=>o.Parameters[Grant(Tag)].Numbers["revoked_month"]=9,"A revoked witness was recognized.");
        Reject(o=>o.Parameters[Seen(Tag)].Numbers["day"]=270,"A future sighting was read.");
        Reject(o=>Add(o,"A",A,2),"One person simultaneously attended two independent cases.");
        Reject(o=>o.Parameters[Seen("repeat")]=o.Parameters[Seen(Tag)],"Inconsistent duplicate witness records produced a second hearing.");
        foreach(string outcome in new[]{"death_by_exhaustive_census","no_longer_present"})
        {
            var contradiction=world.State;
            contradiction.Accounts[Region].Text["resident_coverage_outcome/"+Person]=outcome;
            Check(Read(Controls(),contradiction).Count==0,"A separately controlled finding overruled "+outcome);
        }
    }

    internal static void Run(string directory)
    {
        void Save(string name,string body)
        {
            if(directory==null)return;
            Directory.CreateDirectory(directory);File.WriteAllText(Path.Combine(directory,name),body);
        }

        var o=Controls();var opening=LocalCourtWindowChecks.OpeningForCases(o);var rules=LocalCourtWindowChecks.Rules();
        var world=new World(opening,o,rules);
        world.AdvanceTo(1);world.ChangeResidentCoverage(Person,"controlled/materialize-steppe-holder",1,0,true);
        world.AdvanceTo(240);var old=world.State;
        var loss=old.Batches[8].Facts["resident_coverage_outcomes"].Single(f=>f.Subject==Person);
        Check(loss.S("outcome")=="residence_unresolved" && old.Domains["public"].Rows["case/"+A].N("filed_month")==6 &&
            old.Domains["public"].Rows["case/"+B].N("filed_month")==5,"Expected the original local custody loss and its two separate earlier filings.");
        world.AdvanceTo(269);NegativeSources(world,opening);
        world.AdvanceTo(270);var source=world.State;
        var witness=source.SignalPools.Values.Single(n=>n.Topic==ControlledTitleAppearance.Topic);
        Check(witness.Status=="pending" && witness.SourceMonth==9 && witness.DueMonth==10 && witness.Values.S("case_id")==B &&
            witness.Values.Refs.Contains(loss.Basis) && witness.Values.Refs.Contains(source.Domains["public"].Rows["case/"+B].S("petition_id")) &&
            witness.Values.Refs.Contains(Deed) && witness.Values.Refs.Contains(Grant(Tag)) && witness.Values.Refs.Contains(Attend(Tag)),
            "The pending envelope lost its original role, property, appearance or custody evidence.");
        string common=world.Save();Save("common-M9.mms",common);
        var held=World.Load(common,opening,o,rules);held.WithholdStatistic(witness.Id,"controlled/withhold-only-hearing-witness");
        foreach(var arm in new[]{world,held})
        {
            bool deliver=arm==world;arm.AdvanceTo(300);var received=arm.State;
            var n=received.SignalPools[witness.Id];
            Check(n.Status==(deliver?"received":"withheld") && received.Batches[10].ReachedStatistics.Contains(n.Id)==deliver &&
                !arm.View("region:steppe").Any(v=>v.Id==n.Id) &&
                !arm.Recall("region:steppe",10,ControlledTitleAppearance.Topic).Any(),"Private mail leaked, disappeared or bypassed withholding.");
            var office=received.Domains["public"].Rows[Region];
            Check(office.N("justice_credits")==1 && office.N("justice_financed")==1 && office.N("justice_spent")==0 &&
                received.Accounts[Region].QualifiedServiceWorkers==5,"Original funds, staff or receipt-to-hearing order changed.");
            if(deliver)
            {
                var expired=Controls();expired.Parameters[Grant(Tag)].Numbers["through_month"]=10;
                Check(!ControlledTitleAppearance.CanDeliver(expired,opening,received,n,11),"An expired mandate was used at the hearing.");
                var changed=arm.State;changed.Jurisdictions[Region].Controller="ming";
                Check(!ControlledTitleAppearance.CanDeliver(o,opening,changed,n,11),"A new controller inherited the old witness authority.");
                var newlyLost=arm.State;newlyLost.Accounts[Region].MigrationOut++;
                Check(!ControlledTitleAppearance.CanDeliver(o,opening,newlyLost,n,11),"A later anonymous departure was bridged by an old observation.");
            }
            arm.AdvanceTo(330);var hearing=arm.State;
            var b=hearing.Domains["public"].Rows["case/"+B];var a=hearing.Domains["public"].Rows["case/"+A];
            var h=hearing.Domains["public"].Rows[Region];
            Check(b.S("stage")==(deliver?"accepted":"filed") && b.N("accepted_month")==(deliver?11:0) &&
                a.S("stage")=="filed" && a.N("accepted_month")==0,"Witness failed to influence exactly its own original hearing.");
            Check(h.N("justice_hours")== (deliver?1:0) && h.N("justice_spent")== (deliver?1:0) && h.N("justice_credits")==(deliver?0:1),
                "A hearing failed to use exactly one original session and its real appropriation.");
            var executed=hearing.Batches[11].Facts["public"].Where(f=>f.Topic=="civil_case_accepted" && f.Subject==Region).ToArray();
            Check(executed.Length==(deliver?1:0) && executed.All(f=>f.Basis==B && f.Refs.Contains(b.S("petition_id"))),
                "The court did not preserve the true petition of the case it accepted.");
            Check(arm.ReadResidentCoverage(Person).S("authority")=="residence_unresolved" &&
                hearing.Batches[8].Facts["resident_coverage_outcomes"].Any(f=>f.Basis==loss.Basis) &&
                hearing.Batches[11].Land[Region].S("title_owner")==Holder && hearing.Batches[11].Land[Region].N("right_version")==1 &&
                b.N("awarded")==0 && b.N("executed")==0,"A one-case hearing rewrote resident custody, land, or judgment.");
            arm.AdvanceTo(360);var end=arm.State;
            Check(end.Domains["public"].Rows[Region].N("justice_spent")==(deliver?1:0) &&
                end.SignalPools.Values.Count(m=>m.Topic==ControlledTitleAppearance.Topic)==1,"The same evidence was republished or paid twice.");
            string name=deliver?"received":"withheld";string final=arm.Save();Save(name+"-M12.mms",final);
            Check(World.Load(final,opening,o,rules).Save()==final,"The closed hearing or rejected branch changed on native reload.");
            Save(name+".tsv","witness_id\tcase\tpetition\tloss\tobserved_day\tissued\treceived\thearing\tspent\ttitle_version\n"+
                string.Join("\t",n.Id,B,b.S("petition_id"),loss.Basis,n.Values.N("observed_day"),n.SourceMonth,n.ReceivedMonth,
                    b.N("accepted_month"),h.N("justice_spent"),hearing.Batches[11].Land[Region].N("right_version"))+"\n");
            Console.WriteLine($"{name}: observed D255, original B filed M5, mail {n.Status}, B hearing M{b.N("accepted_month")}, A hearing M{a.N("accepted_month")}, spent={h.N("justice_spent")}, unresolved resident and v1 title retained.");
        }
        Console.WriteLine($"PASS {checks} scoped court appearance checks.");
    }
}
