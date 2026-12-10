using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class EconomyChecks
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static MonthInput OpeningMonth(int month = 2)
        {
            var i = new MonthInput { Month = month, Day = month * 30, Year = 1640, MonthOfYear = month };
            foreach (var id in new[] { "a", "b", "c" })
            {
                var s = new RegionSpec { Id = id, People = 30, NeedPerMonth = 10, SaleReserveMonths = 1 };
                s.MarketContacts.AddRange(new[] { "a", "b", "c" }.Where(x => x != id));
                s.AuthorityContacts.AddRange(new[] { "north", "south" });
                i.Opening.Regions[id] = s;
                i.Accounts[id] = new Account { Id = id, Location = id, People = 30, AbleWorkers = 27,
                    QualifiedWorkers = 5, QualifiedServiceWorkers = 3, Need = 10, Silver = 30 };
                i.Jurisdictions[id] = new Jurisdiction { Region = id, Collector = "north", Controller = "north" };
            }
            i.Opening.Polities["north"] = new PolitySpec { Id = "north", Seat = "a" };
            i.Opening.Polities["south"] = new PolitySpec { Id = "south", Seat = "c" };
            foreach (var p in i.Opening.Polities.Values)
                i.Accounts["treasury:" + p.Id] = new Account { Id = "treasury:" + p.Id, Location = p.Seat, Silver = 4 };
            foreach (var lane in new[] { ("a", "b", 4), ("a", "c", 5), ("c", "b", 1) })
            {
                foreach (var pair in new[] { (lane.Item1, lane.Item2), (lane.Item2, lane.Item1) })
                {
                    var key = pair.Item1 + ">" + pair.Item2;
                    i.Opening.Routes[key] = new RouteSpec { Id = key, Origin = pair.Item1, Destination = pair.Item2,
                        Corridor = string.Join(":", new[] { pair.Item1, pair.Item2 }.OrderBy(x => x, StringComparer.Ordinal)),
                        Capacity = 20, TravelDays = lane.Item3 };
                    i.RouteRoom[key] = 20;
                }
            }
            i.State = Economy.Initial(i.Opening);
            i.State.Row("assessment_period").Numbers["month"] = month - 1;
            return i;
        }

        private static Observation Observe(MonthInput i, string from, string to, string topic, int source, int received)
        {
            var id = string.Join("/", topic, from, to, source);
            var o = new Observation { Id = id, Source = "region:" + from, Recipient = "region:" + to,
                Topic = topic, SourceMonth = source, ReceivedMonth = received, BatchId = "batch/" + source + "/" + from };
            i.Known[id] = o;
            return o;
        }

        private static void Offer(MonthInput i, string seller, string buyer, long amount, long price, long places = 0)
        {
            var o = Observe(i, seller, buyer, "regional_offer", 1, 2);
            o.Values.Text["region"] = seller;
            o.Values.Numbers["grain"] = amount;
            o.Values.Numbers["unit_price"] = price;
            o.Values.Numbers["host_places"] = places;
        }

        private static Observation Paid(MonthInput i, string seller, string buyer, long grain, long silver, int month, int received)
        {
            var o = Observe(i, buyer, seller, "trade_paid", month, received);
            o.Values.Text["origin"] = seller;
            o.Values.Text["destination"] = buyer;
            o.Values.Numbers["grain"] = grain;
            o.Values.Numbers["silver"] = silver;
            return o;
        }

        private static Policy Fiscal(string kind, string rid, string government, long amount)
        {
            return new Policy { Kind = kind, Purpose = kind == "tax" ? "civil_levy" : "food_relief", Region = rid,
                Polity = government, Limit = amount, Basis = "last regional statistics", StartMonth = 2, EndMonth = 4 };
        }

        private static void MonthlyViewsAndLocalFood()
        {
            var i = OpeningMonth();
            i.Accounts["a"].Grain = 15;
            var pending = Observe(i, "a", "b", "regional_offer", 1, 3);
            pending.Values.Text["region"] = "a";
            pending.Values.Numbers["grain"] = 12;
            pending.Values.Numbers["unit_price"] = 1;
            Check(Economy.Plan(i).Flows.Count == 0, "A region bought from an undelivered statistic.");
            Offer(i, "a", "b", 12, 1);
            Offer(i, "a", "c", 12, 1);
            var plan = Economy.Plan(i);
            var grain = plan.Flows.Where(f => f.Kind == "trade").OrderBy(f => f.Destination).ToList();
            Check(grain.Count == 2 && grain.Sum(f => f.Grain) == 5 &&
                  Math.Abs(grain[0].Grain - grain[1].Grain) == 1, "Competing regions did not share the five available units.");
            Check(grain.All(f => f.Grain == f.Silver && f.Origin == "a"),
                  "The group quotation lost its total counterpayment.");
            Check(i.Accounts["a"].Grain == 15 && i.Accounts["b"].Silver == 30 && !i.State.Row("tax/a").Numbers.Any(),
                  "The planner booked a regional stock or mutated the previous period.");
            i.Accounts["a"].Grain = 10;
            Check(Economy.Plan(i).Flows.Count == 0, "A stale aggregate offer got a seller to export its subsistence reserve.");
            i.Accounts["a"].Grain = 30;
            i.Accounts["a"].People = 0;
            Check(Economy.Plan(i).Flows.Count == 0, "An empty resident account acted as a trading household.");
            i.Accounts["a"].People = 30;
            i.Pools.Add(new FlowPool { Kind = "trade", Origin = "c", Destination = "b", Grain = 20, DueMonth = 3 });
            Check(Economy.Plan(i).Flows.All(f => f.Kind != "trade" || f.Destination != "b"), "The buyer double ordered its existing inbound batch.");
            i.Options.BlockedRoutes.AddRange(new[] { "a>b", "b>a", "a>c", "c>a" });
            var blocked = Economy.Plan(i);
            Check(blocked.Flows.Count == 0 && !blocked.Signals.Any(s => s.Sender == "region:a" && s.Topic == "regional_offer"),
                  "A physically severed region exchanged goods or published a report over the cut.");
        }

        internal static void BoundedPurchasing()
        {
            var input = OpeningMonth(3);
            input.Accounts["a"].Grain = 40;
            input.Accounts["c"].Grain = 20;
            input.RouteRoom["a>b"] = input.RouteRoom["b>a"] = 4;
            Offer(input,"a","b",20,1);
            Offer(input,"c","b",10,2);
            FlowProposal[] Purchases() => Economy.Plan(input).Flows
                .Where(f=>f.Kind=="trade" && f.Destination=="b").ToArray();
            var first = Purchases();
            Check(first.Any(f=>f.Origin=="a" && f.Grain==3 && f.Silver==3) &&
                  first.Any(f=>f.Origin=="c" && f.Grain==10 && f.Silver==20),
                  "The physically impossible preferred quantity preempted a real alternative");

            var preferred = input.Known["regional_offer/a/b/1"];
            preferred.Values.Text["arrival_source"] = "an-already-settled-local-arrival";
            preferred.Values.Numbers["community_grain"] = 2;
            input.Options.Parameters["community_exchange_enabled"] = new Record { Numbers = { ["enabled"] = 1 } };
            input.RouteRoom["a>b"] = input.RouteRoom["b>a"] = 5;
            var shared = Purchases().Where(f=>f.Origin=="a").ToArray();
            Check(shared.Length==2 && shared.Any(f=>f.Purpose=="community_exchange" && f.Grain==2) &&
                  shared.Any(f=>f.Purpose=="grain_market" && f.Grain==1),
                  "Two offers for one buyer reused the same lane or forgot one return per physical ticket");

            input.RouteRoom["b>a"] = 1;
            var returnLimited = Purchases();
            Check(returnLimited.Length==1 && returnLimited[0].Origin=="c" && returnLimited[0].Grain==10,
                  "A return path with room only for its receipt still displaced an alternative");
            input.Accounts["c"].Grain = 10;
            Check(Purchases().Length==0,"A spare budget and route cannot spend a seller's protected grain");
        }

        private static void MigrationReservesReceivingFood()
        {
            var i = OpeningMonth();
            i.Accounts["a"].Grain = 13;
            i.Accounts["a"].People = 36;
            i.Accounts["b"].MigrationPressure = 8;
            Offer(i, "a", "b", 10, 1, 8);
            Offer(i, "a", "c", 10, 1);
            var plan = Economy.Plan(i);
            var movement = plan.Flows.Single(f => f.Kind == "migration");
            Check(movement.Origin == "b" && movement.Destination == "a" && movement.People == 3 &&
                  movement.Grain == 0 && movement.Silver == 0, "The finite host group was mis-sized.");
            Check(!plan.Flows.Any(f => f.Kind == "trade"), "A host sold the food reserved for incoming residents.");
            i.Pools.Add(new FlowPool { Kind = "migration", Origin = "c", Destination = "a", People = 3, DueMonth = 4 });
            Check(Economy.Plan(i).Flows.Count == 0, "Prior migrants' food was offered again.");
            i.Pools.Clear();
            i.Accounts["b"].MigrationPressure = 0;
            Check(Economy.Plan(i).Flows.All(f => f.Kind != "migration"), "People left without persistent local need.");
        }

        private static void SettlementChangesLaterChoice()
        {
            var i = OpeningMonth(3);
            i.Accounts["a"].Grain = i.Accounts["c"].Grain = 15;
            i.Accounts["b"].Grain = 19; // The buyer wants just one more unit.
            var prior = Paid(i, "a", "b", 4, 8, 2, 4);
            var unchanged = Economy.Plan(i);
            var quote = unchanged.Signals.Single(s => s.Sender == "region:a" && s.Recipient == "region:b" && s.Topic == "regional_offer");
            Check(quote.Values.N("unit_price") == 2 && !quote.Values.Numbers.ContainsKey("paid_month"), "Future payment improved terms early.");
            prior.ReceivedMonth = 3;
            var after = Economy.Plan(i);
            var settled = after.Signals.Single(s => s.Sender == "region:a" && s.Recipient == "region:b" && s.Topic == "regional_offer");
            Check(settled.Values.N("unit_price") == 1 && settled.Values.S("payment_batch") == prior.BatchId, "Actual returned silver did not change buyer-specific terms.");
            var other = after.Signals.Single(s => s.Sender == "region:a" && s.Recipient == "region:c" && s.Topic == "regional_offer");
            Check(other.Values.N("unit_price") == 2, "One buyer learned another partner's paid terms.");
            string BuyerSource(DomainPlan posted)
            {
                var next = OpeningMonth(4);
                foreach (var rid in new[] { "a", "b", "c" }) next.Accounts[rid].Grain = i.Accounts[rid].Grain;
                foreach (var s in posted.Signals.Where(s => s.Topic == "regional_offer" && s.Recipient == "region:b"))
                {
                    var o = Observe(next, s.Values.S("region"), "b", s.Topic, 3, 4);
                    o.Values = s.Values;
                }
                return Economy.Plan(next).Flows.Single(f => f.Kind == "trade" && f.Destination == "b").Origin;
            }
            Check(BuyerSource(unchanged) == "c" && BuyerSource(after) == "a", "The next buyer did not switch actual sourcing after settled terms.");
            i.Options.Parameters["economy"] = new Record();
            i.Options.Parameters["economy"].Numbers["trade_feedback_enabled"] = 0;
            Check(BuyerSource(Economy.Plan(i)) == "c", "Cutting the feedback channel did not restore the prior source.");
        }

        private static void FiscalCustodyAndQualifiedService()
        {
            var i = OpeningMonth();
            i.Accounts["b"].People = 126;
            i.Accounts["b"].AbleWorkers = 65;
            i.Policies.Add(Fiscal("tax", "b", "south", 20));
            i.Policies.Add(Fiscal("tax", "b", "north", 20));
            i.Policies.Add(Fiscal("relief", "b", "north", 3));
            i.Policies.Add(Fiscal("relief", "c", "north", 3));
            var paid = Paid(i, "b", "a", 8, 16, 1, 2);
            var gift = Observe(i, "a", "b", "relief_arrived", 1, 2);
            gift.Values.Numbers["amount"] = 80;
            var plan = Economy.Plan(i);
            var tax = plan.Flows.Single(f => f.Kind == "tax");
            var ledger = plan.State.Rows["tax/b"];
            Check(ledger.N("assessed") == 5 && ledger.N("sale_due") == 2 && ledger.N("remitted") == 0 &&
                  tax.Silver == 1 && tax.Destination == "treasury:north", "Claim, true settled sale, or actual processing rate crossed ownership.");
            var grants = plan.Flows.Where(f => f.Kind == "relief").ToArray();
            Check(grants.Length == 2 && grants.All(g => g.Silver == 2 && g.Origin == "treasury:north"), "A common treasury overpaid or favoured iteration order.");
            i.Accounts["b"].CivilCapacityBonus = 2;
            var served = Economy.Plan(i);
            Check(served.Flows.Single(f => f.Kind == "tax").Silver == 3 && served.State.Rows["tax/b"].N("assessed") == 5,
                  "Civil service printed tax liabilities or failed to release processing capacity.");
            i.Accounts["b"].QualifiedServiceWorkers = 0;
            Check(Economy.Plan(i).Flows.All(f => f.Kind != "tax"), "Unassigned but able residents collected a levy.");
            i.Accounts["b"].QualifiedServiceWorkers = 3;
            i.Accounts["b"].QualifiedWorkers = 0;
            Check(Economy.Plan(i).Flows.All(f => f.Kind != "tax"), "An empty credential roster supplied staffed workers.");
            i.Accounts["b"].QualifiedWorkers = 5;
            i.Month = 3;
            i.State = served.State;
            var remittance = Observe(i, "b", "b", "tax_remitted", 2, 3);
            remittance.Values.Text["region"] = "b";
            remittance.Values.Numbers["amount"] = 1;
            i.Options.Relief = false;
            var next = Economy.Plan(i);
            var current = next.State.Rows["tax/b"];
            Check(current.N("assessed") == 8 && current.N("remitted") == 1 && current.N("due") == 7 &&
                  current.N("sale_assessed") == 2 && current.N("sale_due") == 1, "A prior sale or remittance was assessed twice.");
            Check(next.Flows.All(f => f.Kind != "relief") && paid.Values.N("silver") == 16, "Closed relief or existing settled silver changed.");
            var reported = next.Signals.Single(s => s.Sender == "region:b" && s.Recipient == "polity:north" && s.Topic == "regional_return");
            Check(reported.Lag >= 1 && reported.Values.N("sale_levy_due") == 1 && reported.Values.N("tax_remitted") == 1,
                  "Receivable, amount paid and future reported capacity became indistinguishable.");
        }

        private static void AlreadyDispatchedAssessmentCannotBeCollectedAgain()
        {
            var i = OpeningMonth(2);
            i.Accounts["b"].CivilCapacityBonus = 12;
            i.Accounts["b"].QualifiedWorkers = 8;
            i.Accounts["b"].QualifiedServiceWorkers = 8;
            i.Policies.Add(Fiscal("tax", "b", "north", 20));
            Paid(i, "b", "a", 16, 32, 1, 2);
            var first = Economy.Plan(i);
            var actual = first.Flows.Single(f => f.Kind == "tax");
            Check(actual.Silver == 5, "One household unit plus four settled turnover units ought to be collectible.");
            i.State = first.State;
            i.Month = 3;
            i.Pools.Add(new FlowPool { Kind = "tax", Origin = "b", Destination = "treasury:north",
                Silver = actual.Silver, StartMonth = 2, DueMonth = 5 });
            var unreported = Economy.Plan(i);
            var pending = unreported.State.Rows["tax/b"];
            Check(pending.N("remitted") == 0 && pending.N("due") == 6 && pending.N("awaiting_debit_report") == 5 &&
                  unreported.Flows.Single(f => f.Kind == "tax").Silver == 1, "A dispatched tax was collected twice before its local debit report.");
            var reported = Observe(i, "b", "b", "tax_remitted", 2, 3);
            reported.Values.Text["region"] = "b";
            reported.Values.Numbers["amount"] = 5;
            var confirmed = Economy.Plan(i);
            var ledger = confirmed.State.Rows["tax/b"];
            Check(ledger.N("remitted") == 5 && ledger.N("due") == 1 && ledger.N("tax_in_transit") == 5 &&
                  ledger.N("awaiting_debit_report") == 0 && confirmed.Flows.Single().Silver == 1,
                  "The same principal was subtracted twice as soon as the sending office received its aggregate debit report.");
        }

        public static void Run()
        {
            MonthlyViewsAndLocalFood();
            BoundedPurchasing();
            MigrationReservesReceivingFood();
            SettlementChangesLaterChoice();
            FiscalCustodyAndQualifiedService();
            AlreadyDispatchedAssessmentCannotBeCollectedAgain();
        }
    }
}
