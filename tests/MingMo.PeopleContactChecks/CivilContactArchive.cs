using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class CivilContactArchive
{
    const string Rules="71685235e2f44d5f633ac6eb8fbe542f820c84ad2b54b9c217c039bdf0f60f20";
    const string Claim="credit/59/later_jin/joseon", Next="credit/80/later_jin/joseon";
    const string Lender="region:later_jin", Debtor="region:joseon";
    static int checkedCount;
    static void Require(bool ok,string label) { if(!ok)throw new InvalidDataException(label); checkedCount++; }
    static string Hash(string path) {using var input=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();}
    static JsonDocument Read(string path)
    {
        using var file=File.OpenRead(path);
        if(!path.EndsWith(".gz",StringComparison.Ordinal)) return JsonDocument.Parse(file);
        using var unzipped=new GZipStream(file,CompressionMode.Decompress);
        return JsonDocument.Parse(unzipped);
    }
    static string S(JsonElement row,string k)=>row.GetProperty(k).GetString();
    static int N(JsonElement row,string k)=>row.GetProperty(k).GetInt32();
    static ContactActivity Wake(Observation receipt,string address,int month)
    {
        var scope=new ContactScope {Region=address==Debtor?"joseon":"later_jin",Subject=address,Level=ContactLevel.L1,Day=30*month};
        var evidence=ContactWorldEvidence.Received(receipt,address,scope.Day);
        return LocalContactRules.Evaluate(scope,evidence==null?Array.Empty<ContactEvidence>():new[]{evidence}).Activity;
    }

    static void Arm(string dir,bool withheld)
    {
        string arm=withheld?"petition":"normal";
        using var actual=Read(Path.Combine(dir,arm,withheld?"held.json.gz":"normal.json.gz"));
        using var notes=Read(Path.Combine(dir,withheld?"petition/observations.json":"normal-observations.json"));
        var obs=notes.RootElement.GetProperty("selected").Deserialize<Observation[]>(new JsonSerializerOptions{IncludeFields=true});
        Require(S(actual.RootElement,"rules_sha")==Rules && S(notes.RootElement,"source")==Rules,"rule mismatch");
        Require(N(notes.RootElement,"silver")==1899,"custody total");
        var months=actual.RootElement.GetProperty("periods").EnumerateArray().ToDictionary(b=>N(b,"period"));
        var original=months[60].GetProperty("actual_settlements").EnumerateArray()
            .Single(f=>S(f,"Kind")=="loan" && S(f,"Basis")==Claim);
        Require(N(original,"StartMonth")==59 && N(original,"Silver")==2 &&
            S(original,"Origin")=="later_jin" && S(original,"Destination")=="joseon","original private silver");
        foreach(string owner in new[]{Lender,Debtor})
        {
            var inception=obs.Single(o=>o.Topic=="loan_settled" && o.Recipient==owner && o.Values.S("claim")==Claim);
            Require(inception.Source==Debtor && inception.ReceivedMonth==61 && inception.Values.N("principal")==2 &&
                inception.Values.N("due_month")==62 && inception.Values.Refs.Contains(S(original,"Id")),"parties' own principal and maturity");
        }
        var filing=obs.Single(n=>n.Topic=="credit_dispute"&&n.Values.S("claim")==Claim);
        Require(filing.Source==Lender&&filing.Recipient==Debtor&&filing.SourceMonth==63&&filing.DueMonth==64&&
            filing.Status==(withheld?"withheld":"received")&&filing.ReceivedMonth==(withheld?0:64),"petition cut");
        Require(Wake(filing,Debtor,64)==(withheld?ContactActivity.Dormant:ContactActivity.EventDriven),"local filing wake");
        Require(Wake(filing,"person:unidentified-traveller",64)==ContactActivity.Dormant && Wake(filing,Lender,64)==ContactActivity.Dormant,"unaddressed authority");
        var stages=new[]{"filed","accepted","decided","authorized"};
        for(int i=0;i<stages.Length;i++)
        {
            var events=months[65+i].GetProperty("facts").GetProperty("public").EnumerateArray()
                .Where(e=>S(e,"Basis")==Claim&&S(e,"Topic")=="civil_case_"+stages[i]).ToArray();
            Require(events.Length==(withheld?0:1),"court stage "+stages[i]);
            if(!withheld)Require(S(events[0],"Subject")=="joseon"&&S(events[0].GetProperty("Text"),"authority")=="joseon"&&
                events[0].GetProperty("Refs").EnumerateArray().Any(x=>x.GetString()==filing.Id),"jurisdiction and filed source");
        }
        var warrant=obs.SingleOrDefault(n=>n.Topic=="justice_award"&&n.Values.S("claim")==Claim);
        var paid=months[71].GetProperty("actual_settlements").EnumerateArray().Where(f=>S(f,"Basis")==Claim&&S(f,"Kind")=="court_collection").ToArray();
        Require((warrant==null)==withheld && paid.Length==(withheld?0:1),"warrant and actual receipt");
        if(!withheld)Require(warrant.Source==Debtor&&warrant.Recipient==Debtor&&warrant.SourceMonth==68&&warrant.ReceivedMonth==69&&
            warrant.Values.Refs.Contains(filing.Id)&&N(paid[0],"StartMonth")==70&&N(paid[0],"Silver")==2&&
            S(paid[0],"Origin")=="joseon"&&S(paid[0],"Destination")=="later_jin"&&S(paid[0],"Authorization")==warrant.Id,"warrant cannot substitute for actual settlement");
        var returnedWork=months[73].GetProperty("facts").GetProperty("public").EnumerateArray()
            .Where(f=>S(f,"Topic")=="civil_execution_returned" && S(f,"Subject")=="joseon" && S(f,"Basis")==Claim).ToList();
        Require(returnedWork.Count==(withheld?0:1) && (withheld || N(returnedWork[0].GetProperty("Numbers"),"amount")==2),
            "court did not reconcile its own received execution");
        var returned=obs.Where(n=>n.Topic=="court_collection_settled"&&n.Values.S("claim")==Claim).ToArray();
        Require(returned.Length==(withheld?0:2),"separate local returns");
        foreach(string owner in new[]{Lender,Debtor})
        {
            var own=returned.SingleOrDefault(n=>n.Recipient==owner);
            Require(Wake(own,owner,72)==(withheld?ContactActivity.Dormant:ContactActivity.EventDriven),"own repayment wake");
            if(withheld)continue;
            Require(own.Source==Lender&&own.SourceMonth==71&&own.ReceivedMonth==72&&own.Values.N("cumulative_repaid")==2&&
                own.Values.Refs.Contains(S(paid[0],"Id"))&&own.Values.S("authorization")==warrant.Id,"each holder must receive this claim");
            Require(Wake(own,owner,71)==ContactActivity.Dormant&&Wake(own,owner==Debtor?Lender:Debtor,72)==ContactActivity.Dormant,
                "future or other party's receipt");
        }
        Observation Terms(int m)=>obs.Single(n=>n.Topic=="credit_terms"&&n.SourceMonth==m&&n.Source==Lender&&n.Recipient==Debtor);
        Require(Terms(72).Values.N("limit")==0&&Terms(72).Values.N("prior_repaid")==5,"prior month unchanged");
        var first=Terms(73);var latest=Terms(76);
        Require(first.ReceivedMonth==74 && first.Values.N("prior_repaid")== (withheld?5:7)&&
            first.Values.N("overdue")== (withheld?2:0)&&first.Values.N("limit")== (withheld?0:3),"lender's first terms after return");
        var demand=obs.SingleOrDefault(n=>n.Topic=="credit_request"&&n.Source==Debtor&&n.Recipient==Lender&&n.SourceMonth==78);
        Require((demand==null)==withheld,"next borrower decision");
        if(!withheld)Require(demand.ReceivedMonth==79&&demand.Values.N("limit")==3&&latest.ReceivedMonth==77&&
            demand.Values.Refs.Contains(latest.Id)&&demand.Values.Refs.Contains("stat/76/region%3Asoutheast/region%3Ajoseon/regional_offer/"),
            "new request must use a received current quote and actual partner food offer");
        var newLoans=months[81].GetProperty("actual_settlements").EnumerateArray().Where(f=>S(f,"Basis")==Next&&S(f,"Kind")=="loan").ToArray();
        Require(newLoans.Length==(withheld?0:1),"new business count");
        if(!withheld)Require(N(newLoans[0],"StartMonth")==80&&N(newLoans[0],"Silver")==3&&
            S(newLoans[0],"Origin")=="later_jin"&&S(newLoans[0],"Destination")=="joseon","actual subsequent advance");
        Console.WriteLine($"{arm} petition_received={filing.ReceivedMonth} processed_stages={(withheld?0:4)} court_pay_M71={(withheld?0:2)} "+
            $"own_M72={returned.Length} terms_M73={first.Values.N("limit")} request_M78={demand?.Values.N("limit")??0} actual_M81={(withheld?0:3)} silver=1899");
    }
    internal static void Run(string dir)
    {
        var common=Hash(Path.Combine(dir,"normal/before-M63.mms"));
        Require(common=="a72e5f7926df9d1d28943adb61f723c94d7cb296348c64e8e25b500688e7784b"&&
            common==Hash(Path.Combine(dir,"petition/before-M63.mms")),"native common save");
        using var cut=Read(Path.Combine(dir,"petition/intervention.json"));
        Require(S(cut.RootElement,"Id")=="stat/63/region%3Alater_jin/region%3Ajoseon/credit_dispute/credit%2F59%2Flater_jin%2Fjoseon"&&
            S(cut.RootElement,"beforeStatus")=="pending"&&S(cut.RootElement,"afterStatus")=="withheld","exact single intervention");
        Arm(dir,false);Arm(dir,true);
        Console.WriteLine("PASS "+checkedCount+" archived civil contact checks; existing creditor and debtor holdings only");
    }
}
