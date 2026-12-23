using System;

namespace MingMo.Core.Continuity
{
    // The same synthetic price, authority and emergency limits apply to
    // opening enquiries and subsequent regional market reports.
    internal static class GrainMarket
    {
        internal const string Pending = "v5/committed_grain";
        internal const string Bridge = "v5/until_harvest";

        internal static void Quote(Record quote, long sale, long need, bool regular)
        {
            quote.Numbers["grain"] = regular ? sale : Math.Min(sale, Math.Max(1, (need + 2) / 3));
            quote.Numbers["unit_price"] = regular || sale > checked(2 * need) ? 1 : 2;
        }

        internal static bool OpeningLicense(Opening opening, string id, Jurisdiction j) =>
            opening.Polities.TryGetValue(j.Controller, out var p) && p.Active && p.Seat == id &&
            opening.Regions[id].Controller == j.Controller;

        internal static bool Emergency(long shortage, long localNeed, long budget) =>
            shortage >= Math.Max(2, localNeed / 2) && budget > 0;

        internal static bool Emergency(Record request) =>
            Emergency(request.N("urgent_need", request.N("food_need")), request.N("local_need"), request.N("buying_budget"));

        internal static long TemporaryStock(long sale, Record request) =>
            Math.Min(4, Math.Min(sale, request.N("food_need")));

        // The two windows overlap. They compete for the same storage and
        // pending authorizations. A shipment arriving at the close of the
        // harvest day cannot bridge any of the meals in that window.
        internal static long Demand(Record book, long lead) =>
            lead < book.N("bridge_days") ? Math.Max(book.N("seek"), book.N("bridge_seek")) : book.N("seek");

        internal static void Commit(Record book, long quantity)
        {
            book.Numbers["seek"] = Math.Max(0, book.N("seek") - quantity);
            if (book.Numbers.ContainsKey("bridge_seek"))
                book.Numbers["bridge_seek"] = Math.Max(0, book.N("bridge_seek") - quantity);
            book.Numbers["pending"] = checked(book.N("pending") + quantity);
        }

        // Buy at most one provisional market lot. Insurance against the
        // scarcity price is assessed on that lot alone, before reservation.
        internal static (long quantity,long limit) Bid(Record request)
        {
            long budget = request.N("buying_budget");
            long lot = TemporaryStock(budget,request);
            return (lot, budget / 2 >= lot ? 2 : 1);
        }

        // The plan has already reserved this day's single meal and any
        // purchases by private beneficiary accounts. Neither can be resold.
        internal static void Review(RegionSpec profile, Account account, Record local, Record book,
            long guests, long pending, long capacity, long replacement)
        {
            long ration = Math.Max(1, profile.NeedPerMonth / profile.People +
                (profile.NeedPerMonth % profile.People == 0 ? 0 : 1));
            long keep = checked(account.Need * profile.SaleReserveMonths + guests * ration);
            long stock = local.N("grain_after_ration");
            if (local.Numbers.ContainsKey("harvest_cut"))
            {
                // Even a licensed urgent sale cannot spend the meals needed
                // while an ordinary replenishment would make its two trips.
                book.Numbers["replacement_reserve"] = Math.Min(local.N("harvest_need"), replacement);
                keep = Math.Max(keep, book.N("replacement_reserve"));
            }
            long target = account.People == 0 ? 0 : checked(2 * account.Need);
            book.Numbers["reserve"] = keep;
            book.Numbers["sale"] = account.People == 0 ? 0 : Math.Max(0, Math.Min(stock, capacity) - keep);
            // Ordinary offers protect households up to the next local harvest.
            // Only an actual urgent request may release the margin over the
            // hard reserve. A prospective yield is never spendable.
            if(local.Numbers.ContainsKey("harvest_cut"))
            {
                book.Numbers["routine_sale"]=Math.Min(book.N("sale"), Math.Max(0,stock-local.N("harvest_need")));
                book.Numbers["crop_reserve"]=Math.Max(keep,local.N("harvest_need"));
            }
            stock = checked(stock + local.N("relief_after_ration"));
            book.Numbers["need"] = Math.Max(0, target - stock);
            book.Numbers["pending"] = pending;
            book.Numbers["seek"] = Math.Max(0, Math.Min(target, capacity) - stock - pending);
            if (account.People > 0 && local.Numbers.ContainsKey("harvest_cut"))
            {
                long room = Math.Max(0, capacity - stock);
                book.Numbers["bridge_days"] = local.N("harvest_meals");
                book.Numbers["bridge_need"] = local.N("harvest_gap");
                book.Numbers["bridge_seek"] = Math.Max(0, Math.Min(room, local.N("harvest_gap")) - pending);
            }
            book.Numbers["budget"] = Math.Max(0, local.N("available_cash") - Math.Max(2, account.Need / 3));
            long gap = Math.Max(book.N("need"), book.N("bridge_need"));
            book.Text["stage"] = gap == 0 ? "supplied" :
                Demand(book,0) == 0 ? (pending >= gap ? "await_delivery" : "no_storage") :
                book.N("budget") == 0 ? "no_cash" : "await_quote";
        }
    }
}
