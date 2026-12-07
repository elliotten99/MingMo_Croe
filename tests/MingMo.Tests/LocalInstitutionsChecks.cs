using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class LocalInstitutionsChecks
    {
        const string R="songjiang";
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException("Local institutions: "+why);}

        static MonthInput Start()
        {
            var i=new MonthInput{Year=1640};i.Options.StartYear=1640;i.Opening=Geography.Create(i.Options);
            i.State=PublicWorks.Initial(i.Opening);
            foreach(var s in i.Opening.Regions.Values)
            {
                i.Jurisdictions[s.Id]=new Jurisdiction{Region=s.Id,LegalPolity=s.LegalPolity,Controller=s.Controller,Collector=s.Controller};
                i.Accounts[s.Id]=new Account{Id=s.Id,People=s.People,AbleWorkers=50,QualifiedWorkers=4,QualifiedServiceWorkers=2};
            }
            foreach(var s in i.Opening.Polities.Values)i.Accounts["treasury:"+s.Id]=new Account();
            return i;
        }

        static Observation Notice(MonthInput i,string topic,string source,int month)
        {
            var n=new Observation{Id=topic+"/"+source+"/"+month,Recipient="region:"+R,Source=source,SourceMonth=month,
                ReceivedMonth=month+1,Status="received",Topic=topic,BatchId="batch/"+month};
            n.Values.Text["region"]=R;n.Values.Text["polity"]="ming";n.Values.Numbers["as_of"]=month;
            i.Known[n.Id]=n;return n;
        }

        static Fact F(string topic,int month,params (string key,long value)[] amounts)
        {
            var f=new Fact{Topic=topic,Subject=R,Basis=topic+"/"+month}; f.Numbers["month"]=month;
            foreach(var a in amounts)f.Numbers[a.key]=a.value;return f;
        }

        static DomainPlan Step(MonthInput i,int m,long labor=0,long care=0,long arrival=0,long damage=0,long risk=0,long stock=0,long cloth=0,long pupils=0)
        {
            i.Month=m;i.MonthOfYear=(m-1)%12+1;i.Day=m*30;
            i.PreviousFacts["environment"]=new List<Fact>{
                F("region_social_settled",m-1,("working_age",60),("people",100),("care_waiting",care),("migration_in",arrival),
                    ("public_labor_used",labor),("care_workers",2),("new_qualifications",m==2?2:0),("qualified",4),("teachers",pupils>0?1:0),("students",pupils)),
                F("group_pressure",m-1,("people_at_risk",risk),("distress_months",risk>0?3:0),("recovery_backlog",damage))};
            i.PreviousFacts["nonfarm"]=new List<Fact>{
                F("regional_supplies_delivered",m-1,("building_material",stock),("tools",stock),("medicine",13)),
                F("cloth_provided",m-1,("amount",cloth))};
            var p=PublicWorks.Plan(i);i.State=p.State;return p;
        }

        static Fact Completed(DomainPlan p){return p.Facts.SingleOrDefault(f=>f.Topic=="local_recovery_completed" && f.Subject==R);}
        static Record Report(DomainPlan p)
        {return p.Signals.Single(s=>s.Topic=="local_recovery_return" && s.Sender=="region:"+R && s.Recipient==s.Sender).Values;}

        static void RealCare()
        {
            var i=Start();var cash=Notice(i,"relief_arrived","treasury:ming",1);
            cash.Values.Numbers["amount"]=2;cash.Values.Text["purpose"]="recovery_service";cash.Values.Refs.Add("settled/pool");
            var p=Step(i,2,care:8);Check(Completed(p)==null && p.State.Rows[R].N("public_labor")==2,"arrived cash completed care before the shift");
            Step(i,3,care:8);var q=Step(i,4,labor:1,care:8);
            var f=Completed(q);var book=q.State.Rows["recovery/"+R];
            Check(f.N("care_units")==1 && f.N("workers_used")==1 && f.N("labor_month")==3 && f.Refs.Contains("settled/pool") &&
                book.N("financed")==2 && book.N("credits")==1 && book.N("spent")==1,"cash, real people or cutoff drift");
            Check(q.Signals.Count(s=>s.Topic=="local_recovery_return" && s.Sender=="region:"+R)==2 &&
                Report(q).N("service_units")==1,"county and current authority did not get limited reports");
            var stopped=Start();stopped.Options.Parameters["local_recovery"]=new Record();stopped.Options.Parameters["local_recovery"].Numbers["service_enabled"]=0;
            stopped.Known[cash.Id]=cash;Step(stopped,2,care:8);Step(stopped,3,care:8);
            Check(Completed(Step(stopped,4,labor:4,care:8))==null && stopped.State.Rows["recovery/"+R].N("credits")==2,"unrequested labor cashed a real grant");
            var food=Start();cash.Values.Text["purpose"]="food_relief";food.Known[cash.Id]=cash;Step(food,2,care:8);
            Check(food.State.Rows["recovery/"+R].N("credits")==0,"ordinary relief bought another service");
        }

        static void SuppliesAndSpace()
        {
            var i=Start();Step(i,2,damage:9,stock:2);Step(i,3,damage:9);
            var p=Step(i,4,labor:3,damage:9);var f=Completed(p);var r=p.State.Rows["recovery/"+R];
            Check(f.N("reconstruction_units")==2 && f.N("tools_used")==2 && f.Refs.Contains("regional_supplies_delivered/1") && !f.Refs.Contains("regional_supplies_delivered/3") && r.N("building_material")==0 &&
                r.N("building_material_received")==r.N("building_material_used") && !r.Numbers.ContainsKey("medicine"),"repair used another district's or unissued stores");
            Check(Completed(Step(i,5,labor:3,damage:9))==null,"two overlapping shifts reused materials");
            var locked=Start();Step(locked,2,damage:9,stock:2);Step(locked,3,damage:9);
            locked.Options.Parameters["local_recovery"]=new Record();locked.Options.Parameters["local_recovery"].Numbers["material_issue_enabled"]=0;
            Check(Completed(Step(locked,4,labor:2,damage:9))==null && locked.State.Rows["recovery/"+R].N("tools")==2,
                "voluntary labor drew public materials without the storekeeper's permission");
            var home=Start();Step(home,2,arrival:3,cloth:2);Step(home,3);
            var built=Step(home,4,labor:2);var s=Report(built);
            Check(s.N("hosting_places")==2 && Completed(built).N("cloth_used")==2 && Completed(built).Refs.Contains("cloth_provided/1") &&
                built.State.Rows[R].N("cloth_stock")==0,"new admissions capacity lacked staff and clothed places");
            Check(Report(Step(home,5,labor:0)).N("hosting_places")==0,"a later report certified the same place again");
        }

        static void PetitionSchoolAndCredentials()
        {
            var i=Start();var n=Notice(i,"regional_recovery_assessment","region:"+R,1);
            n.Values.Text["stage"]="recovered";n.Values.Numbers["source_period"]=1;
            var a=Step(i,2,care:8,risk:4,cloth:3,pupils:4);
            Check(Report(a).N("review_pending")==1 && a.State.Rows[R].N("public_labor")==0 &&
                a.State.Rows[R].N("eligible_candidates")==2,"a contested report controlled local spending or manufactured credentials");
            i.Accounts[R].QualifiedServiceWorkers=0;
            Check(Report(Step(i,3,care:8,risk:4,pupils:4)).N("review_pending")==1,"review bypassed the staffing limit");
            i.Accounts[R].QualifiedServiceWorkers=1;
            var resolved=Step(i,4,care:8,pupils:4);
            Check(resolved.OfficeHoursUsed[R]==1 && resolved.Facts.Any(f=>f.Topic=="local_review_resolved" && f.Basis==n.Id) &&
                resolved.State.Rows[R].N("public_labor")==1 && Report(resolved).S("school_choice")=="preserve_teaching","review and school held no distinct authority");
            var noSchool=Start();Step(noSchool,2,care:8,cloth:3);
            Check(noSchool.State.Rows[R].N("public_labor")==3,"the same workers were promised to both teaching and aid");
        }

        static void ExaminationPrecedesAppointment()
        {
            var i=Start();i.State.Rows[R].Numbers["backlog"]=1;
            var fee=Notice(i,"investment_settled","treasury:ming",1);fee.Values.Numbers["amount"]=2;
            fee.Values.Text["purpose"]="commission_review";fee.Values.Refs.Add("settled/exam-fees");
            var exam=Step(i,2);var result=exam.Facts.Single(f=>f.Topic=="local_qualification_examined"&&f.Subject==R);
            Check(exam.OfficeHoursUsed[R]==1 && exam.AdminBonus[R]==0 && exam.State.Rows["selection/"+R].N("passed")==1 &&
                result.Refs.Contains("settled/exam-fees"),"qualification immediately conferred an appointment");
            i.Accounts[R].QualifiedServiceWorkers=0;Check(Step(i,3).AdminBonus[R]==0,"a missing appointment board confirmed an appointment");
            i.Accounts[R].QualifiedServiceWorkers=1;var hired=Step(i,4);var appointment=hired.Facts.Single(f=>f.Topic=="local_officers_appointed");
            Check(appointment.Basis==result.Basis && appointment.Refs.Contains("settled/exam-fees") && hired.AdminBonus[R]==1 &&
                hired.State.Rows[R].N("backlog")==0 && hired.State.Rows["selection/"+R].N("spent")==2,"appointment ignored the exam, payment or opening");
            var empty=Start();empty.State.Rows[R].Numbers["backlog"]=1;Step(empty,2);var noFee=Step(empty,3);
            Check(noFee.AdminBonus[R]==0 && noFee.State.Rows[R].N("eligible_candidates")==2,"unfunded education granted office");
        }

        static void VoluntaryWorkAndPaidReplacement()
        {
            var i=Start();Step(i,2,care:9,risk:5,cloth:6);
            var cash=Notice(i,"relief_arrived","treasury:ming",2);cash.Values.Text["purpose"]="recovery_service";
            cash.Values.Numbers["amount"]=2;cash.Values.Refs.Add("settled/recovery-wages");
            var held=Step(i,3,care:9,risk:5);var association=held.State.Rows["recovery/"+R];
            Check(held.Facts.Any(f=>f.Topic=="mutual_service_withheld" && f.Subject==R) && association.N("volunteer_hours_declined")==3 &&
                association.N("substitute_hours_requested")==1 && held.State.Rows[R].N("public_labor")==1,"volunteers under strain did not constrain the real future call");
            Step(i,4,care:9,risk:5);var work=Step(i,5,care:9,risk:5,labor:1);var paid=Completed(work);
            Check(paid.N("substitutes_worked")==1 && paid.N("grant_sessions")==1 && paid.Refs.Contains("settled/recovery-wages") &&
                work.Facts.Any(f=>f.Topic=="mutual_service_resumed"),"replacement work bypassed actual labor, fee or continued withholding");
            var unfunded=Start();Step(unfunded,2,care:9,risk:5,cloth:6);
            var refused=Step(unfunded,3,care:9,risk:5);
            Check(refused.State.Rows[R].N("public_labor")==0,"unpaid replacements materialized");
            var grain=Notice(unfunded,"trade_received","region:suzhou",3);grain.Values.Text["destination"]=R;
            grain.Values.Numbers["grain"]=2;grain.Values.Refs.Add("actual/grain-arrival");
            var returned=Step(unfunded,4,care:9,risk:5);
            Check(returned.State.Rows[R].N("public_labor")>0 && returned.Facts.Any(f=>f.Topic=="mutual_service_resumed" &&
                f.Basis==grain.Id && f.Refs.Contains("actual/grain-arrival")),"an arrived food shipment did not restore voluntary work");
            var alternate=Start();alternate.Options.Parameters["local_recovery"]=new Record();
            alternate.Options.Parameters["local_recovery"].Numbers["mutual_refusal_enabled"]=0;
            Step(alternate,2,care:9,risk:5,cloth:6);
            Check(Step(alternate,3,care:9,risk:5).State.Rows[R].N("public_labor")==3,"the refusal switch changed local capacity elsewhere");
        }

        public static void Run(){RealCare();SuppliesAndSpace();PetitionSchoolAndCredentials();ExaminationPrecedesAppointment();VoluntaryWorkAndPaidReplacement();Console.WriteLine("LocalInstitutionsChecks: 5 groups passed");}
    }
}
