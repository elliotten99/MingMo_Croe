using System;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class ShelterServiceChecks
    {
        private const string Home="district";
        private static void Check(bool value,string description)
        {
            if(!value)throw new InvalidOperationException(description);
        }

        // The public reporting authority and the physical inventory are separate inputs.
        // All allocation, observation and storage decisions here use the production economy.
        private static MonthInput District()
        {
            var i=new MonthInput{Year=1640};
            i.Options.Parameters["building_assets"]=new Record();
            i.Options.Parameters["building_assets"].Numbers["enabled"]=1;
            i.Options.Parameters["outcome_feedback"]=new Record();
            i.Options.Parameters["outcome_feedback"].Numbers["enabled"]=1;
            foreach(string id in new[]{Home,"away"})
            {
                i.Opening.Regions[id]=new RegionSpec{Id=id,People=6,NeedPerMonth=6,Polity="p",LegalPolity="p",Controller="p"};
                i.Accounts[id]=new Account{Id=id,Location=id,People=6,Grain=12,Need=6,AbleWorkers=3};
                i.Jurisdictions[id]=new Jurisdiction{Region=id,Collector="p",Controller="p",LegalPolity="p"};
                i.Assets[id+"/housing"]=new AssetStock{Region=id,Family="housing",Opening=6,Sound=id==Home?0:6,Destroyed=id==Home?6:0,CapacityPerUnit=1};
                i.Assets[id+"/granary"]=new AssetStock{Region=id,Family="granary",Opening=12,Sound=12,CapacityPerUnit=1};
            }
            i.Opening.Polities["p"]=new PolitySpec{Id="p",Seat=Home};
            i.Accounts["treasury:p"]=new Account{Id="treasury:p",Location=Home,Polity="p"};
            i.State=Economy.Initial(i.Opening);
            return i;
        }

        private static Observation Grant(string id,int source,int received,int through,long places)
        {
            var o=new Observation{Id=id,Topic="local_recovery_return",Source="region:"+Home,Recipient="region:"+Home,
                Status="received",SourceMonth=source,ReceivedMonth=received};
            o.Values.Text["region"]=Home;o.Values.Text["controller"]="p";
            o.Values.Text["service_completed_kind"]=places>0?"reception":"none";
            o.Values.Numbers["as_of"]=source;o.Values.Numbers["valid_until"]=through;
            o.Values.Numbers["service_units"]=o.Values.Numbers["hosting_places"]=places;
            if(places>0)o.Values.Refs.Add("completed-reception-shift/"+source);
            return o;
        }

        private static (Fact Balance,Record Report) Settle(MonthInput i,Observation latest=null)
        {
            i.Month++;i.MonthOfYear=i.Month;i.Day=i.Month*30;i.Known.Clear();
            if(latest!=null)i.Known["receipt"]=latest;
            var plan=Economy.Plan(i);i.State=plan.State;
            var b=plan.Facts.Single(f=>f.Topic=="regional_shelter_balance" && f.Subject==Home);
            Check(b.N("people")==b.N("ordinary_housed")+b.N("kin_hosted")+b.N("service_hosted")+b.N("unsheltered")+b.N("other_shortfall"),
                "resident subsets do not sum to the people actually present");
            return (b,plan.Signals.Single(s=>s.Topic=="regional_return" && s.Sender=="region:"+Home && s.Recipient==s.Sender).Values);
        }

        private static void TwoRealBatchesHaveSeparateLimits()
        {
            var i=District();Settle(i);Settle(i);
            var first=Grant("first",1,2,5,2);
            var a=Settle(i,first);Check(a.Balance.N("service_admitted")==2 && a.Balance.N("service_hosted")==2 &&
                a.Balance.N("unsheltered")==4 && a.Report.S("service_receipt")==first.Id && a.Report.Refs.Contains(first.Id),
                "receipt did not place exactly two local residents or reach their local office");
            var b=Settle(i,Grant("no-new-work",2,3,6,0));
            Check(b.Balance.N("service_continued")==2 && b.Balance.N("service_admitted")==0 && b.Balance.N("service_released")==0 &&
                b.Balance.N("service_places_used/first")==2,"new monthly report discarded a still valid occupied place");
            var second=Grant("second",3,4,6,1);
            var c=Settle(i,second);
            Check(c.Balance.N("service_hosted")==3 && c.Balance.N("service_continued")==2 && c.Balance.N("service_admitted")==1 &&
                c.Balance.N("service_places_used/first")==2 && c.Balance.N("service_occupants/second")==1 &&
                c.Report.S("service_receipt")=="second" && c.Report.N("service_places_used/first")==2,
                "two independent public work batches lost their individual limits");
            var d=Settle(i);
            Check(d.Balance.N("service_hosted")==1 && d.Balance.N("service_released")==2 &&
                d.Balance.N("service_places_used/first")==0 && d.Balance.N("service_places_used/second")==1,
                "an expired assignment survived its deadline or removed the other grant");
            var e=Settle(i);
            Check(e.Balance.N("service_released")==1 && e.Balance.N("service_hosted")==0 && e.Balance.N("unsheltered")==6 &&
                i.Accounts[Home].People==6 && i.Accounts[Home].Grain==12,"release removed residents or food");
        }

        private static void RequiresActualLocalReceiptAndAccessibleFood()
        {
            foreach(string condition in new[]{"pending","at-cutoff","same-month-delivery","out-of-jurisdiction","no-completion","wrong-service","no-grain","disabled"})
            {
                var i=District();Settle(i);Settle(i);
                var report=Grant("checked",1,2,5,2);
                if(condition=="pending")report.Status="pending";
                if(condition=="at-cutoff")report.ReceivedMonth=3;
                if(condition=="same-month-delivery")report.ReceivedMonth=report.SourceMonth;
                if(condition=="out-of-jurisdiction")report.Values.Text["controller"]="other";
                if(condition=="no-completion")report.Values.Refs.Clear();
                if(condition=="wrong-service")report.Values.Text["service_completed_kind"]="care";
                if(condition=="no-grain"){i.Assets[Home+"/granary"].Sound=0;i.Assets[Home+"/granary"].Destroyed=12;}
                if(condition=="disabled"){i.Options.Parameters["economy"]=new Record();i.Options.Parameters["economy"].Numbers["shelter_feedback_enabled"]=0;}
                var b=Settle(i,report).Balance;
                Check(b.N("service_hosted")==0 && b.N("service_admitted")==0 && b.N("unsheltered")==6 &&
                    !b.Refs.Contains(report.Id) && i.Accounts[Home].Grain==12,"unavailable local shelter or food consumed under "+condition);
            }
        }

        private static void LocalAndIncomingGroupsShareTheSameCertificate()
        {
            var i=District();Settle(i);Settle(i);
            var report=Grant("one-allocation",1,2,6,2);
            i.Pools.Add(new FlowPool{Id="already-sent",Kind="migration",Origin="away",Destination=Home,Authorization=report.Id,
                People=1,StartMonth=2,DueMonth=4,Status="in_transit"});
            var a=Settle(i,report).Balance;
            Check(a.N("service_admitted")==1 && a.N("service_places_used/"+report.Id)==1,
                "the local office used the incoming cohort's place");
            i.Pools.Clear();
            var b=Settle(i,report).Balance;
            Check(b.N("service_hosted")==1 && b.N("service_admitted")==0,"arrival reopened its used place");
            i.Assets[Home+"/housing"].Sound=6;i.Assets[Home+"/housing"].Destroyed=0;
            var c=Settle(i,report).Balance;
            Check(c.N("service_released")==1 && c.N("service_hosted")==0 &&
                c.N("service_places_used/"+report.Id)==1,"housing recovery erased the completed assignment history");
            i.Assets[Home+"/housing"].Sound=0;i.Assets[Home+"/housing"].Destroyed=6;
            var d=Settle(i,report).Balance;
            Check(d.N("service_hosted")==0 && d.N("service_places_used/"+report.Id)==1,"spent intake capacity was offered again");
        }

        private static void RemainingPlacesCanBeOfferedUntilTheSignedDate()
        {
            var i=District();
            var houses=i.Assets[Home+"/housing"];houses.Opening=10;houses.Sound=10;houses.Destroyed=0;
            Settle(i);Settle(i);
            var g=Grant("spare-funded-places",1,2,5,2);
            var first=Settle(i,g);
            var next=Settle(i,Grant("nothing-new",2,3,6,0));
            Check(first.Report.N("host_places")==3 && next.Report.N("host_places")==3 &&
                i.State.Rows["movement/"+Home].S("hosting_receipt")==g.Id,
                "an unexpired real placement offer was lost with a newer zero-work bulletin");
            Settle(i);var expired=Settle(i);
            Check(expired.Report.N("host_places")==1 && i.State.Rows["movement/"+Home].S("hosting_receipt")=="",
                "expired places were still advertised beyond ordinary receiving capacity");
        }

        private static void AResidentPlaceKeepsItsPurposeThroughExpiry()
        {
            var i=District();var houses=i.Assets[Home+"/housing"];
            houses.Opening=10;houses.Sound=10;houses.Destroyed=0;Settle(i);Settle(i);
            var grant=Grant("one-of-two-reserved",1,2,6,2);
            grant.Values.Numbers["resident_places"]=1;
            var before=Settle(i,grant);
            Check(before.Report.N("host_places")==2 && before.Balance.N("service_hosted")==0,
                "offered the resident-only place in addition to the one general and one ordinary place");
            var after=Settle(i,Grant("no-new-shift",2,3,8,0));
            Check(after.Report.N("host_places")==2,"the protected place became available to migrants after a zero-work bulletin");
            // The accepted inbound movement uses the one public general place. Local
            // housing is then lost; the resident-specific place still serves one resident.
            i.Pools.Add(new FlowPool{Id="one-inbound",Kind="migration",Origin="away",Destination=Home,
                Authorization=grant.Id,People=1,StartMonth=4,DueMonth=6,Status="in_transit"});
            houses.Sound=0;houses.Destroyed=10;
            var local=Settle(i).Balance;
            Check(local.N("service_hosted")==1 && local.N("service_places_used/"+grant.Id)==1,
                "the actual incoming group consumed a place earmarked for local residents");
        }

        public static void Run()
        {
            TwoRealBatchesHaveSeparateLimits();
            RequiresActualLocalReceiptAndAccessibleFood();
            LocalAndIncomingGroupsShareTheSameCertificate();
            RemainingPlacesCanBeOfferedUntilTheSignedDate();
            AResidentPlaceKeepsItsPurposeThroughExpiry();
        }
    }
}
