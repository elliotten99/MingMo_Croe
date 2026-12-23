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
            Emergency(request.N("food_need"), request.N("local_need"), request.N("buying_budget"));

        internal static long TemporaryStock(long sale, Record request) =>
            Math.Min(4, Math.Min(sale, request.N("food_need")));

        // The plan has already reserved this day's single meal and any
        // purchases by private beneficiary accounts. Neither can be resold.
        internal static void Review(RegionSpec profile, Account account, Record local, Record book,
            long guests, long pending, long capacity)
        {
            long ration = Math.Max(1, profile.NeedPerMonth / profile.People +
                (profile.NeedPerMonth % profile.People == 0 ? 0 : 1));
            long keep = checked(account.Need * profile.SaleReserveMonths + guests * ration);
            long stock = local.N("grain_after_ration");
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
            book.Numbers["budget"] = Math.Max(0, local.N("available_cash") - Math.Max(2, account.Need / 3));
            book.Text["stage"] = book.N("need") == 0 ? "supplied" :
                book.N("seek") == 0 ? (pending >= book.N("need") ? "await_delivery" : "no_storage") :
                book.N("budget") == 0 ? "no_cash" : "await_quote";
        }
    }
}
