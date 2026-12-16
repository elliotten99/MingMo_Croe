using System.Reflection;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Nature;

// Synthetic, closed records only. No employment, receipt, account or hours are
// introduced into a running simulation by this check.
internal static class ArrivalShiftChecks
{
    private const string Region="middle_yangtze", Ticket="controlled/arrival", Task="spinning";
    private const string Business="controlled/work", Skill="controlled/spinning", Payer="private:middle_yangtze:mill";
    private static readonly string Holder="arrival/"+Uri.EscapeDataString(Ticket);

    private static void Check(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException(reason);
    }

    internal static void Run()
    {
        var reader=typeof(World).GetMethod("ReadArrivalWork",BindingFlags.Static|BindingFlags.NonPublic);
        Check(reader!=null,"World has no arrival work read from the closed shift ledger.");
        var s=new WorldState{Month=10,Day=315};
        var cut=new DecisionReadPoint("world","cut/315",315,315,DecisionReadPhase.DayClosed);
        var flow=new FlowPool{Id=Ticket,Kind="migration",Origin="central_plains",Destination=Region,
            Status="settled",People=10,StartMonth=7,DueMonth=8,SettledMonth=8,BatchId="cut/7",Route={"route"},
            PeopleGroups={["qualified"]=4,["qualification_unknown"]=6}};
        s.FlowPools.Add(Ticket,flow);
        foreach(string id in new[]{Region,flow.Origin,Holder,Payer})
            s.Accounts.Add(id,new Account{Id=id,Location=id==flow.Origin?id:Region});
        s.Accounts[Payer].Silver=8;
        var local=s.Accounts[Region];
        local.People=9;
        local.Deaths=1;
        local.Numbers["daily_household_day"]=315;
        local.Numbers["daily_household_consumed"]=local.Numbers["daily_household_need"]=1;
        for(int m=7;m<=10;m++)s.Batches.Add(m,new Batch{Id="cut/"+m,Month=m,CutoffExclusive=m*30});
        s.Batches[7].PostedFlows.Add(Ticket);
        s.Batches[8].SettledFlows.Add(Ticket);
        var group=new Fact{Topic=ResidentArrivalPresence.ArrivalGroupTopic,Subject=Region,Basis="group",
            Text={["ticket"]=Ticket,["origin"]=flow.Origin,["custody"]="arrived"},Refs={Ticket},
            Numbers={["day"]=240,["arrival_month"]=8,["people"]=10,
                ["qualification/qualified"]=4,["qualification/qualification_unknown"]=6}};
        s.Batches[8].Facts.Add(group.Topic,new(){group});
        for(int m=9;m<=10;m++)
        {
            var batch=s.Batches[m];
            int deaths=m==9?1:0;
            batch.OpeningBalances[Region]=new Account{People=9+deaths,Deaths=1-deaths};
            batch.Regions[Region]=new RegionSettlement{Deaths=deaths};
            batch.Facts["environment"]=new(){new Fact{Subject=Region,Topic="region_environment_settled",
                Numbers={["month"]=m,["day"]=m*30,["births"]=0,["deaths"]=deaths}}};
        }

        var terms=new Fact{Topic=AddressedWorkOffer.Topic,Subject=Region,Basis="terms",
            Text={["business_key"]=Business,["recipient"]=Holder,["task"]=Task,["payer"]=Payer,
                ["authority"]="employer",["required_qualification"]=Skill},Refs={"employer"},
            Numbers={["as_of"]=9,["valid_until"]=11,["hours"]=8,["unit_wage"]=1,["spendable"]=8,
                ["terms_version"]=1,["work_day"]=316,["hours_per_applicant"]=2}};
        s.Batches[9].Facts.Add(terms.Topic,new(){terms});
        var notice=new Observation{Id="notice",Source=Payer,Recipient="group:"+Holder,Topic=terms.Topic,
            SourceMonth=9,DueMonth=10,ReceivedMonth=10,Status="received",BatchId="cut/9"};
        foreach(var kv in terms.Text)notice.Values.Text.Add(kv.Key,kv.Value);
        foreach(var kv in terms.Numbers)notice.Values.Numbers.Add(kv.Key,kv.Value);
        notice.Values.Text["offer"]=terms.Basis;
        notice.Values.Text["region"]=Region;
        notice.Values.Refs.Add(terms.Basis);
        s.SignalPools.Add(notice.Id,notice);
        s.Known.Add("known",notice);
        var due=typeof(World).GetMethod("DueArrivalOffers",BindingFlags.Static|BindingFlags.NonPublic);
        Check(due!=null,"No due-date lookup for terms received after arrival verification.");
        bool Scheduled(int day) => ((ILookup<string,Observation>)due.Invoke(null,new object[]{s,day}))[notice.Recipient]
            .Any(n=>n.Id==notice.Id);
        Check(Scheduled(316) && !Scheduled(315) && !Scheduled(317),"Terms did not wait for the original work day.");
        notice.Values.Numbers["work_day"]=317;
        Check(!Scheduled(316) && !Scheduled(317),"Future work was read in advance.");
        notice.Values.Numbers["work_day"]=316;
        notice.Status="withheld";
        Check(!Scheduled(316),"Withheld offer scheduled a work read.");
        notice.Status="received";
        notice.Values.Text["recipient"]="another-holder";
        Check(!Scheduled(316),"One holder could see a different payee's offer.");
        notice.Values.Text["recipient"]=Holder;
        var current=s.Batches[10];
        current.ReachedStatistics.Add(notice.Id);
        var right=new Fact{Topic=AddressedWorkOffer.StandingTopic,Subject=Region,Basis="standing",
            Text={["business_key"]=Business,["ticket"]=Ticket,["recipient"]=Holder,["address"]=notice.Recipient,
                ["task"]=Task,["authority"]="worker",["arrival_group"]=group.Basis,["read_cutoff"]=current.Id,
                ["current_qualification"]=Skill,["qualification_basis"]="recognition",["shift_basis"]="shift",
                ["offer"]=terms.Basis},Numbers={["as_of"]=10,["valid_until"]=11,["available_hours"]=8,["shift_day"]=316},
            Refs={"worker",Ticket,group.Basis,current.Id,"recognition","shift",terms.Basis}};
        current.Facts.Add(right.Topic,new(){right});
        var roster=new DomainState();
        s.Domains.Add("public",roster);
        var intake=ResidentArrivalIntake.OnSettlement(s.Batches[8],flow);

        (ArrivalQualificationEvidence Evidence,PersonActionIntent Intent,string Reason,long ApplicationLimit) Read() =>
            ((ArrivalQualificationEvidence,PersonActionIntent,string,long))reader.Invoke(null,
                new object[]{s,Ticket,current.Id,notice,cut});
        Check(Read().Reason=="no_bound_shift","A group mailbox and standing created a shift.");
        Record Add(string label,int count)
        {
            var source=intake.Slices.Single(a=>a.Labels["qualification"]==label);
            string id="arrival_shift_slice/"+label;
            var row=new Record{Text={["ticket"]=Ticket,["region"]=Region,["source_slice"]=source.Key,
                ["business_key"]=Business,["standing_basis"]=right.Basis,["shift_basis"]="shift",
                ["qualification_basis"]="recognition",["shift_notice"]=notice.Id,["choice"]="trial",
                ["shift_commit"]=cut.CommitId,["shift_world"]=cut.WorldKey,["shift_seen"]=Business,["shift_use"]="Free"},
                Numbers={["shift_day"]=316,["people"]=count,["work_hours"]=5,["care_hours"]=1,
                    ["public_duty_hours"]=1,["committed_hours"]=1,["shift_held_hours"]=0},
                Refs={Ticket,right.Basis,"shift","recognition",notice.Id}};
            roster.Rows.Add(id,row);
            return row;
        }
        var a=Add("qualified",2);
        var b=Add("qualification_unknown",1);
        var success=Read();
        Check(success.ApplicationLimit==2 && success.Intent?.WorkHours==4 && success.Intent.ActorId==Holder &&
            success.Evidence.CarriedLower==0 && success.Evidence.CurrentShift.People==10 &&
            success.Evidence.CurrentShift.Slices.Sum(r=>r.People)==10,
            $"Two locally recognized subsets less one anonymous exit should yield two applications: {success.Reason}.");
        Check(Read().Intent.Id==success.Intent.Id && s.Accounts[Payer].Silver==8,
            "A read duplicated work, changed payment or changed proposal identity.");
        foreach(string field in new[]{"care_hours","public_duty_hours","committed_hours","shift_held_hours"})
        {
            long before=a.N(field);
            a.Numbers[field]++;
            Check(Read().Intent==null,"Double occupation: "+field);
            a.Numbers.Remove(field);
            Check(Read().Intent==null,"Unknown occupancy defaulted to zero: "+field);
            a.Numbers[field]=before;
        }
        foreach(string field in new[]{"ticket","source_slice","standing_basis","shift_basis","shift_notice",
            "business_key","qualification_basis","choice","shift_commit","shift_world","region","shift_seen"})
        {
            string before=a.S(field);
            a.Text[field]="unrelated";
            Check(Read().Intent==null,"Cross-case or unknown eligibility: "+field);
            a.Text[field]=before;
        }
        a.Numbers["shift_day"]--;
        Check(Read().Intent==null,"Stale shift was re-used.");
        a.Numbers["shift_day"]++;
        a.Numbers["people"]=5;
        Check(Read().Intent==null,"A source slice gained people.");
        a.Numbers["people"]=2;
        roster.Rows.Add("arrival_shift_slice/duplicate",a);
        Check(Read().Intent==null,"A duplicate source was counted twice.");
        roster.Rows.Remove("arrival_shift_slice/duplicate");
        var competing=new Record{Text={["ticket"]=Ticket,["source_slice"]=a.S("source_slice"),
            ["business_key"]="other/invitation"},Numbers={["shift_day"]=316}};
        roster.Rows.Add("arrival_shift_slice/other",competing);
        Check(Read().Intent==null,"The same subset could have answered two invitations.");
        competing.Numbers["shift_day"]=317;
        Check(Read().ApplicationLimit==2,"A later shift occupied today's schedule.");
        roster.Rows.Remove("arrival_shift_slice/other");
        a.Numbers["worker_months"]=1;
        Check(Read().Intent==null,"A monthly allocation became hourly evidence.");
        a.Numbers.Remove("worker_months");
        foreach(var (field,value) in new[]{("task","other"),("work","paid"),("pay_basis","already_paid"),
            ("task_eligibility","denied"),("shift_use","PublicDuty")})
        {
            string previous=a.S(field);
            a.Text[field]=value;
            Check(Read().Intent==null,"Conflicting shift evidence was ignored: "+field);
            if(previous=="")a.Text.Remove(field);
            else a.Text[field]=previous;
        }
        b.Text["choice"]="refused";
        Check(Read().ApplicationLimit==1,"A refusal erased another subset or became consent.");
        b.Text["choice"]="trial";
        // The month closes the previous queue before staging its last
        // day's records. An archived row must never revive yesterday's plan.
        s.Day=300;
        local.Numbers["daily_household_day"]=300;
        cut=new DecisionReadPoint("world","cut/300",300,300,DecisionReadPhase.DayClosed);
        foreach(var plan in new[]{a,b})
        {
            plan.Text["shift_commit"]=cut.CommitId;
            plan.Numbers["shift_day"]=301;
        }
        terms.Numbers["work_day"]=notice.Values.Numbers["work_day"]=right.Numbers["shift_day"]=301;
        Check(Read().ApplicationLimit==2,"A valid D300 queue vanished at the month boundary.");
        const BindingFlags methods=BindingFlags.NonPublic|BindingFlags.Static;
        var archive=typeof(World).GetMethod("ArchiveArrivalWorkReads",methods);
        var strip=typeof(World).GetMethod("RemoveArrivalWorkReads",methods);
        var other=new Record();
        roster.Rows.Add("another_domain_row",other);
        archive.Invoke(null,new object[]{roster,current});
        strip.Invoke(null,new object[]{roster});
        var archived=current.Facts["arrival_shift_slice"];
        Check(archived.Count==2 && archived.All(r=>r.Topic=="arrival_shift_slice" && r.Subject==Region &&
            r.S("ticket")==Ticket && r.Refs.Contains(notice.Id)) && roster.Rows.Single().Value==other &&
            Read().Intent==null,"Archived schedules leaked, revived or removed unrelated data.");
        s.Day=315;
        local.Numbers["daily_household_day"]=315;
        cut=new DecisionReadPoint("world","cut/315",315,315,DecisionReadPhase.DayClosed);
        terms.Numbers["work_day"]=notice.Values.Numbers["work_day"]=right.Numbers["shift_day"]=316;
        Add("qualified",2);
        Add("qualification_unknown",1);
        local.People--;
        local.MigrationOut++;
        Check(Read().ApplicationLimit==1,"The current day exit was lost or charged twice.");
        local.Numbers["daily_household_day"]--;
        Check(Read().Intent==null,"Stale daily custody supplied a shift.");
        local.Numbers["daily_household_day"]++;
        current.Facts.Remove(right.Topic);
        Check(Read().Reason=="no_unique_standing","Shift evidence granted its own worker standing.");
        current.Facts.Add(right.Topic,new(){right});
        current.ReachedStatistics.Clear();
        Check(Read().Reason=="unconfirmed_delivery","Shift evidence issued its own letter.");
        s.Accounts.Remove(Holder);
        Check(Read().Reason=="no_bound_payee","Shift evidence issued its own wallet.");
        Console.WriteLine("PASS controlled shift D315 to D316, 3 jointly eligible less 1 anonymous exit, " +
            "2 applications / 4 hours, no assignment or payment. Custody, authority and occupancy controls passed.");
    }
}
