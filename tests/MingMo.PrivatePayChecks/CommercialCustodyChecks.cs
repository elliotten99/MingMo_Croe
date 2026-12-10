using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static World OpenEarnedFixture()
        {
            var o=new WorldOptions{StartYear=1644,Seed=0};
            foreach(var key in new[]{"private_employment","earned_livelihood"})
            {
                o.Parameters[key]=new Record();
                o.Parameters[key].Numbers["enabled"]=1;
            }
            return Game.Open(o);
        }

        // Only the purchase agreements are fixtures. The production dispatch ledger,
        // delivery, remittance, receipt accrual and cost/loss accounting run unchanged.
        private Fact TestPaidSale(string seller,string buyer,long count,long silver,int month)
        {
            var a=state.Accounts[seller];var b=state.Accounts[buyer];
            Require(a.Grain>=count&&b.Silver>=silver,"Fixture lacks sale stock or cash");
            var start=new Batch{Id="test-sale/"+month,Month=month};
            var goods=AddPool(state,start,"trade",seller,buyer,new List<string>(),new List<string>(),
                count,silver,0,0,"test_agreed_price","sale/"+month,0);
            a.Grain-=count;b.Silver-=silver;
            long own=UseDatedIncome(b,GeneralIncome,silver);
            RecordSale(state,start,goods,count,silver,0,own);
            state.Batches[month]=start;
            var delivered=new Batch{Id="test-delivery/"+month,Month=month+1};
            Settle(state,delivered,new List<FlowPool>{goods});
            state.Batches[month+1]=delivered;
            var payment=state.FlowPools[delivered.PostedFlows.Single()];
            var ended=new Batch{Id="test-payment/"+month,Month=month+2};
            Settle(state,ended,new List<FlowPool>{payment});
            CottonProceeds(state,ended,new Dictionary<string,long>());
            state.Batches[month+2]=ended;
            MatureKnowledge(state,new Batch{Month=month+3});state.Month=month+3;
            CheckCommercialCustody(state);
            return ended.Facts["settlement"].Single(r=>r.Topic=="commodity_margin_settled");
        }

        public static void CheckMerchandiseAndIncome()
        {
            const string firm="private:southeast:port_merchants",supplier="southeast",customer="lingnan";
            var w=OpenEarnedFixture();
            var original=w.Conservation().N("silver");
            var firmAccount=w.state.Accounts[firm];
            // The merchant's opening capital pays 8 for four goods. The supplier
            // owns its stock but has no audited acquisition cost for this sale.
            var unpriced=w.TestPaidSale(supplier,firm,4,8,1);
            Require(unpriced.N("net_earnings")==0&&firmAccount.N(StockBook+"grain/business/cost")==8,"Unpriced margin or missing acquisition basis");
            var first=w.TestPaidSale(firm,customer,1,3,5);
            var second=w.TestPaidSale(firm,customer,1,3,9);
            string firstNote=first.Refs.Last(),secondNote=second.Refs.Last();
            Require(first.N("cost_basis")==2&&first.N("net_earnings")==1&&second.N("net_earnings")==1&&
                firmAccount.N(GeneralIncome+firstNote)==1&&firmAccount.N(GeneralIncome+secondNote)==1,"Two separate realized margins differ");
            var purchase=new FlowProposal{Kind="trade",Origin=customer,Destination=firm,Purpose="port_reinvestment",
                Basis=firstNote,Authorization="fixture-original-quote",Grain=1,Silver=2};
            var auth=new Fact{Topic="merchant_reinvestment_authorized",Subject=firm,Basis=firstNote};
            auth.Text["supplier"]=customer;auth.Refs.Add(purchase.Authorization);
            foreach(string id in new[]{firstNote,secondNote}){auth.Refs.Add(id);auth.Numbers["funding/"+id]=1;}
            var batch=new Batch{Id="test-reinvestment",Month=13};batch.Facts["economy"]=new List<Fact>{auth};
            var claim=new Claim{Order=purchase};
            Require(w.AllowReinvestment(w.state,batch,claim),"Two positive same-owner realized margins cannot authorize one purchase");
            var competing=w.Draft();
            claim.Silver=2;claim.Done=1;
            FundReinvestments(competing,batch,new List<Claim>{claim});
            var posted=batch.Facts["settlement"].Single();
            Require(posted.N("earned_silver")==2&&posted.N("other_capital")==0&&
                competing.Accounts[firm].N(GeneralIncome+firstNote)==0&&competing.Accounts[firm].N(GeneralIncome+secondNote)==0&&
                !w.AllowReinvestment(competing,batch,new Claim{Order=purchase}),"Individually exhausted earned sources reused");
            // Under the same cash balance and agreed order, withdrawing a payment
            // report bars its use as proof, independently of physical settlement.
            w.state.SignalPools[firstNote].Status="withheld";
            Require(!w.AllowReinvestment(w.state,batch,new Claim{Order=purchase}),"Unheard margin authorized a purchase");
            w.state.SignalPools[firstNote].Status="received";
            var loss=w.TestPaidSale(firm,customer,1,1,13);
            Require(loss.N("realized_loss")==1&&firmAccount.N(GeneralIncome+firstNote)==0&&
                firmAccount.N(GeneralIncome+secondNote)==1,"Real sale loss did not retire the earlier margin");
            var remaining=w.TestPaidSale(firm,customer,1,4,17);
            Require(remaining.N("net_earnings")==2&&firmAccount.N(StockBook+"grain/business/units")==0&&
                firmAccount.N(StockBook+"grain/business/cost")==0,"Final stock retained a fictitious cost");
            Require(w.Conservation().N("silver")==original,"Gross trade or realized profit minted cash");

            // With no old margin left, a realized loss survives its period. A
            // later profitable sale first restores that capital before it may fund work.
            var lossFirst=OpenEarnedFixture();
            long oldSilver=lossFirst.Conservation().N("silver");
            lossFirst.TestPaidSale(supplier,firm,3,6,1);
            var lossOnly=lossFirst.TestPaidSale(firm,customer,1,1,5);
            Require(lossOnly.N("realized_loss")==1&&lossFirst.state.Accounts[firm].N("unrecovered_commercial_loss")==1,
                "A sale below acquisition cost failed to carry its loss");
            var breakEven=lossFirst.TestPaidSale(firm,customer,1,3,9);
            Require(breakEven.N("loss_recovered")==1&&breakEven.N("net_earnings")==0&&
                lossFirst.state.Accounts[firm].N("unrecovered_commercial_loss")==0,
                "Cash repairing an earlier loss was mislabelled spendable profit");
            var gainAfterRecovery=lossFirst.TestPaidSale(firm,customer,1,3,13);
            Require(gainAfterRecovery.N("net_earnings")==1&&lossFirst.Conservation().N("silver")==oldSilver,
                "Subsequent true profit was lost or minted");
            Console.WriteLine("PASS prior realized loss 1 carried into next sale, later gross return 3 less cost 2 recovered that loss and released 0; following identical sale released 1");

            var household=w.state.Accounts["nanjing"];string mark=StockBook+"grain/business/";
            household.Numbers[mark+"units"]=1;household.Numbers[mark+"cost"]=3;
            // Exercise the physical withdrawal hook even for non-trade dispatch;
            // the current public tax law separately permits only silver remittances.
            household.Grain--;
            w.RecordSale(w.state,new Batch(),new FlowPool{Kind="withdrawal-fixture",Origin=household.Id,Grain=1},1,0,0,0);
            household.Grain++;
            var after=TakeCommercialStock(household,"grain",1,true);
            Require(after.N("business_units")==0&&after.N("business_cost")==0&&after.N("unpriced_units")==1,
                "A later locally grown unit inherited the disposed purchase's cost");
            household.Numbers[mark+"units"]=household.Grain+1;
            bool rejected=false;
            try{w.CheckCommercialCustody(w.state);}catch(InvalidOperationException){rejected=true;}
            Require(rejected,"Attributed stock exceeding physical grain was accepted");
            Console.WriteLine("PASS true cash returns: two 1-silver margins at cost 2 each, one reinvestment at price 2; no duplicate, unreceived or manufactured cash; loss 1 retired earlier margin; physical withdrawal exhausted the old basis");
        }

        private (Batch Batch,WorldState Draft) TradeTestFiber(string from,string to,long price,int month)
        {
            var b=new Batch{Month=month,Id="fiber-order/"+month,OpeningBalances=WorldSave.Copy(state.Accounts)};
            string id="known-fiber-offer/"+month;
            var offer=new Observation{Id=id,Topic="fiber_offer",Source="region:"+from,Recipient="region:"+to,
                Status="received",SourceMonth=month-2,ReceivedMonth=month-1};
            offer.Values.Numbers["unit_price"]=price;offer.Values.Numbers["units"]=1;
            state.SignalPools[id]=offer;state.Month=month-1;
            string route=opening.Routes.Single(x=>x.Value.Origin==from&&x.Value.Destination==to).Key;
            var plan=new DomainPlan();
            plan.Flows.Add(new FlowProposal{Kind="fiber_trade",Origin=from,Destination=to,Fiber=1,Silver=price,
                Purpose="textile_input",Basis="buyer-request/"+month,Authorization=id,Route=new List<string>{route}});
            var d=Draft();
            Clear(d,b,new SortedDictionary<string,DomainPlan>{{"nonfarm",plan},{"polities",new DomainPlan()}},
                RouteRoom(new List<FlowPool>()),new Dictionary<string,long>());
            return (b,d);
        }

        public static void CheckFinancedCottonCustody()
        {
            const string seller="nanjing",borrower="jianghuai";
            var w=OpenEarnedFixture();var accounts=w.state.Accounts;
            // Isolate one legitimate mixed-finance purchase and its only unit of cotton.
            // All silver is transferred between extant holders.
            accounts[seller].Fiber=Math.Max(1,accounts[seller].Fiber);accounts[borrower].Fiber=0;
            accounts[seller].Silver-=3;accounts[borrower].Silver+=3;accounts[borrower].WorkingCapital=3;
            var loan=new CreditAccount{Id="test-real-input-finance",Lender=seller,Borrower=borrower,Purpose="working_capital",
                Principal=3,WorkingBalance=3,OpenedMonth=1,DueMonth=30};
            w.state.Credits.Add(loan.Id,loan);
            long worldSilver=w.Conservation().N("silver");long buyerCashBefore=accounts[borrower].Silver;
            var purchase=w.TradeTestFiber(seller,borrower,4,4);
            w.state=purchase.Draft;w.state.Batches[4]=purchase.Batch;
            var item=w.state.FlowPools[purchase.Batch.PostedFlows.Single()];
            Require(item.WorkingCapitalUses[loan.Id]==3&&w.state.Accounts[borrower].Silver==buyerCashBefore-4,
                "Cotton order did not debit three restricted plus one own silver");
            var b=new Batch{Id="restricted-arrival",Month=item.DueMonth};
            w.Settle(w.state,b,new List<FlowPool>{item});w.state.Batches[b.Month]=b;
            var actual=w.state.Accounts[borrower];
            Require(actual.Fiber==1&&actual.N(StockBook+"fiber/restricted/units")==1&&
                actual.WorkingCapital==0&&w.state.Credits[loan.Id].Principal-w.state.Credits[loan.Id].Repaid==3,
                "Purchase turned lender principal into free stock or erased the claim");
            var resale=w.TradeTestFiber(borrower,seller,4,b.Month+1);
            Require(resale.Batch.PostedFlows.Count==0&&resale.Draft.Accounts[borrower].Silver==buyerCashBefore-4&&
                resale.Draft.Accounts[borrower].Fiber==1&&resale.Draft.Accounts[borrower].N(StockBook+"fiber/restricted/cost")==4&&
                resale.Draft.Credits[loan.Id].Principal-resale.Draft.Credits[loan.Id].Repaid==3,
                "Funded input produced spendable sale cash before repaying its original principal");
            // One additional own unit next month can really dispatch under exactly the
            // same offer; the restricted unit and cost remain with the borrower.
            actual.Fiber++;
            var freeSale=w.TradeTestFiber(borrower,seller,4,b.Month+1);
            Require(freeSale.Batch.PostedFlows.Count==1&&freeSale.Draft.Accounts[borrower].Fiber==1&&
                freeSale.Draft.Accounts[borrower].N(StockBook+"fiber/restricted/units")==1,
                "Protection of the financed unit removed authority over a distinct own unit");
            w.state=freeSale.Draft;w.CheckCommercialCustody(w.state);
            Require(w.Conservation().N("silver")==worldSilver,"Restriction or resale changed total silver");
            Console.WriteLine("PASS cotton invoice 4 = working credit 3 + own 1; actual buyer receives 1 restricted unit, owes 3, resale of that unit yields zero shipments and zero spendable cash; a distinct own unit may ship");
        }
    }
}
