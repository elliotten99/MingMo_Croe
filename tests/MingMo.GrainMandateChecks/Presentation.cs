using MingMo.Core;

internal static class Presentation
{
    private const long Day = World.SecondsPerDay;
    private const string Prefix = "granary/order/";

    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    internal static void CheckReturn()
    {
        var world = Game.OpenWorld(new WorldOptions { StartYear = 1627, Seed = 0 });
        var map = world.ReadWorldMap().Rows;
        var silver = world.Conservation().N("silver");
        // The first courier to find an empty desk, on any ordinary service.
        for (int d = 1; d <= 180; d++)
        {
            world.AdvanceTo(d);
            var rows = world.ReadWorldDay().Rows;
            foreach (var item in rows.Where(p => p.Key.StartsWith(Prefix, StringComparison.Ordinal)))
            {
                var o = item.Value;
                if (o.N("order_sent_day") <= 0 || o.S("purchase_intent") == "" ||
                    o.N("leg_arrived_at") != d * Day || o.N("leg_start_day") != o.N("order_sent_day") ||
                    o.N("return_fee_paid") != 0 || o.S("purpose") == "market_introduction") continue;
                var local = rows["local/" + o.S("seller")];
                if (local.N("house_present_light", Math.Max(0,local.N("house_light_fit")-local.N("journey_workers"))) > 0)
                    continue;
                var key = o.S("sealed_homeward");
                long held = o.N("escrow");
                string edge = o.S("out");
                Check(o.S("stage") == "sealed_return" && o.N("unpresented_day") == d && held > 0 &&
                    o.N("broker_day") == 0 && o.N("mandate_review_day") == 0 &&
                    o.N("refunded_day") == 0 && o.N("held_silver") == held,
                    "an unattended desk signed for the order " + edge + " D" + d);
                var ticket = world.ReadWorldMap().Rows[key];
                Check(ticket.S("ticket") == item.Key && ticket.N("places") == 1 &&
                    ticket.S("charter") == o.S("back") && ticket.Refs.SequenceEqual(new[]{edge}) &&
                    ticket.N("left_at") == d * Day, "wrong return charter");
                int home = checked(d + (int)map["edge/" + edge].N("service_days"));
                world.AdvanceToSecond(home * Day - 1);
                var prior = world.ReadWorldDay().Rows[item.Key];
                Check(prior.N("escrow") == held && prior.N("refund") == 0 && prior.N("refunded_day") == 0,
                    "the buyer saw the missed delivery before the courier returned");
                var replay = Game.Restore(world.Save());
                foreach (var w in new[] {world, replay})
                {
                    w.AdvanceTo(home);
                    var frame = w.ReadWorldDay().Rows;
                    var returned = frame[item.Key];
                    Check(returned.N("refund") == held && returned.N("refunded_day") == home &&
                        returned.N("sealed_home_at") == home * Day && returned.N("held_silver") == 0 &&
                        returned.N("broker_day") == 0 && returned.N("declined_day") == 0 &&
                        returned.N("dispatched_day") == 0 && !w.ReadWorldMap().Rows.ContainsKey(key) &&
                        frame["grain_memory/" + edge].S("outcome") == "unpresented" &&
                        w.Conservation().N("silver") == silver, "handback without its letter or silver");
                    w.AdvanceTo(home+1);
                    Check(w.Conservation().N("silver") == silver, "double refund after handback");
                }
                Check(world.StateHash() == replay.StateHash(), "interrupted return diverged");
                // Block only after this same letter has reached the seller.
                // The issuer must bear both the delay and the prior commitment.
                var options = new WorldOptions { StartYear = 1627, Seed = 0 };
                var road = map["edge/"+edge];
                options.Parameters["v5/closure/on_return"] = new Record {
                    Text = { ["corridor"] = road.S("corridor") },
                    Numbers = { ["from"] = d * Day + 1, ["until"] = (d + 2) * Day + 1 }
                };
                var delayed = Game.OpenWorld(options);
                delayed.AdvanceTo(home);
                var slow = delayed.ReadWorldDay().Rows[item.Key];
                Check(slow.S("sealed_homeward") == key && slow.N("escrow") == held && slow.N("refund") == 0 &&
                    delayed.ReadWorldMap().Rows.ContainsKey(key), "nominal date released a stopped journey");
                delayed.AdvanceTo(home+2);
                slow = delayed.ReadWorldDay().Rows[item.Key];
                Check(slow.N("sealed_home_at") == (home+2) * Day && slow.N("refund") == held &&
                    delayed.Conservation().N("silver") == silver, "stopped return lost its credit");
                Console.WriteLine($"PASS ordinary order {edge} undelivered D{d}, home D{home}, released {held}");
                return;
            }
        }
        throw new InvalidOperationException("No ordinary desk interruption observed");
    }
}
