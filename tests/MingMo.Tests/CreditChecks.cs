using System;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class CreditChecks
    {
        private static void Require(bool ok, string reason)
        { if (!ok) throw new InvalidOperationException(reason); }

        private static MonthInput Input(int month)
        {
            var i = new MonthInput { Month = month, Day = 30 * month, MonthOfYear = 1 + (month - 1) % 12, Year = 1640 };
            foreach (var rid in new[] { "mill", "saver" })
            {
                var other = rid == "mill" ? "saver" : "mill";
                var r = new RegionSpec { Id = rid, People = 70, NeedPerMonth = 12, SaleReserveMonths = 1 };
                r.MarketContacts.Add(other); r.AuthorityContacts.Add("civil"); i.Opening.Regions[rid] = r;
                i.Accounts[rid] = new Account { Id = rid, Location = rid, People = 70, Need = 12, Grain = 30,
                    Silver = rid == "saver" ? 90 : 2, AbleWorkers = 40, QualifiedWorkers = 6, QualifiedServiceWorkers = 3 };
                i.Jurisdictions[rid] = new Jurisdiction { Region = rid, Controller = "civil", Collector = "civil" };
                var lane = rid + ">" + other;
                i.Opening.Routes[lane] = new RouteSpec { Id = lane, Origin = rid, Destination = other, TravelDays = 6, Capacity = 12 };
                i.RouteRoom[lane] = 12;
            }
            i.Opening.Polities["civil"] = new PolitySpec { Id = "civil", Seat = "saver" };
            i.Accounts["treasury:civil"] = new Account { Id = "treasury:civil", Location = "saver", Silver = 10 };
            i.State = Economy.Initial(i.Opening); i.State.Row("assessment_period").Numbers["month"] = month - 1;
            return i;
        }

        private static Observation Note(MonthInput i, string topic, string from, string to, int sourceMonth, Record data)
        {
            string id = topic + "/" + from + "/" + to + "/" + sourceMonth;
            var o = new Observation { Id = id, Topic = topic, Status = "received", Source = "region:" + from, Recipient = "region:" + to,
                SourceMonth = sourceMonth, ReceivedMonth = sourceMonth + 1, BatchId = "batch/" + sourceMonth, Values = data };
            i.Known[id] = o; return o;
        }

        private static DomainPlan Plan(MonthInput i) { return Economy.Plan(i); }
        private static Signal Terms(DomainPlan p)
        { return p.Signals.Single(s => s.Topic == "credit_terms" && s.Sender == "region:saver" && s.Recipient == "region:mill"); }

        private static void RequireRealApplication()
        {
            var i = Input(3); i.Opening.Regions["mill"].Numbers["seasonal_working_credit_allowed"] = 1;
            var term = Terms(Plan(i)); Note(i, "credit_terms","saver","mill",1,term.Values);
            Require(!Plan(i).Signals.Any(s => s.Topic == "credit_request"), "A credit line alone invented a need to borrow.");
            var capital = new Record(); capital.Numbers["required_cash"] = 9; capital.Numbers["limit"] = 6;
            var need = Note(i,"working_capital_request","mill","mill",1,capital);
            var p = Plan(i); var request = p.Signals.Single(s => s.Topic == "credit_request");
            Require(request.Values.N("term_months") == 4 && request.Values.N("limit") == 4 &&
                    request.Values.Refs[0] == need.Id, "Only a dated unfunded material purchase can justify the regional seasonal facility.");
            Require(!p.Flows.Any(f => f.Kind == "loan") && i.Credits.Count == 0, "A borrower's application moved money or created debt.");
            capital.Numbers.Remove("required_cash");
            i.Accounts["mill"].Silver = 7;
            Require(Plan(i).Signals.Single(s => s.Topic == "credit_request").Values.N("limit") == 4,
                    "Cash already deducted in a net shortfall statistic must not be subtracted a second time.");
            i.Accounts["mill"].Silver = 2; capital.Numbers["required_cash"] = 9;
            i.Opening.Regions["mill"].Numbers["seasonal_working_credit_allowed"] = 0;
            Require(Plan(i).Signals.Single(s => s.Topic == "credit_request").Values.N("term_months") == 2,
                    "Ordinary working capital must remain available outside the seasonal reference.");
            var next = Input(5);
            var ask = Note(next,"credit_request","mill","saver",3,request.Values);
            var financed = Plan(next); var loan = financed.Flows.Single(f => f.Kind == "loan");
            Require(loan.Origin == "saver" && loan.Destination == "mill" && loan.Silver == 4 && loan.Purpose == "working_capital" &&
                    financed.State.Rows["credit/offer/" + loan.Basis].Refs[0] == ask.Id, "Cash proposal is not bound to the delivered application.");
            Require(next.Accounts["saver"].Silver == 90 && next.Accounts["mill"].Silver == 2 && next.Credits.Count == 0,
                    "Domain rules must never issue cash or double-book principal.");
            next.Options.Parameters["economy"] = new Record(); next.Options.Parameters["economy"].Numbers["private_credit_enabled"] = 0;
            Require(!Plan(next).Flows.Any(f => f.Kind == "loan"), "The zero-credit condition did not remove real new lending.");
            next.Options.Parameters.Clear(); next.RouteRoom["mill>saver"] = 0;
            Require(!Plan(next).Flows.Any(f => f.Kind == "loan"), "Lender funded a loan with no possible repayment route.");
            next.RouteRoom["mill>saver"] = 12; next.Accounts["saver"].WorkingCapital = 88;
            Require(!Plan(next).Flows.Any(f => f.Kind == "loan"), "Working capital already held for cotton was lent to a different household.");
        }

        private const string Claim = "credit/1/saver/mill";
        private static Record Receipt(long repaid)
        {
            var v = new Record(); v.Text["claim"] = Claim; v.Text["creditor"] = "saver"; v.Text["debtor"] = "mill";
            v.Text["purpose"] = "working_capital"; v.Numbers["due_month"] = 4; v.Numbers["principal"] = 8;
            v.Numbers["cumulative_repaid"] = repaid; return v;
        }

        private static void IrreversibleStockAndLocalKnowledge()
        {
            var normal = Input(8);
            normal.Credits[Claim] = new CreditAccount { Id = Claim, Lender = "saver", Borrower = "mill",
                Principal = 8, Repaid = 8, OpenedMonth = 2, DueMonth = 4, Purpose = "working_capital" };
            var early = Input(2);
            early.Pools.Add(new FlowPool { Id = "departed", Basis = Claim, Kind = "loan", Origin = "saver", Destination = "mill",
                Silver = 8, StartMonth = 1, DueMonth = 2, Purpose = "working_capital" });
            var ownOnly = Plan(early);
            var local = ownOnly.State.Rows["credit/account/" + Claim];
            Require(local.N("unconfirmed_advance") == 8 && local.N("due_month") == 0 && local.N("arrears") == 0 &&
                    !ownOnly.Signals.Any(s => s.Topic == "credit_dispute"), "A distant lender inferred legal maturity from the borrower's news.");
            Note(normal,"loan_settled","mill","mill",2,Receipt(0));
            Note(normal, "loan_settled","mill","saver",2,Receipt(0));
            var withheld = Plan(normal);
            var loss = withheld.State.Rows["credit/account/" + Claim];
            Require(loss.N("written_off_balance") == 8 && loss.N("carrying_value") == 0 && Terms(withheld).Values.N("limit") == 0 &&
                    normal.Credits[Claim].Repaid == 8, "An unreceived repayment statistic restored the known claim or the bilateral credit line.");
            var cure = Note(normal, "repayment_settled","saver","saver",6,Receipt(8));
            var now = Plan(normal);
            Require(Terms(now).Values.N("limit") > 0 && !now.Signals.Any(s => s.Topic == "credit_dispute") &&
                    normal.Credits[Claim].Repaid == 8 && normal.Accounts["saver"].Silver == 90,
                    "A fully settled obligation should reopen the facility only after local allocation of the repayment.");
            var later = Input(9); later.State = withheld.State;
            Note(later,"repayment_settled","saver","saver",7,cure.Values);
            var recovery = Plan(later).State.Rows["credit/account/" + Claim];
            Require(recovery.N("written_off_total") == 8 && recovery.N("written_off_balance") == 0 &&
                    recovery.N("recovered_after_writeoff") == 8, "Recovery must reverse a carrying loss without recreating silver.");
        }

        private static void AwardAndOrdinaryPaymentShareOneObligation()
        {
            var i = Input(7); i.Accounts["mill"].Silver = 30;
            var opening = Receipt(0); Note(i,"loan_settled","mill","mill",2,opening);
            var d = new Record(); d.Text["claim"] = d.Text["observation_key"] = Claim;
            d.Text["region"] = d.Text["debtor"] = "mill"; d.Text["creditor"] = "saver";
            d.Text["asset"] = "silver"; d.Text["jurisdiction"] = "civil"; d.Numbers["limit"] = 6; d.Refs.Add("real-petition");
            var warrant = Note(i,"justice_award","mill","mill",5,d); i.AwardDebits[warrant.Id] = 2;
            i.Pools.Add(new FlowPool { Id = "own-remittance", Kind = "repayment", Basis = Claim,
                Origin = "mill", Destination = "saver", Silver = 2, StartMonth = 6, DueMonth = 8 });
            var p = Plan(i);
            var forced = p.Flows.Single(f => f.Kind == "court_collection");
            var ordinary = p.Flows.Single(f => f.Kind == "repayment");
            Require(forced.Silver == 4 && ordinary.Silver == 2 && forced.Authorization == warrant.Id &&
                    forced.Basis == Claim && forced.Silver + ordinary.Silver + 2 == 8,
                    "Warrant, ordinary payment, and actual pending funds exceed the same unpaid principal.");
            warrant.ReceivedMonth = 8;
            Require(!Plan(i).Flows.Any(f => f.Kind == "court_collection"), "An unreceived judgment took private money.");
            i.Options.Parameters["economy"] = new Record(); i.Options.Parameters["economy"].Numbers["voluntary_repayment_enabled"] = 0;
            Require(!Plan(i).Flows.Any(f => f.Kind == "repayment" || f.Kind == "court_collection"), "An unenforceable judgment caused payment.");
        }

        private static void WithheldLocalTaxNeverReleasesPrincipalTwice()
        {
            var i = Input(4); var old = i.State.Row("tax/mill");
            old.Numbers["assessed"] = 9; old.Numbers["remitted"] = 2; old.Numbers["sale_due"] = 3;
            i.Accounts["mill"].Silver = 40; i.Accounts["mill"].TaxRemitted = 9;
            i.Accounts["mill"].QualifiedWorkers = 15; i.Accounts["mill"].QualifiedServiceWorkers = 15;
            i.Accounts["mill"].CivilCapacityBonus = 9;
            i.Policies.Add(new Policy { Kind = "tax", Region = "mill", Polity = "civil", Purpose = "civil_levy",
                Limit = 20, StartMonth = 4, EndMonth = 5, Basis = "prior local report" });
            var p = Plan(i); var held = p.State.Rows["tax/mill"];
            Require(held.N("actual_local_debit") == 9 && held.N("remitted") == 2 && held.N("awaiting_debit_report") == 7 &&
                    p.Flows.Single(f => f.Kind == "tax").Silver == 1, "A lost report must not revive an actually paid local assessment.");
            var report = new Record(); report.Text["region"] = "mill"; report.Numbers["amount"] = 1; report.Numbers["cumulative_remitted"] = 9;
            Note(i,"tax_remitted","mill","mill",3,report);
            var corrected = Plan(i).State.Rows["tax/mill"];
            Require(corrected.N("remitted") == 9 && corrected.N("sale_due") == 0 && corrected.N("due") == 1,
                    "A later cumulative report did not repair knowledge of the missing remittance.");
        }

        private static World CottonScenario(Opening opening, WorldOptions options)
        {
            var rules = new[] {
                new DomainRule("environment", "environment/1", EnvironmentRules.Initial, EnvironmentRules.Plan),
                new DomainRule("polities", "polities/1", Polities.Initial, Polities.Plan),
                new DomainRule("public", "public/1", PublicWorks.Initial, PublicWorks.Plan),
                new DomainRule("land", "tenure/1", LandTenure.Initial, LandTenure.Plan),
                new DomainRule("history", "history/1", History.Initial, History.Plan),
                new DomainRule("nonfarm", "textiles/1", Nonfarm.Initial, Nonfarm.Plan),
                new DomainRule("economy", "economy/1", Economy.Initial, Economy.Plan)
            };
            foreach (var rule in rules) rule.ImplementationId = SourceIdentity.Sha256;
            return new World(opening, options, rules);
        }

        private static void FiniteCottonSupplyTurnsSettledCreditIntoCloth()
        {
            var options = new WorldOptions { Seed = 0, StartYear = 1640, HistoryEnabled = false, Shock = false };
            var opening = Geography.Create(options);
            // A bounded liquidity-and-stock fixture keeps the ordinary calendar,
            // loan maturity, transport, prices, actors and industry rules.
            opening.Regions["songjiang"].Silver = 0;
            opening.Regions["southeast"].Fiber += 40;
            var normal = CottonScenario(opening, options);
            var initialSilver = normal.Conservation().N("silver");
            const int lastMonth = 22;
            normal.AdvanceTo(30 * lastMonth);
            var state = normal.State;
            var purchase = state.FlowPools.Values.Where(f => f.Kind == "fiber_trade" && f.Destination == "songjiang" &&
                f.WorkingCapitalUses.Count > 0 && f.Status == "settled" && f.SettledMonth + 2 <= lastMonth)
                .OrderBy(f => f.StartMonth).FirstOrDefault();
            Require(purchase != null, "A cash-poor district with an available cotton supplier must receive a financed shipment in this fixture.");
            var contractId = purchase.WorkingCapitalUses.Keys.First();
            var obligation = state.Credits[contractId];
            var request = state.SignalPools[obligation.Request];
            var quote = state.SignalPools[purchase.Authorization];
            Require(request.Topic == "credit_request" && request.Source == "region:songjiang" &&
                    obligation.Purpose == "working_capital" && obligation.OpenedMonth < purchase.StartMonth &&
                    purchase.StartMonth < obligation.DueMonth && quote.Topic == "fiber_offer" &&
                    quote.Status == "received" && quote.ReceivedMonth < purchase.StartMonth,
                    "The crop, available quote and actual loan cash must precede their designated purchase.");
            Require(purchase.WorkingCapitalUses[contractId] <= purchase.Silver &&
                    obligation.WorkingSpent + obligation.WorkingReleased + obligation.WorkingBalance == obligation.Principal,
                    "The one private cash balance failed to reconcile restricted, spent and released principal.");

            var cut = CottonScenario(opening, options);
            cut.AdvanceTo(30 * request.SourceMonth);
            Require(cut.State.SignalPools[request.Id].Status == "pending", "The intervention must address a real pending borrower application.");
            cut.WithholdStatistic(request.Id, "hold_one_cotton_finance_request");
            cut.AdvanceTo(30 * lastMonth);
            var other = cut.State;
            long quantity(WorldState s) => s.FlowPools.Values.Where(f => f.Kind == "fiber_trade" &&
                f.Destination == purchase.Destination && f.StartMonth == purchase.StartMonth).Sum(f => f.Fiber);
            Require(quantity(state) > quantity(other), "Removing that application failed to change the real quantity of cotton purchased.");
            var next = Enumerable.Range(purchase.SettledMonth + 1, Math.Min(4, lastMonth - purchase.SettledMonth)).ToList();
            Require(next.Any(m => state.Batches[m].Industry[purchase.Destination].YarnProduced >
                                  other.Batches[m].Industry[purchase.Destination].YarnProduced) &&
                    next.Any(m => state.Batches[m].Industry[purchase.Destination].ClothProduced >
                                  other.Batches[m].Industry[purchase.Destination].ClothProduced),
                    "A credit decision without later real fibre use, yarn and cloth does not satisfy the manufacturing case.");
            Require(normal.Conservation().N("silver") == initialSilver && cut.Conservation().N("silver") == initialSilver,
                    "The financed and unfunded manufacturing branches must each preserve the original silver.");
        }

        public static void Run()
        {
            RequireRealApplication();
            IrreversibleStockAndLocalKnowledge();
            AwardAndOrdinaryPaymentShareOneObligation();
            WithheldLocalTaxNeverReleasesPrincipalTwice();
            FiniteCottonSupplyTurnsSettledCreditIntoCloth();
        }
    }
}
