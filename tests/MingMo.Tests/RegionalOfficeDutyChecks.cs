using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class RegionalOfficeDutyChecks
    {
        const string R="songjiang",Local="region:songjiang";
        static void Need(bool yes,string why){if(!yes)throw new InvalidOperationException("Register duty: "+why);}
        internal static MonthInput Open()
        {
            var i=new MonthInput{Options=new WorldOptions{StartYear=1640},Year=1640};
            var openingRegions=Geography.Create(i.Options).Regions.Keys.ToArray();
            var population=new Record();population.Numbers["enabled"]=1;
            foreach(string region in openingRegions)population.Numbers["initial_clerical/"+region]=region==R?2:0;
            i.Options.Parameters["population_composition"]=population;
            i.Options.Parameters["regional_office"]=new Record();i.Opening=Geography.Create(i.Options);i.State=PublicWorks.Initial(i.Opening);
            foreach(var r in i.Opening.Regions.Values) {
                i.Accounts[r.Id]=new Account{Id=r.Id,People=r.People,Silver=r.Silver,AbleWorkers=50,QualifiedWorkers=3,QualifiedServiceWorkers=1,ClericalServiceWorkers=1};
                i.Jurisdictions[r.Id]=new Jurisdiction{Region=r.Id,Controller=r.Controller,Collector=r.Controller,LegalPolity=r.LegalPolity};
            }
            foreach(var p in i.Opening.Polities.Values)i.Accounts["treasury:"+p.Id]=new Account{Silver=p.TreasurySilver};
            return i;
        }
        internal static void Observe(MonthInput i,string topic,string sender,int source,string purpose="",long amount=0)
        {
            var o=new Observation{Id=topic+"/"+R+"/"+source+"/"+purpose,Topic=topic,Source=sender,Recipient=Local,
                SourceMonth=source,ReceivedMonth=source+1,Status="received"};
            o.Values.Text["region"]=R;o.Values.Text["controller"]="ming";o.Values.Text["collector"]="ming";
            o.Values.Numbers["as_of"]=source;
            if(topic=="regional_assessment_return") {
                o.Values.Numbers["people"]=200;o.Values.Numbers["register_due"]=3;
                foreach(string k in new[]{"births","deaths","migration_in","migration_out"})o.Values.Numbers[k]=0;
            }else {
                o.Values.Text["polity"]="ming";o.Values.Text["purpose"]=purpose;o.Values.Numbers["amount"]=amount;
                o.Values.Refs.Add("settled/"+purpose);
            }
            i.Known[o.Id]=o;
        }
        internal static DomainPlan Step(MonthInput i,int m,long clerks=-1)
        {
            i.Month=i.MonthOfYear=m;i.Day=m*30;
            var social=new Fact{Topic="region_social_settled",Subject=R};
            social.Numbers["month"]=m-1;social.Numbers["people"]=200;social.Numbers["qualified"]=i.Accounts[R].QualifiedWorkers;
            if(clerks>=0)social.Numbers["clerical_qualified"]=clerks;
            i.PreviousFacts["environment"]=new List<Fact>{social};
            var p=PublicWorks.Plan(i); i.State=p.State;
            p.ClericalHoursUsed.TryGetValue(R,out long used);
            Need(used<=p.OfficeHoursUsed[R]&&used<=i.Accounts[R].ClericalServiceWorkers,"double-booked specialty");
            return p;
        }
        static Fact Fact(DomainPlan p,string topic)=>p.Facts.SingleOrDefault(x=>x.Subject==R && x.Topic==topic);
        static (MonthInput I,DomainPlan P) ThroughSurvey(bool delegateAllowed=true,long clerks=1)
        {
            var i=Open();i.Options.Parameters["regional_office"].Numbers["register_delegation_enabled"]=delegateAllowed?1:0;
            i.Accounts[R].ClericalServiceWorkers=clerks;Step(i,1);
            Observe(i,"regional_assessment_return",Local,1);Observe(i,"investment_settled","treasury:ming",1,"register_review",2);
            return (i,Step(i,3));
        }
        static void CheckChain(bool arrive)
        {
            var (i,p)=ThroughSurvey();
            var surveyed=Fact(p,"regional_register_surveyed");
            Need(surveyed?.S("signer_role")=="commissioned_survey_clerks"&&surveyed.N("clerical_hours")==1&&
                !p.Signals.Any(s=>s.Topic=="regional_office_return"),"a funded local survey needs no principal but cannot certify");
            Observe(i,"regional_assessment_return",Local,3);
            Observe(i,"investment_settled","treasury:ming",2,"commission_review",1);
            i.Options.Parameters["regional_office"].Numbers["registrar_attendance_enabled"]=arrive?1:0;
            p=Step(i,4);var appointed=Fact(p,"register_officer_appointed");
            Need(appointed!=null&&appointed.Refs.Contains(surveyed.Basis)&&appointed.Refs.Contains("settled/commission_review")&&
                Fact(p,"register_officer_reported_for_duty")==null,"appointment lacks a paid distinct mandate and witnessed work");
            p=Step(i,5);Need((Fact(p,"register_officer_reported_for_duty")!=null)==arrive&&
                Fact(p,"regional_register_certified")==null,"approval issued before the check-in had finished");
            Observe(i,"regional_assessment_return",Local,4);
            p=Step(i,6);var certified=Fact(p,"regional_register_certified");var ledger=i.State.Rows["register/"+R];
            if(!arrive) {
                Need(certified==null&&ledger.N("spent")==1&&!p.Signals.Any(s=>s.Topic=="regional_office_return")&&
                    i.State.Rows["desk/"+R].S("appointment_id")==appointed.Basis,"blocking arrival erased survey or conferred signing power");
                return;
            }
            Need(certified?.S("appointment_id")==appointed.Basis&&certified.S("signer_role")=="registrar"&&
                ledger.N("spent")==2&&p.Signals.Count(s=>s.Topic=="regional_office_return"&&
                s.Values.Refs.Contains(appointed.Basis)&&s.Values.N("signer_on_duty_month")==6)==2,"unbacked or prior-period signature");
            i.Accounts[R].Numbers["skill_out/clerical"]=1;
            p=Step(i,7);Need(Fact(p,"registrar_attendance_unconfirmed")!=null&&i.State.Rows["desk/"+R].N("on_duty_month")==0,
                "local qualified replacement inherited a departed cohort's attendance");
        }
        public static void Run()
        {
            CheckChain(true);CheckChain(false);
            RegionalClericalGroupChecks.Run();
            Need(Fact(ThroughSurvey(false).P,"regional_register_surveyed")==null,"funds alone conferred deputy powers");
            Need(Fact(ThroughSurvey(true,0).P,"regional_register_surveyed")==null,"generic credentials became clerical service");
            var (i,p)=ThroughSurvey();Observe(i,"regional_assessment_return",Local,3);p=Step(i,4);
            Need(Fact(p,"register_officer_appointed")==null&&i.State.Rows["register/"+R].N("credits")==1,
                "ordinary register money paid for appointment");
            Console.WriteLine("RegionalOfficeDutyChecks: delegate, witness, funded appointment, delayed duty, signature and blocked cases passed");
        }
    }
}
