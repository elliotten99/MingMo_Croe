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

        // Keep the lesson with the factor for one observed cycle. Evaluate
        // its age at signature so a purchase does not speed up in transit
        // when the memory of a slow delivery grows older.
        private (long scheduled,long lead,long quantity) PurchaseForecast(long signing, DomainState frame, Record order)
        {
            long scheduled = GrainDays(order,true) + 1L + GrainDays(order,false);
            long quantity = order.N("requested");
            if (!PersonalPurchases || IndirectGrain(order) ||
                !frame.Rows.TryGetValue(GrainMemory+order.S("out"),out var last) ||
                !frame.Rows.TryGetValue(Member+Key(order.S("buyer"),"factor","1"),out var factor) ||
                last.S("actor") != factor.S("id") || last.N("learned") >= signing ||
                signing-last.N("learned") > Math.Max(scheduled,last.N("turnaround")))
                return (scheduled,scheduled,quantity);

            // A new quote revises terms, not the return journey. Without it
            // credit at most the last partial load, nothing after a refusal.
            if (last.N("received") < last.N("asked") &&
                (order.N("heard_day") <= last.N("learned") || last.S("outcome") == "unsent"))
                quantity = Math.Min(quantity,last.N("received"));
            long lead = last.N("received") > 0 ? Math.Max(scheduled,last.N("turnaround")) : scheduled;
            return (scheduled,lead,quantity);
        }

        private (long due,long quantity) ExpectedPurchase(int day, DomainState frame, Record order)
        {
            long signed = order.N("ordered_day");
            long posted = signed == day ? day : order.N("order_sent_day");
            if (posted == 0) return default;
            // The observed cycle already includes the wait for the post.
            var (scheduled,lead,quantity) = PurchaseForecast(signed,frame,order);
            return (checked(Math.Max(signed+lead,posted+scheduled)),quantity);
        }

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
                           let receipt = ExpectedPurchase(day,plan,order)
                           where receipt.due >= day && receipt.quantity > 0
                           orderby receipt.due
                           select receipt;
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

        // A direct inquiry can be overdue, or even an on-time answer can
        // leave too little time to sign and receive. The sender knows neither
        // the remote verdict nor the current whereabouts of a posted order.
        private string MissedGrainWindow(int day, DomainState plan, string buyer, long covered)
        {
            string basis = "";
            foreach (var order in Orders(plan).Where(o => o.S("buyer") == buyer && !IndirectGrain(o)))
            {
                if (order.N("ordered_day") > 0)
                {
                    if (order.N("delivered_day") > 0 || order.N("refunded_day") > 0) continue;
                    var (due,quantity) = ExpectedPurchase(day,plan,order);
                    if (quantity > 0 && due >= day && due <= day+covered) return "";
                    basis = order.S("quote");
                }
                else if (order.N("inquiry_day") > 0 && order.N("heard_day") == 0)
                {
                    if (AwaitGrainReply(plan,order,day,day+covered,covered)) return "";
                    basis = order.S("basis");
                }
                else if (order.S("stage") == "unavailable" && order.N("heard_day") > 0 &&
                    order.N("heard_day") < day) basis = order.S("quote");
            }
            return basis;
        }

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
                // A short route normally waits for a price. Reopen at most
                // one such option when earlier attempts cannot bridge the gap,
                // no ordinary resupply fits, and the direct bid still can.
                string missed = PersonalPurchases && covered > 0 && covered < book.N("replacement_days") &&
                    GrainMarket.Emergency(book.N("seek"),account.Need,book.N("budget"))
                    ? MissedGrainWindow(day,plan,buyer,covered) : "";
                var contacts = from edge in opening.Routes.Values
                               where edge.Destination == buyer && edge.Listed &&
                                   !plan.Rows.ContainsKey(GrainOrder+edge.Id)
                               let row = GrainContact(edge)
                               where row != null && !IsClosed(row.S("back"),CloseAt(day-1)+GrainSigning)
                               let back = GrainDays(row,true)
                               let forecast = PurchaseForecast(day,plan,row)
                               let scheduled = forecast.scheduled
                               let lead = forecast.lead
                               let nearby = scheduled+1 <= 30
                               where (!nearby || missed != "" && lead <= covered) &&
                                   covered < scheduled+1+lead && lead < local.N("harvest_meals")
                               orderby lead
                               select (row,back,scheduled,lead,nearby);
                // Try to land before the uncovered meal. If even the nearest
                // market is late, bind cash only for that earliest service.
                var routes = contacts.ToArray();
                if (routes.Length == 0) continue;
                long latest = Math.Max(covered,routes[0].lead);
                foreach (var (row,back,scheduled,lead,nearby) in routes)
                {
                    if (lead > latest) break;
                    long gap = book.N("bridge_seek");
                    if (covered >= scheduled+1+lead || PendingPurchase(day,plan,buyer,row.S("seller"))) continue;
                    if (nearby)
                    {
                        if (missed == "") continue;
                        row.Text["alternative_to"] = missed;
                        missed = "";
                    }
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
                    row.Numbers["ordinary_days"] = scheduled+1+lead;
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
