using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool LicensedGrain(int day, WorldState closed, Record order)
        {
            if (day > order.N("expires") || !CompactAuthorized(closed,day,order,"seller") ||
                !CompactAuthorized(closed,day,order,"buyer")) return false;
            if (opening.Metadata.S("market_registration_model") != "regional_register/1") return true;
            string seller = order.S("seller");
            if (order.S("channel") == "temporary_market")
                return GrainRule("temporary_markets_enabled") && closed.Accounts[seller].Shortfall == 0;
            var j = closed.Jurisdictions[seller];
            int month = BusinessMonthForDay(day);
            if (order.S("channel") != "licensed_market" || month > order.N("market_valid_until") ||
                j.Controller != order.S("market_controller") || j.Collector != order.S("market_collector")) return false;
            if (closed.Month == 0) return Continuity.GrainMarket.OpeningLicense(opening, seller, j);
            return closed.Domains["economy"].Rows.TryGetValue("market_register/"+seller, out var reg) &&
                reg.N("valid_until") >= month && j.Controller == reg.S("controller") && j.Collector == reg.S("collector");
        }

        private long RoomForGrain(int day, Record row, SortedDictionary<string,long> room)
        {
            if (IndirectGrain(row)) return ReliefRoom(day,room,GrainPath(row,false),GrainPath(row,true));
            string edge = row.S("out"), back = row.S("back");
            if (atlas!=null) return IsClosed(edge, CloseAt(day)) ? 0 : room[edge];
            if (IsClosed(edge, CloseAt(day)) || room[back] < 1 || IsClosed(back, CloseAt(day))) return 0;
            // Like TakeLot, reserve one return courier alongside the cargo.
            return Math.Max(0, room[edge] - (corridorEdges[edge].Contains(back) ? 1 : 0));
        }

        private void AllocateGrain(int day, WorldState closed, DomainState plan, SortedDictionary<string,long> room)
        {
            var ready = Orders(plan).Where(o => o.S("stage") == "at_market" && o.N("broker_day") < day);
            foreach (var source in ready.GroupBy(o => o.S("seller"), StringComparer.Ordinal))
            {
                var book = plan.Rows[Pantry+source.Key];
                // Port and community orders can cite this same delivery.
                // Like AllowQuotedTrade, enforce its single shared ceiling.
                foreach (var row in source)
                {
                    if (GrainMandate(row)) ReviewGrainMandate(day,closed,plan,row);
                    long used = closed.FlowPools.Values.Where(f => f.Kind == "trade" &&
                        f.Authorization == row.S("quote")).Sum(f => f.Grain);
                    // The seller may have placed a purchase after quoting.
                    // Keep a refusal binding while its return courier waits.
                    if (!IndirectGrain(row) && row.N("offered") > 0 && PendingPurchase(day,plan,source.Key,row.S("buyer")))
                        row.Text["sale_refusal"] = "reverse_purchase";
                    row.Numbers["unclaimed"] = row.S("sale_refusal") == "" ? Math.Max(0, row.N("offered") - used) : 0;
                }
                long Maximum(Record row) => LicensedGrain(day, closed, row) ?
                    Math.Min(Math.Min(row.N("unclaimed"), row.N("requested")), RoomForGrain(day, row, room)) : 0;
                var claims = source.ToDictionary(o => o.S("out"), Maximum, StringComparer.Ordinal);
                if (book.Numbers.ContainsKey("routine_sale"))
                {
                    // A future-facing quote expires with its actual surplus.
                    // Pro-rate ordinary applications first under the narrower
                    // ceiling. Then apply one shared physical ceiling to all.
                    var ordinary=source.Where(o=>o.N("urgent_request")==0)
                        .ToDictionary(o=>o.S("out"),o=>claims[o.S("out")],StringComparer.Ordinal);
                    var secure=Economy.Apportion(ordinary,book.N("routine_sale"),day);
                    foreach(string edge in ordinary.Keys)
                        claims[edge]=secure.TryGetValue(edge,out long cap) ? cap : 0;
                }
                var shares = Economy.Apportion(claims, book.N("sale"), day);
                foreach (var row in source)
                {
                    string edge = row.S("out");
                    shares.TryGetValue(edge, out long award);
                    long space = RoomForGrain(day, row, room);
                    long quantity = Math.Min(award, space);
                    // Only a funded order already received by the seller
                    // can expose missing capacity. A return reservation
                    // constrains this sale but creates no trip at the buyer.
                    if (atlas != null && space < row.N("requested") && LicensedGrain(day, closed, row))
                    {
                        long stock = row.N("urgent_request") > 0 ? book.N("sale") : book.N("routine_sale",book.N("sale"));
                        long demand = Math.Min(stock, Math.Min(row.N("unclaimed"), row.N("escrow") / row.N("unit_price")));
                        var route = GrainPath(row,false);
                        if (demand > space && !IsClosed(route[0], CloseAt(day)))
                        {
                            RecordPassage(plan, route[0], source.Key, "denied", demand - space);
                            Continuity.CarrierClock.Refused(row, day, demand - space);
                        }
                    }
                    if (quantity == 0)
                    {
                        long remaining=row.N("urgent_request")>0 ? book.N("sale") : book.N("routine_sale",book.N("sale"));
                        if (remaining > 0 && row.N("unclaimed") > 0 && LicensedGrain(day, closed, row))
                        {
                            Add(row, "waiting_days", 1);
                            continue;
                        }
                        if (SendGrainLetter(day, plan, room, row, edge, "decline"))
                            row.Numbers["declined_day"] = day;
                        continue;
                    }
                    if (GrainMandate(row)) row.Numbers["unit_price"] = row.N("seller_floor");
                    long payment = checked(quantity * row.N("unit_price"));
                    if (quantity > book.N("sale") || payment > row.N("escrow"))
                        throw new InvalidOperationException("Unfunded grain shipment");
                    void Reserve(string direction, long units)
                    {
                        DebitCorridor(room, direction, units);
                        // Only today's new load. Starting tomorrow RouteRoom
                        // reads the charter directly from the physical FlowPool.
                        Add(plan.Row(DailyRoad+direction), "new_load", units);
                    }
                    foreach (string id in HireLegs(GrainPath(row,false))) Reserve(id, quantity);
                    if (atlas==null) foreach (string id in GrainPath(row,true)) Reserve(id, 1);
                    Add(book, "sale", -quantity);
                    if(book.Numbers.ContainsKey("routine_sale"))
                        book.Numbers["routine_sale"]=Math.Max(0,book.N("routine_sale")-quantity);
                    Add(row, "escrow", -payment);
                    row.Numbers["grain"] = row.Numbers["held_grain"] = quantity;
                    row.Numbers["silver"] = payment;
                    row.Numbers["dispatched_day"] = day;
                    row.Text["stage"] = "cargo";
                }
            }
        }

        private void ScheduleGranary(int day, DomainState plan, Action<int,int,string,Action> at)
        {
            foreach (var row in Orders(plan).Where(o => o.N("ordered_day") == day))
                at(GrainSigning, 2, "granary/sign/"+row.S("out"), () =>
                {
                    var holder = state.Accounts[row.S("buyer")];
                    long amount = row.N("escrow");
                    if (!plan.Rows.TryGetValue(GrainSignature+row.S("out"),out var receipt) ||
                        !ConfirmLocal(receipt,day,GrainSigning,row.S("buyer"),row.S("seller"),
                            ReliefOrder(row) ? "relief_order" : "grain_order",GrainOrderBasis(row),amount))
                        throw new InvalidOperationException("Unmatched grain authorization");
                    if (ReliefOrder(row))
                    {
                        if(!ConfirmGrantParts(day,holder,row,receipt,amount))
                            throw new InvalidOperationException("Unmatched relief authorization");
                        MoveRelief(holder,row,amount,false);
                        return;
                    }
                    if (amount <= 0 || amount > UntaggedCapital(holder))
                        throw new InvalidOperationException("Grain buyer cannot spend restricted silver");
                    holder.Silver -= amount;
                });
        }

        private void GranaryCustody(Record total)
        {
            long escrow = Orders(state.Domains[DayFrame]).Sum(o => o.N("escrow"));
            if (secondInDay >= GrainSigning)
                escrow += Orders(reservedDay).Where(o => o.N("ordered_day") == OpenDayPhase).Sum(o => o.N("escrow"));
            Add(total, "silver", escrow);
            Add(total, "grain_escrow", escrow);
        }

        // Physical dispatch at close, after rations and before the monthly
        // planners. Detach the rows touched by this posting for atomic retry.
        private DomainState DispatchGranaryDay(int day, DomainState plan)
        {
            var outgoing = WithPrefix(plan, GrainOrder).Where(p => p.Value.N("dispatched_day") == day).ToArray();
            if (outgoing.Length == 0) return plan;
            var frame = new DomainState { Rows = Table(plan.Rows) };
            state.FlowPools = Table(state.FlowPools);
            int month = BusinessMonthForDay(day);
            var receipt = new Batch { Id = FreightBatch(month), Month = month, CutoffExclusive = checked(month*30) };
            foreach (var p in outgoing)
            {
                var order = frame.Rows[p.Key] = EnvironmentRules.CloneRecord(p.Value);
                string seller = order.S("seller");
                int days = GrainDays(order,false);
                long units = order.N("grain"), silver = order.N("silver");
                var stock = state.Accounts[seller];
                if (units <= 0 || stock.Grain - units < frame.Rows[Pantry+seller].N("reserve"))
                    throw new InvalidOperationException("A grain dispatch encroached on resident food");
                stock.Grain -= units;
                var goods = AddPool(state, receipt, "trade", seller, order.S("buyer"),
                    GrainPath(order,false), GrainPath(order,true), units, silver, 0,
                    days, order.S("channel"), order.S("basis"), 0,
                    authorization:order.S("quote"));
                goods.DueMonth = BusinessMonthForDay(checked(day + days));
                order.Text["goods"] = goods.Id;
                frame.Rows.Add(FreightLine+goods.Id, DispatchFreight(goods, day));
                RecordSale(state, receipt, goods, units, silver, 0, 0);
                // Preserve the signed terms after a later quote replaces the
                // live ticket. Opening inquiries have no preceding batch.
                var proof = new Fact { Topic = "grain_order_accepted", Subject = seller,
                    Basis = goods.Authorization, Refs = { goods.Id, goods.Basis } };
                foreach (string field in new[]{"buyer","channel","market_controller","market_collector"})
                    proof.Text[field] = order.S(field);
                foreach (string field in new[]{"inquiry_day","inquiry_received","food_need","local_need",
                    "quoted_day","heard_day","market_valid_until","expires","observed_inquiry_days","quoted_cycle_days","offered","unit_price",
                    "ordered_day","requested","broker_day","grain","silver"})
                    proof.Numbers[field] = order.N(field);
                if (order.N("order_sent_day") > 0)
                    proof.Numbers["order_sent_day"] = order.N("order_sent_day");
                if (GrainMandate(order))
                    foreach (string field in MandateFields) proof.Numbers[field] = order.N(field);
                if (ReliefOrder(order))
                {
                    proof.Text["purpose"] = FoodGrant;
                    proof.Text["via"] = order.S("via");
                    foreach (var part in order.Numbers.Where(p => p.Key.StartsWith(GrantShare,StringComparison.Ordinal)))
                        proof.Numbers[part.Key] = part.Value;
                }
                if (Introduction(order))
                {
                    proof.Text["purpose"]=Introduced;
                    proof.Text["via"]=order.S("via");
                    proof.Numbers["worked_day"]=order.N("worked_day");
                    proof.Refs.Add(order.S("demand_report"));
                    proof.Refs.Add(order.S("supply_report"));
                }
                if (CompactOrder(order))
                {
                    proof.Text["compact_proposal"] = order.S("compact_proposal");
                    proof.Refs.Add(order.S("compact_buyer_receipt"));
                    proof.Refs.Add(order.S("compact_seller_receipt"));
                }
                Journal(receipt, proof);
            }
            SaveFreightIncome(receipt, day, frame);
            // Cost leaves the seller at dispatch. The actual arrival belongs
            // exclusively to the freight ticket.
            foreach (var fact in receipt.Facts["settlement"])
            {
                var evidence = frame.Rows[FreightIncome+fact.Basis];
                evidence.Numbers.Remove("arrived_day");
                evidence.Numbers["dispatched_day"] = day;
            }
            return frame;
        }

        // Goods can arrive before their dispatch month's summary exists.
        // Recover the actual RecordSale evidence staged by SaveFreightIncome.
        private static bool TryDailySaleBasis(WorldState d, FlowPool goods, out Fact basis)
        {
            basis = null;
            if (!d.Domains.TryGetValue(DayFrame, out var prior) ||
                !prior.Rows.TryGetValue(FreightIncome+goods.Id, out var row) ||
                row.S("journal_topic") != "sale_inventory_basis" || row.S("journal_basis") != goods.Id ||
                row.S("journal_subject") != goods.Origin || row.S("buyer") != goods.Destination ||
                row.N("price_paid") != goods.Silver) return false;
            basis = new Fact { Subject = goods.Origin, Basis = goods.Id, Topic = "sale_inventory_basis",
                Numbers = row.Numbers, Text = row.Text };
            return true;
        }

        private void DeliverGranaryDay(int day, DomainState frame)
        {
            // Settle already delivered grain, started the payment and posted
            // remittances. This is a receipt index and returns unused escrow.
            foreach (var row in Orders(frame).ToArray())
            {
                string buyer = row.S("buyer"), seller = row.S("seller");
                if (row.S("stage") == "cargo" && state.FlowPools[row.S("goods")].Status == "settled")
                {
                    var payment = state.FlowPools.Values.Single(p => p.Kind == "payment" && p.Basis == row.S("goods"));
                    row.Text["payment"] = payment.Id;
                    row.Numbers["delivered_day"] = day;
                    row.Numbers["held_grain"] = 0;
                    row.Text["stage"] = "remit";
                    Add(frame.Rows[Pantry+buyer], "purchased", row.N("grain"));
                    Add(frame.Rows[Pantry+buyer], "paid", row.N("silver"));
                    Add(frame.Rows[Pantry+seller], "sold", row.N("grain"));
                }
                if (row.S("stage") == "remit" && state.FlowPools[row.S("payment")].Status == "settled")
                {
                    row.Numbers["paid_day"] = day;
                    row.Numbers["held_silver"] = 0;
                    row.Text["stage"] = "paid";
                    Add(frame.Rows[Pantry+seller], "received", row.N("silver"));
                }
                if (row.N("delivered_day") != day && row.N("refunded_day") != day) continue;
                RememberPurchase(day,frame,row);
                var book = frame.Rows[Pantry+buyer];
                Add(book, "pending", -row.N("requested"));
                book.Text["stage"] = row.N("delivered_day") == day ? "delivered" : "refunded";
                long refund = row.N("escrow");
                if (refund == 0) continue;
                var holder = state.Accounts[buyer];
                if (ReliefOrder(row)) MoveRelief(holder,row,refund,true);
                else holder.Silver = checked(holder.Silver + refund);
                Add(row, "held_silver", -refund);
                row.Numbers["refund"] = refund;
                row.Numbers["refunded_day"] = day;
                row.Numbers["escrow"] = 0;
            }
        }

        private void ProjectGranaryOrders(MonthInput input)
        {
            if (!DailyGrainMarket) return;
            foreach (var id in opening.Regions.Keys)
            {
                input.Accounts[id].Numbers[Continuity.GrainMarket.Pending] = checked(reservedDay.Rows[Pantry+id].N("pending") +
                    input.Accounts[id].N(AidStock));
                ProjectFoodMarket(input,input.Accounts[id],id);
            }
        }

        private void ValidateGranary(DomainState frame)
        {
            foreach (var p in WithPrefix(frame, GrainOrder))
            {
                var row = p.Value;
                if (p.Key != GrainOrder+row.S("out") || !ValidGrainPath(row) || !ValidHandback(frame,row) ||
                    row.N("escrow") < 0 || row.N("ordered_day") > state.Day ||
                    (GrainMandate(row) ? !ValidGrainMandate(row) : row.N("requested") > row.N("offered")) ||
                    row.N("grain") > row.N("requested") ||
                    row.N("escrow") + row.N("refund") + row.N("silver") != checked(row.N("requested") * row.N("max_unit_price",row.N("unit_price"))) ||
                    row.N("held_silver") != row.N("escrow") + (row.N("paid_day") == 0 ? row.N("silver") : 0))
                    throw new InvalidDataException("Invalid granary order");
                if (row.N("dispatched_day") == 0) continue;
                if (!state.FlowPools.TryGetValue(row.S("goods"), out var pool) || pool.Kind != "trade" ||
                    pool.Authorization != row.S("quote") || pool.Origin != row.S("seller") || pool.Destination != row.S("buyer") ||
                    !pool.Route.SequenceEqual(GrainPath(row,false)) || !pool.ReturnRoute.SequenceEqual(GrainPath(row,true)) ||
                    pool.Grain != row.N("grain") || pool.Silver != row.N("silver") ||
                    row.N("held_grain") != (pool.Status == "settled" ? 0 : pool.Grain) ||
                    (row.N("delivered_day") != 0) != (pool.Status == "settled"))
                    throw new InvalidDataException("Invalid granary freight");
                if (row.N("delivered_day") != 0 &&
                    (!state.FlowPools.TryGetValue(row.S("payment"), out var pay) || pay.Kind != "payment" ||
                     pay.Basis != pool.Id || pay.Silver != pool.Silver || pay.UnderlyingGrain != pool.Grain ||
                     (row.N("paid_day") > 0) != (pay.Status == "settled")))
                    throw new InvalidDataException("Invalid granary remittance");
            }
        }
    }
}
