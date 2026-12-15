using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Nature;

internal static class ArrivalAuthorityChecks
{
    const string Ticket="controlled/arrival", Group="controlled/group", Region="middle_yangtze";
    static void Require(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException(reason);
    }

    internal static void Run()
    {
        var s=ArrivalWorkChecks.ControlledArrival();
        var t=s.FlowPools[Ticket];
        string office="region:"+Region, actor="group:arrival/"+Uri.EscapeDataString(Ticket);
        s.Accounts[t.Origin].Location=t.Origin;
        var local=s.Accounts[Region];
        local.Location=Region; local.People=9; local.Deaths=1;
        for(int m=11;m<=13;m++)
        {
            var b=new Batch{Id="cut/"+m,Month=m,CutoffExclusive=m*30};
            b.OpeningBalances[Region]=new Account{People=9,Deaths=1};
            b.Regions[Region]=new RegionSettlement();
            b.Facts["environment"]=new List<Fact>{new Fact{Topic="region_environment_settled",Subject=Region,
                Numbers={["month"]=m,["day"]=m*30,["births"]=0,["deaths"]=0}}};
            s.Batches.Add(m,b);
        }
        Observation Send(string id,string topic,string from,string to,int month)
        {
            var n=new Observation{Id=id,Topic=topic,Source=from,Recipient=to,BatchId=s.Batches[month].Id,
                SourceMonth=month,DueMonth=month+1,ReceivedMonth=month+1,Status="received"};
            n.Values.Text["region"]=Region; n.Values.Text["ticket"]=Ticket; n.Values.Text["group"]=Group;
            n.Values.Text["business_key"]=n.Values.Text["observation_key"]=Ticket;
            n.Values.Numbers["through_month"]=17; n.Values.Numbers["people"]=9; n.Values.Refs.Add(Ticket);
            s.SignalPools.Add(id,n);
            if(month!=12)s.Batches[month+1].ReachedStatistics.Add(id);
            return n;
        }
        var host=Send("host","migration_arrived","region:"+t.Origin,office,8);
        host.Values.Text["origin"]=t.Origin;host.Values.Text["destination"]=Region;host.Values.Numbers["people"]=10;
        var encounter=Send("encounter",ArrivalVerification.OwnArrivalTopic,office,actor,8);
        encounter.Values.Numbers["people"]=10;encounter.Values.Refs.Add(Group);
        var ask=Send("ask",ResidentArrivalReview.RequestTopic,actor,office,10);
        ask.Values.Text["intent"]="intent";ask.Values.Text["encounter"]=encounter.Id;
        ask.Values.Text["original_request"]=ask.Id; ask.Values.Refs.Add(encounter.Id);
        var work=new Fact{Topic="arrival_verification_performed",Subject=Region,Basis="done",
            Text={["ticket"]=Ticket,["original_request"]=ask.Id},Numbers={["people"]=9,["day"]=360},
            Refs={ask.Id,host.Id,encounter.Id}};
        s.Batches[12].Facts[work.Topic]=new List<Fact>{work};
        var result=Send("result",ArrivalVerification.ResultTopic,office,actor,12);
        result.Values.Text["request"]=result.Values.Text["original_request"]=ask.Id;
        result.Values.Text["response"]="verified"; result.Values.Text["verification"]=work.Basis;
        result.Values.Refs.AddRange(new[]{ask.Id,work.Basis});
        var legacy=s.Batches[13]; s.Batches.Remove(13);
        string key=string.Join("/",new[]{actor,result.Topic,office,Ticket}.Select(Uri.EscapeDataString));
        result.Values.Numbers["sent_day"]=360;
        result.Values.Numbers["due_day"]=result.Values.Numbers["received_day"]=361;
        result.Values.Text["received_commit"]="day/361";
        ArrivalVerificationContact Read()=>ArrivalVerificationContact.Read(s,Ticket,result.Id);
        s.Day=360; s.Month=12;
        s.Known[key]=result;
        Require(Read()==null,"future notice visible");
        s.Day=361;
        local.Numbers["daily_household_day"]=361;
        local.Numbers["daily_household_consumed"]=local.Numbers["daily_household_need"]=1;
        var contact=Read();
        Require(contact?.People==9 && contact.ReceivedDay==361 && contact.VerifiedDay==361 &&
            contact.SentDay==360 && contact.ReceivedCommit=="day/361" && contact.Group==Group,"valid daily result");
        s.Known.Remove(key); Require(Read()==null,"not known"); s.Known[key]=result;
        result.Recipient=office; Require(Read()==null,"regional copy"); result.Recipient=actor;
        result.Values.Text["received_commit"]=""; Require(Read()==null,"no day commit"); result.Values.Text["received_commit"]="day/361";
        result.Values.Text["group"]="other"; Require(Read()==null,"wrong group"); result.Values.Text["group"]=Group;
        s.Batches[11].ReachedStatistics.Remove(ask.Id);
        Require(Read()==null,"no delivered request"); s.Batches[11].ReachedStatistics.Add(ask.Id);
        work.Refs.Remove(host.Id); Require(Read()==null,"no host evidence"); work.Refs.Add(host.Id);
        work.Refs.Remove(ask.Id); Require(Read()==null,"unlinked execution"); work.Refs.Add(ask.Id);
        result.Values.Numbers["through_month"]=12; Require(Read()==null,"expired mandate");
        result.Values.Numbers["through_month"]=17;
        local.MigrationOut++; local.People--;
        Require(Read()?.People==8 && Read()?.ReportedPeople==9,"later departure must not rewrite notice");
        local.MigrationOut--; local.People++;
        Require(ResidentArrivalPresence.Read(s,Ticket,12).HistoricalQualification["qualification_unknown"]==10 &&
            ArrivalWorkContact.Read(s,Ticket,"job","clerical").Reason=="no_bound_payee","verification granted employment");
        result.Values.Numbers.Remove("sent_day"); result.Values.Numbers.Remove("due_day");
        result.Values.Numbers.Remove("received_day"); result.Values.Text.Remove("received_commit");
        s.Month=13;s.Day=390;s.Batches.Add(13,legacy);
        Require(Read()==null,"no legacy settlement");
        legacy.ReachedStatistics.Add(result.Id);
        Require(Read()?.ReceivedDay==390 && Read()?.ReceivedCommit==legacy.Id,"legacy settlement missing");
        Console.WriteLine("Controlled D360 performed, D361 known 9, subsequent departure leaves 8 without changing report. Legacy D390 only with delivery. Unknown qualification 10, no payee.");
    }
}
