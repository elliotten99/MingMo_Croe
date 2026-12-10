using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class LocalShelterChecks
    {
        const string R="lingnan", Local="region:lingnan";
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException("Resident shelter: "+why);}
        static MonthInput Open(bool funds=true,bool feedback=true)
        {
            var i=new MonthInput{Year=1641};i.Opening=Geography.Create(i.Options);i.State=PublicWorks.Initial(i.Opening);
            i.Options.Parameters["outcome_feedback"]=new Record();i.Options.Parameters["outcome_feedback"].Numbers["enabled"]=feedback?1:0;
            foreach(var s in i.Opening.Regions.Values)
            {
                i.Accounts[s.Id]=new Account{Id=s.Id,People=s.People,AbleWorkers=60,QualifiedWorkers=4,QualifiedServiceWorkers=2};
                i.Jurisdictions[s.Id]=new Jurisdiction{Region=s.Id,Controller=s.Controller,LegalPolity=s.LegalPolity,Collector=s.Controller};
            }
            foreach(var p in i.Opening.Polities.Values)i.Accounts["treasury:"+p.Id]=new Account();
            if(funds)
            {
                var n=Notice(i,"paid/1","relief_arrived","treasury:ming",1,2);
                n.Values.Text["polity"]="ming";n.Values.Text["purpose"]="recovery_service";n.Values.Numbers["amount"]=2;
                n.Values.Refs.Add("settled/relief-1");
            }
            return i;
        }
        static Observation Notice(MonthInput i,string id,string topic,string source,int from,int reached)
        {
            var n=new Observation{Id=id,Topic=topic,Source=source,Recipient=Local,Status="received",SourceMonth=from,ReceivedMonth=reached};
            n.Values.Text["region"]=R;n.Values.Numbers["as_of"]=from;i.Known[n.Id]=n;return n;
        }
        static Observation Return(MonthInput i,int from,int reached,long waiting=3,long hosted=0)
        {
            var n=Notice(i,"local-housing/"+from,"regional_return",Local,from,reached);
            var v=n.Values;v.Text["controller"]="ming";v.Numbers["people"]=90;v.Numbers["displaced"]=waiting+hosted;
            v.Numbers["unsheltered"]=waiting;v.Numbers["kin_hosted"]=0;v.Numbers["service_hosted"]=hosted;
            return n;
        }
        static DomainPlan Step(MonthInput i,int m,long actualLabor=0)
        {
            i.Month=m;i.MonthOfYear=(m-1)%12+1;i.Day=m*30;
            var s=new Fact{Topic="region_social_settled",Subject=R};s.Numbers["month"]=m-1;
            s.Numbers["qualified"]=4;s.Numbers["people"]=90;s.Numbers["working_age"]=60;s.Numbers["public_labor_used"]=actualLabor;
            var p=new Fact{Topic="group_pressure",Subject=R};p.Numbers["month"]=m-1;
            i.PreviousFacts["environment"]=new List<Fact>{s,p};
            var result=PublicWorks.Plan(i);i.State=result.State;return result;
        }
        static Record Report(DomainPlan p)=>p.Signals.Single(s=>s.Topic=="local_recovery_return"&&s.Sender==Local&&s.Recipient==Local).Values;
        static Fact Completion(DomainPlan p)=>p.Facts.SingleOrDefault(f=>f.Topic=="local_recovery_completed"&&f.Subject==R);

        static void DelayedAndFunded()
        {
            var i=Open();var original=Return(i,1,3);
            Check(Report(Step(i,2)).N("recovery_need")==0,"county read an undelivered count");
            var cutoff=Report(Step(i,3));
            Check(cutoff.N("recovery_need")==0&&!cutoff.Numbers.ContainsKey("housing_source_month"),"same-month delivery entered the frozen county decision");
            var booked=Report(Step(i,4));Check(booked.N("recovery_need")==3&&booked.N("capacity")==2&&booked.N("hosting_places")==0&&
                i.State.Rows["recovery/"+R].N("credits")==2,"request spent money or became occupancy");
            Return(i,3,4);Step(i,5);
            var checkedReport=Return(i,4,5);var finished=Step(i,6,1);var f=Completion(finished);var v=Report(finished);
            Check(f!=null&&f.N("resident_places")==1&&f.N("labor_month")==5&&f.N("office_hours")==1&&
                f.Refs.Contains(original.Id)&&f.Refs.Contains(checkedReport.Id)&&f.Refs.Contains("settled/relief-1")&&
                v.N("hosting_places")==1&&v.N("reported_service_hosted")==0&&i.State.Rows["recovery/"+R].N("credits")==1,
                "permit lacks original local demand, recheck, staff or actual funding");
            var feedback=Return(i,5,6,2,1);feedback.Values.Text["service_receipt"]="accepted/issue";feedback.Values.Refs.Add("accepted/issue");
            feedback.Values.Numbers["service_admitted"]=1;
            v=Report(Step(i,7));Check(v.N("reported_unsheltered")==2&&v.N("reported_service_hosted")==1&&
                v.N("reported_service_admitted")==1&&v.S("reported_service_receipt")=="accepted/issue"&&v.N("hosting_places")==0&&
                v.N("capacity")==0,"observation minted a duplicate permit");
            var continuing=Return(i,6,7,2,1);continuing.Values.Numbers["service_continued"]=1;
            v=Report(Step(i,8));Check(v.N("reported_service_continued")==1&&v.N("hosting_places")==0,"a continuing stay created another permit");
            Return(i,9,10,2);v=Report(Step(i,11));
            Check(v.N("capacity")==1&&v.N("housing_source_month")==9,"a fresh post-expiry count failed to reopen the queue");
        }

        static void Limits()
        {
            var noCash=Open(false);Return(noCash,1,2);var v=Report(Step(noCash,3));
            Check(v.N("recovery_need")==3&&v.N("capacity")==0&&v.N("hosting_places")==0,"county awarded itself a grant");
            var noWork=Open();Return(noWork,1,2);Step(noWork,3);Return(noWork,2,3);Step(noWork,4);
            Return(noWork,3,4);Check(Completion(Step(noWork,5,0))==null&&noWork.State.Rows["recovery/"+R].N("credits")==2,"absent workers cashed a funded shift");
            var noDesk=Open();Return(noDesk,1,2);Step(noDesk,3);Return(noDesk,2,3);Step(noDesk,4);
            noDesk.Accounts[R].QualifiedServiceWorkers=0;Return(noDesk,3,4);
            Check(Completion(Step(noDesk,5,2))==null&&noDesk.State.Rows["recovery/"+R].N("credits")==2,"absent official signed local places");
            var over=Open();Return(over,1,2);Step(over,3);Return(over,2,3,0);Step(over,4);
            Return(over,3,4,0);Check(Completion(Step(over,5,2))==null,"unsigned stale demand survived actual local recovery");
            var wrong=Open();var n=Return(wrong,1,2);n.Values.Text["controller"]="northwest";
            Check(Report(Step(wrong,3)).N("recovery_need")==0,"other jurisdiction's return made a local application");
            var baseline=Open(true,false);Return(baseline,1,2);v=Report(Step(baseline,3));
            Check(v.N("recovery_need")==0&&!v.Numbers.ContainsKey("reported_unsheltered"),"opt-out changed ordinary reception");
        }
        public static void Run(){DelayedAndFunded();Limits();Console.WriteLine("LocalShelterChecks: delayed need, actual staff/funds and single permit passed");}
    }
}
