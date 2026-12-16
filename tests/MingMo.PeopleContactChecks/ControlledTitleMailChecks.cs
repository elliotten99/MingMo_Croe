using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class ControlledTitleMailChecks
{
    const string Region="lingnan", Person="controlled-case-owner", Other="controlled-other";
    const string Place="controlled/lingnan/owner-presence", Holder="private:lingnan:land_title";
    const string A="title-review/controlled-a", B="title-review/controlled-b", C="title-review/withdrawn";
    static int checks;
    static void Check(bool condition,string reason)
    {
        if(!condition)throw new InvalidOperationException(reason);
        checks++;
    }

    static Record Deed(string key,long end=18,long revocation=0) => new Record {
        Text={["source"]=ControlledTitleReview.Instrument,["principal"]=Person,["presence"]=Place,["region"]=Region,
            ["holder"]=Holder,["parcel_id"]=Region+"/holding",["right_kind"]="title",["case_id"]=key},
        Numbers={["right_version"]=1,["share"]=3,["from_month"]=1,["through_month"]=end,["revoked_month"]=revocation}
    };

    static WorldOptions Options()
    {
        var o=new WorldOptions{StartYear=1644,Seed=0,HistoryEnabled=false};
        o.Parameters[World.DailyHouseholdFoodOption]=new Record{Numbers={["enabled"]=1}};
        o.Parameters[World.DailyPhaseCheckpointOption]=new Record{Numbers={["enabled"]=1}};
        o.Parameters[World.SyntheticResidentCoveragePrefix+Person]=new Record{
            Text={["source"]="synthetic_opening",["region"]=Region,["household"]="controlled-home",
                ["presence"]=Place,["contact"]="controlled-opening-contact"},Numbers={["slot"]=0}};
        o.Parameters[World.SyntheticResidentCoveragePrefix+Other]=new Record{
            Text={["source"]="synthetic_opening",["region"]=Region,["household"]="second-controlled-home",
                ["presence"]="other-presence",["contact"]="second-opening-contact"},Numbers={["slot"]=1}};
        void Put(string id,Record deed) => o.Parameters[ControlledTitleReview.DeedPrefix+id]=deed;
        Put("doc-A",Deed(A));Put("doc-B",Deed(B));Put("doc-C",Deed(C,18,5));
        Put("expired",Deed("title-review/expired",1));Put("unrequested",Deed("title-review/unrequested"));
        var stale=Deed("title-review/stale");stale.Numbers["right_version"]=2;Put("stale",stale);
        Put("conflict1",Deed("title-review/ambiguous"));Put("conflict2",Deed("title-review/ambiguous"));
        void Command(string id,string actor,string deed,string target,long month=2,long share=2) =>
            o.Parameters[ControlledTitleReview.RequestPrefix+id]=new Record{
                Text={["actor"]=actor,["deed"]=ControlledTitleReview.DeedPrefix+deed,["case_id"]=target},
                Numbers={["send_month"]=month,["share"]=share}};
        Command("01-A",Person,"doc-A",A);Command("02-A-again",Person,"doc-A",A);
        Command("03-later-A",Person,"doc-A",A,3);Command("04-B",Person,"doc-B",B);
        Command("05-C",Person,"doc-C",C);Command("06-wrong-person",Other,"doc-B",B);
        Command("07-wrong-case",Person,"doc-A","title-review/not-in-doc");Command("08-expired",Person,"expired","title-review/expired");
        Command("09-stale",Person,"stale","title-review/stale");Command("10-conflict",Person,"conflict1","title-review/ambiguous");
        Command("11-too-much",Person,"doc-A",A,2,4);
        const string departed="nanjing-original-owner", localCase="title-review/nanjing-unresolved";
        o.Parameters[World.SyntheticResidentCoveragePrefix+departed]=new Record{
            Text={["source"]="synthetic_opening",["region"]="nanjing",["household"]="controlled-original-household",
                ["presence"]="controlled/nanjing/original",["contact"]="controlled-original-contact"},Numbers={["slot"]=0}};
        var custody=Deed(localCase);custody.Text["principal"]=departed;custody.Text["region"]="nanjing";
        custody.Text["presence"]="controlled/nanjing/original";custody.Text["parcel_id"]="nanjing/holding";
        custody.Text["holder"]="private:nanjing:land_title";Put("nanjing-title",custody);
        Command("nanjing-filing",departed,"nanjing-title",localCase);
        return o;
    }

    static Observation[] Personal(World w) => w.State.SignalPools.Values.Where(n=>
        n.Topic=="inheritance_petition" && n.Source=="person:"+Person).ToArray();

    // Test the existing World transport under opposite arrival order. The optional
    // grain partition is an opening-only fixture. Both arms use its exact same
    // laws, legal holdings, money, population and finite quantity of grain.
    internal static void OutOfOrder(string directory)
    {
        void RunPair(bool grainPartition)
        {
            var o=Options();
            var provision=o.Parameters;
            foreach(var id in provision.Keys.Where(k=>ControlledTitleReview.IsPrivateOption(k)).ToArray())provision.Remove(id);
            provision[ControlledTitleReview.DeedPrefix+"A"]=Deed(A);
            provision[ControlledTitleReview.DeedPrefix+"B"]=Deed(B);
            void Send(string id,string docket,int month,int lag)
            {
                provision[ControlledTitleReview.RequestPrefix+id]=new Record {
                    Text={["actor"]=Person,["deed"]=ControlledTitleReview.DeedPrefix+(docket==A?"A":"B"),["case_id"]=docket},
                    Numbers={["send_month"]=month,["share"]=2,["transport_lag_months"]=lag}
                };
            }
            Send("first",A,2,3);Send("second",B,3,1);Send("repeat-first-before-arrival",A,4,1);
            var opening=Geography.Create(o);
            var rules=((IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null)).ToArray();
            if(grainPartition)
            {
                const int allotment=192;
                long total=opening.Regions.Values.Sum(r=>r.Grain);
                if(opening.Regions["jianghuai"].Grain<allotment)throw new InvalidOperationException("Insufficient controlled opening grain");
                opening.Regions["jianghuai"].Grain-=allotment;
                opening.Regions[Region].Grain+=allotment;
                opening.Metadata.Text["controlled_ration_partition"]="synthetic logistics test: 192 opening grain units assigned from jianghuai to lingnan";
                Check(opening.Regions.Values.Sum(r=>r.Grain)==total,"The synthetic transport fixture created grain.");
            }
            var original=new World(opening,o,rules);
            original.AdvanceTo(1);original.ChangeResidentCoverage(Person,"controlled/order-source",1,0,true);
            original.AdvanceTo(60);var a=Personal(original).Single();
            Check(a.Values.S("case_id")==A && a.Status=="pending" && a.DueMonth==5,"The first case was not pending for month five.");
            string shared=original.Save();var withheld=World.Load(shared,opening,o,rules);
            withheld.WithholdStatistic(a.Id,"controlled/hold-early-filing");
            string label=grainPartition?"controlled-grain-partition":"original-geography";
            void Save(string filename,string content)
            {
                if(directory==null)return;
                Directory.CreateDirectory(directory);File.WriteAllText(Path.Combine(directory,label+"-"+filename+".mms"),content);
            }
            Save("common-M2",shared);
            foreach(var arm in new[]{original,withheld})
            {
                bool hold=arm==withheld;arm.AdvanceTo(120);var mid=arm.State;
                var first=mid.SignalPools[a.Id];var second=Personal(arm).Single(n=>n.Values.S("case_id")==B);
                Check((hold?first.Status=="withheld":first.Status=="pending") && second.SourceMonth==3 &&
                    second.Status=="received" && second.ReceivedMonth==4 && second.Source==a.Source && second.Recipient==a.Recipient &&
                    Personal(arm).Length==2 && !mid.Domains["public"].Rows.ContainsKey("case/"+A),
                    "The later docket did not arrive alone, or the earlier docket was sent twice.");
                arm.AdvanceTo(150);var fifth=arm.State;
                Check(fifth.Accounts[Region].Deaths>mid.Accounts[Region].Deaths &&
                    arm.ReadResidentCoverage(Person).S("authority")=="residence_unresolved",
                    "The once-verified individual did not lose local custody at the fifth cutoff.");
                arm.AdvanceTo(180);var final=arm.State;var late=final.SignalPools[a.Id];
                Check(late.Status==(hold?"withheld":"expired") && late.ReceivedMonth==0 &&
                    !final.Domains["public"].Rows.ContainsKey("case/"+A) && !final.Domains["public"].Rows.ContainsKey("case/"+B) &&
                    Personal(arm).Length==2 && !final.Batches[5].ReachedStatistics.Contains(a.Id),
                    "An undelivered case or a case with a now unresolved principal was filed.");
                Check(final.Batches[6].Land[Region].S("title_owner")==Holder && final.Batches[6].Land[Region].N("right_version")==1,
                    "Receipt or filing changed a property title.");
                string saved=arm.Save();Check(World.Load(saved,opening,o,rules).Save()==saved,"Out-of-order mail or withholding failed replay.");
                Save(hold?"withheld-M6":"received-M6",saved);
                Console.WriteLine($"{label} withheld={hold} A_sent=2 A_status={late.Status} A_received={late.ReceivedMonth} " +
                    $"B_sent=3 B_received={second.ReceivedMonth} deaths_M4={mid.Accounts[Region].Deaths} deaths_M5={fifth.Accounts[Region].Deaths} A_filed={(final.Domains["public"].Rows.TryGetValue("case/"+A,out var ar)?ar.N("filed_month"):0)} " +
                    $"B_filed={(final.Domains["public"].Rows.TryGetValue("case/"+B,out var br)?br.N("filed_month"):0)}");
            }
        }
        RunPair(false);RunPair(true);
        Console.WriteLine($"PASS {checks} out-of-order title mail checks.");
    }

    internal static void Run(string directory)
    {
        void Save(string name,string data) {if(directory!=null){Directory.CreateDirectory(directory);File.WriteAllText(Path.Combine(directory,name),data);}}
        var world=Game.Open(Options());world.AdvanceTo(1);
        world.ChangeResidentCoverage(Person,"controlled/materialize-owner",1,0,true);
        world.ChangeResidentCoverage(Other,"controlled/materialize-nonowner",1,1,true);
        world.ChangeResidentCoverage("nanjing-original-owner","controlled/materialize-nanjing",1,0,true);
        Check(world.ReadResidentCoverage(Person).S("authority")=="resident_detail" &&
            world.ReadResidentCoverage(Other).S("authority")=="resident_detail","Expected two independent existing persons.");
        world.AdvanceTo(60);var pending=Personal(world);
        Check(pending.Length==3 && pending.All(n=>n.Source=="person:"+Person && n.Recipient=="region:"+Region &&
            n.SourceMonth==2 && n.DueMonth==3 && n.Status=="pending" && n.Values.N("area")==2) &&
            pending.Select(n=>n.Values.S("case_id")).OrderBy(s=>s).SequenceEqual(new[]{A,B,C}.OrderBy(s=>s)),
            "Only the three valid owner/case pairs may publish; duplicates and invalid instruments must not publish.");
        foreach(var n in pending)
        {
            var v=n.Values;
            Check(v.S("holder")==Holder && v.S("principal")==Person && v.S("filing_intent").StartsWith("person-intent/",StringComparison.Ordinal) &&
                v.Refs.SequenceEqual(new[]{v.S("holder_binding"),v.S("filing_intent"),v.S("filing_command")}),
                "Each original envelope must retain the independent instrument, choice and command.");
        }
        Check(!world.Recall("region:"+Region,2,"inheritance_petition").Any(n=>n.Source=="person:"+Person) &&
            !world.State.Domains["public"].Rows.ContainsKey("case/"+A),"A proposed or in-transit request was acted on early.");
        var original=world.Save();Save("common-M2.mms",original);
        var cut=Game.Restore(original);Check(cut.Save()==original,"Native save lost pending case mail.");
        var excluded=pending.Single(n=>n.Values.S("case_id")==A);
        cut.WithholdStatistic(excluded.Id,"controlled/withhold-case-a");
        foreach(var arm in new[]{world,cut})
        {
            bool all=ReferenceEquals(arm,world);
            arm.AdvanceTo(90);
            var receivedState=arm.State;
            var known=receivedState.Batches[3].ReachedStatistics.Select(id=>receivedState.SignalPools[id])
                .Where(n=>n.Source=="person:"+Person && n.Topic=="inheritance_petition").ToArray();
            Check(!arm.Recall("region:"+Region,3,"inheritance_petition").Any(n=>n.Source=="person:"+Person) &&
                !arm.View("region:"+Region).Any(n=>n.Source=="person:"+Person),"An ordinary geographic viewer learned a private court filing.");
            var expected=all?new[]{A,B,C}:new[]{B,C};
            Check(known.Select(n=>n.Values.S("case_id")).OrderBy(s=>s).SequenceEqual(expected.OrderBy(s=>s)) &&
                known.All(n=>n.Status=="received" && n.ReceivedMonth==3 && pending.Any(p=>p.Id==n.Id)),
                "Two case IDs shared the same regional inbox but only actually delivered originals may be read.");
            Check(Personal(arm).Length==3 && expected.All(k=>!arm.State.Domains["public"].Rows.ContainsKey("case/"+k)),
                "Resubmission bypassed withholding or receipt immediately became a hearing.");
            arm.AdvanceTo(120);var filed=arm.State;
            foreach(string k in expected)
            {
                Check(filed.Domains["public"].Rows.ContainsKey("case/"+k),"Missing received case: "+k+"; holder presence="+arm.ReadResidentCoverage(Person).S("authority"));
                var row=filed.Domains["public"].Rows["case/"+k];
                var n=known.Single(note=>note.Values.S("case_id")==k);
                Check(row.S("kind")=="title_review" && row.S("stage")=="filed" && row.S("petition_id")==n.Id &&
                    row.S("holder_binding")==n.Values.S("holder_binding") && row.N("filed_month")==4,
                    "The original CivilJustice filing did not consume this case's actual receipt.");
            }
            var lost=receivedState.SignalPools.Values.Single(n=>n.Values.S("case_id")=="title-review/nanjing-unresolved");
            Check(lost.Status=="received" && lost.ReceivedMonth==3 && receivedState.Accounts["nanjing"].Deaths==0 &&
                filed.Accounts["nanjing"].Deaths==1 && arm.ReadResidentCoverage("nanjing-original-owner").S("authority")=="residence_unresolved" &&
                !filed.Domains["public"].Rows.ContainsKey("case/title-review/nanjing-unresolved"),
                "The court filed despite the original applicant losing verified local presence after receipt.");
            Check(filed.Domains["public"].Rows.ContainsKey("case/"+A)==all,"Case B disclosed, revived or filed case A.");
            arm.AdvanceTo(300);var end=arm.State;
            var rows=end.Domains["public"].Rows;
            Check(rows["case/"+C].S("stage")=="filed" && rows["case/"+C].N("accepted_month")==0 &&
                expected.All(k=>rows["case/"+k].N("awarded")==0 && rows["case/"+k].N("executed")==0) &&
                end.Batches[10].Land[Region].S("title_owner")==Holder && end.Batches[10].Land[Region].N("right_version")==1 &&
                Personal(arm).Length==3,"Expiry, hearing or duplicate mail granted title, paid costs twice, or bypassed revocation.");
            string final=arm.Save();Save(all?"received-M10.mms":"withheld-M10.mms",final);
            Check(Game.Restore(final).Save()==final,"Native replay did not restore the same case outcomes.");
            Console.WriteLine($"{(all?"received":"withheld-A")} sent={pending.Length} actual_receipts={known.Length} filed={expected.Length} " +
                $"A_accepted={(all?rows["case/"+A].N("accepted_month"):0)} B_accepted={rows["case/"+B].N("accepted_month")} " +
                $"revoked_C={rows["case/"+C].S("stage")} holder={Holder} v1");
        }
        Console.WriteLine($"PASS {checks} controlled native title-mail checks.");
    }
}
