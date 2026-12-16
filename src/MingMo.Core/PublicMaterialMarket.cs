using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // Candidate prices, workshop reserves and the two-item lot are synthetic.
    // This rule proposes transactions. World holds the silver and physical goods.
    public static class PublicMaterialMarket
    {
        private const string Requests = "public_material_request", Offers = "public_material_offer";
        private const string Memory = "public_material_market/";
        private static readonly StringComparer Ordinal = StringComparer.Ordinal;
        private static string Region(string id) => "region:" + id;
        private static string Polity(string id) => "polity:" + id;
        private static string Escrow(string id) => "repair_escrow:" + id;
        private static long Stock(Account account, string kind) =>
            account.SectorStock.TryGetValue(kind, out var units) ? units : 0;

        public static void Plan(MonthInput input, DomainPlan output)
        {
            if (!input.Options.Parameters.TryGetValue("repair_procurement", out var options) ||
                options.N("enabled") != 1) return;
            string mode = options.S("mode", "purchase");
            if (mode != "purchase" && mode != "gift" && mode != "refuse")
                throw new ArgumentException("Unsupported repair procurement mode.");

            foreach (var pair in input.State.Rows.Where(p => p.Key.StartsWith(Memory, StringComparison.Ordinal) &&
                                                            p.Value.N("valid_until") >= input.Month))
                output.State.Rows.Add(pair.Key, WorldSave.Copy(pair.Value));

            var reached = input.Known.Values.Where(o => o.Status == "received" && o.SourceMonth > 0 &&
                o.SourceMonth <= o.ReceivedMonth && o.ReceivedMonth < input.Month &&
                (o.Topic == Requests || o.Topic == Offers || o.Topic == "repair_funds_received")).ToList();
            var requests = reached.Where(o => o.Topic == Requests && ValidRequest(input, o))
                .OrderBy(o => o.Values.N("valid_until")).ThenBy(o => o.Id, Ordinal).ToList();
            if (requests.Count == 0) return;

            var network = new Network(input);
            var offers = reached.Where(o => o.Topic == Offers).ToLookup(o => (o.Recipient, o.Values.S("case_id")));
            var payments = reached.Where(o => o.Topic == "repair_funds_received")
                .ToLookup(o => (o.Recipient, o.Values.S("case_id")));
            var proposedFrom = new Dictionary<string, long>(Ordinal);
            foreach (var request in requests)
            {
                var v = request.Values;
                string target = v.S("region"), controller = v.S("controller"), who = request.Recipient;
                if (who.StartsWith("region:", StringComparison.Ordinal))
                {
                    string seller = who.Substring(7);
                    if (input.Opening.Regions.ContainsKey(seller))
                        Offer(input, output, request, seller, mode, network);
                }
                if (!input.Jurisdictions.TryGetValue(target, out var authority) ||
                    authority.Controller != controller) continue;

                bool treasury = who == Polity(controller);
                if (!treasury && who != Region(target)) continue;
                var key = (who, v.S("case_id"));
                var quotes = offers[key].Where(q => ValidOffer(input, request, q)).ToList();
                if (treasury && options.N("funding_enabled", 1) == 1)
                    Fund(input, output, request, quotes, network, proposedFrom);
                if (!treasury)
                    Purchase(input, output, request, quotes, payments[key], network);
            }
        }

        private static bool ValidRequest(MonthInput input, Observation r)
        {
            var v = r.Values;
            return r.Id.Length > 0 && v.S("case_id").Length > 0 && v.S("observation_key") == v.S("case_id") &&
                   r.Source == Region(v.S("region")) && input.Opening.Regions.ContainsKey(v.S("region")) &&
                   input.Opening.Polities.ContainsKey(v.S("controller")) && v.N("units") == 1 &&
                   v.N("as_of") > 0 && v.N("as_of") <= r.SourceMonth && v.N("valid_until") >= input.Month;
        }

        private static bool ValidOffer(MonthInput input, Observation request, Observation q)
        {
            var r = request.Values;
            var v = q.Values;
            string seller = v.S("seller"), mode = v.S("mode");
            return q.Source == Region(seller) && input.Opening.Regions.ContainsKey(seller) &&
                   q.SourceMonth > request.SourceMonth && q.Recipient == request.Recipient &&
                   v.S("region") == r.S("region") && v.S("controller") == r.S("controller") &&
                   v.S("case_id") == r.S("case_id") && v.S("observation_key") == r.S("case_id") + "/" + seller &&
                   v.N("units") == 1 && v.N("request_month") == request.SourceMonth &&
                   v.N("as_of") == q.SourceMonth && v.N("valid_until") <= r.N("valid_until") &&
                   v.N("valid_until") >= input.Month && v.Refs.Count == 1 && v.Refs[0].Length > 0 &&
                   (q.Source != request.Recipient || v.Refs[0] == request.Id) &&
                   ((mode == "gift" && v.N("unit_price") == 0) || (mode == "purchase" && v.N("unit_price") > 0));
        }

        private static void Offer(MonthInput input, DomainPlan output, Observation request, string seller,
                                  string mode, Network network)
        {
            var r = request.Values;
            string target = r.S("region"), controller = r.S("controller");
            string key = Memory + "offer/" + request.Id;
            var local = output.State.Row(key);
            if (local.S("decision") == "offered") return;

            var stock = input.Accounts[seller];
            long floor = stock.PublicBacklog > 0 ? 2 : 1;
            long held = output.State.Rows.Values.LongCount(row => row.S("offering_workshop") == seller &&
                row.S("decision") == "offered" && row.N("valid_until") >= input.Month);
            long surplus = Math.Min(Stock(stock, "timber"), Stock(stock, "iron_tools")) - floor - held;
            // This is the first firm offer for this seller and request. Its price must
            // reach an actor before that actor can use it on the next cutoff. A new
            // paid offer also needs funding, treasury transit and the local funds notice.
            // Existing signed prices and their funding are handled by Purchase below.
            bool reviewWindow = input.Options.Parameters["repair_procurement"].N("material_market_feedback") == 1;
            long firstDispatch = checked((long)input.Month + (mode == "gift" ? 2 : 5));
            string reason = mode == "refuse" ? "owner_refused" :
                surplus < 1 ? "retain_for_local_use" :
                reviewWindow && firstDispatch > r.N("valid_until") ? "insufficient_offer_window" : "offered";
            local.Numbers["valid_until"] = r.N("valid_until");
            if (local.S("decision") == reason) return;
            local.Text["decision"] = reason;
            local.Text["offering_workshop"] = seller;
            var decision = new Fact { Topic = "public_material_owner_decision", Subject = seller, Basis = request.Id };
            decision.Text["case_id"] = r.S("case_id");
            decision.Text["decision"] = reason;
            decision.Text["mode"] = mode;
            decision.Numbers["timber"] = Stock(stock, "timber");
            decision.Numbers["iron_tools"] = Stock(stock, "iron_tools");
            decision.Numbers["retained_per_material"] = floor;
            if (reviewWindow)
            {
                decision.Numbers["committed_kits"] = held;
                decision.Numbers["available_kits"] = Math.Max(0, surplus);
                decision.Numbers["earliest_dispatch"] = firstDispatch;
                decision.Numbers["valid_until"] = r.N("valid_until");
            }
            output.Facts.Add(decision);
            if (reason != "offered") return;

            var offer = new Record();
            offer.Text["region"] = target;
            offer.Text["controller"] = controller;
            offer.Text["seller"] = seller;
            offer.Text["case_id"] = r.S("case_id");
            offer.Text["observation_key"] = r.S("case_id") + "/" + seller;
            offer.Text["mode"] = mode;
            offer.Numbers["as_of"] = input.Month;
            offer.Numbers["request_month"] = request.SourceMonth;
            offer.Numbers["valid_until"] = r.N("valid_until");
            offer.Numbers["units"] = 1;
            offer.Numbers["retained_timber"] = floor;
            offer.Numbers["retained_iron_tools"] = floor;
            offer.Numbers["unit_price"] = mode == "gift" ? 0 : surplus == 1 ? 3 : 2;
            offer.Refs.Add(request.Id);
            foreach (var receiver in new[] { (Region(target), target), (Polity(controller), input.Opening.Polities[controller].Seat) })
            {
                var route = network.Post.Find(seller, receiver.Item2);
                if (route != null) output.Signals.Add(new Signal { Sender = Region(seller), Recipient = receiver.Item1,
                    Topic = Offers, Values = offer, Lag = (int)Math.Max(1, (route.Days + 29) / 30) });
            }
        }

        // A failed proposal leaves the authority free to retry. Only its own
        // physical dispatch can mark a request as already funded or purchased.
        private static bool Dispatched(MonthInput input, DomainPlan output, Observation request, bool funding)
        {
            string key = Memory + (funding ? "funded/" : "ordered/") + request.Id;
            if (output.State.Rows.ContainsKey(key)) return true;
            var r = request.Values;
            string treasury = "treasury:" + r.S("controller");
            var pool = input.Pools.FirstOrDefault(p => p.Purpose == r.S("case_id") && p.Basis == request.Id &&
                p.Destination == Escrow(r.S("region")) &&
                (funding ? p.Kind == "repair_funding" && p.Origin == treasury :
                           p.Kind == "repair_purchase" || p.Kind == "repair_gift"));
            if (pool == null) return false;
            var receipt = output.State.Row(key);
            receipt.Refs.Add(pool.Id);
            receipt.Numbers["valid_until"] = r.N("valid_until");
            return true;
        }

        private static void Fund(MonthInput input, DomainPlan output, Observation request, List<Observation> quotes,
                                 Network network, Dictionary<string, long> proposedFrom)
        {
            if (Dispatched(input, output, request, true)) return;
            string target = request.Values.S("region"), pid = request.Values.S("controller");
            string treasury = "treasury:" + pid;
            var polity = input.Opening.Polities[pid];
            var route = network.Courier.Find(polity.Seat, target);
            if (route == null || !input.Accounts.TryGetValue(treasury, out var account)) return;
            proposedFrom.TryGetValue(treasury, out long planned);
            long spendable = Math.Max(0, account.Silver - polity.N("reserve") - planned);
            var best = quotes.Where(q => q.Values.S("mode") == "purchase" && q.Values.N("unit_price") <= spendable)
                .Select(q => (Quote: q, Route: network.Paid.Find(q.Values.S("seller"), target)))
                .Where(pair => pair.Route != null).OrderBy(pair => pair.Quote.Values.N("unit_price"))
                .ThenBy(pair => pair.Route.Days).ThenBy(pair => pair.Quote.Source, Ordinal).FirstOrDefault();
            if (best.Quote == null) return;
            long price = best.Quote.Values.N("unit_price");
            AddFlow(output, "repair_funding", treasury, target, request, best.Quote, route, price);
            proposedFrom[treasury] = checked(planned + price);
        }

        private static void Purchase(MonthInput input, DomainPlan output, Observation request, List<Observation> quotes,
                                     IEnumerable<Observation> payments, Network network)
        {
            if (Dispatched(input, output, request, false)) return;
            var r = request.Values;
            string target = r.S("region");
            var eligible = new List<(Observation Quote, Economy.Path Route)>();
            foreach (var q in quotes)
            {
                var v = q.Values;
                bool gift = v.S("mode") == "gift";
                if (!gift && (!input.Accounts.TryGetValue(Escrow(target), out var funds) ||
                    funds.Silver < v.N("unit_price") || !payments.Any(p => p.Source == Region(target) && p.Recipient == Region(target) &&
                    p.SourceMonth > q.SourceMonth && p.Values.S("region") == target &&
                    p.Values.S("controller") == r.S("controller") && p.Values.S("seller") == v.S("seller") &&
                    p.Values.N("amount") == v.N("unit_price") && p.Values.Refs.Count > 0))) continue;
                var path = (gift ? network.InKind : network.Paid).Find(v.S("seller"), target);
                if (path != null) eligible.Add((q, path));
            }
            var best = eligible.OrderBy(pair => pair.Quote.Values.N("unit_price")).ThenBy(pair => pair.Route.Days)
                .ThenBy(pair => pair.Quote.Source, Ordinal).FirstOrDefault();
            if (best.Quote == null) return;
            var terms = best.Quote.Values;
            AddFlow(output, terms.S("mode") == "gift" ? "repair_gift" : "repair_purchase",
                terms.S("seller"), target, request, best.Quote, best.Route, terms.N("unit_price"));
        }

        private static void AddFlow(DomainPlan output, string kind, string from, string target, Observation request,
                                    Observation quote, Economy.Path path, long price)
        {
            output.Flows.Add(new FlowProposal { Kind = kind, Origin = from, Destination = Escrow(target),
                Purpose = request.Values.S("case_id"), Basis = request.Id, Authorization = quote.Id, Silver = price,
                Priority = 20, Route = path.Edges.ToList() });
        }

        private sealed class Network
        {
            internal readonly Economy.Roads Post, Courier, InKind, Paid;
            internal Network(MonthInput input)
            {
                var blocked = new HashSet<string>(input.Options.BlockedRoutes, Ordinal);
                var open = input.Opening.Routes.Values.Where(e => !blocked.Contains(e.Id) && e.Listed).ToList();
                string Corridor(RouteSpec e) => string.IsNullOrEmpty(e.Corridor) ? e.Id : e.Corridor;
                long Room(RouteSpec e) => input.RouteRoom.TryGetValue(e.Id, out var room) ? room : 0;
                Economy.Roads Roads(IEnumerable<RouteSpec> edges) =>
                    new Economy.Roads(edges.Select(e => (e.Id, e.Origin, e.Destination, e.TravelDays)));
                Post = Roads(open);
                if(input.Opening.Metadata.S("atlas")!="")
                {
                    Courier=Economy.Roads.ForHire(input,open);
                    InKind=Economy.Roads.ForHire(input,open,2);
                    Paid=Economy.Roads.ForHire(input,open.Where(e=>open.Any(back=>
                        back.Origin==e.Destination && back.Destination==e.Origin)),2);
                    return;
                }
                Courier = Roads(open.Where(e => Room(e) >= 1));
                InKind = Roads(open.Where(e => Room(e) >= 2));
                Paid = Roads(open.Where(e => Room(e) >= 2 && open.Any(back =>
                    back.Origin == e.Destination && back.Destination == e.Origin && Room(back) >= 1 &&
                    (Corridor(e) != Corridor(back) || Math.Min(Room(e), Room(back)) >= 3))));
            }
        }
    }
}
