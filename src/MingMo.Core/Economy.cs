using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MingMo.Core
{
    // The economy proposes volumes for a whole accounting period. World owns
    // actual posting, transport custody and the repayment leg of each market.
    public static partial class Economy
    {
        private static readonly StringComparer IdOrder = StringComparer.Ordinal;

        public static DomainState Initial(Opening opening)
        {
            var state = new DomainState();
            state.Row("assessment_period").Numbers["month"] = 0;
            foreach (var id in opening.Regions.Keys) state.Row("tax/" + id);
            return state;
        }

        private sealed class Local
        {
            public long Sale, NeedToBuy, Ration, Vacancies, Spendable, OrdinaryPlaces, InboundGrain;
            public Observation Reception;
        }

        private sealed class Bid
        {
            public string Partner = "";
            public long Price, Amount;
            public bool PreviouslyDelivered, Community;
            public Path Path;
            public Observation Offer;
        }

        private sealed partial class Market
        {
            private readonly MonthInput input;
            private readonly DomainPlan result;
            private readonly Roads roads, reporting;
            private readonly Dictionary<string, Local> locals = new Dictionary<string, Local>(IdOrder);
            private readonly int rotation;
            private readonly Dictionary<(string Region,string Topic,int Age),Dictionary<string,Observation>> receipts =
                new Dictionary<(string,string,int),Dictionary<string,Observation>>();

            public Market(MonthInput input, DomainPlan result)
            {
                this.input = input;
                this.result = result;
                rotation = (int)((input.Seed % int.MaxValue + input.Month) % int.MaxValue);
                var closed = new HashSet<string>(input.Options.BlockedRoutes, IdOrder);
                var physical = input.Opening.Routes.Values.Where(edge => !closed.Contains(edge.Id)).ToList();
                reporting = new Roads(physical.Where(e => e.Capacity > 0)
                    .Select(e => (e.Id, e.Origin, e.Destination, e.TravelDays)));
                roads = new Roads(physical.Where(e => input.RouteRoom.TryGetValue(e.Id, out var v) && v > 0)
                    .Select(e => (e.Id, e.Origin, e.Destination, e.TravelDays)));
                seaRoads = new Roads(physical.Where(e => e.S("route_transport_class")=="sea" &&
                    input.RouteRoom.TryGetValue(e.Id,out var space) && space>0).Select(e=>(e.Id,e.Origin,e.Destination,e.TravelDays)));
                foreach (var pair in input.Opening.Regions)
                {
                    var id = pair.Key;
                    var region = pair.Value;
                    var a = input.Accounts[id];
                    var arriving = input.Pools.Where(p => p.Destination == id && p.Status == "in_transit").ToList();
                    var inboundGrain = arriving.Where(p => p.Kind == "trade" && p.DueMonth <= input.Month + 1).Sum(p => p.Grain);
                    var inboundPeople = arriving.Where(p => p.Kind == "migration").Sum(p => p.People);
                    var ration = MonthlyRation(region.NeedPerMonth, region.People);
                    var sale = a.People == 0 ? 0 : Math.Max(0, a.Grain -
                        checked(a.Need * region.SaleReserveMonths + inboundPeople * ration));
                    locals[id] = new Local {
                        Sale = sale, Ration = ration,
                        NeedToBuy = Math.Max(0, checked(2 * a.Need) - a.Grain - inboundGrain),
                        Vacancies = a.People == 0 ? 0 : Math.Min(sale / ration, Math.Max(1, a.People / 12)),
                        Spendable = Math.Max(0, a.Silver - a.WorkingCapital - Math.Max(2, a.Need / 3))
                    };
                    ApplyGranary(id, locals[id], inboundPeople, arriving.Where(p => p.Kind == "trade").Sum(p => p.Grain));
                    PrepareReception(id,locals[id],inboundPeople,inboundGrain);
                }
            }

            private bool StaffedCollection => input.Options.Parameters.TryGetValue("population_composition", out var setting)
                && setting.N("enabled") == 1 && Enabled("clerical_collection_enabled");

            private bool Enabled(string name)
            {
                return !input.Options.Parameters.TryGetValue("economy", out var options) || options.N(name, 1) != 0;
            }

            private Dictionary<string, Observation> Received(string region, string topic, int maxAge = int.MaxValue)
            {
                // Each source has one latest, actually delivered monthly statistic.
                // Receipt and source dates both matter if a staged input contains an early row.
                var key=(region,topic,maxAge);
                if(receipts.TryGetValue(key,out var existing))return existing;
                return receipts[key]=input.Observations("region:" + region, topic)
                    .Where(o => o.SourceMonth >= 0 && o.SourceMonth < input.Month &&
                                o.ReceivedMonth >= o.SourceMonth && o.ReceivedMonth > 0 &&
                                o.ReceivedMonth <= input.Month && input.Month - o.SourceMonth <= maxAge)
                    .GroupBy(o => o.Source, IdOrder)
                    .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.SourceMonth)
                        .ThenByDescending(o => o.ReceivedMonth).ThenBy(o => o.Id, IdOrder).First(), IdOrder);
            }

            private IEnumerable<Observation> Offers(string buyer)
            {
                var contacts = input.Opening.Regions[buyer].MarketContacts;
                return Received(buyer, "regional_offer", 3).Values.Where(o => {
                    var seller = o.Values.S("region");
                    return buyer != seller && o.Source == "region:" + seller &&
                           input.Opening.Regions.ContainsKey(seller) && contacts.Contains(seller);
                }).OrderBy(o => o.Source, IdOrder);
            }

            private void Signal(string source, string destination, string topic, Record values, long days = 0)
            {
                result.Signals.Add(new Signal { Sender = source, Recipient = destination, Topic = topic,
                    Values = values, Lag = (int)Math.Max(1, (days + 29) / 30) });
            }

            private void Flow(string kind, string from, string to, Path path, string basis,
                              long grain = 0, long silver = 0, long people = 0, string purpose = "", string authorization = "")
            {
                result.Flows.Add(new FlowProposal { Kind = kind, Origin = from, Destination = to,
                    Route = path.Edges.ToList(), Basis = basis, Authorization = authorization, Priority = 20, Grain = grain,
                    Silver = silver, People = people, Purpose = purpose });
            }

            public void Assess()
            {
                // Synthetic obligations: household assessment per 42 residents,
                // plus one silver per eight silver of actually returned outside sales.
                foreach (var id in input.Opening.Regions.Keys)
                {
                    if (!input.State.Rows.TryGetValue("tax/" + id, out var old)) old = new Record();
                    var a = input.Accounts[id];
                    var row = result.State.Row("tax/" + id);
                    foreach (var saved in old.Numbers.Where(k => k.Key.StartsWith("seen/", StringComparison.Ordinal)))
                        row.Numbers[saved.Key] = saved.Value;
                    var turnover = old.N("sale_remainder");
                    var temporary = new Dictionary<string,long>(IdOrder);
                    foreach (var pair in Received(id, "trade_paid"))
                    {
                        var o = pair.Value;
                        var v = o.Values;
                        if (v.S("origin") != id || v.S("destination") == id || pair.Key != "region:" + v.S("destination") ||
                            v.N("grain") <= 0 || v.N("silver") <= 0 || o.SourceMonth <= old.N("seen/" + pair.Key, -1)) continue;
                        row.Numbers["seen/" + pair.Key] = o.SourceMonth;
                        long unsigned = MarketRegisters?v.N("silver_by_purpose/temporary_market",
                            v.S("purpose")=="temporary_market"?v.N("silver"):0):0;
                        if(unsigned<0 || unsigned>v.N("silver"))throw new InvalidOperationException("Temporary turnover exceeds settled payment");
                        if(unsigned>0)temporary.Add(o.Id,unsigned);
                        if (Enabled("sale_levy_enabled")) turnover = checked(turnover + v.N("silver") - unsigned);
                    }
                    long debit = 0, debitMonth = old.N("debit_month", -1);
                    if (Received(id, "tax_remitted").TryGetValue("region:" + id, out var receipt) &&
                        receipt.SourceMonth > debitMonth && receipt.Values.S("region") == id)
                    {
                        debit = receipt.Values.Numbers.TryGetValue("cumulative_remitted", out var cumulative)
                            ? Math.Max(0, cumulative - old.N("remitted")) : receipt.Values.N("amount");
                        debitMonth = receipt.SourceMonth;
                    }
                    var qualified = Math.Min(a.People, Math.Min(a.QualifiedWorkers, a.QualifiedServiceWorkers));
                    var reviewed = MarketAdministration(id,qualified,temporary);
                    var portPaid = PortTurnover(id,old,row);
                    if(Enabled("sale_levy_enabled"))turnover=checked(turnover+reviewed+portPaid);
                    var sale = turnover / 8;
                    var household = RegionalDues.Household(input, result, id, old, row);
                    var assessed = checked(old.N("assessed") + household + sale);
                    var remitted = checked(old.N("remitted") + debit);
                    var due = Math.Max(0, assessed - remitted);
                    // The sending office can honour its own committed batch
                    // while the formal debit statistic is still travelling.
                    var sent = input.Pools.Where(p => p.Kind == "tax" && p.Origin == id && p.Status == "in_transit").ToList();
                    var awaitingDebit = Math.Max(Math.Max(0, a.TaxRemitted - remitted),
                        sent.Where(p => p.StartMonth > debitMonth).Sum(p => p.Silver));
                    // Only credentialed, separately staffed local service time
                    // can clear obligations. A completed review improves that
                    // office's throughput within its staffed ceiling.
                    result.OfficeHoursUsed.TryGetValue(id,out var marketHours);
                    var staffed=qualified-marketHours;row.Numbers["market_office_hours"]=marketHours;
                    var basic = staffed / 3 + (staffed % 3 == 0 ? 0 : 1);
                    var ordinary = Math.Min(staffed, checked(basic + a.CivilCapacityBonus));
                    if (StaffedCollection)
                    {
                        // The ordinary office already handles part of the work with general staff.
                        // One remaining professional shift handles at most one additional existing unit.
                        row.Numbers["general_collection_capacity"] = ordinary;
                        var extra = Math.Min(staffed - ordinary, a.ClericalServiceWorkers);
                        ordinary += extra;
                    }
                    var capacity = RegionalDues.Capacity(row, staffed, ordinary);
                    row.Numbers["assessed"] = assessed;
                    row.Numbers["remitted"] = remitted;
                    row.Numbers["actual_local_debit"] = Math.Max(remitted, a.TaxRemitted);
                    row.Numbers["due"] = due;
                    row.Numbers["sale_assessed"] = checked(old.N("sale_assessed") + sale);
                    row.Numbers["sale_due"] = checked(Math.Max(0, old.N("sale_due") - debit) + sale);
                    row.Numbers["sale_remainder"] = turnover % 8;
                    row.Numbers["debit_month"] = debitMonth;
                    row.Numbers["tax_in_transit"] = sent.Sum(p => p.Silver);
                    row.Numbers["awaiting_debit_report"] = awaitingDebit;
                    row.Numbers["collection_capacity"] = capacity;
                    row.Numbers["qualified_service_workers"] = staffed;
                    row.Numbers["collectible"] = Math.Min(Math.Max(0, due - awaitingDebit), Math.Min(locals[id].Spendable, capacity));
                }
            }

            public void Publish()
            {
                foreach (var pair in input.Opening.Regions)
                {
                    var id = pair.Key;
                    var profile = pair.Value;
                    var local = locals[id];
                    var a = input.Accounts[id];
                    if (Enabled("market_reports_enabled"))
                    {
                        var paid = Received(id, "trade_paid", 6);
                        foreach (var buyer in profile.MarketContacts.Distinct(IdOrder).OrderBy(k => k, IdOrder))
                        {
                            var path = reporting.Find(id, buyer);
                            if (buyer == id || path == null) continue;
                            paid.TryGetValue("region:" + buyer, out var prior);
                            bool regular = Enabled("trade_feedback_enabled") && prior != null &&
                                prior.Values.S("origin") == id && prior.Values.S("destination") == buyer &&
                                prior.Values.N("silver") > 0 && prior.Values.N("grain") > 0;
                            var quote = new Record();
                            quote.Text["region"] = id;
                            quote.Numbers["as_of"] = input.Month;
                            quote.Numbers["grain"] = regular ? local.Sale : Math.Min(local.Sale, Math.Max(1, (a.Need + 2) / 3));
                            quote.Numbers["unit_price"] = regular || local.Sale > checked(2 * a.Need) ? 1 : 2;
                            quote.Numbers["host_places"] = local.Vacancies;
                            DescribeBuildingRoom(id, quote);
                            HostHistory(id,buyer,quote);
                            quote.Numbers["food_need"] = local.NeedToBuy;
                            quote.Numbers["buying_budget"] = local.Spendable;
                            quote.Numbers["local_need"] = a.Need;
                            DescribeMarket(id,buyer,quote);
                            if (regular)
                            {
                                quote.Numbers["paid_month"] = prior.SourceMonth;
                                quote.Text["payment_batch"] = prior.BatchId;
                            }
                            Signal("region:" + id, "region:" + buyer, "regional_offer", quote, path.Days);
                        }
                    }
                    if (!Enabled("fiscal_reports_enabled")) continue;
                    var district = input.Jurisdictions[id];
                    var tax = result.State.Rows["tax/" + id];
                    RegionalDues.Report(input, result, id, tax);
                    var v = new Record();
                    v.Text["region"] = id; v.Text["collector"] = district.Collector; v.Text["controller"] = district.Controller;
                    v.Numbers["as_of"] = input.Month; v.Numbers["food_need"] = local.NeedToBuy;
                    v.Numbers["grain"] = a.Grain; v.Numbers["people"] = a.People; v.Numbers["need"] = a.Need;
                    v.Numbers["produced"] = a.LastYield; v.Numbers["consumed"] = Math.Max(0, a.Need - a.Shortfall);
                    v.Numbers["available_silver"] = tax.N("collectible"); v.Numbers["sale_levy_due"] = tax.N("sale_due");
                    v.Numbers["arrears"] = tax.N("due"); v.Numbers["tax_remitted"] = tax.N("remitted");
                    v.Numbers["awaiting_debit_report"] = tax.N("awaiting_debit_report");
                    v.Numbers["qualified_service_workers"] = tax.N("qualified_service_workers");
                    v.Numbers["public_works"] = a.PublicWorks; v.Numbers["public_backlog"] = a.PublicBacklog;
                    RegionalReport(id,v);
                    Signal("region:"+id,"region:"+id,"regional_return",v);
                    foreach (var pid in profile.AuthorityContacts.Concat(profile.Claimants)
                        .Concat(new[] { district.Collector }).Distinct(IdOrder).OrderBy(k => k, IdOrder))
                    {
                        if (!input.Opening.Polities.TryGetValue(pid,out var polity)) continue;
                        var path=reporting.Find(id,polity.Seat);
                        if (path!=null) Signal("region:"+id,"polity:"+pid,"regional_return",v,path.Days);
                    }
                }
                PublishPortOffers();
                if (!Enabled("fiscal_reports_enabled")) return;
                foreach (var pid in input.Opening.Polities.Keys)
                {
                    var v = new Record();
                    v.Text["polity"] = pid;
                    v.Numbers["as_of"] = input.Month;
                    v.Numbers["available_silver"] = input.Accounts["treasury:" + pid].Silver;
                    Signal("treasury:" + pid, "polity:" + pid, "treasury_statement", v);
                }
            }

            public void Fiscal()
            {
                // Coalesce declarations of the same authority/month ceiling.
                var candidates = new Dictionary<(string From, string To, string Purpose), (Policy Rule, Path Path)>();
                foreach (var p in input.Policies.OrderBy(p => p.Basis, IdOrder))
                {
                    if (p.Limit <= 0 || p.StartMonth > input.Month || input.Month > p.EndMonth ||
                        !input.Jurisdictions.ContainsKey(p.Region) || !input.Opening.Polities.ContainsKey(p.Polity)) continue;
                    var fund = "treasury:" + p.Polity;
                    string from, to;
                    if (p.Kind == "tax" && p.Purpose == "civil_levy" && input.Jurisdictions[p.Region].Collector == p.Polity)
                    { from = p.Region; to = fund; }
                    else if (p.Kind == "relief" && (p.Purpose == "food_relief" || p.Purpose == "recovery_service") && input.Options.Relief)
                    { from = fund; to = p.Region; }
                    else continue;
                    var path = roads.Find(input.Accounts[from].Location, input.Accounts[to].Location);
                    if (path == null) continue;
                    if (!candidates.TryGetValue((from, to, p.Purpose), out var prior) || p.Limit > prior.Rule.Limit)
                        candidates[(from, to, p.Purpose)] = (p, path);
                }
                foreach (var group in candidates.GroupBy(c => c.Key.From).OrderBy(g => g.Key, IdOrder))
                {
                    var from = group.Key;
                    var directions = group.ToDictionary(c => c.Key.To + "/" + c.Key.Purpose, c => c, IdOrder);
                    var claims = directions.ToDictionary(c => c.Key, c => c.Value.Value.Rule.Limit, IdOrder);
                    long available;
                    if (input.Opening.Regions.ContainsKey(from)) available = result.State.Rows["tax/" + from].N("collectible");
                    else
                    {
                        var polity = input.Opening.Polities[group.First().Value.Rule.Polity];
                        available = Math.Max(0, input.Accounts[from].Silver - polity.N("reserve", 0));
                    }
                    foreach (var part in Apportion(claims, available, rotation).OrderBy(v => v.Key, IdOrder))
                    {
                        if (part.Value == 0) continue;
                        var entry = directions[part.Key];
                        var c = entry.Value;
                        var register = c.Rule.Kind == "tax" ? result.State.Rows["tax/" + from] : null;
                        string certificate = register != null && part.Value > register.N("ordinary_capacity")
                            ? register.S("register_authorization") : "";
                        Flow(c.Rule.Kind, from, entry.Key.To, c.Path, c.Rule.Basis, silver: part.Value,
                            purpose: c.Rule.Purpose, authorization: certificate);
                        if (c.Rule.Kind == "tax")
                        {
                            locals[from].Spendable -= part.Value;
                            if (StaffedCollection)
                            {
                                long specialized = Math.Min(part.Value, register.N("ordinary_capacity"))
                                    - register.N("general_collection_capacity");
                                if (specialized > 0)
                                {
                                    result.OfficeHoursUsed.TryGetValue(from, out var otherHours);
                                    result.OfficeHoursUsed[from] = checked(otherHours + specialized);
                                    result.ClericalHoursUsed[from] = specialized;
                                }
                            }
                        }
                    }
                }
            }

            public void Migrate() { PlanMovements(); }

            private long TradeRouteLimit(Path path, Dictionary<string,long> alreadyPlanned,
                                         out Dictionary<string,(long Room,long Forward,long Return)> charges)
            {
                var chargesByCorridor = new Dictionary<string,(long Room,long Forward,long Return)>(IdOrder);
                charges = chargesByCorridor;
                void Include(string edgeId, bool returning)
                {
                    string corridor = World.PhysicalCorridor(edgeId,input.Opening.Routes[edgeId]);
                    long room = input.RouteRoom[edgeId];
                    if (!chargesByCorridor.TryGetValue(corridor,out var charge)) charge.Room = room;
                    charge.Room = Math.Min(charge.Room,room);
                    if (returning) charge.Return++;
                    else charge.Forward++;
                    chargesByCorridor[corridor] = charge;
                }

                long maximum = long.MaxValue;
                foreach (string forward in path.Edges)
                {
                    string back = World.TradeReturnEdge(input.Opening,input.Opening.Routes[forward],input.RouteRoom);
                    if (back == null) return 0;
                    Include(forward,false);
                    Include(back,true);
                }
                foreach (var entry in charges)
                {
                    var charge = entry.Value;
                    alreadyPlanned.TryGetValue(entry.Key,out long prior);
                    long free = charge.Room-prior;
                    if (free < charge.Return) return 0;
                    if (charge.Forward > 0) maximum = Math.Min(maximum,(free-charge.Return)/charge.Forward);
                }
                return maximum;
            }

            public void Trade()
            {
                if (!Enabled("trade_enabled")) return;
                PortPurchases();
                var choices = new Dictionary<string, List<Bid>>(IdOrder);
                foreach (var buyer in input.Opening.Regions.Keys)
                {
                    if (locals[buyer].NeedToBuy == 0 || locals[buyer].Spendable == 0) continue;
                    var arrived = Received(buyer, "trade_received", 6);
                    var bids = new List<Bid>();
                    foreach (var offer in Offers(buyer))
                    {
                        var seller = offer.Values.S("region");
                        var path = roads.Find(seller, buyer, true);
                        if (path == null || offer.Values.N("unit_price") < 1) continue;
                        var confirmed = Enabled("trade_feedback_enabled") && arrived.TryGetValue("region:" + seller, out var delivery)
                            && delivery.Values.N("grain") > 0 && delivery.Values.S("origin") == seller
                            && delivery.Values.S("destination") == buyer;
                        if (Enabled("community_exchange_enabled") && path.Edges.Length==1 &&
                            offer.Values.N("community_grain")>0 && offer.Values.S("arrival_source").Length>0)
                            bids.Add(new Bid{Partner=seller,Price=1,Amount=offer.Values.N("community_grain"),
                                Community=true,PreviouslyDelivered=confirmed,Path=path,Offer=offer});
                        if(offer.Values.N("grain")<1 || !IsCurrentMarket(offer,seller))continue;
                        bids.Add(new Bid { Partner = seller, Price = offer.Values.N("unit_price"), Amount = offer.Values.N("grain"),
                            PreviouslyDelivered = confirmed, Path = path, Offer = offer });
                    }
                    bids.AddRange(PortBids(buyer));
                    choices[buyer] = bids.OrderBy(b => b.Price).ThenByDescending(b => b.PreviouslyDelivered).ThenByDescending(b=>b.Community)
                        .ThenBy(b => b.Path.Days).ThenBy(b => b.Partner, IdOrder).ToList();
                }
                // Seek the next known alternative only for unsatisfied demand. All
                // buyers at the same rank compete together for each seller's surplus.
                int ranks = choices.Count == 0 ? 0 : choices.Values.Max(v => v.Count);
                var reservedAgainst = new Dictionary<(string Buyer,string Offer),long>();
                var ownRouteUse = choices.Keys.ToDictionary(buyer=>buyer,buyer=>new Dictionary<string,long>(IdOrder),IdOrder);
                var routeCharges = new Dictionary<string,Dictionary<string,(long Room,long Forward,long Return)>>(IdOrder);
                for (int rank = 0; rank < ranks; rank++)
                {
                    var requests = new Dictionary<string, Dictionary<string, long>>(IdOrder);
                    foreach (var buyer in choices.Keys.OrderBy(k => k, IdOrder))
                    {
                        if (choices[buyer].Count <= rank) continue;
                        var b = choices[buyer][rank];
                        reservedAgainst.TryGetValue((buyer,b.Offer.Id),out var claimed);
                        long want = Math.Min(Math.Max(0,b.Amount-claimed), Math.Min(locals[buyer].NeedToBuy, locals[buyer].Spendable / b.Price));
                        // A buyer can only plan against its own use and capacity already
                        // visible at this cutoff. Other buyers still compete in World.Clear.
                        if (!merchantStock.ContainsKey(b.Partner) && want > 0)
                        {
                            want = Math.Min(want,TradeRouteLimit(b.Path,ownRouteUse[buyer],out var charges));
                            routeCharges[buyer] = charges;
                        }
                        if (want <= 0) continue;
                        if (!requests.TryGetValue(b.Partner, out var bids))
                            requests[b.Partner] = bids = new Dictionary<string, long>(IdOrder);
                        bids[buyer] = want;
                    }
                    foreach (var seller in requests.Keys.OrderBy(k => k, IdOrder))
                    {
                        bool port=merchantStock.TryGetValue(seller,out long inventory);
                        var shares=AllocateSale(seller,requests[seller],port?inventory:locals[seller].Sale);
                        foreach (var share in shares.OrderBy(v => v.Key, IdOrder))
                        {
                            if (share.Value == 0) continue;
                            var buyer = share.Key;
                            var b = choices[buyer][rank];
                            var silver = checked(share.Value * b.Price);
                            reservedAgainst.TryGetValue((buyer,b.Offer.Id),out var claimed);
                            reservedAgainst[(buyer,b.Offer.Id)]=checked(claimed+share.Value);
                            locals[buyer].NeedToBuy -= share.Value;
                            locals[buyer].Spendable -= silver;
                            if (port) merchantStock[seller] -= share.Value;
                            else
                            {
                                locals[seller].Sale -= share.Value;
                                var own = ownRouteUse[buyer];
                                foreach (var entry in routeCharges[buyer])
                                {
                                    own.TryGetValue(entry.Key,out long prior);
                                    own[entry.Key] = checked(prior+entry.Value.Forward*share.Value+entry.Value.Return);
                                }
                            }
                            string channel=port?"port_resale":b.Community?"community_exchange":b.Offer.Values.S("market_channel","grain_market");
                            Flow("trade",seller,buyer,b.Path,b.Offer.BatchId,grain:share.Value,silver:silver,
                                purpose:channel,authorization:port||b.Community||MarketRegisters?b.Offer.Id:"");
                            var fact = new Fact { Topic = "aggregate_market_choice", Subject = buyer, Basis = b.Offer.BatchId };
                            fact.Text["partner"] = seller;
                            fact.Text["mechanism"]=channel;
                            fact.Text["transport"]=string.Join("+",b.Path.Edges.Select(e=>input.Opening.Routes[e].S("route_transport_class","unclassified")).Distinct());
                            if(b.Community)fact.Refs.Add(b.Offer.Values.S("arrival_source"));
                            fact.Numbers["unit_price"] = b.Price; fact.Numbers["requested_grain"] = share.Value;
                            fact.Numbers["offer_month"] = b.Offer.SourceMonth;
                            if (b.Offer.Values.Numbers.TryGetValue("paid_month", out var paid)) fact.Numbers["previous_paid_month"] = paid;
                            if (b.Offer.Values.Text.TryGetValue("payment_batch", out var payment)) fact.Text["payment_batch"] = payment;
                            fact.Refs.AddRange(choices[buyer].Select(candidate => candidate.Partner));
                            result.Facts.Add(fact);
                        }
                    }
                }
            }

            public void QuoteWorkerFood()
            {
                if (!PrivateEmployment.EarnedLivelihood(input) || !Enabled("market_reports_enabled")) return;
                foreach (var local in locals.OrderBy(p => p.Key, IdOrder))
                    PrivateEmployment.QuoteWorkerFood(input, result, local.Key, local.Value.Sale);
            }

            public void Credit() { PrivateCredit.Plan(input, result, roads); }
        }

        public static DomainPlan Plan(MonthInput input)
        {
            if (input.Month < 1 || (input.State.Rows.TryGetValue("assessment_period", out var previous) &&
                                    previous.N("month") != input.Month - 1))
                throw new ArgumentException("The economy requires the next closed period.", nameof(input));
            var result = new DomainPlan();
            result.State.Row("assessment_period").Numbers["month"] = input.Month;
            var market = new Market(input, result);
            market.Assess();
            market.Publish();
            market.Fiscal();
            market.Migrate();
            market.Trade();
            market.Credit();
            market.QuoteWorkerFood();
            PublicMaterialMarket.Plan(input,result);
            return result;
        }

        internal sealed class Path
        {
            public long Days;
            public string[] Edges = Array.Empty<string>();
        }

        internal sealed class Roads
        {
            private readonly Dictionary<string, List<(string Id, string To, int Days)>> outgoing =
                new Dictionary<string, List<(string, string, int)>>(IdOrder);
            private readonly HashSet<(string From, string To)> open = new HashSet<(string, string)>();
            private readonly Dictionary<(string From, string To, bool Return), Path> cache =
                new Dictionary<(string, string, bool), Path>();

            public Roads(IEnumerable<(string Id, string From, string To, int Days)> lanes)
            {
                foreach (var lane in lanes.OrderBy(l => l.Id, IdOrder))
                {
                    if (!outgoing.TryGetValue(lane.From, out var list))
                        outgoing[lane.From] = list = new List<(string, string, int)>();
                    list.Add((lane.Id, lane.To, lane.Days));
                    open.Add((lane.From, lane.To));
                }
            }

            public Path Find(string from, string to, bool requireReturn = false)
            {
                var key = (from, to, requireReturn);
                if (cache.TryGetValue(key, out var result)) return result;
                var reached = new Dictionary<string, Path>(IdOrder) { [from] = new Path() };
                var settled = new HashSet<string>(IdOrder);
                while (true)
                {
                    var next = reached.Keys.Where(k => !settled.Contains(k))
                        .OrderBy(k => reached[k].Days).ThenBy(k => k, IdOrder).FirstOrDefault();
                    if (next == null) break;
                    if (next == to) return cache[key] = reached[next];
                    settled.Add(next);
                    if (!outgoing.TryGetValue(next, out var edges)) continue;
                    foreach (var edge in edges)
                    {
                        if (settled.Contains(edge.To) || (requireReturn && !open.Contains((edge.To, next)))) continue;
                        var days = reached[next].Days + edge.Days;
                        if (reached.TryGetValue(edge.To, out var earlier) && earlier.Days <= days) continue;
                        reached[edge.To] = new Path { Days = days, Edges = reached[next].Edges.Concat(new[] { edge.Id }).ToArray() };
                    }
                }
                cache[key] = null;
                return null;
            }
        }

        private static long MonthlyRation(long needAtOpening, long peopleAtOpening)
        {
            var people = Math.Max(1, peopleAtOpening);
            return Math.Max(1, needAtOpening / people + (needAtOpening % people == 0 ? 0 : 1));
        }

        // Proportional shares preserve integer units. Identity only breaks
        // equal remainders, with the first tie rotating between periods.
        internal static Dictionary<string, long> Apportion(
            Dictionary<string, long> requested, long available, int rotation)
        {
            var ids = requested.Keys.Where(k => requested[k] > 0).OrderBy(k => k, IdOrder).ToArray();
            var shares = new Dictionary<string, long>(IdOrder);
            var total = ids.Aggregate(BigInteger.Zero, (sum, id) => sum + requested[id]);
            if (ids.Length == 0 || available >= total)
            {
                foreach (var id in ids) shares[id] = requested[id];
                return shares;
            }
            var remainders = new Dictionary<string, BigInteger>(IdOrder);
            var order = new Dictionary<string, int>(IdOrder);
            var offset = ((rotation % ids.Length) + ids.Length) % ids.Length;
            for (int i = 0; i < ids.Length; i++)
            {
                var id = ids[i];
                BigInteger rem;
                shares[id] = (long)BigInteger.DivRem((BigInteger)available * requested[id], total, out rem);
                remainders[id] = rem;
                order[ids[(i + offset) % ids.Length]] = i;
            }
            var extra = available - shares.Values.Sum();
            foreach (var id in ids.OrderByDescending(k => remainders[k]).ThenBy(k => order[k]).Take((int)extra))
                shares[id]++;
            return shares;
        }
    }
}
