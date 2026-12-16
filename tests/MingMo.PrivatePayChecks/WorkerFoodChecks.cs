using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Controlled completed work, risk and market inputs. Payroll posting, report
        // delivery, food clearing and household ration posting are production code.
        private enum FoodCase
        {
            Purchase, NoRisk, NoPresence, NoOldOffer, SameMonthReceipt, NoCurrentConsent,
            NoOpeningCash, AtHouseholdReserve, InboundClaim, AlreadyStored, PurchaseDisabled
        }

        public static void CheckWorkerPurchases()
        {
            foreach (FoodCase scenario in Enum.GetValues(typeof(FoodCase)))
                RunWorkerFoodCase(scenario);
            MixedSettlement(3);
            MixedSettlement(0);
        }

        // Controlled pre-cleared quantity. Exercise the normal charge and
        // refund path with five silver on one sale and three on own account.
        private static void MixedSettlement(long worked)
        {
            const string rid = "jianghuai", sale = "sale", basis = "mixed";
            var o = new WorldOptions { StartYear = 1640 };
            o.Parameters["earned_livelihood"] = new Record { Numbers = { ["worker_payment_day_delivery_enabled"] = 0 } };
            var world = Game.OpenNew(o, Game.WorldBaseline);
            var local = world.state.Accounts[rid];
            var workers = world.state.Accounts[WageHolder(rid)];
            long before = local.Silver;
            var job = new WageReservation { Region = rid, Month = 1, WorkedUnits = worked,
                Offer = new Fact { Basis = basis, Numbers = { ["hours"] = 4, ["unit_wage"] = 2 },
                    Refs = { sale, "capital/" + basis } } };
            local.Numbers[CottonIncome + sale] = 2;
            local.Numbers[GeneralIncome + sale] = 3;
            job.Funds.Add(sale, 5);
            job.Funds.Add("capital/" + basis, 3);
            local.Silver -= job.ReservedSilver;
            var entries = new List<Fact>();
            world.SettlePrivateWork(world.state, new List<WageReservation> { job }, entries);
            var reserve = entries.Single(f => f.Topic == "private_wage_reserved");
            var release = entries.Single(f => f.Topic == "private_wage_released");
            Require(reserve.N("offered_hours") == 4 && reserve.N("reserved_silver") == 8 &&
                release.N("released_silver") == 8 - 2 * worked && workers.Silver == 2 * worked &&
                local.Silver + workers.Silver == before && local.N(CottonIncome + sale) == (worked == 0 ? 2 : 0) &&
                local.N(GeneralIncome + sale) == (worked == 0 ? 3 : 0), "Mixed payroll did not reconcile");
            if (worked > 0)
            {
                var paid = entries.Single(f => f.Topic == "private_wage_settled");
                Require(paid.N("funding/sale") == 5 && paid.N("funding/capital/" + basis) == 1 &&
                    paid.N("worked_hours") == 3 && paid.N("paid_silver") == 6 &&
                    paid.N("output_units") == 3 && paid.N("fiber_used") == 3, "Wrong charge order");
            }
            Console.WriteLine($"PASS mixed payroll reserve=8 units={worked} refund={8 - 2 * worked}");
        }

        private static Fact FoodAsk(string topic, string region, string buyer, int month)
        {
            var f = new Fact { Topic = topic, Subject = region, Basis = Key(topic, region, Number(month)) };
            f.Text["buyer"] = buyer;
            f.Text["worker_group"] = WageGroup;
            f.Numbers["as_of"] = month;
            f.Numbers["grain"] = 1;
            return f;
        }

        private static void RunWorkerFoodCase(FoodCase scenario)
        {
            const string rid = "jianghuai";
            const int paidMonth = 1, riskMonth = 2, offerMonth = 3, buyMonth = 5;
            const long dailyRation = 2;
            string walletId = WageHolder(rid);
            var opts = new WorldOptions { StartYear = 1644, Seed = 0 };
            opts.Parameters["private_employment"] = new Record();
            opts.Parameters["private_employment"].Numbers["enabled"] = 1;
            opts.Parameters["earned_livelihood"] = new Record();
            opts.Parameters["earned_livelihood"].Numbers["enabled"] = 1;
            if (scenario == FoodCase.PurchaseDisabled)
                opts.Parameters["earned_livelihood"].Numbers["grain_purchase_enabled"] = 0;
            var w = Game.Open(opts);
            var d = w.state;
            var seller = d.Accounts[rid];
            var wallet = d.Accounts[walletId];
            long totalMoney = seller.Silver + wallet.Silver;
            long initialPeople = seller.People;

            // One previously matched and funded spinning shift. Settlement writes the
            // recipient's money and employment anchor. This case does not test hiring.
            var job = new WageReservation {
                Region = rid, Month = paidMonth, WorkedUnits = 1,
                Offer = new Fact { Basis = "fixture/matched-shift", Numbers = { ["hours"] = 1, ["unit_wage"] = 1 } }
            };
            const string proceeds = "fixture/settled-cotton-return";
            job.Funds.Add(proceeds, 1);
            seller.Numbers[CottonIncome + proceeds] = 1;
            seller.Silver -= job.ReservedSilver;
            var payroll = new Batch { Month = paidMonth };
            payroll.Facts["settlement"] = new List<Fact>();
            w.SettlePrivateWork(d, new List<WageReservation> { job }, payroll.Facts["settlement"]);
            d.Batches[paidMonth] = payroll;
            var pay = payroll.Facts["settlement"].Single(f => f.Topic == "private_wage_settled");
            Require(pay.N("paid_silver") == 1 && wallet.Silver == 1 && wallet.People == 0 &&
                wallet.S("last_wage_basis") == pay.Basis && wallet.N("last_wage_month") == paidMonth,
                "M1 paid work failed to credit the actual wage wallet");

            var priorRisk = new Batch { Month = riskMonth };
            priorRisk.Regions[rid] = new RegionSettlement {
                Need = dailyRation, Consumed = scenario == FoodCase.NoRisk ? dailyRation : dailyRation - 1
            };
            d.Batches[riskMonth] = priorRisk;
            var offered = new Batch { Month = offerMonth, Id = "fixture/offer-period" };
            var sellerOffer = FoodAsk("worker_food_offer", rid, walletId, offerMonth);
            sellerOffer.Text["seller"] = rid;
            sellerOffer.Numbers["unit_price"] = 1;
            offered.Facts["economy"] = new List<Fact> { sellerOffer };
            var signal = new Signal { Sender = "region:" + rid, Recipient = "region:" + rid,
                Topic = sellerOffer.Topic, Lag = scenario == FoodCase.SameMonthReceipt ? 2 : 1 };
            signal.Values.Text["seller"] = rid;
            signal.Values.Text["buyer"] = walletId;
            signal.Values.Numbers["as_of"] = offerMonth;
            signal.Values.Numbers["grain"] = 1;
            signal.Values.Numbers["unit_price"] = 1;
            signal.Values.Numbers["valid_until"] = offerMonth + 3;
            string quoteId = Key("stat", Number(offerMonth), signal.Sender, signal.Recipient, signal.Topic, "");
            if (scenario != FoodCase.NoOldOffer)
            {
                w.VerifyFoodPublication(offered, "economy", signal);
                w.AddSignal(d, offered, signal, false);
                w.MatureKnowledge(d, new Batch { Month = offerMonth + 1 });
                if (scenario == FoodCase.SameMonthReceipt)
                    w.MatureKnowledge(d, new Batch { Month = buyMonth });
            }
            d.Batches[offerMonth] = offered;
            d.Month = buyMonth - 1;

            if (scenario == FoodCase.NoPresence)
            {
                seller.MigrationOut += 1;
                seller.People -= 1;
            }
            if (scenario == FoodCase.NoOpeningCash)
            {
                wallet.Silver -= 1;
                seller.Silver += 1;
            }
            long reserve = checked(w.opening.Regions[rid].SaleReserveMonths * dailyRation);
            seller.Grain = dailyRation + reserve + (scenario == FoodCase.AtHouseholdReserve ? 0 : 1);
            if (scenario == FoodCase.AlreadyStored)
            {
                wallet.Grain = 1;
                seller.Grain -= 1;
            }
            if (scenario == FoodCase.InboundClaim)
            {
                var incoming = new FlowPool {
                    Id = "fixture/incoming", Kind = "migration", Origin = "nanjing", Destination = rid,
                    People = 1, StartMonth = buyMonth - 1, DueMonth = buyMonth + 1
                };
                d.FlowPools[incoming.Id] = incoming;
            }

            var b = new Batch { Month = buyMonth, OpeningBalances = WorldSave.Copy(d.Accounts) };
            b.Regions[rid] = new RegionSettlement { Need = dailyRation, Consumed = dailyRation };
            long oldConsumed = seller.Consumed;
            long oldStocks = seller.Grain + wallet.Grain;
            Post(seller, b.Regions[rid]);
            if (scenario == FoodCase.NoOpeningCash)
            {
                // Even a new credit in this batch cannot buy grain with zero opening silver.
                seller.Silver -= 1;
                wallet.Silver += 1;
            }
            long beforeMoney = wallet.Silver, beforeGrain = wallet.Grain;
            long beforeSellerMoney = seller.Silver, beforeSellerGrain = seller.Grain;
            long peopleBeforePurchase = seller.People;
            var market = new DomainPlan();
            var current = FoodAsk("worker_food_offer", rid, walletId, buyMonth);
            current.Text["seller"] = rid;
            current.Numbers["unit_price"] = 1;
            if (scenario != FoodCase.NoCurrentConsent) market.Facts.Add(current);
            var natural = new DomainPlan();
            var bid = FoodAsk("worker_food_bid", rid, walletId, buyMonth);
            bid.Numbers["risk_month"] = riskMonth;
            bid.Numbers["wage_month"] = paidMonth;
            bid.Numbers["max_unit_price"] = 1;
            bid.Refs.Add(pay.Basis);
            bid.Refs.Add(quoteId);
            bid.Refs.Add("region_environment_settled/" + rid + "/" + Number(riskMonth));
            natural.Facts.Add(bid);
            w.SettleWorkerFood(d, b, natural, market);
            long want = scenario == FoodCase.Purchase ? 1 : 0;
            Require(wallet.Silver == beforeMoney - want && seller.Silver == beforeSellerMoney + want &&
                wallet.Grain == beforeGrain + want && seller.Grain == beforeSellerGrain - want,
                "Incorrect purchase transfers for " + scenario);
            Require(seller.Silver + wallet.Silver == totalMoney && seller.Grain + wallet.Grain == oldStocks - dailyRation &&
                seller.Consumed == oldConsumed + dailyRation && wallet.Consumed == 0 && wallet.People == 0 &&
                seller.People == peopleBeforePurchase, "Cash, grain or census mismatch for " + scenario);
            var buys = b.Facts.TryGetValue("settlement", out var journal)
                ? journal.Where(f => f.Topic == "worker_food_purchased").ToList() : new List<Fact>();
            Require(buys.Count == want, "Incorrect settled purchase count for " + scenario);
            if (want == 0)
            {
                Console.WriteLine("PASS worker food / " + scenario + ": zero settled purchases and zero transfer");
                return;
            }
            Require(buys[0].Refs.Contains(quoteId) && buys[0].Refs.Contains(pay.Basis) &&
                buys[0].N("grain") == 1 && buys[0].N("silver") == 1 && buys[0].N("reserved_grain") == reserve &&
                seller.Grain == reserve && seller.People == initialPeople, "Purchase lacks prior pay, quote or actual surplus");

            // Next period the same residents still eat two units. One is now owned
            // by the worker group, so only one comes from the region's warehouse.
            const int useMonth = buyMonth + 1;
            var usePlan = new DomainPlan();
            usePlan.Regions[rid] = new RegionSettlement { Need = dailyRation, Consumed = dailyRation };
            var use = FoodAsk("worker_food_use", rid, walletId, useMonth);
            usePlan.Facts.Add(use);
            long preUseStock = seller.Grain, preUseConsumed = seller.Consumed;
            Post(seller, usePlan.Regions[rid]);
            var foodJournal = new List<Fact>();
            Require(w.UseWorkerFood(d, rid, usePlan, useMonth, foodJournal) == 1 &&
                wallet.Grain == 0 && wallet.Consumed == 0 && seller.Grain == preUseStock - (dailyRation - 1) &&
                seller.Consumed == preUseConsumed + dailyRation && foodJournal.Single().N("grain") == 1,
                "Group food did not substitute exactly one unit of the residents' existing ration");
            Require(w.UseWorkerFood(d, rid, usePlan, useMonth, foodJournal) == 0 && foodJournal.Count == 1,
                "An empty wallet was eaten twice");
            Console.WriteLine("PASS worker food / M1 paid 1; M3 offer reached M4; M5 purchased 1 for 1; M6 ate 2 total (1 regional + 1 wallet)");
        }
    }
}
