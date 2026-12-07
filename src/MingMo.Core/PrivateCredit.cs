using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core
{
    // The World owns lending cash, principal, actual repayment and transit.
    // This rule owns requests, bilateral risk decisions and carrying-value estimates.
    internal static class PrivateCredit
    {
        private static readonly StringComparer Id = StringComparer.Ordinal;
        private static string Region(string rid) { return "region:" + rid; }
        private static Record Previous(MonthInput input, string key)
        { return input.State.Rows.TryGetValue(key, out var row) ? row : new Record(); }

        private static bool Enabled(MonthInput input, string key)
        { return !input.Options.Parameters.TryGetValue("economy", out var p) || p.N(key, 1) != 0; }

        private static IEnumerable<Observation> Known(MonthInput i, string rid, string topic, int maxAge = int.MaxValue)
        {
            return i.Observations(Region(rid), topic).Where(o => o.SourceMonth >= 0 && o.SourceMonth < i.Month
                && o.ReceivedMonth > 0 && o.ReceivedMonth >= o.SourceMonth && o.ReceivedMonth <= i.Month
                && i.Month - o.SourceMonth <= maxAge).OrderByDescending(o => o.SourceMonth).ThenBy(o => o.Id, Id);
        }

        private static IEnumerable<Record> Books(DomainState state, string prefix)
        { return state.Rows.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)).Select(p => p.Value); }

        private static Record Copy(Record r)
        {
            var copy = new Record();
            foreach (var p in r.Text) copy.Text.Add(p.Key, p.Value);
            foreach (var p in r.Numbers) copy.Numbers.Add(p.Key, p.Value);
            copy.Refs.AddRange(r.Refs);
            return copy;
        }

        private static long BalanceAfterProposals(MonthInput i, DomainPlan plan, string rid)
        {
            long promised = plan.Flows.Where(f => (f.Kind == "trade" ? f.Destination : f.Origin) == rid).Sum(f => f.Silver);
            var account = i.Accounts[rid];
            return Math.Max(0, account.Silver - account.WorkingCapital - promised);
        }

        private static long HouseholdReserve(Account a)
        { return Math.Max(2, a.Need / 3) + Math.Max(0, a.Need - a.Grain); }

        private static long Lendable(MonthInput i, DomainPlan plan, string lender)
        {
            var a = i.Accounts[lender];
            if (a.People == 0) return 0;
            return Math.Min(Math.Max(4, a.Need / 3),
                Math.Max(0, BalanceAfterProposals(i, plan, lender) - HouseholdReserve(a)) / 3);
        }

        private static long Facility(MonthInput i, DomainPlan plan, string lender, string borrower)
        {
            var bilateral = Books(plan.State,"credit/account/")
                .Where(c => c.S("creditor") == lender && c.S("debtor") == borrower).ToList();
            if (bilateral.Any(c => Math.Max(c.N("advanced"), c.N("principal")) > c.N("repaid"))) return 0;
            long repaid = bilateral.Sum(c => c.N("repaid"));
            long charge = bilateral.Sum(c => c.N("written_off_total"));
            var initial = Math.Max(4, Math.Min(8, i.Accounts[lender].Need / 6));
            var limit = initial + Math.Min(6, repaid / 3);
            // A recovered written-down claim can reopen business, on narrower terms.
            if (charge > 0) limit = Math.Max(1, limit / 2);
            return Math.Min(limit, Lendable(i, plan, lender));
        }

        private static Record Book(DomainPlan plan, bool lenderView, string claim, string lender, string borrower)
        {
            var row = plan.State.Row((lenderView ? "credit/account/" : "credit/debtor/") + claim);
            row.Text["claim"] = claim; row.Text["creditor"] = lender; row.Text["debtor"] = borrower;
            return row;
        }

        private static void ObserveOwnAccounts(MonthInput i, DomainPlan plan)
        {
            // Each office knows the cash it actually released. It cannot know
            // when the distant office received or applied it from a transit pool.
            foreach (var p in i.Pools.Where(x => x.Status == "in_transit"))
            {
                if (p.Kind == "loan")
                {
                    var row = Book(plan, true, p.Basis, p.Origin, p.Destination);
                    row.Numbers["advanced"] = Math.Max(row.N("advanced"), p.Silver);
                    row.Text["purpose"] = p.Purpose;
                }
                else if (p.Kind == "repayment" || p.Kind == "court_collection")
                {
                    var row = Book(plan, false, p.Basis, p.Destination, p.Origin);
                    if (!row.Refs.Contains(p.Id))
                    {
                        row.Refs.Add(p.Id);
                        row.Numbers["dispatched"] = checked(row.N("dispatched") + p.Silver);
                    }
                }
            }
            foreach (var o in i.Known.Values.Where(n => n.Topic == "loan_settled" || n.Topic == "repayment_settled" ||
                         n.Topic == "court_collection_settled").OrderBy(n => n.SourceMonth).ThenBy(n => n.Id, Id))
            {
                var v = o.Values; var lender = v.S("creditor"); var borrower = v.S("debtor"); var claim = v.S("claim");
                if (o.SourceMonth < 0 || o.SourceMonth >= i.Month || o.ReceivedMonth < 1 ||
                    o.ReceivedMonth > i.Month || o.ReceivedMonth < o.SourceMonth || claim.Length == 0 ||
                    lender == borrower || !i.Opening.Regions.ContainsKey(lender) || !i.Opening.Regions.ContainsKey(borrower) ||
                    o.Source != Region(o.Topic == "loan_settled" ? borrower : lender) ||
                    (o.Recipient != Region(lender) && o.Recipient != Region(borrower)) ||
                    v.N("principal") <= 0 || v.N("cumulative_repaid") > v.N("principal") || v.N("due_month") <= 0) continue;
                var row = Book(plan, o.Recipient == Region(lender), claim, lender, borrower);
                row.Numbers["principal"] = Math.Max(row.N("principal"), v.N("principal"));
                row.Numbers["repaid"] = Math.Max(row.N("repaid"), v.N("cumulative_repaid"));
                row.Numbers["due_month"] = v.N("due_month");
                if (v.S("purpose").Length > 0) row.Text["purpose"] = v.S("purpose");
                row.Text[o.Topic == "loan_settled" ? "opening_receipt" : "return_receipt"] = o.Id;
            }
        }

        private static void AccountAndFile(MonthInput i, DomainPlan plan)
        {
            foreach (var row in Books(plan.State,"credit/account/").ToList())
            {
                string claim = row.S("claim"), lender = row.S("creditor"), borrower = row.S("debtor");
                var old = Previous(i, "credit/account/" + claim);
                var principal = row.N("principal"); var repaid = row.N("repaid"); var dueMonth = row.N("due_month");
                var outstanding = principal - repaid;
                var arrears = dueMonth > 0 && i.Month > dueMonth ? outstanding : 0;
                var recovered = Math.Min(old.N("written_off_balance"), Math.Max(0, repaid - old.N("repaid")));
                var impairment = old.N("written_off_balance") - recovered;
                long newLoss = dueMonth > 0 && i.Month >= dueMonth + 3 ? Math.Max(0, arrears - impairment) : 0;
                row.Numbers["outstanding"] = outstanding; row.Numbers["arrears"] = arrears;
                row.Numbers["unconfirmed_advance"] = Math.Max(0, row.N("advanced") - principal);
                row.Numbers["written_off_balance"] = impairment + newLoss;
                row.Numbers["written_off_total"] = checked(old.N("written_off_total") + newLoss);
                row.Numbers["recovered_after_writeoff"] = checked(old.N("recovered_after_writeoff") + recovered);
                row.Numbers["carrying_value"] = outstanding - row.N("written_off_balance");
                if (newLoss > 0 || recovered > 0)
                {
                    var f = new Fact { Topic = newLoss > 0 ? "private_credit_written_down" : "private_credit_recovered", Subject = lender, Basis = claim };
                    f.Numbers["new_loss"] = newLoss; f.Numbers["reported_recovery"] = recovered;
                    f.Numbers["known_outstanding"] = outstanding; plan.Facts.Add(f);
                }
                if (arrears == 0 || row.N("filed_month") > 0 || !Enabled(i, "credit_filing_enabled")) continue;
                var s = new Signal { Sender = Region(lender), Recipient = Region(borrower), Topic = "credit_dispute", Lag = 1 };
                var v = s.Values;
                v.Text["claim"] = v.Text["observation_key"] = claim; v.Text["region"] = borrower;
                v.Text["creditor"] = lender; v.Text["debtor"] = borrower; v.Text["asset"] = "silver"; v.Text["purpose"] = row.S("purpose");
                v.Numbers["arrears"] = arrears; v.Numbers["outstanding"] = arrears; v.Numbers["principal"] = principal;
                v.Numbers["due_month"] = dueMonth; v.Numbers["as_of"] = i.Month; v.Refs.Add(claim);
                if (row.S("opening_receipt").Length > 0) v.Refs.Add(row.S("opening_receipt"));
                plan.Signals.Add(s); row.Numbers["filed_month"] = i.Month;
            }
        }

        private static void Repay(MonthInput i, DomainPlan plan, Economy.Roads roads)
        {
            foreach (var group in Books(plan.State,"credit/debtor/").Where(c => c.N("due_month") > 0 &&
                         i.Month >= c.N("due_month") && c.N("principal") > Math.Max(c.N("repaid"), c.N("dispatched")))
                         .GroupBy(c => c.S("debtor"), Id).OrderBy(g => g.Key, Id))
            {
                var debtor = group.Key; var a = i.Accounts[debtor];
                var eligible = group.Where(c => roads.Find(debtor, c.S("creditor")) != null).ToDictionary(c => c.S("claim"), Id);
                var remaining = eligible.ToDictionary(x => x.Key, x => x.Value.N("principal") -
                    Math.Max(x.Value.N("repaid"), x.Value.N("dispatched")), Id);
                var warrants = new Dictionary<string, Observation>(Id);
                var claims = new Dictionary<string, long>(Id);
                foreach (var o in Known(i, debtor, "justice_award"))
                {
                    var v = o.Values; var key = v.S("claim");
                    if (!eligible.TryGetValue(key, out var c) || warrants.ContainsKey(key) ||
                        o.Source != Region(debtor) || v.S("region") != debtor || v.S("debtor") != debtor ||
                        v.S("creditor") != c.S("creditor") || v.S("asset") != "silver" || v.S("observation_key") != key ||
                        v.S("jurisdiction") != i.Jurisdictions[debtor].Controller || v.Refs.Count == 0) continue;
                    i.AwardDebits.TryGetValue(o.Id, out var alreadyDebited);
                    var collectible = Math.Min(remaining[key], Math.Max(0, v.N("limit") - alreadyDebited));
                    if (collectible > 0) { warrants[key] = o; claims[key] = collectible; }
                }
                long attachable = Math.Max(0, a.Silver - a.WorkingCapital - Math.Max(1, a.Need / 10));
                foreach (var share in Economy.Apportion(claims, attachable, i.Month).Where(x => x.Value > 0).OrderBy(x => x.Key, Id))
                {
                    var c = eligible[share.Key]; var lender = c.S("creditor");
                    plan.Flows.Add(new FlowProposal { Kind = "court_collection", Origin = debtor, Destination = lender,
                        Silver = share.Value, Basis = share.Key, Authorization = warrants[share.Key].Id, Purpose = c.S("purpose"),
                        Route = roads.Find(debtor,lender).Edges.ToList(), Priority = 10 });
                    remaining[share.Key] -= share.Value;
                }
                if (!Enabled(i, "voluntary_repayment_enabled")) continue;
                var canPay = Math.Max(0, BalanceAfterProposals(i, plan, debtor) - HouseholdReserve(a));
                foreach (var share in Economy.Apportion(remaining, canPay, i.Month).Where(x => x.Value > 0).OrderBy(x => x.Key, Id))
                {
                    var c = eligible[share.Key]; var lender = c.S("creditor");
                    plan.Flows.Add(new FlowProposal { Kind = "repayment", Origin = debtor, Destination = lender,
                        Silver = share.Value, Basis = share.Key, Purpose = c.S("purpose"), Priority = 25,
                        Route = roads.Find(debtor,lender).Edges.ToList() });
                }
            }
        }

        private sealed class Need
        {
            internal long Amount;
            internal string Purpose = "";
            internal Observation Source;
        }

        private static Need FinancingNeed(MonthInput i, DomainPlan plan, string id)
        {
            var a = i.Accounts[id];
            if (a.People == 0) return null;
            long cash = Math.Max(0, BalanceAfterProposals(i, plan, id) - Math.Max(2, a.Need / 3));
            var shop = Known(i, id, "working_capital_request", 3).FirstOrDefault(o => o.Source == Region(id));
            if (shop != null)
            {
                long missing = shop.Values.N("limit", shop.Values.N("unfunded"));
                long amount = shop.Values.Numbers.TryGetValue("required_cash", out var gross)
                    ? Math.Min(missing, Math.Max(0, gross - cash - a.WorkingCapital)) : missing;
                if (amount > 0) return new Need { Amount = amount, Purpose = "working_capital", Source = shop };
            }
            long arriving = i.Pools.Where(p => p.Kind == "trade" && p.Destination == id && p.DueMonth <= i.Month + 1).Sum(p => p.Grain);
            long projected = plan.Flows.Where(p => p.Kind == "trade" && p.Destination == id).Sum(p => p.Grain);
            long deficit = Math.Max(0, a.Need - a.Grain - arriving - projected);
            if (deficit == 0) return null;
            var grain = Known(i, id, "regional_offer", 3).Where(o =>
                o.Source == Region(o.Values.S("region")) && o.Values.N("grain") > 0 && o.Values.N("unit_price") > 0)
                .OrderBy(o => o.Values.N("unit_price")).ThenBy(o => o.Source, Id).FirstOrDefault();
            if (grain == null) return null;
            long cost = checked(Math.Min(deficit, grain.Values.N("grain")) * grain.Values.N("unit_price"));
            return cost > cash ? new Need { Amount = cost - cash, Purpose = "food_purchase", Source = grain } : null;
        }

        private static void Requests(MonthInput i, DomainPlan plan)
        {
            foreach (var borrower in i.Opening.Regions.Keys)
            {
                var previous = Previous(i, "credit/solicitation/" + borrower);
                if (i.Month - previous.N("month", -10) < 4) continue;
                var need = FinancingNeed(i, plan, borrower);
                if (need == null || Books(plan.State,"credit/debtor/").Any(c => c.S("debtor") == borrower && c.S("purpose") == need.Purpose &&
                      c.N("repaid") < c.N("principal") && i.Month <= c.N("due_month"))) continue;
                var contacts = i.Opening.Regions[borrower].MarketContacts;
                var quote = Known(i, borrower, "credit_terms", 3).Where(o =>
                    contacts.Contains(o.Values.S("lender")) && o.Source == Region(o.Values.S("lender")) &&
                    o.Values.S("borrower") == borrower && o.Values.N("limit") > 0)
                    .OrderByDescending(o => Math.Min(o.Values.N("limit"), need.Amount))
                    .ThenByDescending(o => o.Values.N("prior_repaid"))
                    .ThenBy(o => o.Values.S("lender") == previous.S("lender")).ThenBy(o => o.Source, Id).FirstOrDefault();
                if (quote == null) continue;
                var lender = quote.Values.S("lender");
                var row = new Record();
                row.Text["borrower"] = row.Text["debtor"] = row.Text["region"] = borrower;
                row.Text["lender"] = row.Text["creditor"] = lender;
                row.Text["purpose"] = row.Text["observation_key"] = need.Purpose;
                row.Numbers["as_of"] = i.Month; row.Numbers["limit"] = Math.Min(need.Amount, quote.Values.N("limit"));
                row.Numbers["term_months"] = need.Purpose == "working_capital" &&
                    i.Opening.Regions[borrower].N("seasonal_working_credit_allowed") > 0 ? 4 : 2;
                row.Refs.Add(need.Source.Id); row.Refs.Add(quote.Id);
                plan.Signals.Add(new Signal { Sender = Region(borrower), Recipient = Region(lender), Topic = "credit_request", Values = row, Lag = 1 });
                var marker = new Record(); marker.Text["lender"] = lender; marker.Numbers["month"] = i.Month;
                marker.Text["purpose"] = need.Purpose; plan.State.Rows["credit/solicitation/" + borrower] = marker;
            }
        }

        private static void QuotesAndAdvances(MonthInput i, DomainPlan plan, Economy.Roads roads)
        {
            foreach (var lender in i.Opening.Regions.Keys)
            {
                var contacts = i.Opening.Regions[lender].MarketContacts.Distinct(Id).OrderBy(r => r, Id).ToList();
                var limits = new Dictionary<string, long>(Id);
                foreach (var borrower in contacts)
                {
                    if (!i.Opening.Regions.ContainsKey(borrower) || borrower == lender) continue;
                    var related = Books(plan.State,"credit/account/").Where(c => c.S("creditor") == lender && c.S("debtor") == borrower).ToList();
                    var terms = new Record();
                    terms.Text["lender"] = lender; terms.Text["borrower"] = borrower;
                    terms.Numbers["limit"] = limits[borrower] = Facility(i, plan, lender, borrower);
                    terms.Numbers["prior_repaid"] = related.Sum(c => c.N("repaid"));
                    terms.Numbers["overdue"] = related.Sum(c => c.N("arrears"));
                    terms.Numbers["as_of"] = i.Month;
                    plan.Signals.Add(new Signal { Sender = Region(lender), Recipient = Region(borrower), Topic = "credit_terms", Values = terms, Lag = 1 });
                }
                var bids = new Dictionary<string, Observation>(Id);
                var wants = new Dictionary<string, long>(Id);
                foreach (var request in Known(i, lender, "credit_request", 3))
                {
                    var v = request.Values; var borrower = v.S("borrower"); var purpose = v.S("purpose");
                    if (bids.ContainsKey(borrower) || request.Source != Region(borrower) || v.S("lender") != lender ||
                        !limits.TryGetValue(borrower, out var line) || line <= 0 || v.N("limit") <= 0 || v.Refs.Count == 0 ||
                        (purpose != "working_capital" && purpose != "food_purchase") ||
                        (v.N("term_months") != 2 && v.N("term_months") != 4) || roads.Find(lender, borrower, true) == null) continue;
                    var used = plan.State.Rows.Any(pair => pair.Key.StartsWith("credit/offer/", StringComparison.Ordinal) &&
                        pair.Value.Refs.Contains(request.Id) && plan.State.Rows.ContainsKey("credit/account/" + pair.Value.S("claim")));
                    if (used) continue;
                    bids[borrower] = request;
                    wants[borrower] = Math.Min(v.N("limit"), line);
                }
                var shares = Economy.Apportion(wants, Lendable(i, plan, lender), i.Month);
                foreach (var item in shares.Where(x => x.Value > 0).OrderBy(x => x.Key, Id))
                {
                    var borrower = item.Key; var request = bids[borrower]; var purpose = request.Values.S("purpose");
                    var id = "credit/" + i.Month.ToString(CultureInfo.InvariantCulture) + "/" + lender + "/" + borrower;
                    var offer = new Record(); offer.Text["lender"] = lender; offer.Text["borrower"] = borrower;
                    offer.Text["purpose"] = purpose; offer.Text["claim"] = id;
                    offer.Numbers["issue_month"] = i.Month; offer.Numbers["term_months"] = request.Values.N("term_months");
                    offer.Numbers["limit"] = item.Value; offer.Refs.Add(request.Id);
                    plan.State.Rows["credit/offer/" + id] = offer;
                    plan.Flows.Add(new FlowProposal { Kind = "loan", Origin = lender, Destination = borrower, Basis = id, Purpose = purpose,
                        Silver = item.Value, Route = roads.Find(lender, borrower, true).Edges.ToList(), Priority = 28 });
                    var fact = new Fact { Topic = "private_finance_authorized", Subject = borrower, Basis = request.Id };
                    fact.Text["lender"] = lender; fact.Text["claim"] = id; fact.Text["purpose"] = purpose;
                    fact.Numbers["limit"] = item.Value; fact.Refs.AddRange(request.Values.Refs); plan.Facts.Add(fact);
                }
            }
        }

        internal static void Plan(MonthInput input, DomainPlan result, Economy.Roads roads)
        {
            foreach (var entry in input.State.Rows.Where(e => e.Key.StartsWith("credit/", StringComparison.Ordinal)))
                result.State.Rows.Add(entry.Key, Copy(entry.Value));
            ObserveOwnAccounts(input,result);
            AccountAndFile(input, result);
            Repay(input, result, roads);
            if (!Enabled(input, "private_credit_enabled")) return;
            Requests(input, result);
            QuotesAndAdvances(input, result, roads);
        }
    }
}
