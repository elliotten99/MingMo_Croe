using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    // The documented, unforced 1627 opening already contains a re-issued granary request and
    // an expired housing request in the same district. No test supplies assets, workers or money.
    public static class RepairReissueChecks
    {
        const string District="jianghuai", Local="region:jianghuai", Treasury="polity:ming";

        static void Require(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException(message);
        }

        static IEnumerable<FlowPool> Orders(WorldState s,string id)=>s.FlowPools.Values.Where(p=>p.Purpose==id);

        static Observation Publication(WorldState s,string topic,string recipient,int issued,string id)
        {
            return s.SignalPools.Values.Single(o=>o.Topic==topic && o.Recipient==recipient &&
                o.SourceMonth==issued && o.Values.S("case_id")==id);
        }

        static void Trace(WorldState s,Observation renewed,Observation prior,string family)
        {
            var flows=Orders(s,renewed.Values.S("case_id")).ToList();
            var funding=flows.Single(f=>f.Kind=="repair_funding");
            var cargo=flows.Single(f=>f.Kind=="repair_purchase");
            var payment=flows.Single(f=>f.Kind=="repair_payment");
            var approval=s.SignalPools[funding.Authorization];
            var sellerRequest=s.SignalPools[approval.Values.Refs.Single()];
            var purchaseQuote=s.SignalPools[cargo.Authorization];
            Require(renewed.Values.S("family")==prior.Values.S("family") && renewed.Values.S("operation")==prior.Values.S("operation") &&
                prior.Values.S("family")==family && prior.Values.S("operation")=="new_build" && prior.Source==renewed.Source &&
                prior.Values.S("controller")==renewed.Values.S("controller") && prior.Values.N("valid_until")<renewed.SourceMonth,
                "the second request must renew the same jurisdiction, asset and use after the old deadline");
            var localData=renewed.Values.Refs.Where(s.SignalPools.ContainsKey).Select(id=>s.SignalPools[id])
                .Single(o=>o.Topic=="regional_return" && o.Source==Local && o.Recipient==Local);
            Require(localData.ReceivedMonth<renewed.SourceMonth && localData.SourceMonth>prior.SourceMonth,
                "reissued request lacks an updated, already received own return");
            Require(funding.Basis==renewed.Id && funding.Origin=="treasury:ming" && funding.Destination==RepairProcurement.Escrow(District) &&
                renewed.ReceivedMonth<funding.StartMonth && approval.ReceivedMonth<funding.StartMonth &&
                approval.Values.N("request_month")==renewed.SourceMonth && sellerRequest.ReceivedMonth<approval.SourceMonth &&
                sellerRequest.SourceMonth==renewed.SourceMonth && sellerRequest.Source==Local &&
                sellerRequest.Recipient==approval.Source && approval.Source=="region:"+cargo.Origin &&
                approval.Values.N("valid_until")>=funding.StartMonth && funding.Silver==approval.Values.N("unit_price"),
                "a fresh local request and the seller's new quote must reach the spending treasury before funding");
            var localRequest=s.SignalPools[cargo.Basis];
            var cashReceipt=s.SignalPools.Values.Single(n=>n.Topic=="repair_funds_received" && n.Recipient==Local &&
                n.Values.Refs.Contains(funding.Id));
            Require(cashReceipt.SourceMonth==funding.SettledMonth && cashReceipt.ReceivedMonth<cargo.StartMonth &&
                localRequest.SourceMonth==renewed.SourceMonth && localRequest.Recipient==Local &&
                purchaseQuote.Recipient==Local && purchaseQuote.Source==approval.Source &&
                purchaseQuote.Values.Refs.Single()==sellerRequest.Id && purchaseQuote.Values.N("unit_price")==funding.Silver &&
                purchaseQuote.ReceivedMonth<cargo.StartMonth && cargo.Silver==funding.Silver && cargo.Load==2 &&
                purchaseQuote.Values.N("valid_until")>=cargo.StartMonth && cargo.Destination==funding.Destination &&
                payment.Origin==cargo.Destination && payment.Destination==cargo.Origin && payment.Basis==cargo.Id &&
                payment.Status=="settled" && payment.StartMonth==cargo.SettledMonth && payment.Silver==cargo.Silver,
                "the receiving district must use that case's cash and current quotation; two actual materials and seller payment must settle");
            var completed=s.Batches.Values.SelectMany(b=>b.Facts["public"]).Single(f=>f.Topic=="asset_project_completed" &&
                f.Subject==District && f.N("input/tools/"+cargo.Id)==1 && f.N("input/building_material/"+cargo.Id)==1);
            var intake=s.Domains["public"].Rows["repair_delivery/"+District+"/"+cargo.Id];
            Require(intake.S("case_id")==cargo.Purpose && intake.S("family")==family && intake.S("operation")=="new_build" &&
                intake.N("settled_month")==cargo.SettledMonth && intake.N("received_month")==cargo.SettledMonth+1 &&
                intake.Refs.Contains(cargo.Id), "warehouse intake must follow the landed, earmarked physical lot exactly once");
            var service=s.FlowPools[completed.S("funding_pool")];
            int workMonth=checked((int)completed.N("labor_month")), finish=checked((int)completed.N("as_of"));
            var work=s.Batches[workMonth].Facts["environment"].Single(f=>f.Topic=="region_social_settled" && f.Subject==District);
            var entered=s.Batches[finish+1].Facts["assets"].Single(f=>f.Topic=="asset_project_commissioned" && f.Basis==completed.Basis);
            var balance=s.Batches[finish+1].Facts["assets"].Single(f=>f.Topic=="asset_stock_closed" && f.Subject==District &&
                f.S("family")==family);
            Require(completed.S("family")==family && completed.S("operation")=="new_build" &&
                service.Kind=="relief" && service.Purpose=="recovery_service" && service.Status=="settled" &&
                service.Destination==District && completed.N("silver_used")>0 && service.SettledMonth<finish &&
                workMonth==finish-1 && completed.N("workers_used")==1 && work.N("public_labor_used")>=1 &&
                entered.N("units")==1 && balance.N("closing/usable_capacity")-balance.N("opening/usable_capacity")==
                s.Assets[District+"/"+family].CapacityPerUnit,
                "paid material, separately funded local labor, completed works, and commissioned capacity are separate");
            var old=Orders(s,"repair/jianghuai/ming/18").ToList();
            var oldCash=old.Single(f=>f.Kind=="repair_funding");var refund=old.Single(f=>f.Kind=="repair_refund");
            Require(old.Count==2 && refund.Basis==oldCash.Id && refund.Origin==oldCash.Destination &&
                refund.Destination==oldCash.Origin && refund.Silver==oldCash.Silver && refund.Status=="settled" &&
                refund.SettledMonth<funding.StartMonth,"an expired competing authorization was not refunded to its owner");
            Console.WriteLine("Jianghuai "+family+" fresh return "+localData.SourceMonth+"/"+localData.ReceivedMonth+
                " renewal "+renewed.SourceMonth+" quote "+approval.SourceMonth+"/"+approval.ReceivedMonth+
                " funding "+funding.StartMonth+"/"+funding.SettledMonth+" cargo "+cargo.StartMonth+"/"+cargo.SettledMonth+
                " seller "+cargo.Origin+" paid "+payment.Silver+" M"+payment.SettledMonth+
                " separate local service "+completed.N("silver_used")+" labor/finish/available "+workMonth+"/"+finish+"/"+(finish+1));
        }

        static void AttemptExpiredOffer(WorldOptions options,List<Observation> oldQuotes,string caseId,int previousRound)
        {
            int attempts=0;string rejectedQuote="";
            DomainPlan Misquote(MonthInput input)
            {
                var plan=Economy.Plan(input);
                foreach(var order in plan.Flows.Where(f=>f.Kind=="repair_funding" && f.Purpose==caseId && input.Month==36))
                {
                    var fresh=input.Known.Values.Single(n=>n.Id==order.Authorization);
                    var old=oldQuotes.Single(n=>n.Source==fresh.Source && n.Recipient==fresh.Recipient);
                    Require(old.Values.N("unit_price")==order.Silver && old.Values.S("seller")==fresh.Values.S("seller") &&
                        old.Values.S("case_id")==caseId && old.Values.N("request_month")==previousRound &&
                        fresh.Values.N("request_month")==32 && fresh.ReceivedMonth<input.Month,
                        "test must change only the offer's round while keeping the same actual case, seller and price");
                    attempts++;order.Authorization=old.Id;rejectedQuote=old.Id;
                }
                return plan;
            }
            var rules=MacroScaleProbe.FormalRules().Select(r=>r.Id!="economy"?r:
                new DomainRule(r.Id,r.Version,r.Initial,Misquote){ImplementationId=SourceIdentity.Sha256+"/test-stale-quote"});
            var wrong=new World(Geography.Create(options),options,rules);
            wrong.AdvanceTo(36*30);
            var state=wrong.State;
            Require(attempts==1 && !Orders(state,caseId).Any() && state.SignalPools[rejectedQuote].Status=="received",
                "the shared clearing engine accepted an expired archived offer for the same seller and case");
            Console.WriteLine("M36 same seller/price/case, genuine expired first-round quote: 1 proposal, 0 posted");
        }

        public static void Run()
        {
            Scenario(false);
            Scenario(true);
        }

        static void Scenario(bool housingCandidate)
        {
            int previousRound=housingCandidate?19:20;
            string caseId="repair/jianghuai/ming/"+previousRound;
            var o=HousingProcurementChecks.Options(false);
            if(housingCandidate)o.Parameters["building_assets"].Numbers["reconfirm_expired_project"]=1;
            o.Parameters["building_assets"].Numbers["local_crowding_new_build"]=1;
            var normal=Game.Open(o);normal.AdvanceTo(32*30);
            var before=normal.State;
            long silver=normal.Conservation().N("silver");
            var prior=Publication(before,"public_material_request",Treasury,previousRound,caseId);
            var fresh=Publication(before,"public_material_request",Treasury,32,caseId);
            var expired=before.SignalPools.Values.Where(n=>n.Topic=="public_material_offer" && n.Recipient==Treasury &&
                n.Values.S("case_id")==caseId && n.Values.N("request_month")==prior.SourceMonth).ToList();
            Require(fresh.Status=="pending" && prior.Status=="received" && expired.Count>0 &&
                expired.All(n=>n.ReceivedMonth>n.Values.N("valid_until")) && !Orders(before,caseId).Any(),
                "archived first-round quotes and the pending new treasury petition must be distinct");
            var housing=Publication(before,"public_material_request",Treasury,19,"repair/jianghuai/ming/19");
            Require(housing.Values.S("family")=="housing" && !Orders(before,housing.Values.S("case_id")).Any(),
                "the original expired housing application must have no expenditure");
            AttemptExpiredOffer(o,expired,caseId,previousRound);
            var checkpoint=normal.Save();
            var cut=Game.Restore(checkpoint);
            cut.WithholdStatistic(fresh.Id,"test-withhold-only-renewed-treasury-petition");
            normal.AdvanceTo(44*30);cut.AdvanceTo(44*30);
            var s=normal.State;Trace(s,fresh,prior,housingCandidate?"housing":"granary");
            var withheld=cut.State;
            Require(normal.Conservation().N("silver")==silver && cut.Conservation().N("silver")==silver,
                "renewal or single-message intervention changed total physical silver");
            Require(!Orders(withheld,caseId).Any() && !Orders(withheld,housing.Values.S("case_id")).Any() &&
                withheld.SignalPools[fresh.Id].Status=="withheld" &&
                withheld.SignalPools.Values.Any(n=>n.Topic=="public_material_offer" && n.Recipient==Treasury &&
                    n.Values.S("case_id")==caseId && n.Values.N("request_month")==32 && n.Status=="received") &&
                withheld.SignalPools.Values.Any(n=>n.Topic=="public_material_request" && n.Recipient==Local &&
                    n.Values.S("case_id")==caseId && n.SourceMonth==32 && n.Status=="received"),
                "an expired or local copy or a current quotation substituted for the missing treasury petition");
            var continued=Game.Restore(checkpoint);continued.AdvanceTo(39*30);
            Require(Orders(continued.State,caseId).Any(p=>p.Kind=="repair_purchase" && p.Status=="in_transit"),
                "missing independent transit replay boundary");
            var fromTransit=Game.Restore(continued.Save());fromTransit.AdvanceTo(44*30);
            Require(fromTransit.StateHash()==normal.StateHash(),"split resume changed request, escrow, cargo, payment or use");
            Console.WriteLine("withheld M32 treasury petition: 0 debits; local request and fresh offer still delivered; in-transit replay exact");
        }

        public static int Main(string[] args)
        {
            try
            {
                if(args.Length==0)Run();
                else if(args.Length==1 && args[0]=="--housing")Scenario(true);
                else if(args.Length==1 && args[0]=="--granary")Scenario(false);
                else throw new ArgumentException("Expected no argument, --granary or --housing");
                Console.WriteLine("PASS repair-reissue");return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
