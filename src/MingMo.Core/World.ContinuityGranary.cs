using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string Pantry = "granary/", GrainOrder = "granary/order/";
        private const int GrainSigning = MarketIssue + 3600;

        private bool GrainRule(string flag) =>
            !options.Parameters.TryGetValue("economy", out var e) || e.N(flag, 1) != 0;

        // A substituted planner owns its own offers. Do not invent an opening
        // market for an economy which never authorized one.
        private bool DailyGrainMarket => rules["economy"].Plan == Economy.Plan &&
            GrainRule("trade_enabled") && GrainRule("market_reports_enabled");

        private static IEnumerable<Record> Orders(DomainState frame) =>
            WithPrefix(frame, GrainOrder).Select(p => p.Value);

        private void PrepareGranaryDay(int day, WorldState closed, DomainState plan)
        {
            if (!DailyGrainMarket) return;
            var prior = closed.Domains[DayFrame];
            foreach (var p in WithPrefix(prior, GrainOrder))
            {
                var old = p.Value;
                if (old.N("remaining") == 0 && old.N("held_silver") == 0 && old.S("stage") != "inbox" &&
                    (old.N("expires") < day || ReliefOrder(old) && (old.N("paid_day") > 0 || old.N("refunded_day") > 0)) &&
                    old.N("paid_day") < day-1 && old.N("refunded_day") < day-1) continue;
                plan.Rows.Add(p.Key, EnvironmentRules.CloneRecord(old));
            }

            // The buyer knows the full authorization, not the seller's future
            // award. Keep the entire request covered until the cargo or the
            // rejection reaches the buyer. Other committed purchases count too.
            var incoming = closed.FlowPools.Values.Where(f => f.Status == "in_transit" &&
                (f.Kind == "migration" || f.Kind == "trade")).ToLookup(f => f.Destination, StringComparer.Ordinal);
            var held = Orders(prior).Where(o => o.N("ordered_day") > 0 && o.N("delivered_day") == 0 &&
                o.N("refunded_day") == 0).ToLookup(o => o.S("buyer"), StringComparer.Ordinal);
            foreach (var id in opening.Regions.Keys)
            {
                var key = Pantry + id;
                var book = plan.Row(key);
                PlanReliefFunds(day,closed,plan,id);
                if (prior.Rows.TryGetValue(key, out var last))
                {
                    foreach (string field in new[]{"purchased","sold","paid","received"})
                        book.Numbers[field] = last.N(field);
                    foreach (var entry in last.Numbers.Where(n => n.Key.StartsWith("compact_asked/",StringComparison.Ordinal) && day<=n.Value))
                        book.Numbers[entry.Key] = entry.Value;
                    foreach (var entry in last.Numbers.Where(n => n.Key.StartsWith("relief_referral/",StringComparison.Ordinal)))
                        book.Numbers[entry.Key] = entry.Value;
                }
                // A booked guest reserves a meal below. Their travel food
                // can still be eaten on the road and is no purchase here.
                long committed = incoming[id].Sum(f => f.Kind == "trade" ? f.Grain : 0) +
                    held[id].Sum(o => o.N("requested") - o.N("held_grain"));
                long capacity = closed.Assets.TryGetValue(id + "/granary", out var store) ?
                    store.UsableCapacity : long.MaxValue;
                var local = plan.Rows["local/"+id];
                long replacement = 0;
                if (local.N("harvest_need") > 0 && local.N("grain_after_ration") > 0)
                {
                    // Protect local meals until the earliest ordinary resupply.
                    // A desk without a signer cannot count on placing an order.
                    long wait = local.N("harvest_meals");
                    if (!PersonalPurchases || GrainBuyerAvailable(local))
                    {
                        foreach (var edge in opening.Routes.Values)
                        {
                            if (!edge.Listed || edge.Destination != id) continue;
                            var contact = GrainContact(edge);
                            if (contact != null)
                                wait = Math.Min(wait, 2L * (GrainDays(contact,true) + 1L + edge.TravelDays) + 1);
                        }
                    }
                    book.Numbers["replacement_days"] = wait;
                    replacement = StapleRequirement(id,closed.Accounts[id].People,wait);
                }
                GrainMarket.Review(opening.Regions[id], closed.Accounts[id], local,
                    book, incoming[id].Sum(f => f.People), committed, capacity, replacement);
            }
        }

        // Morning signatures use only prior correspondence. In particular,
        // tonight's arrival cannot expose or replace an offer this morning.
        private void SignGranaryDay(int day, WorldState closed, DomainState plan, SortedDictionary<string,long> room)
        {
            if (!DailyGrainMarket) return;
            ReadGrainOffers(day, closed, plan);
            foreach (var group in Orders(plan).Where(o => o.S("stage") == "visible" &&
                o.N("heard_day") < day).GroupBy(o => o.S("buyer"), StringComparer.Ordinal))
            {
                foreach (var row in group.OrderBy(o => o.N("unit_price")).ThenBy(o => GrainDays(o,false))
                    .ThenBy(o => o.S("seller"), StringComparer.Ordinal))
                    SignGrainOrder(day, plan, room, row);
            }
            SeekGrainMandates(day,closed,plan);
        }

        private void RouteGranaryDay(int day, WorldState closed, DomainState plan, SortedDictionary<string,long> room)
        {
            if (!DailyGrainMarket) return;
            foreach (var row in Orders(plan).ToArray())
            {
                if (row.S("stage") == "sealed_return")
                    CheckInOriginal(day, closed.Domains[DayFrame], plan, row);
                else if (row.N("remaining") > 0 && TravelTradeLeg(day, plan, row) &&
                    !RetainOriginal(day, plan, row))
                    ReceiveGrainLetter(day, row);
                if (row.S("stage") == "await_letter" && row.N("ordered_day") < day)
                    PostSignedOrder(day,plan,room,row);
                if (row.S("stage") == "inbox" && row.N("inquiry_received") < day)
                    AnswerGrainInquiry(day, closed, plan, room, row);
            }
            AllocateGrain(day, closed, plan, room);
            foreach (var row in Orders(plan).Where(o => o.S("stage") == "await_letter" && o.N("ordered_day") == day).ToArray())
                PostSignedOrder(day,plan,room,row);
        }

        private void SeekGranaryDay(int day, WorldState closed, DomainState plan, SortedDictionary<string,long> room)
        {
            if (!DailyGrainMarket) return;
            // Before the first ordinary regional reports, a buyer can ask
            // known neighbours. Thereafter use the delivered regional mail.
            AskGrainAgain(day,closed,plan,room);
            ReconsiderGrain(day,closed,plan,room);
            if (day < 30) SeekOpeningGrain(day, closed, plan, room);
            SeekRelief(day, closed, plan, room);
            SeekCompactGrain(day, closed, plan, room);
            SendIntroductions(day,closed,plan,room);
            SeekLocalGrain(day,closed,plan,room);
        }

        private bool SendGrainLetter(int day, DomainState plan, SortedDictionary<string,long> room,
            Record row, string edge, string stage)
        {
            if (IndirectGrain(row)) return SendReliefLetter(day,plan,room,row,edge,stage);
            if (!StartTradeLeg(day, plan, room, row, edge, SecondsPerDay)) return false;
            row.Text["stage"] = stage;
            return true;
        }

        private static void ReceiveGrainLetter(int day, Record row)
        {
            switch (row.S("stage"))
            {
                case "inquiry":
                    row.Numbers["inquiry_received"] = day;
                    row.Text["stage"] = "inbox";
                    break;
                case "quote":
                    row.Numbers["heard_day"] = day;
                    row.Text["stage"] = row.N("offered") == 0 ? "unavailable" : "visible";
                    break;
                case "order":
                    row.Numbers["broker_day"] = day;
                    row.Text["stage"] = "at_market";
                    break;
                case "decline":
                    row.Numbers["refunded_day"] = day;
                    row.Text["stage"] = "refunded";
                    break;
                default: throw new InvalidOperationException("Invalid grain correspondence");
            }
        }

        private RouteSpec GrainReturn(RouteSpec route) => opening.Routes.Values.Where(e =>
            e.Origin == route.Destination && e.Destination == route.Origin && e.Listed)
            .OrderBy(e => e.TravelDays).ThenBy(e => e.Id, StringComparer.Ordinal).FirstOrDefault();

        private Record GrainContact(RouteSpec route)
        {
            var back = GrainReturn(route);
            if (back == null || !opening.Regions[route.Origin].MarketContacts.Contains(route.Destination) ||
                !opening.Regions[route.Destination].MarketContacts.Contains(route.Origin)) return null;
            return new Record { Text = { ["out"] = route.Id, ["back"] = back.Id,
                ["seller"] = route.Origin, ["buyer"] = route.Destination } };
        }

        private void SeekOpeningGrain(int day, WorldState closed, DomainState plan, SortedDictionary<string,long> room)
        {
            foreach (var route in opening.Routes.Values)
            {
                string buyer = route.Destination;
                var book = plan.Rows[Pantry+buyer];
                if (GrainMarket.Demand(book,0) == 0 || book.N("budget") == 0 || !route.Listed ||
                    plan.Rows.ContainsKey(GrainOrder+route.Id)) continue;
                if (PersonalPurchases && !GrainBuyerAvailable(plan.Rows["local/"+buyer])) continue;
                var row = GrainContact(route);
                if (row == null) continue;
                if (book.N("seek") == 0)
                {
                    long ordinary = 2L * (GrainDays(row,true) + 1L + GrainDays(row,false)) + 1;
                    long cover = MandateCover(day,plan,buyer,closed.Accounts[buyer].People,plan.Rows["local/"+buyer]);
                    if (cover < ordinary || cover >= ordinary + reviews.Local(closed.Day).Next - closed.Day) continue;
                }
                RequestGrain(day,closed,plan,room,route,row,book);
            }
        }

        private void AnswerGrainInquiry(int day, WorldState closed, DomainState plan,
            SortedDictionary<string,long> room, Record row)
        {
            if (ReliefOrder(row) && ForwardRelief(day,plan,room,row)) return;
            string seller = row.S("seller");
            if (!SendGrainLetter(day, plan, room, row, row.S("out"), "quote")) return;
            var terms = GrainTerms(day,closed,plan,row);
            row.Numbers["offered"] = day - row.N("inquiry_day") > 30 ? 0 : terms.N("grain");
            row.Numbers["unit_price"] = terms.N("unit_price");
            row.Numbers["quoted_day"] = day;
            long term = IndirectGrain(row) && row.N("offered") > 0 ? 90L : 30L;
            if (atlas!=null && row.N("offered")>0 && !IndirectGrain(row))
            {
                // The seller has just received a dated inquiry by the same
                // service the buyer will use to place an order. Allow the
                // scheduled quote trip, that observed return time and the
                // two separate review cuts. No future closure is knowable.
                long measured = row.N("inquiry_received")-row.N("inquiry_day");
                if(measured<1)throw new InvalidOperationException("Undated market inquiry");
                long cycle = checked(GrainDays(row,false)+measured+2);
                row.Numbers["observed_inquiry_days"]=measured;
                row.Numbers["quoted_cycle_days"]=cycle;
                // The ordinary regional report horizon still bounds the
                // offer. Licences and compact terms can lapse earlier.
                term=Math.Max(term,Math.Min(90,cycle));
            }
            row.Numbers["expires"] = checked(day+term);
            row.Text["quote"] = ReliefOrder(row) ?
                Key(AidQuote,seller,row.S("buyer"),Number(day),row.S("out")) :
                Key("opening_grain", seller, row.S("buyer"), Number(day));
            if (Introduction(row)) row.Text["quote"]=Key("introduced_quote",row.S("out"),Number(day));
            if (CompactOrder(row)) QuoteCompact(closed,day,row);
        }

        // A seller knows its own unsettled subscriptions, including those
        // whose outcome is still in the post. Never inspect the far desk's
        // decision or cancel the original escrow to avoid a round trip.
        private static bool PendingPurchase(int day, DomainState plan, string buyer, string seller) =>
            Orders(plan).Any(o => !IndirectGrain(o) && o.S("buyer") == buyer &&
                o.S("seller") == seller && o.N("ordered_day") > 0 &&
                // A receipt in tonight's route pass must not release an
                // obligation for later keys in the same pass.
                (o.N("delivered_day") == 0 || o.N("delivered_day") >= day) &&
                (o.N("refunded_day") == 0 || o.N("refunded_day") >= day));

        private Record GrainTerms(int day, WorldState closed, DomainState plan, Record row)
        {
            string seller = row.S("seller");
            var a = closed.Accounts[seller];
            var j = closed.Jurisdictions[seller];
            var terms = new Record();
            var supply=plan.Rows[Pantry+seller];
            // A second-hand shortage is not a buyer's emergency application.
            bool urgent=!Introduction(row) && GrainMarket.Emergency(row);
            long quoted=urgent ? supply.N("sale") : supply.N("routine_sale",supply.N("sale"));
            GrainMarket.Quote(terms, quoted, a.Need, false);
            if (seasonalProvision && urgent) row.Numbers["urgent_request"]=1;
            long offer = terms.N("grain");
            // The seller reviews a delivered letter under today's authority.
            // Opening seats apply only until the first register has closed.
            bool useRegister = closed.Month > 0 || IndirectGrain(row) || CompactOrder(row);
            if (opening.Metadata.S("market_registration_model") != "regional_register/1")
                row.Text["channel"] = "grain_market";
            else if (useRegister ? LocalGrainLicense(day,closed,row,j) : GrainMarket.OpeningLicense(opening, seller, j))
            {
                row.Text["channel"] = "licensed_market";
                if (!useRegister) row.Numbers["market_valid_until"] = 6;
                row.Text["market_controller"] = j.Controller;
                row.Text["market_collector"] = j.Collector;
            }
            else if (GrainRule("temporary_markets_enabled") && a.Shortfall == 0 && urgent)
            {
                row.Text["channel"] = "temporary_market";
                offer = GrainMarket.TemporaryStock(offer, row);
            }
            else offer = 0;
            if (offer > 0 && !IndirectGrain(row) && PendingPurchase(day,plan,seller,row.S("buyer")))
            {
                row.Text["sale_refusal"] = "reverse_purchase";
                offer = 0;
            }
            terms.Numbers["grain"] = offer;
            return terms;
        }

        private void ReadGrainOffers(int day, WorldState closed, DomainState plan)
        {
            if (closed.Month == 0) return;
            foreach (var note in closed.Known.Values)
            {
                if (note.Topic != "regional_offer" || note.Status != "received" || !IsPost(note) ||
                    !PostCurrent(note, day) || note.Values.N("post_readable_day") > day) continue;
                var v = note.Values;
                string seller = v.S("region"), edge = v.S("post_edge/0");
                if (note.Source != "region:"+seller || !opening.Routes.TryGetValue(edge, out var route) ||
                    route.Origin != seller ||
                    note.Recipient != "region:"+route.Destination || v.N("post_sent_day")+90 < day) continue;
                var key = GrainOrder + edge;
                if (plan.Rows.TryGetValue(key, out var prior) &&
                    (prior.S("quote") == note.Id || prior.N("quoted_day") >= v.N("post_sent_day") ||
                     prior.N("remaining") > 0 || prior.S("stage") == "inbox" ||
                     prior.N("held_silver") > 0 || prior.N("refunded_day") == day)) continue;
                if (v.N("grain") < 1 || v.N("unit_price") < 1)
                {
                    if (prior?.S("stage") == "visible") prior.Text["stage"] = "superseded";
                    continue;
                }
                var row = GrainContact(route);
                if (row == null) continue;
                row.Text["quote"] = note.Id;
                row.Text["basis"] = note.BatchId;
                row.Text["channel"] = v.S("market_channel", "grain_market");
                row.Text["market_controller"] = v.S("market_controller");
                row.Text["market_collector"] = v.S("market_collector");
                row.Numbers["market_valid_until"] = v.N("market_valid_until");
                row.Numbers["offered"] = v.N("grain");
                row.Numbers["unit_price"] = v.N("unit_price");
                row.Numbers["quoted_day"] = v.N("post_sent_day");
                row.Numbers["heard_day"] = v.N("post_received_day");
                row.Numbers["expires"] = v.N("post_sent_day") + 90;
                row.Text["stage"] = "visible";
                plan.Rows[key] = row;
            }
        }

        private void SignGrainOrder(int day, DomainState plan, SortedDictionary<string,long> room, Record row)
        {
            string buyer = row.S("buyer");
            var book = plan.Rows[Pantry+buyer];
            long lead = PurchaseForecast(day,plan,row).lead;
            long demand = IndirectGrain(row) ? book.N("seek") : GrainMarket.Demand(book,lead);
            if (demand == 0 || !IndirectGrain(row) && PendingPurchase(day,plan,buyer,row.S("seller"))) return;
            if (!CompactAuthorized(state,day,row,"buyer")) { row.Text["stage"]="expired"; return; }
            bool relief = ReliefOrder(row);
            if (!plan.Rows.TryGetValue(Fund+buyer, out var fund) && relief) return;
            long budget = relief ? fund.N("available") : book.N("budget");
            long requested = Math.Min(row.N("offered"), Math.Min(demand, budget / row.N("unit_price")));
            if (requested == 0) { book.Text["stage"] = "no_cash"; return; }
            long deadline = row.N("expires");
            if (row.S("channel") == "licensed_market") deadline = Math.Min(deadline, 30L*row.N("market_valid_until"));
            if (day + (long)GrainDays(row,true) + 1 > deadline)
            {
                row.Text["stage"] = "expired";
                return;
            }
            // On the fixed timetable a signed order leaves immediately. Check
            // the whole path without taking a courier before authorization.
            bool ready = atlas != null ? !IsClosed(row.S("back"),CloseAt(day-1)+GrainSigning) :
                IndirectGrain(row) ? ReliefRoom(day,room,GrainPath(row,true),Array.Empty<string>()) > 0 :
                CanDispatch(CloseAt(day),room,row.S("back"));
            if (!ready)
            {
                book.Text["stage"] = "no_route";
                return;
            }
            if (!ChooseGrainOrder(day,plan,row,book,requested,relief ? fund : null)) return;
            if (atlas == null && !SendGrainLetter(day,plan,room,row,row.S("back"),"order"))
                throw new InvalidOperationException("Authorized grain order lost its courier");
            HoldGrainOrder(day,plan,row,requested,book,fund,deadline);
        }

        private void HoldGrainOrder(int day, DomainState plan,
            Record row, long requested, Record book, Record fund, long deadline)
        {
            long charge = checked(requested * row.N("unit_price"));
            row.Numbers["requested"] = requested;
            row.Numbers["ordered_day"] = day;
            row.Numbers["held_silver"] = row.Numbers["escrow"] = charge;
            if (ReliefOrder(row)) ReserveRelief(fund,row,plan.Rows[GrainSignature+row.S("out")],charge);
            else
            {
                Add(plan.Rows["local/"+row.S("buyer")], "available_cash", -charge);
                Add(book, "budget", -charge);
            }
            GrainMarket.Commit(book,requested);
            book.Text["stage"] = "ordered";
            if (atlas == null) return;
            row.Numbers["last_send_day"] = deadline - GrainDays(row,true) - 1;
            row.Text["stage"] = "await_letter";
        }

        // A signature at 10:00 cannot depend on the road at the evening
        // departure. Keep one escrow while waiting. Only a letter still in
        // the buyer's hands may be cancelled without a return journey.
        private void PostSignedOrder(int day, DomainState plan, SortedDictionary<string,long> room, Record row)
        {
            if (day > row.N("last_send_day"))
            {
                row.Text["stage"] = "refunded";
                row.Numbers["refunded_day"] = row.Numbers["unsent_expired_day"] = day;
            }
            else if (SendGrainLetter(day,plan,room,row,row.S("back"),"order"))
                row.Numbers["order_sent_day"] = day;
            else
            {
                row.Text["stage"] = "await_letter";
                DeniedCarrier(plan,room,row.S("back"),CloseAt(day));
            }
        }
    }
}
