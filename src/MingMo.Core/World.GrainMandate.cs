using System;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static readonly string[] MandateFields = {
            "max_unit_price", "ordinary_days", "covered_days", "harvest_gap", "harvest_cut",
            "pending_at_bid", "buying_budget", "seller_floor", "mandate_review_day"
        };

        private static bool GrainMandate(Record order) => order.Numbers.ContainsKey("max_unit_price");

        // Forecast uninterrupted meals, not inventory. A new signature assumes
        // tonight's post. After close only a known departure can date a return.
        // An overdue letter still ties up the full quantity and escrow.
        private long MandateCover(int day, DomainState plan, string buyer, long people, Record local)
        {
            long covered = local.N("emergency_days");
            long food = local.N("harvest_need") - local.N("harvest_gap");
            var expected = from order in Orders(plan)
                           where order.S("buyer") == buyer && order.N("ordered_day") > 0 &&
                               order.N("delivered_day") == 0 && order.N("refunded_day") == 0
                           let posted = order.N("ordered_day") == day ? day : order.N("order_sent_day")
                           where posted > 0
                           let due = checked(posted + GrainDays(order,true) + 1L + GrainDays(order,false))
                           where due >= day
                           orderby due
                           select (due, quantity: order.N("requested"));
            foreach (var (due,quantity) in expected)
            {
                // The cargo arrives after the meal on its due day. Later
                // cargo cannot repair a gap, even if every order is filled.
                if (due - day > covered) break;
                food = checked(food + quantity);
                covered = UntilHarvest(buyer,people,day,local.N("meal_carry"),food,true).covered;
            }
            return covered;
        }

        // A funded letter bypasses a round trip only on services whose quote
        // and signed return would take longer than a normal 30-day offer.
        private void SeekGrainMandates(int day, WorldState closed, DomainState plan)
        {
            if (atlas == null || !seasonalProvision || !GrainRule("grain_mandates_enabled")) return;
            foreach (var buyer in opening.Regions.Keys)
            {
                var book = plan.Rows[Pantry+buyer];
                var local = plan.Rows["local/"+buyer];
                var account = closed.Accounts[buyer];
                if (book.N("budget") == 0 || book.N("bridge_seek") == 0 ||
                    local.N("harvest_gap") <= book.N("pending")) continue;

                long covered = MandateCover(day,plan,buyer,account.People,local);
                var contacts = from edge in opening.Routes.Values
                               where edge.Destination == buyer && edge.Listed &&
                                   !plan.Rows.ContainsKey(GrainOrder+edge.Id)
                               let row = GrainContact(edge)
                               where row != null && !IsClosed(row.S("back"),CloseAt(day-1)+GrainSigning)
                               let back = GrainDays(row,true)
                               let lead = back + 1L + edge.TravelDays
                               where lead+1 > 30 && covered < 2*lead+1 && lead < local.N("harvest_meals")
                               orderby lead
                               select (row,back,lead);
                // Try to land before the uncovered meal. If even the nearest
                // market is late, bind cash only for that earliest service.
                var routes = contacts.ToArray();
                if (routes.Length == 0) continue;
                long latest = Math.Max(covered,routes[0].lead);
                foreach (var (row,back,lead) in routes)
                {
                    if (lead > latest) break;
                    long gap = book.N("bridge_seek");
                    if (covered >= 2*lead+1 || PendingPurchase(day,plan,buyer,row.S("seller"))) continue;
                    row.Numbers["food_need"] = gap;
                    row.Numbers["urgent_need"] = Math.Min(book.N("seek"),gap);
                    row.Numbers["local_need"] = account.Need;
                    row.Numbers["buying_budget"] = book.N("budget");
                    // A distant deficit can justify a funded order on a slow
                    // route. It cannot itself qualify for emergency stock.
                    if (!GrainMarket.Emergency(gap,account.Need,book.N("budget"))) break;
                    // Outside an emergency, a timely ordinary service lets
                    // the buyer seek a price before risking this money.
                    if (!GrainMarket.Emergency(row) && book.N("replacement_days") > 0 &&
                        covered >= book.N("replacement_days")) break;
                    var (quantity,limit) = GrainMarket.Bid(row);
                    row.Text["basis"] = row.Text["quote"] = Key("grain_mandate",row.S("out"),Number(day));
                    row.Numbers["max_unit_price"] = row.Numbers["unit_price"] = limit;
                    row.Numbers["ordinary_days"] = 2*lead+1;
                    row.Numbers["covered_days"] = covered;
                    row.Numbers["harvest_cut"] = local.N("harvest_cut");
                    row.Numbers["harvest_gap"] = local.N("harvest_gap");
                    row.Numbers["pending_at_bid"] = book.N("pending");
                    row.Numbers["expires"] = Math.Min(day + Math.Max(30L,back+1L), local.N("harvest_cut")-GrainDays(row,false)-1);
                    if(!ChooseGrainOrder(day,plan,row,book,quantity))continue;
                    HoldGrainOrder(day,plan,row,quantity,book,null,row.N("expires"));
                    plan.Rows.Add(GrainOrder+row.S("out"),row);
                    covered = MandateCover(day,plan,buyer,account.People,local);
                }
            }
        }

        private void ReviewGrainMandate(int day, WorldState closed, DomainState plan, Record row)
        {
            // A refused letter may have to wait for a return courier. It
            // cannot become an acceptance if stocks or licences later change.
            if (row.S("mandate_refusal").Length != 0) return;
            row.Numbers["mandate_review_day"] = day;
            if (day > row.N("expires")) row.Text["mandate_refusal"] = "late";
            else
            {
                row.Text.Remove("channel");
                row.Text.Remove("market_controller");
                row.Text.Remove("market_collector");
                row.Numbers.Remove("market_valid_until");
                var terms = GrainTerms(day,closed,plan,row);
                row.Numbers["seller_floor"] = terms.N("unit_price");
                if (!LicensedGrain(day,closed,row)) row.Text["mandate_refusal"] = "license";
                else if (row.S("sale_refusal") != "") row.Text["mandate_refusal"] = row.S("sale_refusal");
                else if (terms.N("grain") == 0) row.Text["mandate_refusal"] = "stock";
                else if (terms.N("unit_price") > row.N("max_unit_price")) row.Text["mandate_refusal"] = "price";
                else
                {
                    row.Numbers["offered"] = Math.Min(terms.N("grain"),row.N("requested"));
                    return;
                }
            }
            row.Numbers["offered"] = 0;
        }

        private static bool ValidGrainMandate(Record row) =>
            row.N("max_unit_price") >= 1 && row.N("max_unit_price") <= 2 &&
            row.N("requested") > 0 && row.N("requested") <= GrainMarket.TemporaryStock(row.N("buying_budget")/row.N("max_unit_price"),row) &&
            row.N("covered_days") < row.N("ordinary_days") &&
            row.N("requested") <= row.N("harvest_gap") - row.N("pending_at_bid") &&
            row.N("grain") <= row.N("offered") &&
            row.N("offered") <= row.N("requested") && row.N("unit_price") <= row.N("max_unit_price") &&
            (row.N("mandate_review_day") == 0 || row.N("order_sent_day") >= row.N("ordered_day") &&
                row.N("broker_day") > row.N("order_sent_day") &&
                row.N("mandate_review_day") > row.N("broker_day")) &&
            (row.N("grain") == 0 || row.N("unit_price") == row.N("seller_floor") &&
                row.N("silver") == checked(row.N("unit_price")*row.N("grain")) &&
                row.N("dispatched_day") == row.N("mandate_review_day"));
    }
}
