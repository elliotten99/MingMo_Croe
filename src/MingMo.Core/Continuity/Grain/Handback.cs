using System;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A signed instruction backed by ordinary silver requires a personal
        // handoff. The messenger observes absence at the desk, not the
        // market's private balances. Receipt still precedes any review.
        private bool RetainOriginal(int day, DomainState plan, Record order)
        {
            if (atlas == null || order.S("stage") != "order" || IndirectGrain(order) ||
                order.S("purchase_intent") == "" || order.S("subscriber") == "" ||
                order.N("order_sent_day") <= 0 || order.N("return_fee_paid") != 0 ||
                HouseholdClock.LightHere(plan.Rows["local/" + order.S("seller")]) > 0) return false;
            long at = order.N("leg_arrived_at");
            order.Numbers["unpresented_at"] = at;
            order.Numbers["unpresented_day"] = day;
            order.Text["stage"] = "sealed_return";
            order.Text["sealed_homeward"] = Homeward + Key(GrainOrder + order.S("out"), Number(at));
            if (!ValidHandback(plan,order))
                throw new InvalidOperationException("Unpresented subscription lost its charter.");
            return true;
        }

        // TravelToday already started the return. Use that same charter,
        // including time lost to closures. There is no second service, desk
        // answer or new signature. Ordinary settlement releases the escrow.
        private void CheckInOriginal(int day, DomainState prior, DomainState plan, Record order)
        {
            string key = order.S("sealed_homeward");
            if (!ValidHandback(prior,order))
                throw new InvalidOperationException("Detached subscription on return.");
            if (plan.Rows.ContainsKey(key)) return;
            var trip = prior.Rows[key];
            var home = Position(trip.Refs,trip.N("left_at"),CloseAt(day));
            if (home.Remaining != 0 || home.Arrival <= CloseAt(day-1) || home.Arrival > CloseAt(day) ||
                !plan.Rows.TryGetValue("returned/"+trip.S("charter"),out var entry) || entry.N("places") < 1)
                throw new InvalidOperationException("Subscription returned before the charter.");
            order.Numbers["sealed_home_at"] = home.Arrival;
            order.Numbers["refunded_day"] = day;
            order.Text["stage"] = "refunded";
        }

        private bool ValidHandback(DomainState frame, Record order)
        {
            long day = order.N("unpresented_day"), at = order.N("unpresented_at");
            string key = order.S("sealed_homeward");
            if (day == 0) return key == "" && at == 0 && order.N("sealed_home_at") == 0 &&
                order.S("stage") != "sealed_return";
            string ticket = GrainOrder + order.S("out");
            if (atlas == null || IndirectGrain(order) || order.S("purchase_intent") == "" ||
                order.S("subscriber") == "" || order.N("return_fee_paid") != 0 ||
                order.N("order_sent_day") <= 0 || order.N("order_sent_day") >= day ||
                order.N("leg_start_day") != order.N("order_sent_day") ||
                at != order.N("leg_arrived_at") || at <= CloseAt(day-1) || at > CloseAt(day) ||
                order.N("remaining") != 0 || order.N("broker_day") != 0 ||
                order.N("mandate_review_day") != 0 || order.N("dispatched_day") != 0 ||
                order.N("grain") != 0 || order.N("declined_day") != 0 || order.N("unsent_expired_day") != 0 ||
                key != Homeward + Key(ticket,Number(at))) return false;
            if (order.S("stage") == "refunded")
            {
                long received = order.N("refunded_day");
                if (received <= day || order.N("refund") <= 0 || order.N("escrow") != 0 ||
                    frame.Rows.ContainsKey(key)) return false;
                var home = Position(new[] {order.S("out")},at,CloseAt(received));
                return home.Remaining == 0 && home.Arrival > CloseAt(received-1) &&
                    home.Arrival == order.N("sealed_home_at");
            }
            return order.S("stage") == "sealed_return" && order.N("escrow") > 0 &&
                order.N("held_silver") == order.N("escrow") && order.N("sealed_home_at") == 0 &&
                order.N("refunded_day") == 0 && order.N("refund") == 0 &&
                frame.Rows.TryGetValue(key,out var row) && row.S("ticket") == ticket &&
                row.S("charter") == order.S("back") && row.N("places") == 1 &&
                row.N("left_at") == at && row.Refs.SequenceEqual(new[] {order.S("out")});
        }
    }
}
