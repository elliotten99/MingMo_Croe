using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // Linked with Core to exercise the private clearing boundaries, including
    // withdrawal after reservation. No test accessors are shipped with World.
    public sealed partial class World
    {
        private const string Site="jianghuai";

        private static void RequireWage(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException(message);
        }

        private static World Fixture(bool direct=true,bool daily=false)
        {
            var w=Game.OpenWorld(new WorldOptions {StartYear=1627,Seed=0,
                Parameters={["earned_livelihood"]=new Record {Numbers={
                    ["worker_group_delivery_enabled"]=direct?1:0,["worker_payment_day_delivery_enabled"]=daily?1:0}}}});
            w.AdvanceToSecond(1);
            var s=w.state;
            s.Month=2;s.Day=89;
            var shop=s.Accounts[Site];
            shop.NonfarmWorkers=1;shop.Cloth=shop.Yarn=0;shop.Fiber=1;
            shop.Silver=80;shop.WorkingCapital=0;shop.Grain=2000;
            var local=w.reservedDay.Rows["local/"+Site];
            local.Numbers["house_present_light"]=local.Numbers["house_care_pool"]=2;
            local.Numbers["house_care_hold"]=local.Numbers["canal_today"]=0;
            RequireWage(w.CanSignToday(w.reservedDay,Site),"fixture lacks a signing opportunity");
            return w;
        }

        private MonthInput InputFor(WorldState d,int month) => new MonthInput {Month=month,Day=30*month,
            Options=options,Opening=opening,Accounts=WorldSave.Copy(d.Accounts)};

        private List<WageReservation> BookShift(WorldState d,bool willing)
        {
            var i=InputFor(d,3);
            i.State.Row(Site).Numbers["labor_requested"]=1;
            var labor=new DomainPlan();
            labor.Facts.Add(new Fact {Topic="private_wage_labor_available",Subject=Site,Basis="labor",
                Text={["worker_group"]=WageGroup,["task"]=WageTask},
                Numbers={["as_of"]=3,["workers"]=willing?1:0}});
            var jobs=ReservePrivateWork(d,i,labor,new Dictionary<string,IndustryCapacity>
                {{Site,IndustryCapacity.For(i,Site)}},state);
            RequireWage(i.Accounts[Site].Silver==d.Accounts[Site].Silver,"view diverged from cash");
            return jobs;
        }

        private void CheckDeposit(string change,bool allow)
        {
            var shop=state.Accounts[Site];
            if(change=="absent")reservedDay.Rows["local/"+Site].Numbers["house_present_light"]=0;
            if(change=="impostor")Participant(reservedDay,Site,"steward",1,90).Text["id"]="elsewhere";
            if(change=="due")
            {
                var land=state.Domains["land"];
                land.Rows.Add("rent/lease",new Record {Text={["payer"]=Site,["payee"]="private:"+Site+":land_title",
                    ["region"]=Site},Numbers={["assessed"]=80,["due"]=2}});
                RegisterRents(state,new DomainPlan {State=land});
                RequireWage(DueCash(state,Site,3)>=80,"missing matured rent");
            }
            if(change=="remittance" || change=="wrong buyer")
            {
                var note=new Observation {Id="income",Topic="fiber_paid",Source="region:songjiang",
                    Recipient="region:"+Site,Status="received",SourceMonth=1,ReceivedMonth=2,
                    Values=new Record {Text={["origin"]=Site,["destination"]="songjiang"},
                        Numbers={["silver"]=1,["fiber"]=1},Refs={"payment"}}};
                state.SignalPools.Add(note.Id,note);
                state.FlowPools.Add("payment",new FlowPool {Id="payment",Kind="payment",Status="settled",
                    Destination=Site,Origin=change=="remittance"?"songjiang":"guanzhong",UnderlyingFiber=1,Silver=1});
                shop.Numbers[CottonIncome+note.Id]=1;
            }
            var d=Draft();
            var jobs=BookShift(d,change!="release");
            RequireWage(jobs.Count==(allow?1:0) && d.Accounts[Site].Silver==(allow?79:80),"wrong escrow");
            if(!allow)return;
            if(change=="remittance")RequireWage(jobs.Single().Funds.ContainsKey("income"),"wrong source");
            reservedDay.Rows["local/"+Site].Numbers["house_present_light"]=0;
            var journal=new List<Fact>();
            SettlePrivateWork(d,jobs,journal);
            long paid=change=="release"?0:1;
            RequireWage(d.Accounts[Site].Silver==80-paid && d.Accounts[WageHolder(Site)].Silver==paid,
                "loss of signer disturbed prior wages or refund");
        }

        private void CheckGroup(string change,bool allow)
        {
            var d=Draft();
            var payroll=new Batch {Month=3,Id="pay",CutoffExclusive=90};
            var journal=payroll.Facts["settlement"]=new List<Fact>();
            // Start each delivery mode from the same already settled shift.
            var employer=UsesDailyWagePayment?Fixture():this;
            employer.SettlePrivateWork(d,employer.BookShift(d,true),journal);
            var holder=d.Accounts[WageHolder(Site)];
            RequireWage(holder.Silver==1,"missing pay");
            state.Batches[3]=payroll;
            Observation receipt=null;
            if(UsesDailyWagePayment)
            {
                holder.Numbers[WageGroupCustody.Unspent]=1;
                state.Accounts[holder.Id]=WorldSave.Copy(holder);
                state.Month=3;state.Day=90;
                PublishDailyWagePayments(state,payroll);
                List<Observation> updates=null;
                StageDailyWagePaymentMail(90+LocalHandoverDays,state,ref updates);
                receipt=updates.Single();
                state.SignalPools[receipt.Id]=receipt;
            }
            var previous=state.Batches[4]=new Batch {Month=4,Id="closed",CutoffExclusive=120};
            previous.Regions[Site]=new RegionSettlement {Need=1,Consumed=0};
            state.Month=4;state.Day=149;
            var quoteInput=InputFor(d,3);
            var quotes=new DomainPlan();
            PrivateEmployment.QuoteWorkerFood(quoteInput,quotes,Site,1000);
            PrivateEmployment.OfferWorkerFood(quoteInput,quotes);
            payroll.Facts["economy"]=quotes.Facts;
            var mail=new Observation {Id="stat/offer",Topic="worker_food_offer",Status="received",BatchId=payroll.Id,
                Source="region:"+Site,Recipient=WorkerFoodInbox(Site),SourceMonth=3,ReceivedMonth=4,
                Values=quotes.Signals.Single().Values};
            mail.Values.Numbers["post_sent_day"]=90;
            mail.Values.Numbers["post_received_day"]=100;
            mail.Values.Numbers["post_readable_day"]=101;
            string key=Key(mail.Recipient,mail.Topic,mail.Source,"");
            state.Known[key]=state.SignalPools[mail.Id]=mail;
            var input=InputFor(d,5);
            input.Known[key]=WorldSave.Copy(mail);
            input.State.Row("wage-choice/"+Site).Numbers["month"]=4;
            input.State.Row("region/"+Site).Numbers["last_month"]=4;
            input.State.Row("region/"+Site).Numbers["hunger_shortfall"]=1;
            var market=new DomainPlan();
            PrivateEmployment.QuoteWorkerFood(input,market,Site,1000);
            var natural=new DomainPlan();
            natural.Regions[Site]=new RegionSettlement {Need=1};
            WageLivelihoodRules.Plan(input,natural);
            ChooseWorkerGroupFood(input,natural);
            RequireWage(natural.Facts.Any(f=>f.Topic=="worker_food_bid"),"missing group request");
            var batch=new Batch {Month=5,CutoffExclusive=150,OpeningBalances=WorldSave.Copy(d.Accounts)};
            batch.OpeningBalances[Site].Numbers[MonthOpeningGrain]=2000;
            string topic=WorkerGroupDelivery?"wage_group_food_decision":"worker_food_choice";
            if(change=="unpaid notice")receipt.Status="pending";
            if(change=="wrong day")natural.Facts.Single(f=>f.Topic==topic).Numbers["read_day"]=151;
            if(change=="wrong purpose")natural.Facts.Single(f=>f.Topic=="worker_food_bid").Text["purpose"]="other";
            if(change=="no choice")natural.Facts.RemoveAll(f=>f.Topic==topic);
            if(change=="wrong group")natural.Facts.Single(f=>f.Topic==topic).Text["holder"]="another";
            if(change=="wrong quote")quotes.Facts.Single().Text["buyer"]="another";
            if(change=="unread")mail.Values.Numbers["post_readable_day"]=151;
            if(change=="reserved")holder.WorkingCapital=1;
            if(change=="spent")batch.OpeningBalances[holder.Id].Numbers[WageGroupCustody.Unspent]=0;
            reservedDay.Rows["local/"+Site].Numbers["house_present_light"]=0;
            SettleWorkerFood(d,batch,natural,market);
            long bought=allow?1:0;
            RequireWage(holder.Grain==bought && holder.Silver==1-bought && d.Accounts[Site].Silver==79+bought &&
                d.Accounts[Site].Grain==2000-bought,"wrong group purchase");
        }

        private void CheckTrial(string change,bool allow)
        {
            var jobs=BookShift(state,true);
            var job=jobs.Single();
            state.FlowPools["trip"]=new FlowPool {Id="trip",Kind="migration",Status="settled",Destination=Site,People=1};
            state.SignalPools["invitation"]=new Observation {Id="invitation",Topic="regional_trial_invitation",
                Source="region:"+Site,Recipient=ArrivalAddress("trip"),Status="received",
                Values=new Record {Text={["ticket"]="trip",["region"]=Site,["task"]=WageTask},
                    Numbers={["unit_wage"]=1,["work_day"]=90,["trial_places"]=1,["received_day"]=85}}};
            job.Share=new Record {Text={["ticket"]="trip",["notice"]="invitation",["share_key"]="share"},
                Numbers={["day"]=90,["people"]=1},Refs={"trip","invitation"}};
            job.Choice=new Fact {Numbers={["conditional_workers"]=1}};
            var batch=state.Batches[3]=new Batch {Month=3,CutoffExclusive=90};
            SettlePrivateWork(state,jobs,batch.Facts["settlement"]=new List<Fact>());
            batch.Facts["employment_agreement"]=new List<Fact>{job.Agreement};
            var wallet=state.Accounts[job.Agreement.S("recipient")];
            var seller=state.Accounts[Site];
            state.Day=90;state.Month=3;
            QuoteTrialFood(state,batch);
            RequireWage(wallet.Silver==1 && wallet.N("food_price")==1,"trial earnings or terms missing");
            if(change=="wrong custody")
            {
                wallet.Text["custody_key"]=IdentityOf(state,wallet);
                RecordCustody(state,batch,wallet,Site,"resident",1,0,0);
                wallet.Text["custody_receipt"]="missing";
            }
            if(change=="wrong share")wallet.Text["share_key"]="other";
            if(change=="wrong receipt")wallet.Text["received_in_person"]="other";
            if(change=="reserved")wallet.WorkingCapital=1;
            if(change=="wrong quote")batch.Facts["settlement"].Single(f=>f.Topic=="employment_food_quote")
                .Text["recipient"]="another";
            reservedDay.Rows["local/"+Site].Numbers["house_present_light"]=0;
            var posting=new RationPosting();
            PrepareTrialFood(seller,new[]{wallet},91,1,1,1,posting,out long sold);
            ApplyTrialFood(state.Accounts,seller,posting);
            long bought=allow?1:0;
            RequireWage(sold==bought && wallet.Grain==bought && wallet.Silver==1-bought &&
                seller.Silver==79+bought,"wrong beneficiary purchase");
            if(!allow)return;
            batch.Facts["settlement"].RemoveAll(f=>f.Topic=="employment_food_quote");
            var meal=new RationPosting();
            long eaten=PrepareTrialFood(seller,new[]{wallet},92,1,1,1,meal,out sold);
            ApplyTrialFood(state.Accounts,seller,meal);
            RequireWage(eaten==1 && sold==0 && wallet.Grain==0,"owned meal blocked");
        }

        public static int Main()
        {
            int failures=0;
            void Check(string name,Action test)
            {
                try {test();Console.WriteLine("PASS "+name);}
                catch(Exception e){failures++;Console.WriteLine("FAIL "+name+" "+e.Message);}
            }
            foreach(string test in new[]{"capital","release","due","absent","impostor","remittance","wrong buyer"})
                Check("deposit "+test,()=>Fixture().CheckDeposit(test,test=="capital"||test=="release"||test=="remittance"));
            foreach(string test in new[]{"purchase","no choice","wrong purpose","wrong day","wrong group","wrong quote","unread","reserved","spent"})
                Check("group "+test,()=>Fixture().CheckGroup(test,test=="purchase"));
            foreach(string test in new[]{"purchase","unpaid notice","wrong day"})
                Check("daily "+test,()=>Fixture(true,true).CheckGroup(test,test=="purchase"));
            foreach(string test in new[]{"purchase","no choice"})
                Check("local grant "+test,()=>Fixture(false).CheckGroup(test,test=="purchase"));
            foreach(string test in new[]{"purchase","wrong receipt","wrong share","wrong custody","wrong quote","reserved"})
                Check("trial "+test,()=>Fixture().CheckTrial(test,test=="purchase"));
            return failures==0?0:1;
        }
    }
}
