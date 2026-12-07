using System;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class RegionalOfficeChecks
    {
        const string R="songjiang";

        static void Need(bool yes,string why)
        { if(!yes)throw new InvalidOperationException("Register: "+why); }

        static MonthInput Open()
        {
            var i=new MonthInput{Options=new WorldOptions{StartYear=1640},Year=1640};
            i.Opening=Geography.Create(i.Options);i.State=PublicWorks.Initial(i.Opening);
            foreach(var r in i.Opening.Regions.Values)
            {
                i.Jurisdictions[r.Id]=new Jurisdiction{Region=r.Id,LegalPolity=r.LegalPolity,Collector=r.Controller,Controller=r.Controller};
                i.Accounts[r.Id]=new Account{Id=r.Id,Silver=r.Silver,People=r.People,QualifiedServiceWorkers=2,AbleWorkers=50};
            }
            foreach(var p in i.Opening.Polities.Values)i.Accounts["treasury:"+p.Id]=new Account{Silver=p.TreasurySilver};
            foreach(var e in i.Opening.Routes.Values)i.RouteRoom[e.Id]=e.Capacity;
            return i;
        }
        static DomainPlan Step(MonthInput i,int m)
        {
            i.Month=m;i.MonthOfYear=(m-1)%12+1;i.Year=1640+(m-1)/12;i.Day=m*30;
            var p=PublicWorks.Plan(i);i.State=p.State;return p;
        }
        static Observation Notice(MonthInput i,string topic,string sender,string receiver,int source)
        {
            var n=new Observation{Id=topic+"/"+sender+"/"+source,BatchId="batch/"+source,Source=sender,Recipient=receiver,
                SourceMonth=source,ReceivedMonth=source+1,Status="received",Topic=topic};
            i.Known[topic+"/"+sender+"/"+receiver]=n;return n;
        }
        static Observation Fiscal(MonthInput i,int source,long people,long births=0,string rid=R)
        {
            var addr="region:"+rid;var s=Notice(i,"regional_assessment_return",addr,addr,source);
            var v=s.Values;var j=i.Jurisdictions[rid];v.Text["region"]=rid;v.Text["collector"]=j.Collector;v.Text["controller"]=j.Controller;
            v.Numbers["as_of"]=source;v.Numbers["people"]=people;v.Numbers["births"]=births;v.Numbers["deaths"]=0;
            v.Numbers["migration_in"]=0;v.Numbers["migration_out"]=0;v.Numbers["register_due"]=5;
            return s;
        }
        static Observation Cash(MonthInput i,int source,long amount)
        {
            var j=i.Jurisdictions[R];var s=Notice(i,"investment_settled","treasury:"+j.Controller,"region:"+R,source);
            s.Values.Text["region"]=R;s.Values.Text["purpose"]="register_review";s.Values.Text["polity"]=j.Controller;
            s.Values.Numbers["amount"]=amount;return s;
        }
        static void CertificateAndCash()
        {
            var i=Open();Step(i,1);var first=Fiscal(i,2,200);var fee=Cash(i,2,2);
            Step(i,2);Need(i.State.Rows["register/"+R].N("spent")==0,"cutoff counted future cash");
            var surveyed=Step(i,3);Need(surveyed.OfficeHoursUsed[R]==1 && surveyed.State.Rows["register/"+R].S("phase")=="surveyed","first session");
            var wait=Step(i,4);Need(wait.OfficeHoursUsed[R]==0 && !wait.Signals.Any(x=>x.Topic=="regional_office_return"),"same population return confirmed itself");
            var second=Fiscal(i,4,201,1);var certified=Step(i,5);var row=certified.State.Rows["register/"+R];
            var own=certified.Signals.Single(s=>s.Topic=="regional_office_return" && s.Recipient=="region:"+R);
            Need(certified.Signals.Count(s=>s.Topic=="regional_office_return")==2 && own.Values.N("registered_people")==200 &&
                own.Values.N("return_month")==2 && own.Values.N("confirmation_month")==4 && own.Values.N("capacity")==3 &&
                own.Values.N("valid_until")>5 && own.Values.Refs.Contains(first.Id) && own.Values.Refs.Contains(second.Id) &&
                own.Values.Refs.Contains(fee.Id),"certificate provenance or bounds");
            Need(row.N("financed")==row.N("credits")+row.N("spent")+row.N("expired") && row.N("spent")==2,
                 "duplicated appropriation or unpaid services");
        }
        static void Constraints()
        {
            var i=Open();Step(i,1);Fiscal(i,2,200);var p=Step(i,3);
            Need(p.Signals.Any(x=>x.Topic=="regional_register_petition") && p.OfficeHoursUsed[R]==0,"unpaid officer worked");
            Cash(i,3,2);i.Accounts[R].QualifiedServiceWorkers=0;
            Step(i,4);Need(i.State.Rows["register/"+R].N("credits")==2,"payment invented a qualified clerk");
            i.Accounts[R].QualifiedServiceWorkers=1;Fiscal(i,4,200);Step(i,5);
            i.Options.Parameters["regional_office"]=new Record();
            i.Options.Parameters["regional_office"].Numbers["certification_enabled"]=0;
            Fiscal(i,5,201,1);Need(!Step(i,6).Signals.Any(s=>s.Topic=="regional_office_return"),"suspended sign-off still certified");
            i.Options.Parameters["regional_office"].Numbers["certification_enabled"]=1;
            Fiscal(i,6,250,1);Need(!Step(i,7).Signals.Any(s=>s.Topic=="regional_office_return") &&
                i.State.Rows["register/"+R].N("unreconciled_month")==7,"unexplained population approved");
            Fiscal(i,7,200,0,"xian");var outer=Step(i,8);
            Need(!outer.Signals.Any(s=>s.Sender=="region:xian" && s.Topic=="regional_register_petition"),"unconfigured region acquired a proven register");
        }
        static void RequestsAndAuthority()
        {
            var i=Open();Step(i,1);Fiscal(i,1,200);var step=Step(i,2);
            var petition=step.Signals.Single(s=>s.Topic=="regional_register_petition" && s.Sender=="region:"+R);
            var reached=Notice(i,petition.Topic,petition.Sender,petition.Recipient,2);reached.Values=petition.Values;
            var next=Step(i,4);Need(next.Flows.Any(f=>f.Purpose=="register_review" && f.Destination==R && f.Silver==2 && f.Basis==reached.Id),
                "authority ignored a reached demand or spent against an unseen one");
            var blocked=Open();blocked.Options.Parameters["regional_office"]=new Record();
            blocked.Options.Parameters["regional_office"].Numbers["funding_enabled"]=0;Step(blocked,1);blocked.Known[reached.Id]=reached;
            Need(!Step(blocked,4).Flows.Any(f=>f.Purpose=="register_review"),"no-funding counterfactual purchased sessions");
            var reset=Open();Step(reset,1);Cash(reset,2,2);Fiscal(reset,2,200);Step(reset,3);
            reset.Jurisdictions[R].Collector="northwest";Fiscal(reset,3,200);
            var r=Step(reset,4).State.Rows["register/"+R];
            Need(r.N("credits")==0 && r.N("expired")==1 && r.N("spent")==1 && r.S("phase")!="certified",
                "a new commission inherited the old commissioned and half-reviewed return");
        }
        public static void Run()
        {
            CertificateAndCash();Constraints();RequestsAndAuthority();Console.WriteLine("RegionalOfficeChecks: 3 groups passed");
        }
    }
}
