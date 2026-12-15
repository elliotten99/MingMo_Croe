using System;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class JusticeChecks
    {
        private const string District="xian", Lender="songjiang", Debt="credit/1/songjiang/xian";

        private static void Check(bool value,string reason)
        { if(!value)throw new InvalidOperationException("Justice: "+reason); }

        private static MonthInput Fixture()
        {
            var opts=new WorldOptions();
            var opening=Geography.Create(opts);
            if(opening.Evidence.Count==0)OpeningEvidence.Apply(opening);
            var input=new MonthInput{Opening=opening,Options=opts,State=PublicWorks.Initial(opening)};
            foreach(var r in opening.Regions.Values)
            {
                input.Accounts.Add(r.Id,new Account{AbleWorkers=100,People=r.People,Silver=r.Silver,QualifiedServiceWorkers=2});
                input.Jurisdictions.Add(r.Id,new Jurisdiction{Region=r.Id,Controller=r.Controller,Collector=r.Controller,LegalPolity=r.LegalPolity});
            }
            foreach(var t in opening.Polities.Values)input.Accounts.Add("treasury:"+t.Id,new Account{Silver=t.TreasurySilver});
            foreach(var e in opening.Routes.Values)input.RouteRoom.Add(e.Id,e.Capacity);
            return input;
        }

        private static Observation Add(MonthInput i,string topic,int source,string from="region:xian")
        {
            var n=new Observation{Id=topic+"/"+source+"/"+from,BatchId="batch/"+source,Status="received",Topic=topic,
                Source=from,Recipient="region:"+District,SourceMonth=source,ReceivedMonth=source+1};
            n.Values.Text["region"]=District;n.Values.Numbers["as_of"]=source;i.Known[n.Id]=n;return n;
        }

        private static DomainPlan Run(MonthInput i,int month)
        { i.Month=month;i.Day=month*30;var result=PublicWorks.Plan(i);i.State=result.State;return result; }

        private static Record Case(MonthInput input,string id) { return input.State.Rows["case/"+id]; }

        private static Observation DebtNotice(MonthInput input)
        {
            var n=Add(input,"credit_dispute",2,"region:"+Lender);
            var v=n.Values;v.Text["claim"]=v.Text["observation_key"]=Debt;
            v.Text["asset"]="silver";v.Text["creditor"]=Lender;v.Text["debtor"]=District;
            v.Numbers["principal"]=7;v.Numbers["arrears"]=7;v.Numbers["due_month"]=2;v.Refs.Add("actual-loan-pool");
            return n;
        }

        private static Observation Payment(MonthInput i,string topic,int month,long sum,long amount)
        {
            var n=Add(i,topic,month,topic=="loan_settled"?"region:"+District:"region:"+Lender);
            n.Values.Text["claim"]=Debt;n.Values.Text["debtor"]=District;n.Values.Text["creditor"]=Lender;
            n.Values.Numbers["principal"]=7;n.Values.Numbers["amount"]=amount;n.Values.Numbers["cumulative_repaid"]=sum;
            n.Values.Refs.Add("actual-"+topic+"/"+month);return n;
        }

        private static void Grant(MonthInput input,int month,long units,string purpose="civil_justice")
        {
            string pid=input.Jurisdictions[District].Controller;
            var n=Add(input,"investment_settled",month,"treasury:"+pid);
            n.Values.Text["polity"]=pid;n.Values.Text["purpose"]=purpose;n.Values.Numbers["amount"]=units;
        }

        private static void CreditCase()
        {
            var i=Fixture();var filed=DebtNotice(i);
            Payment(i,"loan_settled",1,0,7);Payment(i,"repayment_settled",3,2,2);
            Grant(i,2,3);
            Run(i,2);Check(!i.State.Rows.ContainsKey("case/"+Debt),"remote claim known early");
            Run(i,3);Check(Case(i,Debt).S("stage")=="filed","filing and hearing collapsed");
            var accepted=Run(i,4);
            Check(Case(i,Debt).S("stage")=="accepted" && accepted.OfficeHoursUsed[District]==1,"no funded hearing");
            var judgment=Run(i,5);
            var c=Case(i,Debt);
            Check(c.S("stage")=="decided" && c.N("awarded")==5 && c.N("executed")==0 &&
                  !judgment.Signals.Any(x=>x.Topic=="justice_award"),"judgment ignored two silver already returned");
            var release=Run(i,6);
            var warrant=release.Signals.Single(s=>s.Topic=="justice_award");
            Check(warrant.Values.N("limit")==5 && warrant.Values.Refs.Contains(filed.Id) && i.State.Rows[District].N("justice_credits")==0,
                  "unsigned order or unspent justice labor");
            var arrived=Add(i,warrant.Topic,6);arrived.Values=warrant.Values;
            Run(i,7);Check(Case(i,Debt).N("executed")==0,"posted/en-route credit treated as repayment");
            var partial=Payment(i,"court_collection_settled",7,5,3);
            partial.Values.Text["authorization"]=arrived.Id;partial.Values.Numbers["cumulative_collected"]=3;
            Run(i,8);Check(Case(i,Debt).N("executed")==3 && Case(i,Debt).S("stage")=="partially_executed","partial enforcement lost");
            Run(i,9);Check(Case(i,Debt).N("executed")==3,"repeated fiscal receipt cleared twice");
            var rest=Payment(i,"court_collection_settled",9,7,2);
            rest.Values.Text["authorization"]=arrived.Id;rest.Values.Numbers["cumulative_collected"]=5;
            Run(i,10);Check(Case(i,Debt).S("stage")=="executed" && Case(i,Debt).N("executed")==5,"final real collection missing");
        }

        private static void Constraints()
        {
            var bare=Fixture();DebtNotice(bare);Payment(bare,"loan_settled",1,0,7);
            Run(bare,3);Run(bare,4);Check(Case(bare,Debt).S("stage")=="filed","unfunded case proceeded");
            Grant(bare,4,3);bare.Accounts[District].QualifiedServiceWorkers=0;Run(bare,5);
            Check(Case(bare,Debt).S("stage")=="filed" && bare.State.Rows[District].N("justice_credits")==3,"cash created certified hours");
            bare.Accounts[District].QualifiedServiceWorkers=1;Run(bare,6);Run(bare,7);
            bare.Options.Parameters["justice"]=new Record();bare.Options.Parameters["justice"].Numbers["execution_enabled"]=0;
            var halted=Run(bare,8);Check(Case(bare,Debt).S("stage")=="decided" && !halted.Signals.Any(s=>s.Topic=="justice_award") &&
                halted.OfficeHoursUsed[District]==0,"disabled enforcement consumed staff or issued order");
            Payment(bare,"repayment_settled",8,7,7);var satisfied=Run(bare,9);
            Check(Case(bare,Debt).S("stage")=="satisfied_with_other_payments" && Case(bare,Debt).N("executed")==0 &&
                  !satisfied.Signals.Any(x=>x.Topic=="justice_award"),"disabled enforcement hid ordinary final payment");
            var paid=Fixture();DebtNotice(paid);Payment(paid,"loan_settled",1,0,7);Grant(paid,2,3);
            Run(paid,3);Run(paid,4);Payment(paid,"repayment_settled",4,7,7);Run(paid,5);
            Check(Case(paid,Debt).S("stage")=="dismissed" && Case(paid,Debt).N("awarded")==0,"already-paid debt adjudicated again");
            var blind=Fixture();DebtNotice(blind);Grant(blind,2,3);Run(blind,3);Run(blind,4);Run(blind,5);
            Check(Case(blind,Debt).S("stage")=="accepted","creditor's unsupported assertion became judgment");
        }

        private static void SharedStaffAndJurisdiction()
        {
            var i=Fixture();DebtNotice(i);Payment(i,"loan_settled",1,0,7);Grant(i,2,6);
            i.Accounts[District].QualifiedServiceWorkers=1;
            Run(i,3);
            i.State.Rows[District].Numbers["backlog"]=2;
            Grant(i,3,2,"commission_review");
            var busy=Run(i,4);
            Check(busy.OfficeHoursUsed[District]==1 && i.State.Rows[District].N("appointments_reviewed")==0,
                  "a credentialed clerk both accepted a case and cleared another office");
            Run(i,5);
            i.Jurisdictions[District].Controller="northwest";
            var referred=Run(i,6);
            Check(!referred.Signals.Any(x=>x.Topic=="justice_award") && Case(i,Debt).S("stage")=="accepted",
                  "new local government enforced the previous office's judgment without review");
            Run(i,7);var signed=Run(i,8).Signals.Single(s=>s.Topic=="justice_award");
            Check(signed.Values.S("jurisdiction")=="northwest" && Case(i,Debt).S("opened_legal_polity")=="ming",
                  "new adjudication erased legal and operational provenance");
            var real=Add(i,"justice_award",8);real.Values=signed.Values;
            Payment(i,"repayment_settled",9,7,7);Run(i,10);
            Check(Case(i,Debt).S("stage")=="satisfied_with_other_payments" && Case(i,Debt).N("executed")==0,
                  "later ordinary settlement was booked as judicial seizure");
        }

        private static void LandCase()
        {
            var i=Fixture();
            var n=Add(i,"inheritance_petition",1);
            var v=n.Values;v.Text["case_id"]=v.Text["observation_key"]="title/xian/1";
            v.Text["from"]="estate:xian:predecessor";v.Text["to"]="estate:xian:successor";v.Text["right_kind"]="title";
            v.Text["parcel_id"]="land/xian/leasehold";v.Numbers["area"]=8;v.Numbers["expected_version"]=1;
            v.Refs.Add("land-source/1");Grant(i,1,3);
            Run(i,2);
            Check(!i.State.Rows.ContainsKey("case/title/xian/1") && i.State.Rows[District].N("justice_spent")==0,
                "an unbound regional petition consumed the court's authority");

            i=Fixture();var policy=i.Options.Parameters["land"]=new Record();
            policy.Numbers[LandTenure.SyntheticRegionalDeathInheritance]=1;
            // Use the actual output of the opt-in land rule, including its existing holders and parcel.
            i.Month=1;i.MonthOfYear=1;i.Year=1644;
            i.Accounts[District].Deaths=i.Opening.Regions[District].N("succession_death_threshold");
            var publicState=i.State;i.State=LandTenure.Initial(i.Opening);
            var petition=LandTenure.Plan(i).Signals.Single(s=>s.Topic=="inheritance_petition" && s.Sender=="region:"+District);
            i.State=publicState;n=Add(i,"inheritance_petition",1);n.Values=petition.Values;v=n.Values;
            string caseId=v.S("case_id");Grant(i,1,3);
            Run(i,2);Run(i,3);Run(i,4);var result=Run(i,5);
            var warrant=result.Signals.Single(s=>s.Topic=="inheritance_warrant");
            var delivered=Add(i,warrant.Topic,5);delivered.Values=warrant.Values;
            var receipt=Add(i,"inheritance_execution_receipt",6);
            receipt.Values.Text["case_id"]=caseId;receipt.Values.Text["from"]=v.S("from");
            receipt.Values.Text["to"]=v.S("to");receipt.Values.Text["parcel_id"]=v.S("parcel_id");
            receipt.Values.Text["result"]="refused";receipt.Values.Text["reason"]="stale_title_version";
            receipt.Values.Numbers["area"]=0;receipt.Values.Refs.Add(delivered.Id);
            Run(i,7);
            Check(Case(i,caseId).S("stage")=="refused" && Case(i,caseId).N("executed")==0,
                  "a rejected local title writ became a transfer");
        }

        private static void PublicMaterials()
        {
            var i=Fixture();
            i.PreviousFacts["nonfarm"]=new System.Collections.Generic.List<Fact>();
            var f=new Fact{Topic="cloth_provided",Subject=District};
            f.Numbers["amount"]=1;i.PreviousFacts["nonfarm"].Add(f);Grant(i,1,3,"route_upkeep");
            Run(i,2);var row=i.State.Rows[District];
            Check(row.N("cloth_received")==1 && row.N("cloth_used")==1 && row.N("cloth_stock")==0 && row.N("works")==1,
                  "upkeep exceeded previous physical cloth");
            i.PreviousFacts["nonfarm"].Clear();Run(i,3);Check(i.State.Rows[District].N("cloth_used")==1,"cloth used twice");
        }

        public static void Run()
        {
            CreditCase(); Constraints(); LandCase(); PublicMaterials(); SharedStaffAndJurisdiction();
            Console.WriteLine("JusticeChecks: 5 groups passed");
        }
    }
}
