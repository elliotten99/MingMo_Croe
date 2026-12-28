using System;
using MingMo.Core.People.Nature;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public static partial class Economy
    {
        internal static long PortReserve(PrivateHolder house,string policy) =>
            Math.Max(1,house.OpeningSilver/(policy=="keep_partners"?2:policy=="spread"?3:4));

        private sealed partial class Market
        {
            private readonly Dictionary<string,long> merchantStock = new Dictionary<string,long>(IdOrder);
            private readonly Roads seaRoads;

            private IEnumerable<PrivateHolder> PortHouses() =>
                input.Opening.PrivateHolders.Values.Where(h => h.Role == "port_merchants" && input.Accounts.ContainsKey(h.Id));

            private IEnumerable<Observation> PortReceipts(PrivateHolder holder, string topic, int age)
            {
                string address="region:"+holder.Region;
                return input.Observations(address,topic).Where(o => o.SourceMonth>0 && o.SourceMonth<input.Month &&
                    o.ReceivedMonth>o.SourceMonth && o.ReceivedMonth<=input.Month && input.Month-o.SourceMonth<=age &&
                    o.Values.S("merchant")==holder.Id && o.Values.N("grain")>0 && o.Values.N("silver")>0 && o.Values.Refs.Count>0)
                    .OrderByDescending(o=>o.SourceMonth).ThenBy(o=>o.Id,IdOrder);
            }

            private void PublishPortOffers()
            {
                if (!Enabled("port_markets_enabled") || !Enabled("market_reports_enabled")) return;
                foreach (var house in PortHouses())
                {
                    var a=input.Accounts[house.Id]; string policy=input.Opening.Regions[house.Region].S("port_merchant_policy","turnover");
                    var returned=PortReceipts(house,"merchant_payment_received",9)
                        .Where(o=>o.Values.S("origin")==house.Id).ToList();
                    var purchase=PortReceipts(house,"merchant_goods_received",int.MaxValue)
                        .FirstOrDefault(o=>o.Values.S("destination")==house.Id);
                    if (a.Grain==0 || purchase==null) continue;
                    long cost=Math.Max(1,purchase.Values.N("silver")/purchase.Values.N("grain"));
                    var candidates=Offers(house.Region).Select(offer=>new {
                        Offer=offer, Market=offer.Values.S("region"), Need=Math.Min(offer.Values.N("food_need"),offer.Values.N("buying_budget")/cost),
                        Paid=returned.FirstOrDefault(o=>o.Values.S("destination")==offer.Values.S("region")),
                        Path=seaRoads.Find(house.Region,offer.Values.S("region"),true)
                    }).Where(c=>c.Path!=null && c.Need>0)
                      .OrderByDescending(c=>policy=="keep_partners" && c.Paid!=null)
                      .ThenByDescending(c=>c.Need).ThenBy(c=>c.Path.Days).ThenBy(c=>c.Market,IdOrder)
                      .Take(policy=="turnover"?2:1);
                    foreach (var c in candidates)
                    {
                        var quote=new Record();
                        quote.Text["merchant"]=quote.Text["observation_key"]=house.Id; quote.Text["region"]=house.Region;
                        quote.Text["destination"]=c.Market; quote.Text["transport_class"]="sea"; quote.Text["policy"]=policy;
                        quote.Numbers["as_of"]=input.Month; quote.Numbers["grain"]=a.Grain;
                        bool freshPremium=policy=="spread" && c.Paid==null && input.Month-purchase.SourceMonth<=3;
                        quote.Numbers["unit_price"]=checked(cost+(freshPremium?1:0));
                        quote.Refs.Add(purchase.Id);quote.Refs.Add(c.Offer.Id);
                        if(c.Paid!=null)quote.Refs.Add(c.Paid.Id);
                        Signal("region:"+house.Region,"region:"+c.Market,"port_market_offer",quote,c.Path.Days);
                    }
                }
            }

            // Several realized margins belong to the same merchant. They fund
            // one order together with its free principal, after its normal reserve.
            private Fact PortFunding(string buyer, Bid bid, long price)
            {
                if (!PrivateEmployment.EarnedLivelihood(input)) return null;
                var account = input.Accounts[buyer];
                long left = Math.Min(price, account.N("earned_reinvestment_budget"));
                if (left <= 0) return null;
                var house = input.Opening.PrivateHolders[buyer];
                var funding = new Fact { Topic = "merchant_reinvestment_authorized", Subject = buyer };
                funding.Text["supplier"] = bid.Partner;
                foreach (var note in PortReceipts(house, "merchant_payment_received", int.MaxValue)
                    .Where(o => o.Status == "received" && o.ReceivedMonth < input.Month &&
                           o.Values.S("origin") == buyer && o.Source == "region:" + o.Values.S("destination"))
                    .GroupBy(o => o.Id, IdOrder).Select(g => g.First())
                    .OrderBy(o => o.SourceMonth).ThenBy(o => o.Id, IdOrder))
                {
                    long share = Math.Min(left, Math.Min(note.Values.N("silver"), account.N("earned_receipt/" + note.Id)));
                    if (share <= 0) continue;
                    if (funding.Refs.Count == 0) funding.Basis = note.Id;
                    funding.Refs.Add(note.Id);
                    funding.Numbers["funding/" + note.Id] = share;
                    left -= share;
                    if (left == 0) break;
                }
                if (funding.Refs.Count == 0) return null;
                funding.Refs.Add(bid.Offer.Id);
                return funding;
            }

            private void PortPurchases()
            {
                if (!Enabled("port_markets_enabled")) return;
                // A firm can spend a fraction of its own available silver. An unsold or
                // in-transit consignment is still exposure, not a fresh buying budget.
                var buyers=PortHouses().OrderBy(h=>h.Id,IdOrder).ToList();
                var petitions=new Dictionary<string,Dictionary<string,Bid>>(IdOrder);
                foreach(var house in buyers)
                {
                    var a=input.Accounts[house.Id]; string policy=input.Opening.Regions[house.Region].S("port_merchant_policy","turnover");
                    merchantStock[house.Id]=a.Grain;
                    long reserve=PortReserve(house,policy);
                    long priorClaims = PrivateEmployment.EarnedLivelihood(input) ?
                        checked(a.WorkingCapital + a.N("due_cash_reserve")) : 0;
                    long cash=Math.Max(0,a.Silver-reserve-priorClaims);
                    var inbound=input.Pools.Where(f=>f.Kind=="trade" && f.Destination==house.Id).Sum(f=>f.Grain);
                    long capacity=Math.Max(0,Math.Max(2,house.OpeningSilver/2)-a.Grain-inbound);
                    var localReports=Offers(house.Region).Where(o=>seaRoads.Find(house.Region,o.Values.S("region"),true)!=null).ToList();
                    var demand=localReports.Where(o=>o.Values.N("food_need")>0 && o.Values.N("buying_budget")>0)
                        .OrderByDescending(o=>Math.Min(o.Values.N("food_need"),o.Values.N("buying_budget"))).ThenBy(o=>o.Id,IdOrder).FirstOrDefault();
                    var received=PortReceipts(house,"merchant_goods_received",9).Where(o=>o.Values.S("destination")==house.Id).ToList();
                    var bids=localReports.Where(o=>o.Values.N("unit_price")>0 && o.Values.N("grain")>0 &&
                            IsCurrentMarket(o,o.Values.S("region")) && o.Values.S("market_channel")!="temporary_market")
                        .Select(o=>new Bid{Partner=o.Values.S("region"),Offer=o,Price=o.Values.N("unit_price"),Amount=o.Values.N("grain"),
                            PreviouslyDelivered=received.Any(r=>r.Values.S("origin")==o.Values.S("region")),
                            Path=seaRoads.Find(o.Values.S("region"),house.Region,true)})
                        .Where(b=>b.Path!=null).OrderBy(b=>b.Price)
                        .ThenByDescending(b=>policy=="keep_partners" && b.PreviouslyDelivered).ThenBy(b=>b.Path.Days)
                        .ThenBy(b=>b.Partner,IdOrder);
                    var best=bids.FirstOrDefault();
                    var book=result.State.Row("port_company/"+house.Id);
                    book.Text["home"]=house.Region;book.Text["policy"]=policy;book.Numbers["silver"]=a.Silver;
                    book.Numbers["held_grain"]=a.Grain;book.Numbers["inbound_grain"]=inbound;book.Numbers["cash_reserve"]=reserve;
                    if(demand==null || best==null || cash<best.Price || capacity==0)
                    {book.Text["decision"]=demand==null?"await_reported_demand":best==null?"await_supply":capacity==0?"hold_inventory":"keep_cash";continue;}
                    best.Amount=Math.Min(capacity,Math.Min(best.Amount,Math.Min(cash/best.Price,demand.Values.N("food_need"))));
                    if(best.Amount==0)continue;
                    book.Text["decision"]="bid";book.Text["demand_report"]=demand.Id;book.Text["supplier_report"]=best.Offer.Id;
                    book.Text["supplier"]=best.Partner;book.Numbers["desired_grain"]=best.Amount;
                    if(!petitions.TryGetValue(best.Partner,out var requests))petitions[best.Partner]=requests=new Dictionary<string,Bid>(IdOrder);
                    requests[house.Id]=best;
                }
                foreach(var region in petitions.OrderBy(p=>p.Key,IdOrder))
                {
                    // Ordinary residents and already accepted newcomers retain their grain.
                    // This finite wholesale share comes out of the same resident sale stock.
                    var sale=locals[region.Key]; long wholesale=sale.Sale>0?Math.Max(1,sale.Sale/4):0;
                    var wants=region.Value.ToDictionary(x=>x.Key,x=>x.Value.Amount,IdOrder);
                    foreach(var picked in Apportion(wants,wholesale,rotation).Where(x=>x.Value>0).OrderBy(x=>x.Key,IdOrder))
                    {
                        var bid=region.Value[picked.Key]; sale.Sale-=picked.Value;
                        long price = checked(picked.Value * bid.Price);
                        var funding = PortFunding(picked.Key,bid,price);
                        if (funding != null) result.Facts.Add(funding);
                        Flow("trade",region.Key,picked.Key,bid.Path,funding?.Basis ?? bid.Offer.BatchId,
                            grain:picked.Value,silver:price,purpose:funding == null ? "port_procurement" : "port_reinvestment",
                            authorization:bid.Offer.Id);
                        var fact=new Fact{Topic="merchant_procurement_authorized",Subject=picked.Key,Basis=bid.Offer.Id};
                        if(Game.ReadBaseline(input.Options)==Game.WorldBaseline)
                            fact.Text["purpose"]=funding==null?"port_procurement":"port_reinvestment";
                        fact.Text["supplier"]=region.Key;fact.Numbers["grain"]=picked.Value;fact.Numbers["price"]=bid.Price;
                        fact.Refs.Add(result.State.Rows["port_company/"+picked.Key].S("demand_report"));
                        result.Facts.Add(fact);
                    }
                }
            }

            private IEnumerable<Bid> PortBids(string buyer)
            {
                if(!Enabled("port_markets_enabled"))yield break;
                var known=input.Observations("region:"+buyer,"port_market_offer").Where(o=>
                    o.SourceMonth>0 && o.SourceMonth<input.Month && o.ReceivedMonth>o.SourceMonth && o.ReceivedMonth<=input.Month &&
                    input.Month-o.SourceMonth<=3 && o.Values.S("destination")==buyer && o.Values.N("grain")>0 && o.Values.N("unit_price")>0);
                foreach(var o in known.OrderBy(o=>o.Id,IdOrder))
                {
                    string merchant=o.Values.S("merchant");
                    if(!input.Opening.PrivateHolders.TryGetValue(merchant,out var h) || h.Role!="port_merchants" ||
                        h.Region==buyer || o.Source!="region:"+h.Region || o.Values.S("region")!=h.Region || !merchantStock.ContainsKey(merchant))continue;
                    var path=seaRoads.Find(h.Region,buyer,true);
                    if(path==null)continue;
                    bool received=input.Observations("region:"+buyer,"merchant_goods_received").Any(r=>r.Source==o.Source &&
                        r.ReceivedMonth>r.SourceMonth && r.ReceivedMonth<=input.Month && r.Values.S("origin")==merchant &&
                        r.Values.S("destination")==buyer && r.Values.N("grain")>0);
                    yield return new Bid{Partner=merchant,Amount=o.Values.N("grain"),Price=o.Values.N("unit_price"),
                        Path=path,Offer=o,PreviouslyDelivered=received};
                }
            }

            private Dictionary<string,long> AllocateSale(string seller,Dictionary<string,long> wants,long available)
            {
                if(!Enabled("trade_feedback_enabled") || !input.Opening.Regions.ContainsKey(seller) ||
                    wants.Count<2 || available>=wants.Values.Sum() || available<2)return Apportion(wants,available,rotation);
                var paid=Received(seller,"trade_paid",6).Values.Where(o=>o.Values.S("origin")==seller &&
                    wants.ContainsKey(o.Values.S("destination")) && o.Source=="region:"+o.Values.S("destination") && o.Values.N("silver")>0)
                    .OrderByDescending(o=>o.SourceMonth).ThenByDescending(o=>o.Values.N("silver")).ThenBy(o=>o.Id,IdOrder).FirstOrDefault();
                if(paid==null)return Apportion(wants,available,rotation);
                string partner=paid.Values.S("destination"); long reserved=Math.Min(wants[partner],Math.Max(1,available/3));
                var rest=new Dictionary<string,long>(wants,IdOrder);rest[partner]-=reserved;
                var shares=Apportion(rest,available-reserved,rotation);
                shares.TryGetValue(partner,out long general);shares[partner]=general+reserved;
                var fact=new Fact{Topic="regional_merchant_priority",Subject=seller,Basis=paid.Id};
                fact.Text["partner"]=partner;fact.Numbers["available_grain"]=available;fact.Numbers["reserved_grain"]=reserved;
                fact.Refs.AddRange(wants.Keys.OrderBy(x=>x,IdOrder));result.Facts.Add(fact);
                return shares;
            }

            private void PrepareReception(string id, Local place, long inboundPeople, long inboundGrain)
            {
                var a = input.Accounts[id];
                var old = input.State.Rows.TryGetValue("movement/" + id, out var saved) ? saved : new Record();
                var ledger = result.State.Row("movement/" + id);
                long newResidents = Math.Max(0, a.MigrationIn - old.N("total_arrivals"));
                long settling = Math.Min(a.People, checked(newResidents + old.N("last_arrivals")));
                ledger.Numbers["total_arrivals"] = a.MigrationIn;
                ledger.Numbers["last_arrivals"] = newResidents;
                ledger.Numbers["settling_people"] = settling;

                var proof = Received(id, "local_recovery_return").Values.FirstOrDefault(o =>
                    o.Source == "region:" + id && o.Values.S("region") == id &&
                    o.Values.S("controller") == input.Jurisdictions[id].Controller &&
                    o.Values.N("valid_until") >= input.Month && o.Values.N("hosting_places") > 0 &&
                    o.Values.N("as_of") == o.SourceMonth && o.Values.Refs.Count > 0);
                long extra = 0;
                if (proof != null)
                {
                    ledger.Text["service"] = proof.Id;
                    if (old.S("service") == proof.Id) { ledger.Refs.AddRange(old.Refs); extra = old.N("service_places_used"); }
                    // Only a real movement consumes the certificate. A refused or capacity-clipped
                    // proposal does not use a funded place. Keep each actual group once in transit.
                    foreach (var movement in input.Pools.Where(p => p.Kind == "migration" && p.Destination == id &&
                                 p.Authorization == proof.Id && !ledger.Refs.Contains(p.Id)))
                    { ledger.Refs.Add(movement.Id); extra = checked(extra + movement.People); }
                    ledger.Numbers["service_places_used"] = extra;
                    extra = Math.Max(0, proof.Values.N("hosting_places") - extra);
                    place.Reception = proof;
                }
                long localBeds = a.People > 0 ? Math.Max(0, Math.Max(1,a.People/12) - settling - inboundPeople) : 0;
                long housingRoom = ReviewShelter(id, place, ledger, old, proof, ref extra, inboundPeople);
                long supportReserve = Math.Min(place.Sale, checked(Math.Min(a.MigrationPressure, Math.Max(1,a.People/12)) * place.Ration));
                place.Sale -= supportReserve;
                place.OrdinaryPlaces = Math.Min(housingRoom, Math.Min(localBeds, place.Sale / place.Ration));
                place.Vacancies = Math.Min(housingRoom, Math.Min(localBeds + extra, place.Sale / place.Ration));
                place.InboundGrain = inboundGrain;
                ledger.Numbers["food_kept_for_recovery"] = supportReserve;
                ledger.Numbers["ordinary_places"] = place.OrdinaryPlaces;
                ledger.Numbers["host_places"] = place.Vacancies;
                ledger.Numbers["previous_stalled"] = old.N("stalled_people");
                foreach (var reply in Received(id,"migration_host_response",3).Values)
                    if (reply.ReceivedMonth==input.Month-1 && reply.Values.S("origin")==id && reply.Values.N("declined")>0 &&
                        (!BuildingNetwork || !VoluntaryHousing || HousingReply(id, reply)))
                        ledger.Numbers["previous_stalled"]=checked(ledger.N("previous_stalled")+reply.Values.N("declined"));
            }

            private void RegionalReport(string id, Record v)
            {
                var a = input.Accounts[id]; var local = locals[id];
                var ledger = result.State.Rows["movement/" + id];
                DescribeBuildingRoom(id, v);
                v.Numbers["shortfall"] = a.Shortfall; v.Numbers["migration_pressure"] = a.MigrationPressure;
                v.Numbers["migration_in"] = a.MigrationIn; v.Numbers["migration_out"] = a.MigrationOut;
                v.Numbers["host_places"] = local.Vacancies; v.Numbers["stalled_people"] = ledger.N("previous_stalled");
                v.Numbers["settling_people"] = ledger.N("settling_people");
                v.Numbers["food_kept_for_recovery"] = ledger.N("food_kept_for_recovery");
                if(MarketRegisters)
                {
                    var market=result.State.Rows["market_register/"+id];
                    v.Numbers["market_valid_until"]=market.N("valid_until");
                    v.Numbers["pending_market_turnover"]=market.N("pending_temporary_turnover");
                    v.Numbers["registered_market_turnover"]=market.N("registered_temporary_turnover");
                }
                var pressure = Received(id,"group_pressure").Values.FirstOrDefault(o =>
                    o.Source == "region:" + id && o.Values.S("region") == id);
                if (pressure != null)
                {
                    foreach (var field in new[]{"distress_months","shortage_months","recovery_months","people_at_risk",
                                 "nutrition_debt_bp","livelihood_backlog","carrying_ratio_bp","carrying_complete_year"})
                        if(pressure.Values.Numbers.TryGetValue(field,out var measured))v.Numbers[field]=measured;
                    v.Refs.Add(pressure.Id);
                }
            }

            private void HostHistory(string id,string partner,Record quote)
            {
                if (!Enabled("migration_feedback_enabled")) return;
                if (!Received(id,"migration_arrived",6).TryGetValue("region:"+partner,out var landed)) return;
                if (landed.Values.S("origin") != partner || landed.Values.S("destination") != id || landed.Values.N("people") <= 0) return;
                quote.Numbers["settled_from_contact"] = landed.Values.N("people");
                quote.Text["arrival_source"] = landed.Id;
                // A settled neighbouring community can offer a small quantity at cost.
                // Shipping, the seller's actual surplus, and the buyer's own cash still apply.
                var route=reporting.Find(id,partner,true);
                if(Enabled("community_exchange_enabled") && route!=null && route.Edges.Length==1 &&
                    input.Opening.Routes[route.Edges[0]].S("route_transport_class")!="sea")
                    quote.Numbers["community_grain"]=Math.Min(2,Math.Min(locals[id].Sale,landed.Values.N("people")));
                quote.Refs.Add(landed.Id);
            }

            private void WaitForPlacement(string id, long people, string cause, string basis = "")
            {
                if (people <= 0) return;
                var row = result.State.Rows["movement/"+id];
                row.Numbers["stalled_people"] = checked(row.N("stalled_people")+people);
                var wait = new Fact { Topic="regional_migration_wait", Subject=id, Basis=basis };
                wait.Text["reason"]=cause; wait.Numbers["people"]=people; result.Facts.Add(wait);
            }

            private void PlanMovements()
            {
                if (BuildingNetwork) { PlanBuildingMovements(); return; }
                if (!Enabled("migration_enabled")) return;
                var petitions = new Dictionary<string,Dictionary<string,Bid>>(IdOrder);
                bool groupChoice = input.Options.Parameters.TryGetValue(ResidentMobilityRules.Policy, out var policy)
                    && policy.N("enabled") == 1;
                foreach (var source in input.Opening.Regions.Keys)
                {
                    var a = input.Accounts[source]; var local = locals[source];
                    long demand = Math.Min(a.MigrationPressure, Math.Min(a.People,Math.Max(1,a.People/10)));
                    if (demand == 0) continue;
                    ResidentMobilityChoice mobility = groupChoice
                        ? ResidentMobilityRules.ReadLocal(input, source, demand, local.InboundGrain, local.Ration) : null;
                    long waiting = mobility?.WaitForFood ?? Math.Min(demand, local.InboundGrain / local.Ration);
                    WaitForPlacement(source,waiting,"expecting_purchased_food");
                    demand = mobility?.Seek ?? (demand - waiting);
                    if (mobility != null)
                    {
                        mobility.Evidence.Text["choice"] = mobility.Remain > 0 ? "retain_local" : "wait_for_food";
                        result.Facts.Add(mobility.Evidence);
                    }
                    if (demand == 0) continue;
                    var replies = Received(source,"migration_host_response",3);
                    var choices = new List<Bid>();
                    foreach (var offer in Offers(source))
                    {
                        string host = offer.Values.S("region");
                        var path = roads.Find(source,host);
                        if (path == null || offer.Values.N("host_places") <= 0 ||
                            groupChoice && (offer.Status != "received" || offer.ReceivedMonth >= input.Month)) continue;
                        replies.TryGetValue("region:"+host, out var response);
                        bool recentRefusal = Enabled("migration_feedback_enabled") && response != null &&
                            response.Values.S("origin") == source && response.Values.S("destination") == host &&
                            response.Values.N("declined") > 0 && offer.SourceMonth <= response.SourceMonth + 1;
                        if (recentRefusal && offer.Values.N("host_places") <= response.Values.N("requested")) continue;
                        choices.Add(new Bid { Partner=host, Amount=offer.Values.N("host_places"), Path=path, Offer=offer,
                            PreviouslyDelivered=Enabled("migration_feedback_enabled") && offer.Values.N("settled_from_contact")>0 });
                    }
                    var choice = choices.OrderByDescending(b => b.PreviouslyDelivered).ThenBy(b => b.Path.Days)
                        .ThenByDescending(b => b.Amount).ThenBy(b => b.Partner,IdOrder).FirstOrDefault();
                    if (mobility != null)
                    {
                        mobility.Evidence.Text["choice"] = choice == null ? "wait_for_credible_host" : "seek_host";
                        mobility.Evidence.Numbers["reachable_host_offers"] = choices.Count;
                        if (choice != null)
                        {
                            mobility.Evidence.Text["host"] = choice.Partner;
                            mobility.Evidence.Numbers["proposed"] = Math.Min(choice.Amount, demand);
                            mobility.Evidence.Numbers["route_days"] = choice.Path.Days;
                            mobility.Evidence.Numbers["route_headroom_at_planning"] =
                                Roads.Available(input,choice.Path);
                            mobility.Evidence.Refs.Add(choice.Offer.Id);
                        }
                    }
                    if (choice == null) { WaitForPlacement(source,demand,"no_reported_open_host"); continue; }
                    choice.Amount = Math.Min(choice.Amount,demand);
                    WaitForPlacement(source,demand-choice.Amount,"offered_places_limited",choice.Offer.Id);
                    if (!petitions.TryGetValue(choice.Partner,out var requests))
                        petitions[choice.Partner] = requests = new Dictionary<string,Bid>(IdOrder);
                    requests[source] = choice;
                }
                foreach (var group in petitions.OrderBy(p => p.Key,IdOrder))
                {
                    string host=group.Key; var place=locals[host];
                    var wants=group.Value.ToDictionary(p=>p.Key,p=>p.Value.Amount,IdOrder);
                    var accepted=Apportion(wants,place.Vacancies,rotation);
                    var ordinary=Apportion(accepted,place.OrdinaryPlaces,rotation);
                    foreach (var entry in group.Value.OrderBy(x=>x.Key,IdOrder))
                    {
                        string source=entry.Key; var choice=entry.Value; long total=accepted[source];
                        ordinary.TryGetValue(source,out long beds);
                        var reply=new Record(); reply.Text["origin"]=source; reply.Text["destination"]=host;
                        reply.Numbers["requested"]=choice.Amount; reply.Numbers["offered"]=total;
                        reply.Numbers["declined"]=choice.Amount-total; reply.Numbers["as_of"]=input.Month;
                        reply.Refs.Add(choice.Offer.Id);
                        Signal("region:"+host,"region:"+source,"migration_host_response",reply);
                        var decision=new Fact{Topic="regional_migration_admission",Subject=host,Basis=choice.Offer.Id};
                        decision.Text["origin"]=source;decision.Numbers["requested"]=choice.Amount;decision.Numbers["offered"]=total;
                        decision.Numbers["local_food"]=place.Sale;decision.Numbers["local_regular_places"]=place.OrdinaryPlaces;
                        if(choice.Offer.Values.S("arrival_source").Length>0)decision.Refs.Add(choice.Offer.Values.S("arrival_source"));
                        result.Facts.Add(decision);
                        // The host records the decision. The rejected group learns it through the
                        // return statistic, and cannot try a different distant host at this cutoff.
                        if (beds>0) Flow("migration",source,host,choice.Path,choice.Offer.BatchId,people:beds,purpose:"hosted_migration");
                        if (total>beds) Flow("migration",source,host,choice.Path,choice.Offer.BatchId,people:total-beds,
                            purpose:"supported_migration",authorization:place.Reception.Id);
                        place.Sale-=checked(total*place.Ration);
                    }
                }
            }
        }
    }
}
