using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // Test-only partial, compiled alongside the production sources. The two
    // prior deliveries and the funded loan are controlled opening obligations.
    // Posting, receipts, monthly knowledge and clearing use the production code.
    public sealed partial class World
    {
        private static void Require(bool condition,string text)
        { if(!condition)throw new InvalidOperationException(text); }

        private void AddTestSale(string producer,string buyer,int month,long silver)
        {
            var seller=state.Accounts[producer];
            var customer=state.Accounts[buyer];
            seller.Fiber-=1;customer.Fiber+=1;customer.Silver-=silver;
            var goods=new FlowPool{Id="goods/"+month,Origin=producer,Destination=buyer,Kind="fiber_trade",
                Silver=silver,Fiber=1,StartMonth=month-1,DueMonth=month,Status="settled",SettledMonth=month};
            state.FlowPools.Add(goods.Id,goods);
            var money=new FlowPool{Id="return/"+month,Origin=buyer,Destination=producer,Kind="payment",Basis=goods.Id,
                UnderlyingFiber=1,Silver=silver,StartMonth=month-1,DueMonth=month};
            state.FlowPools.Add(money.Id,money);
            var batch=new Batch{Id="sale-batch/"+month,Month=month};
            Settle(state,batch,new List<FlowPool>{money});
            MatureKnowledge(state,batch);
            CottonProceeds(state,batch,new Dictionary<string,long>());
            state.Month=month;
        }

        private Account InspectBudget(string rid,int month)
        {
            var account=new Account{Id=rid};
            var input=new MonthInput{Month=month,Known=Table(state.Known)};
            ProjectCottonEarnings(state.Accounts[rid],account,input,state.SignalPools);
            var received=input.Observations("region:"+rid,"fiber_paid").Select(r=>r.Id).ToArray();
            Require(received.Length==received.Distinct().Count(),"A single dated receipt appeared twice");
            return account;
        }

        public static void CheckProducerCash()
        {
            const string producer="jianghuai", counterparty="nanjing";
            var options=new WorldOptions{StartYear=1644,Seed=0};
            options.Parameters["private_employment"]=new Record();
            options.Parameters["private_employment"].Numbers["enabled"]=1;
            var w=Game.Open(options);var local=w.state.Accounts[producer];
            long originalMoney=w.Conservation().N("silver");
            w.AddTestSale(producer,counterparty,1,4);
            string first=Key("stat","1","region:"+counterparty,"region:"+producer,"fiber_paid","");
            Require(w.InspectBudget(producer,2).N("earned_wage_budget")==0,"Physical receipt disclosed before the producer heard");
            w.MatureKnowledge(w.state,new Batch{Month=2});w.state.Month=2;
            Require(w.InspectBudget(producer,3).N("earned_wage_receipt/"+first)==4,"The first known sale did not yield four");
            // Ordinary spending before a second return leaves exactly three of the
            // first payment. A later sale must not erase or restore any of those units.
            Require(w.UseCottonCash(local,1)==1,"Missing freely spent share");
            local.Silver--;w.state.Accounts[counterparty].Silver++;
            w.AddTestSale(producer,counterparty,3,2);
            string next=Key("stat","3","region:"+counterparty,"region:"+producer,"fiber_paid","");
            Require(w.InspectBudget(producer,4).N("earned_wage_budget")==3,"Unheard second return became wage authority");
            var price=new Signal{Sender="region:"+counterparty,Recipient="region:"+producer,Topic="fiber_offer"};
            price.Values.Numbers["unit_price"]=4;price.Values.Numbers["units"]=1;
            w.AddSignal(w.state,new Batch{Id="offer-batch",Month=3},price,false);
            var fourth=new Batch{Month=4};w.MatureKnowledge(w.state,fourth);
            w.CottonProceeds(w.state,fourth,new Dictionary<string,long>());w.state.Month=4;
            Require(fourth.ReachedStatistics.Contains(next),"Second return did not reach its owner");
            Require(!w.View("region:"+producer).Any(r=>r.Id==first),"Fixture did not replace the market's latest reading");
            var both=w.InspectBudget(producer,5);
            Require(both.N("earned_wage_receipt/"+first)==3 && both.N("earned_wage_receipt/"+next)==2 &&
                both.N("earned_wage_budget")==5,"A new receipt cancelled or refilled an older positive balance");
            Console.WriteLine("PASS delivered cotton proceeds: first 4, spent 1, later 2, available 3+2; no early or duplicate authority");

            // A genuine funded working-capital account and one common cotton
            // shipment compete on the normal route with a 4-silver invoice.
            local.WorkingCapital=3;local.Silver+=3;w.state.Accounts[counterparty].Silver-=3;
            var loan=new CreditAccount{Id="test-loan",Lender=counterparty,Borrower=producer,
                Purpose="working_capital",Principal=3,OpenedMonth=4,DueMonth=7,WorkingBalance=3};
            w.state.Credits.Add(loan.Id,loan);
            var draft=w.Draft();var batch=new Batch{Id="mixed-funds",Month=5,OpeningBalances=WorldSave.Copy(draft.Accounts)};
            var applicant=new DomainPlan();
            var route=w.opening.Routes.Single(e=>e.Value.Origin==counterparty&&e.Value.Destination==producer).Key;
            applicant.Flows.Add(new FlowProposal{Origin=counterparty,Destination=producer,Kind="fiber_trade",Fiber=1,Silver=4,
                Basis="synthetic-test-order",Authorization=Key("stat","3","region:"+counterparty,"region:"+producer,"fiber_offer",""),
                Route=new List<string>{route},Purpose="textile_input"});
            var plans=new SortedDictionary<string,DomainPlan>{{"polities",new DomainPlan()},{"nonfarm",applicant}};
            var costs=new Dictionary<string,long>();
            w.Clear(draft,batch,plans,w.RouteRoom(new List<FlowPool>()),costs);
            var shipment=draft.FlowPools[batch.PostedFlows.Single()];
            Require(shipment.Kind=="fiber_trade"&&shipment.Silver==4&&shipment.Fiber==1&&shipment.WorkingCapitalUses[loan.Id]==3,
                "The real lot did not consume its three earmarked units");
            CheckWorkingCapital(draft);
            Require(draft.Accounts[producer].Silver==local.Silver-4 &&
               draft.Accounts[producer].N(CottonIncome+first)==2&&draft.Accounts[producer].N(CottonIncome+next)==2&&costs.Count==0,
               "One earmarked unit was charged again to the producer's own capital");
            w.state=draft;
            Require(w.UseCottonCash(draft.Accounts[producer],4)==4&&w.InspectBudget(producer,6).N("earned_wage_budget")==0,
                "Exhausted dated proceeds reappeared");
            Require(w.Conservation().N("silver")==originalMoney,"The funded shipment added or destroyed silver");
            Console.WriteLine("PASS mixed cotton purchase: invoice 4, restricted credit 3, own 1, remaining dated sources 2+2; closed credit and silver reconcile");
        }
    }

    internal static class Program
    {
        static int Main(string[] args)
        {
            try
            {
                if(args.Length==2 && args[0]=="--audit") CustodyAudit.Read(args[1]);
                else if(args.Length==4 && args[0]=="--production-attribution-evidence") ProductionAttributionGame.Run(args[1],args[2],args[3]);
                else if(args.Length==2 && args[0]=="--noncotton-payroll") NonCottonPayrollChecks.Run(args[1]);
                else if(args.Length==0 || (args.Length==1 && args[0]=="--earned"))
                {
                    if(args.Length==0) World.CheckProducerCash();
                    World.CheckMerchandiseAndIncome();
                    World.CheckFinancedCottonCustody();
                    World.CheckWorkerPurchases();
                    World.CheckAttributionLimits();
                    NonCottonPayrollChecks.Run();
                }
                else throw new ArgumentException("Use --audit SAVE, --earned, or run all custody checks without arguments");
                return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}