using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using MingMo.Core;

static class MarketChecks
{
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { IncludeFields = true };
    private static string Dump<T>(T item) => JsonSerializer.Serialize(item, Json);
    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException("District market: " + why);
    }

    private static void Same<T>(T a, T b, string name, int day) =>
        Check(Dump(a) == Dump(b), name + " diverged at D" + day);

    internal static void Ledger(WorldState s, Batch batch, string topic, List<string> ids)
    {
        var entries = batch.Facts["districts"].Where(f => f.Topic == topic).ToDictionary(f => f.Subject);
        Check(entries.Count == ids.Count && entries.Keys.ToHashSet().SetEquals(ids), "missing duplicate or extra " + topic);
        var members = batch.Facts["districts"].Where(f => f.Topic == "district_member").ToDictionary(f => f.Subject);
        string District(string id)
        {
            var location = s.Accounts.TryGetValue(id, out var account) ? account.Location : id;
            return members.TryGetValue(location, out var member) ? member.S("group") : "unassigned";
        }
        var groups = members.Values.Select(m => m.S("group")).ToHashSet();
        var closes = batch.Facts["districts"].Where(f => f.Topic == "district_close").ToDictionary(f => f.Subject);
        Check(groups.SetEquals(closes.Keys), "missing or extra settlement group");
        var totals = new Dictionary<(string group, string key), long>();
        void Add(string group, string key, long amount)
        {
            var k = (group, key);
            totals[k] = checked(totals.GetValueOrDefault(k) + amount);
        }
        foreach (var id in ids)
        {
            var p = s.FlowPools[id];
            var r = entries[id];
            Check(r.S("origin") == p.Origin && r.S("destination") == p.Destination &&
                  r.S("from") == District(p.Origin) && r.S("to") == District(p.Destination) &&
                  r.S("kind") == p.Kind && r.S("batch") == p.BatchId && r.Refs.SequenceEqual(p.Route) &&
                  r.N("grain",-1) == p.Grain && r.N("people",-1) == p.People &&
                  r.N("silver",-1) == p.Silver && r.N("fiber",-1) == p.Fiber, "misbound " + topic + "/" + id);
            bool purchase = p.Kind is "trade" or "fiber_trade" or "repair_purchase";
            long cash = purchase ? 0 : p.Silver;
            long escrow = purchase ? p.Silver : 0;
            Check(r.N("transported_silver",-1) == cash && r.N("escrow_silver",-1) == escrow,
                  "wrong cash or escrow on " + topic + "/" + id);
            if (p.Kind is "payment" or "repair_payment")
            {
                var goods = s.FlowPools[p.Basis];
                Check((p.Kind == "payment" ? goods.Kind is "trade" or "fiber_trade" : goods.Kind == "repair_purchase")
                      && goods.Destination == p.Origin && goods.Origin == p.Destination && goods.Silver == cash &&
                      goods.Status == "settled", "unmatched return payment " + id);
            }
            var journey = s.Domains[World.DayFrame].Rows["freight/" + id];
            bool intake = topic == "district_intake";
            var sent = journey.N("sent_day");
            var when = intake ? journey.N("arrived_day") : sent;
            var second = checked(when * World.SecondsPerDay);
            Check(journey.Refs[0] == id && r.S("basis") == p.Basis &&
                  r.N("sent_day") == sent && when > (batch.Month-1)*30 && when <= batch.Month*30 &&
                  r.N("posted_second") == second, "event outside posting cut " + id);
            if (intake)
                Check(p.Status == "settled" && r.N("arrived_day") == when && when > sent &&
                      r.N("arrived_at") == journey.N("arrived_at") && r.N("arrived_at") <= second &&
                      r.N("arrived_at") > second - World.SecondsPerDay, "wrong arrival " + id);
            else
                Check(!r.Numbers.ContainsKey("arrived_at") && !r.Numbers.ContainsKey("arrived_day"),
                      "arrival on dispatch " + id);
            var kit = p.Kind is "repair_gift" or "repair_purchase" ? 1L : 0L;
            Check(r.N("timber",-1) == kit && r.N("iron_tools",-1) == kit, "repair cargo " + id);
            bool aid = p.Kind == "trade" && p.Authorization.StartsWith("food_relief_quote/", StringComparison.Ordinal);
            var silverType = purchase ? "buyer_escrow" :
                p.Kind == "relief" && p.Purpose == "food_relief" ? "food_relief" : "transfer";
            var grainType = p.Kind == "migration" ? "passage" : aid ? "food_relief" : "ordinary";
            Check(r.S("grain_custody") == grainType && r.S("silver_custody") == silverType, "wrong custody " + id);
            long owned = 0;
            if (p.Kind == "migration")
            {
                var packed = journey.N("passage_packed");
                owned = journey.N(intake ? "passage_private_stock" : "passage_private_packed");
                Check(r.N("packed_grain",-1) == packed && r.N("private_grain",-1) == owned &&
                      p.Grain == (intake ? journey.N("passage_stock") : packed) &&
                      packed + journey.N("passage_private_packed") ==
                      p.Grain + owned + (intake ? journey.N("passage_issued") : 0), "migration provisions " + id);
            }
            var from = District(p.Origin);
            var to = District(p.Destination);
            if (from == to || !groups.Contains(from) || !groups.Contains(to)) continue;
            foreach (var (unit, amount) in new[] { ("people", p.People), ("grain", p.Grain),
                         ("fiber", p.Fiber), ("timber", kit), ("iron_tools", kit), ("private_grain", owned) })
            {
                Add(from, "out_" + unit, amount);
                Add(to, "in_" + unit, amount);
            }
            Add(from, "out_silver", cash);
            Add(to, "in_silver", cash);
            Add(from, "out_escrow_silver", escrow);
            Add(to, "in_escrow_silver", escrow);
        }
        foreach (var group in groups)
            foreach (var prefix in new[] { "in_", "out_" })
            foreach (var unit in new[] { "silver", "escrow_silver", "people", "grain", "fiber", "timber", "iron_tools", "private_grain" })
            {
                var key = prefix + unit;
                Check(closes[group].N(topic + "_" + key) == totals.GetValueOrDefault((group, key)),
                      $"cross-group ledger M{batch.Month} {group} {topic} {key}");
            }
        Console.WriteLine($"M{batch.Month} {topic} cross-group cash={totals.Where(t => t.Key.key == "out_silver").Sum(t => t.Value)} escrow={totals.Where(t => t.Key.key == "out_escrow_silver").Sum(t => t.Value)}");
    }

    private static void Decisions(Batch a, Batch b)
    {
        Dictionary<string, Fact> Read(Batch batch)
        {
            var facts = batch.Facts["districts"];
            var version = facts.First(f => f.Topic == "district_member").Basis;
            var decisions = facts.Where(f => f.Topic == "district_decision").ToDictionary(f => f.Subject);
            Check(batch.Regions.Count > 0 && batch.Regions.Keys.All(decisions.ContainsKey),
                  "missing pre-plan decision coverage M" + batch.Month);
            Check(decisions.Values.All(f => f.Basis == version && f.S("account_sha256").Length == 64 &&
                  f.S("market_sha256").Length == 64 && !string.IsNullOrEmpty(f.S("group"))) &&
                  decisions.Values.Select(f => f.S("market_sha256")).Distinct().Count() == 1,
                  "unbound market evidence M" + batch.Month);
            return decisions;
        }
        var left = Read(a);
        var right = Read(b);
        Check(left.Keys.ToHashSet().SetEquals(right.Keys), "decision roster M" + a.Month);
        foreach (var p in left)
        {
            var r = right[p.Key];
            Check(p.Value.S("account_sha256") == r.S("account_sha256") &&
                  p.Value.S("market_sha256") == r.S("market_sha256") &&
                  p.Value.Numbers.SequenceEqual(r.Numbers), "decision input M" + a.Month + "/" + p.Key);
        }
        Console.WriteLine($"M{a.Month} decision accounts={left.Count} changed group={left.Count(p => right[p.Key].S("group") != p.Value.S("group"))} market={left.Values.First().S("market_sha256")}");
    }

    // Stress actual pairs selected at opening. Hold their combined stores
    // constant and block every route. An aggregate inventory test would
    // hide the short holder's deficit in every one of these cases.
    private static void SeparateDemand()
    {
        var options = Game.PrepareNewOptions(new WorldOptions { StartYear = 1627 }, Game.WorldBaseline);
        var world = Game.Open(options);
        var opening = Geography.Create(options);
        var rows = world.ReadDistricts().Rows;
        int cases = 0;
        foreach (var group in rows.Where(p => p.Key.StartsWith("settlement/", StringComparison.Ordinal)
            && p.Value.Refs.Count >= 2))
        {
            var ids = group.Value.Refs.Select(key => key["region/".Length..]).ToArray();
            foreach (string buyer in ids)
            {
                string neighbour = ids.First(id => id != buyer);
                long target = checked(2 * opening.Regions[buyer].NeedPerMonth);
                long other = checked(2 * opening.Regions[neighbour].NeedPerMonth);
                if (target <= 0 || other <= 0) continue;
                foreach (long stock in new[] { 0L, target / 2, target - 1, target }.Distinct())
                foreach (int lag in new[] { 0, 1, 3 })
                {
                    var copy = world.State;
                    var input = new MonthInput {
                        Month = 1, Day = 30, Year = opening.StartYear, MonthOfYear = 1,
                        Opening = opening, Accounts = copy.Accounts, Jurisdictions = copy.Jurisdictions,
                        State = Economy.Initial(opening)
                    };
                    foreach (string route in opening.Routes.Keys)
                    {
                        input.Options.BlockedRoutes.Add(route);
                        input.RouteRoom[route] = 0;
                    }
                    input.Accounts[buyer].Grain = stock;
                    input.Accounts[neighbour].Grain = checked(target + other - stock);
                    long shipment = Math.Max(1, target / 3);
                    if (lag > 0)
                        input.Pools.Add(new FlowPool {
                            Id = "test/prior-grain", Origin = neighbour, Destination = buyer, Kind = "trade",
                            Grain = shipment, DueMonth = input.Month + lag
                        });
                    var plan = Economy.Plan(input);
                    long Report(string id) => plan.Signals.Single(r =>
                        r.Sender == "region:" + id && r.Recipient == r.Sender && r.Topic == "regional_return")
                        .Values.N("food_need", -1);
                    long required = Math.Max(0, target - stock - (lag == 1 ? shipment : 0));
                    Check(Report(buyer) == required && Report(neighbour) == 0, "pooled demand " + buyer);
                    Check(!plan.Flows.Any(f => f.Route.Count != 0), "new shipment on blocked routes");
                    cases++;
                }
            }
        }
        Check(cases > 0, "no grouped pair tested");
        Console.WriteLine($"PASS {cases} independent demand reports under closure, no/near/late inbound");
    }

    public static void Run()
    {
        SeparateDemand();
        var single = new WorldOptions { StartYear = 1627 };
        single.Parameters["v5/districts"] = new Record { Numbers = { ["enabled"] = 0 } };
        var a = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        var b = Game.OpenWorld(single);
        var grouped = a.ReadDistricts().Rows;
        var separate = b.ReadDistricts().Rows;
        Check(grouped["districts"].N("groups") < separate["districts"].N("groups"), "no controlled difference");
        var received = new HashSet<string>(StringComparer.Ordinal);
        var visible = new HashSet<string>(StringComparer.Ordinal);
        var offered = new HashSet<string>(StringComparer.Ordinal);
        var dispatched = new HashSet<string>(StringComparer.Ordinal);
        var settled = new HashSet<string>(StringComparer.Ordinal);
        long holders = 0;
        for (int day = 0; day <= 60; day++)
        {
            a.AdvanceTo(day);
            b.AdvanceTo(day);
            var x = a.State;
            var y = b.State;
            Check(x.Accounts.Keys.SequenceEqual(y.Accounts.Keys), "account roster D" + day);
            foreach (var pair in x.Accounts)
                Same(pair.Value, y.Accounts[pair.Key], pair.Key, day);
            holders += x.Accounts.Count;
            Same(x.FlowPools, y.FlowPools, "actual tickets", day);
            Same(x.Known, y.Known, "received knowledge", day);
            Same(x.SignalPools, y.SignalPools, "message custody", day);
            Same(a.Conservation(), b.Conservation(), "conservation", day);
            var frame = x.Domains[World.DayFrame].Rows;
            var peer = y.Domains[World.DayFrame].Rows;
            bool Relevant(string key) => key.StartsWith("granary/", StringComparison.Ordinal) ||
                key.StartsWith("grain_signed/", StringComparison.Ordinal) || key.StartsWith("freight/", StringComparison.Ordinal);
            Same(frame.Where(p => Relevant(p.Key)).ToArray(), peer.Where(p => Relevant(p.Key)).ToArray(), "orders and freight", day);
            foreach (var o in x.SignalPools.Values.Where(o => o.Topic == "regional_offer"))
            {
                offered.Add(o.Id);
                if (o.Status != "received") continue;
                Check(o.Values.N("post_received_day") <= day &&
                      o.Values.N("post_readable_day") == o.Values.N("post_received_day") + 1, "invalid receipt " + o.Id);
                received.Add(o.Id);
            }
            foreach (string id in x.Jurisdictions.Keys)
            {
                string address = "region:" + id;
                var inbox = a.View(address).Where(o => o.Topic == "regional_offer").ToArray();
                Same(inbox, b.View(address).Where(o => o.Topic == "regional_offer").ToArray(), "visible " + address, day);
                foreach (var o in inbox)
                {
                    Check(o.Recipient == address && o.Status == "received" && received.Contains(o.Id) &&
                          o.Values.N("post_expires_day", long.MaxValue) >= day, "future, stale or foreign quote " + o.Id);
                    visible.Add(o.Id);
                }
                var expected = x.Known.Values.Where(o => o.Recipient == address && o.Topic == "regional_offer" &&
                    o.Values.N("post_expires_day", long.MaxValue) >= day).Select(o => o.Id).ToHashSet();
                Check(expected.SetEquals(inbox.Select(o => o.Id)), "wrong recipient view " + address);
            }
            foreach (var entry in frame.Where(p => p.Key.StartsWith("granary/order/", StringComparison.Ordinal)))
            {
                var order = entry.Value;
                if (!x.SignalPools.TryGetValue(order.S("quote"), out var quote) || quote.Topic != "regional_offer") continue;
                Check(quote.Recipient == "region:" + order.S("buyer") && quote.Source == "region:" + order.S("seller") &&
                      quote.Status == "received" && order.N("heard_day") == quote.Values.N("post_received_day") &&
                      (order.N("ordered_day") == 0 || order.N("ordered_day") >= quote.Values.N("post_readable_day")),
                      "order before readable quote " + entry.Key);
            }
            if (day == 0 || day % 30 != 0) continue;
            var one = x.Batches[day / 30];
            var two = y.Batches[day / 30];
            Decisions(one,two);
            Same(one.OpeningBalances, two.OpeningBalances, "opening balances", day);
            Same(one.Facts["economy"], two.Facts["economy"], "market decisions", day);
            Same(one.PostedFlows, two.PostedFlows, "dispatch IDs", day);
            Same(one.SettledFlows, two.SettledFlows, "receipt IDs", day);
            Same(one.ReachedStatistics, two.ReachedStatistics, "delivered messages", day);
            foreach (var s in new[]{x,y})
            {
                var batch = s.Batches[day / 30];
                Ledger(s,batch,"district_dispatch",batch.PostedFlows);
                Ledger(s,batch,"district_intake",batch.SettledFlows);
            }
            foreach (var id in one.PostedFlows) Check(dispatched.Add(id), "double dispatch " + id);
            foreach (var id in one.SettledFlows) Check(settled.Add(id), "double receipt " + id);
            foreach (var kind in x.FlowPools.Values.GroupBy(p => p.Kind))
                Console.WriteLine($"D{day} kind={kind.Key} posted={kind.Count(p=>dispatched.Contains(p.Id))} settled={kind.Count(p=>settled.Contains(p.Id))} grain={kind.Where(p=>settled.Contains(p.Id)).Sum(p=>p.Grain)} silver={kind.Where(p=>settled.Contains(p.Id)).Sum(p=>p.Silver)}");
            Console.WriteLine($"D{day} offers={offered.Count} received={received.Count} visible={visible.Count} posted={dispatched.Count} settled={settled.Count}");
        }
        Check(received.Count > 0 && visible.Count > 0 && dispatched.Count > 0 && settled.Count > 0,
              "unexercised market or transport evidence");
        Console.WriteLine($"PASS district market D0..60: {holders} holder-days including opening, two branches");
    }
}
