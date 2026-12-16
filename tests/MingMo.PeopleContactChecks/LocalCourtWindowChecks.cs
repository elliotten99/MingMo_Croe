using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class LocalCourtWindowChecks
{
    const string Region="steppe", Person="controlled-steppe-holder", Place="controlled/steppe/presence";
    const string Holder="private:steppe:land_title", A="title-review/early", B="title-review/late";
    static int count;
    static void Require(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException(reason);
        count++;
    }

    internal static WorldOptions Options()
    {
        var o=new WorldOptions{StartYear=1644,Seed=0,HistoryEnabled=false};
        o.Parameters[World.DailyHouseholdFoodOption]=new Record { Numbers={["enabled"]=1} };
        o.Parameters[World.DailyPhaseCheckpointOption]=new Record { Numbers={["enabled"]=1} };
        o.Parameters[World.SyntheticResidentCoveragePrefix+Person]=new Record { Text={
            ["source"]="synthetic_opening",["region"]=Region,["household"]="controlled/steppe/household",
            ["presence"]=Place,["contact"]="controlled/steppe/contact"},Numbers={["slot"]=0} };
        foreach(string key in new[]{A,B})
        {
            string deed=ControlledTitleReview.DeedPrefix+key;
            o.Parameters[deed]=new Record { Text={
                ["source"]=ControlledTitleReview.Instrument,["principal"]=Person,["presence"]=Place,
                ["region"]=Region,["holder"]=Holder,["parcel_id"]=Region+"/holding",["right_kind"]="title",["case_id"]=key},
                Numbers={["right_version"]=1,["share"]=3,["from_month"]=1,["through_month"]=18,["revoked_month"]=0} };
            o.Parameters[ControlledTitleReview.RequestPrefix+key]=new Record { Text={
                ["actor"]=Person,["deed"]=deed,["case_id"]=key},Numbers={
                ["send_month"]=key==A?2:3,["transport_lag_months"]=key==A?3:1,["share"]=2} };
        }
        return o;
    }

    static void Write(string dir,string name,string text)
    {
        if(dir==null)return;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir,name),text);
    }

    static void CheckOrdinary()
    {
        var o=new WorldOptions {StartYear=1644,Seed=0,HistoryEnabled=false};
        var ordinary=Game.OpenNew(o);
        ordinary.AdvanceTo(30);
        var s=ordinary.State;
        var parcel=s.Batches[1].Land[Region];
        Require(parcel.S("title_owner")==Holder && parcel.S("operating_holder")!=Holder &&
            parcel.N("right_version")==1 && s.Accounts.ContainsKey(Holder),
            "The ordinary map must have an actual holding and a distinct operating interest.");
        Require(!s.SignalPools.Values.Any(n=>n.Topic=="inheritance_petition" && n.Source.StartsWith("person:",StringComparison.Ordinal)) &&
            !s.Domains["public"].Rows.Keys.Any(k=>k.StartsWith("case/title-review/",StringComparison.Ordinal)),
            "An ordinary holding generated a personal filing without a bound principal.");
    }

    static void CheckStanding(World world,WorldOptions o,Opening opening)
    {
        var current=world.State;
        Require(world.ReadResidentCoverage(Person).S("authority")=="resident_detail","The negative needs an actually present person.");
        // Give the sender the strongest true presence result. It still cannot use an unrelated right.
        bool InPlace(string who,string where,string presence)=>who==Person && where==Region && presence==Place;
        var noDeed=Options();
        foreach(var key in noDeed.Parameters.Keys.Where(k=>k.StartsWith(ControlledTitleReview.DeedPrefix,StringComparison.Ordinal)).ToArray())
            noDeed.Parameters.Remove(key);
        Require(ControlledTitleReview.Proposals(noDeed,opening,current,"standing-test",2,InPlace).Count==0,
            "Commands and resident presence replaced a title instrument.");
        var mismatch=Options();
        mismatch.Parameters[ControlledTitleReview.DeedPrefix+A].Text["holder"]="private:"+Region+":land_heir";
        Require(opening.PrivateHolders.ContainsKey("private:"+Region+":land_heir") &&
            ControlledTitleReview.Proposals(mismatch,opening,current,"standing-test",2,InPlace).Count==0,
            "The distinct standing heir account was treated as current title owner.");
        var noChoice=Options();noChoice.Parameters.Remove(ControlledTitleReview.RequestPrefix+A);
        Require(ControlledTitleReview.Proposals(noChoice,opening,current,"standing-test",2,InPlace).Count==0,
            "A legal holder's instrument was taken as their decision to file.");
        Require(ControlledTitleReview.Proposals(o,opening,current,"standing-test",2,InPlace).Single().Values.S("case_id")==A,
            "The valid case and independent instruction must remain actionable at the same cutoff.");
    }

    internal static Opening OpeningForCases(WorldOptions o)
    {
        var opening=Geography.Create(o);
        const long partition=192;
        long total=opening.Regions.Values.Sum(r=>r.Grain);
        Require(opening.Regions["jianghuai"].Grain>=partition,"Controlled initial store has insufficient grain.");
        opening.Regions["jianghuai"].Grain-=partition;
        opening.Regions[Region].Grain+=partition;
        opening.Metadata.Text["title_window_fixture"]="synthetic opening: 192 original grain units assigned from jianghuai to steppe";
        Require(opening.Regions.Values.Sum(r=>r.Grain)==total,"Opening partition changed total grain.");

        return opening;
    }

    internal static DomainRule[] Rules() => ((IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)
            .Invoke(null,null)).ToArray();

    internal static void Run(string dir)
    {
        CheckOrdinary();
        var o=Options();
        var opening=OpeningForCases(o);
        var rules=Rules();
        var native=new World(opening,o,rules);
        native.AdvanceTo(1);
        native.ChangeResidentCoverage(Person,"controlled/materialize-steppe-holder",1,0,true);
        native.AdvanceTo(30);CheckStanding(native,o,opening);
        native.AdvanceTo(60);
        var early=native.State.SignalPools.Values.Single(n=>n.Source=="person:"+Person);
        Require(early.Values.S("case_id")==A && early.DueMonth==5 && early.Status=="pending","Expected only A in transit.");
        string common=native.Save();Write(dir,"common-M2.mms",common);
        var held=World.Load(common,opening,o,rules);
        held.WithholdStatistic(early.Id,"controlled/withhold-original-A");
        foreach(var arm in new[]{native,held})
        {
            var log=new List<string>{"month\tresident\tdeaths\tleavers\tgrain\tfree_qualified\tcredits\tfinanced\tspent\tA_status\tB_status\tA_filed\tB_filed\tA_accepted\tB_accepted\tproposals"};
            for(int m=3;m<=12;m++)
            {
                arm.AdvanceTo(30*m);
                var s=arm.State;var a=s.Accounts[Region];var office=s.Domains["public"].Rows[Region];
                Record Case(string key)=>s.Domains["public"].Rows.TryGetValue("case/"+key,out var v)?v:new Record();
                var ar=Case(A);var br=Case(B);
                var mail=s.SignalPools.Values.Where(n=>n.Source=="person:"+Person).ToArray();
                string Status(string key)=>mail.SingleOrDefault(n=>n.Values.S("case_id")==key)?.Status??"none";
                bool all=arm==native;
                Require(mail.Length==2 && mail.All(n=>n.Source=="person:"+Person && n.Recipient=="region:"+Region) &&
                    !arm.View("region:"+Region).Any(n=>n.Source=="person:"+Person),"Case sessions were duplicated, misaddressed or exposed.");
                Require(br.N("filed_month")==(m>=5?5:0) && ar.N("filed_month")==(all&&m>=6?6:0) &&
                    br.N("accepted_month")==0 && ar.N("accepted_month")==0 &&
                    office.N("justice_hours")==0 && office.N("justice_spent")==0,"Filing or spending ignored the actual receipt or hearing prerequisites.");
                if(m>=5)
                {
                    var later=mail.Single(n=>n.Values.S("case_id")==B);
                    Require(later.SourceMonth==3 && later.ReceivedMonth==4 && br.S("petition_id")==later.Id,
                        "The later instruction did not produce its own earlier received docket.");
                    if(m>=6 && all)
                        Require(mail.Single(n=>n.Id==early.Id).ReceivedMonth==5 && ar.S("petition_id")==early.Id,
                            "The earlier instruction failed its independent later receipt.");
                }
                Require((m<8?arm.ReadResidentCoverage(Person).S("authority")=="resident_detail":
                    arm.ReadResidentCoverage(Person).S("authority")=="residence_unresolved") &&
                    (m<8?a.Deaths==0:a.Deaths==1), "Could not locate the first cutoff that loses personal custody.");
                if(m==10)Require(office.N("justice_financed")==1 && office.N("justice_credits")==1 && a.QualifiedServiceWorkers==5,
                    "The previously delivered court allowance or actual staffing was lost.");
                Require(s.Batches[m].Land[Region].N("right_version")==1 && s.Batches[m].Land[Region].S("title_owner")==Holder,
                    "A petition or treasury appropriation transferred a land right.");
                log.Add(string.Join("\t",m,arm.ReadResidentCoverage(Person).S("authority"),a.Deaths,a.MigrationOut,a.Grain,
                    a.QualifiedServiceWorkers,office.N("justice_credits"),office.N("justice_financed"),office.N("justice_spent"),
                    Status(A),Status(B),ar.N("filed_month"),br.N("filed_month"),ar.N("accepted_month"),br.N("accepted_month"),
                    string.Join(",",s.Batches[m].PostedFlows.Select(id=>s.FlowPools[id]).Where(x=>x.Destination==Region && x.Kind=="investment").Select(x=>x.Purpose+"="+x.Silver))));
            }
            string label=arm==native?"received":"withheld";
            Write(dir,label+".tsv",string.Join("\n",log)+"\n");
            var end=arm.State;
            var paid=end.FlowPools.Values.Where(f=>f.Kind=="investment" && f.Origin=="treasury:steppe" &&
                f.Destination==Region && f.Purpose=="civil_justice").OrderBy(f=>f.StartMonth).ToArray();
            bool complete=arm==native;
            Require(paid.Length==2 && paid[0].StartMonth==7 && paid[0].SettledMonth==8 && paid[0].Silver==1 &&
                paid[1].StartMonth==10 && paid[1].SettledMonth==11 && paid[1].Silver==(complete?2:1),
                "Treasury dispatch or actual district payment did not match the two independent dockets.");
            var streams=new List<string>{"flow_id\tsent\tsettled\tsilver\tlocal_receipt\tlocal_received\tdemand_basis"};
            foreach(var payment in paid)
            {
                var receipt=end.SignalPools.Values.Single(n=>n.Topic=="investment_settled" && n.Source==payment.Origin &&
                    n.Recipient=="region:"+Region && n.Values.Refs.Contains(payment.Id));
                var demand=end.SignalPools[payment.Basis];
                Require(receipt.Status=="received" && receipt.ReceivedMonth==payment.SettledMonth+1 && receipt.Values.N("amount")==payment.Silver &&
                    demand.Topic=="justice_service_demand" && demand.Source=="region:"+Region && demand.Recipient=="polity:steppe" &&
                    demand.ReceivedMonth<payment.StartMonth && demand.Values.N("units")==payment.Silver,
                    "An actual local receipt or the prior treasury authority behind the payment is missing.");
                streams.Add(string.Join("\t",payment.Id,payment.StartMonth,payment.SettledMonth,payment.Silver,receipt.Id,receipt.ReceivedMonth,payment.Basis));
            }
            Write(dir,label+"-payments.tsv",string.Join("\n",streams)+"\n");
            string final=arm.Save();Write(dir,label+"-M12.mms",final);
            Require(World.Load(final,opening,o,rules).Save()==final,"Native replay changed the individual cases or the funded cash.");
            var rent=end.FlowPools.Values.Where(f=>f.Kind=="rent" && f.Destination==Holder && f.SettledMonth>0).ToArray();
            long rents=rent.Sum(f=>f.Silver);
            Require(rents==2 && !end.FlowPools.Values.Any(f=>f.Kind=="rent" && f.Destination=="person:"+Person),
                "Receipt of private title-holder rent was reclassified as the applicant's own money.");
            Write(dir,label+"-rent.tsv","flow_id\tpayer\tpayee\tsilver\tsettled\n"+
                string.Join("\n",rent.Select(f=>string.Join("\t",f.Id,f.Origin,f.Destination,f.Silver,f.SettledMonth)))+"\n");
            Console.WriteLine($"{label}: B received M4/filed M5; A filed {(complete?"M6":"never")}; M7 paid 1, M10 paid {paid[1].Silver}; "+
                $"authority unresolved M8; qualified staff 5 and court credit 1 at M10; hearings 0; rent received by {Holder} {rents}.");

        }
        Console.WriteLine($"PASS {count} local court window checks.");
    }
}
