using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.LocalContact;
using MingMo.Tests;

internal static class RegisterCaseChecks
{
    const string Region = "songjiang", Local = "region:songjiang";
    static int checkedCount;
    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        checkedCount++;
    }

    sealed class Window
    {
        public readonly MonthInput Input = RegionalOfficeDutyChecks.Open();
        readonly WorldState journal = new WorldState();
        public Window(bool enabled)
        {
            var mode = Input.Options.Parameters["regional_office"];
            mode.Numbers["role_decisions"] = 1; mode.Numbers["case_contact"] = enabled ? 1 : 0;
        }
        public DomainPlan Step(int month, bool staff = true)
        {
            Input.Day = 30 * month; Input.Month = Input.MonthOfYear = month;
            Input.PreviousFacts.Remove("register_contact_delivery");
            if (month > 1)
            {
                var stamp = new Fact { Topic = "world_cut", Basis = "fixture-batch/"+(month-1) };
                stamp.Text["world_key"] = "register-domain-short-check"; stamp.Numbers["version"] = month-1;
                stamp.Numbers["day"] = 30*(month-1); Input.PreviousFacts["world_cut"] = new List<Fact>{stamp};
            }
            var social = new Fact { Topic = "region_social_settled", Subject = Region };
            social.Numbers["month"] = month-1; social.Numbers["people"] = 200;
            social.Numbers["qualified"] = 3; social.Numbers["clerical_service_workers"] = staff ? 1 : 0;
            Input.PreviousFacts["environment"] = new List<Fact>{social};
            if(month >= 3) RegionalOfficeDutyChecks.Observe(Input,"regional_assessment_return",Local,month-2);
            RegisterCaseContact.ProjectDeliveryCuts(Input, journal);
            var p = PublicWorks.Plan(Input); Input.State = p.State;
            journal.Batches[month] = new Batch {Month = month, CutoffExclusive = month*30, Id = "fixture-batch/"+month};
            journal.Batches[month].Facts["public"] = p.Facts;
            return p;
        }
        public void ForkAnswerRead() { journal.Batches[7].Id = "another-branch/7"; }
        public Observation Deliver(Signal signal, int month, bool visible = true)
        {
            var n = new Observation {Topic=signal.Topic, Source=signal.Sender,Recipient=signal.Recipient,
                SourceMonth=checked((int)signal.Values.N("as_of")),ReceivedMonth=month,Status="received",
                Id=signal.Topic+"/"+month,BatchId=journal.Batches[(int)signal.Values.N("as_of")].Id,Values=signal.Values};
            if (visible) { Input.Known[n.Id] = n; journal.Batches[month].ReachedStatistics.Add(n.Id); }
            return n;
        }
        public DomainPlan Start()
        {
            Step(1); RegionalOfficeDutyChecks.Observe(Input,"investment_settled","treasury:ming",1,"register_review",2);
            Step(2); var surveyed=Step(3);
            Check(surveyed.Facts.Any(f=>f.Subject==Region && f.Topic=="regional_register_surveyed" &&
                f.S("signer_role")=="commissioned_survey_clerks"),"original deputy did not perform the survey");
            RegionalOfficeDutyChecks.Observe(Input,"investment_settled","treasury:ming",2,"commission_review",1);
            var appointed=Step(4); var attendance=Step(5);
            Check(appointed.Facts.Any(f=>f.Subject==Region&&f.Topic=="register_officer_appointed") &&
                attendance.Facts.Any(f=>f.Subject==Region&&f.Topic=="register_officer_reported_for_duty"),
                "separate paid appointment and check-in are required");
            return Step(6);
        }
    }

    static void Scenario(string control)
    {
        var env = new Window(control != "off");
        var p = env.Start();
        bool Done(DomainPlan t) => t.Facts.Any(f=>f.Topic=="regional_register_certified" && f.Subject==Region);
        var book = p.State.Rows["register/"+Region];
        var req = p.Signals.SingleOrDefault(s=>s.Topic=="counterparty_request");
        if(control=="off")
        {
            Check(req==null && Done(p) && book.N("spent")==2,"old route changed without case contact");
            return;
        }
        Check(req!=null && !Done(p) && book.N("spent")==1,"request spent a session or did not exist");
        Check(RegisterCaseContact.Authorizes(p.State,"public",req,6) &&
            !RegisterCaseContact.Authorizes(p.State,"economy",req,6) &&
            !RegisterCaseContact.Authorizes(p.State,"public",req,7),"cross-domain or replayed publication");
        Check(RegisterCaseContact.TryLocation(p.State,req.Recipient,out var where) && where==Region &&
            !RegisterCaseContact.TryLocation(p.State,req.Recipient+"/other",out _) &&
            !RegisterCaseContact.TryLocation(p.State,"person:"+Region,out _),"address broadened");
        var forged=new Signal {Topic=req.Topic,Sender=req.Sender,Recipient=req.Recipient,Lag=req.Lag}; forged.Values.Text["reference_id"]="other";
        Check(!RegisterCaseContact.Authorizes(p.State,"public",forged,6),"unrelated invitation authorized");
        var waiting=env.Step(7);
        Check(!Done(waiting) && waiting.Signals.All(s=>s.Topic!="consent_reply"&&s.Topic!="counterparty_request"),"sent is received");
        var n=env.Deliver(req,7,control!="no-request");
        Check(RegisterCaseContact.CanReceive(waiting.State,n,7) && !RegisterCaseContact.CanReceive(waiting.State,n,6),"invalid arrival clock");
        p=env.Step(8,control!="decline");
        var answer=p.Signals.SingleOrDefault(s=>s.Topic=="consent_reply");
        Check(!Done(p) && p.State.Rows["register/"+Region].N("spent")==1,"answer itself worked");
        if(control=="no-request"){Check(answer==null,"answered unseen request"); Console.WriteLine("no-request no reply, register_spent=1");return;}
        Check(answer!=null && answer.Sender==req.Recipient && answer.Recipient==req.Sender &&
            RegisterCaseContact.Authorizes(p.State,"public",answer,8) && answer.Values.Refs.SequenceEqual(new[]{n.Id}),
            "answer lacks original role, receipt or publication");
        Check(answer.Values.S("response")==(control=="decline"?"refused":"accepted"),"respondent's own hours did not govern reply");
        var recorded=p.Facts.Single(f=>f.Topic=="register_contact_answered" && f.Subject==Region);
        Check(recorded.Basis==answer.Values.S("reference_id") && recorded.S("request_receipt")==n.Id &&
            recorded.S("answer_commit")=="fixture-batch/7" && recorded.N("answer_day")==210,
            "answer did not archive the real request delivery and independent read cut");
        p=env.Step(9);
        Check(!Done(p)&&p.Signals.All(s=>s.Topic!="consent_reply"),"undelivered or duplicated response");
        var reply=env.Deliver(answer,9,control!="no-reply");
        if(control=="wrong-fork")env.ForkAnswerRead();
        if(control=="wrong-sent")reply.BatchId="other-batch/8";
        if(control=="wrong-receipt")reply.Values.Refs[0]="unrelated-request-delivery";
        if(control=="wrong-case")reply.Values.Text["business_key"]="other";
        if(control=="lost-role")env.Input.Accounts[Region].Numbers["skill_out/clerical"]=1;
        long seats=env.Input.Accounts[Region].QualifiedServiceWorkers;
        if(control=="deferred-work")env.Input.Accounts[Region].QualifiedServiceWorkers=0;
        p=env.Step(10);
        bool performed=control=="perform";
        Check(Done(p)==performed && p.State.Rows["register/"+Region].N("spent")==(performed?2:1),"unearned certification or silent lost completed work");
        if(control=="deferred-work")
        {
            env.Input.Accounts[Region].QualifiedServiceWorkers=seats;
            p=env.Step(11);
            Check(Done(p) && p.State.Rows["register/"+Region].N("spent")==2 &&
                p.State.Rows["register_contact/"+Region].N("proceed_month")==11,
                "an earlier valid acceptance could not be used when a real session became available");
            Console.WriteLine("deferred-work M10 seats=0 signed=False spent=1; M11 signed=True spent=2");
            return;
        }
        if(performed)
        {
            var result=p.Facts.Single(f=>f.Subject==Region&&f.Topic=="regional_register_certified");
            Check(result.S("register_contact_proceed").Length>0 && result.Refs.Contains(result.S("register_contact_proceed")) &&
                result.S("register_contact_proceed")!=result.S("role_intent"),"missing independent surveyor continuation");
            Check(result.Refs.Contains(reply.Id) && result.S("register_contact_case")==req.Values.S("business_key") &&
                result.N("clerical_hours")==1 && p.OfficeHoursUsed[Region]>=1 && p.ClericalHoursUsed[Region]>=1,"missing actual signed work/fee/received reply");
            Check(!RegisterCaseContact.CanReceive(p.State,n,10),"completed case still receives");
            Check(env.Step(11).State.Rows["register/"+Region].N("spent")==2,"completion replay spent twice");
        }
        Console.WriteLine(control+" request=M6 reply="+answer.Values.S("response")+" signed="+Done(p)+" register_spent="+p.State.Rows["register/"+Region].N("spent"));
    }

    internal static void Run()
    {
        foreach(var mode in new[]{"off","perform","no-request","no-reply","decline","wrong-case","lost-role","wrong-fork","wrong-sent","wrong-receipt","deferred-work"})Scenario(mode);
        Console.WriteLine("PASS "+checkedCount+" register contact checks (PublicWorks.Plan, controlled delivered inputs)");
    }
}
