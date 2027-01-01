using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class SharedInputChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (bool shared in new[] { false, true })
        foreach (bool inspect in new[] { false, true })
        foreach (long stock in new long[] { 2, 3 })
        {
            var t = new TownOpening();
            var keeper = Keeper();
            keeper.Remember(12, "oil", 3);
            var light = Light(1);
            if (shared) light.Change(11, "signal", 1);
            else
            {
                var send = new Operation(2, "send", 1).Change(11, "signal", 1).Change(12, "oil", -1);
                keeper.Learned(send);
                t.Define(send, 1);
            }
            keeper.Learned(light);
            t.Define(light, 1);
            t.Add(keeper, "keeper", 1);
            t.Put(10, 1, "lit", 0);
            t.Put(10, 1, "open", 2);
            t.Put(10, 1, "close", 10);
            t.Put(11, 1, "signal", 0);
            t.Put(12, 1, "oil", stock);
            t.Look(0, 1, 10);
            t.Look(0, 1, 11);
            if (inspect) t.Look(0, 1, 12);
            t.Track(new ConditionWindow(1, 10, "lit", 1, 2, 10));
            var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var log = world.OpenTown(t);
            world.AdvanceToSecond(1);
            var first = log.Proposals.First().Intent;
            bool scarce = !shared && inspect && stock == 2;
            check(scarce ? first.Step == null && first.Reason == "no_joint_window"
                         : first.Step?.Id == 1 && first.Concerns.Count == (shared ? 2 : 1),
                "only observed scarcity distinguishes two claims on the same oil");
            if (scarce || !shared && stock == 2) continue;
            world.AdvanceToSecond(10);
            check(!log.ClosedConditions.Single().Lost && log.Worked(1) == (shared ? 4 : 5) &&
                log.Quantity(12, "oil") == stock - (shared ? 2 : 3) &&
                log.Receipts.Count(r => r.Operation == 1) == 2 && log.Quantity(11, "signal") >= 1,
                "a shared lighting pays once, a separate signal consumes its own oil");
        }

        // One lamp serves two groups. The second group stays for one more cycle.
        {
            var keeper = Keeper();
            keeper.Experienced("notice", "lit", 1);
            keeper.AssociateTime("notice", 10, "open", "late");
            keeper.Remember(10, "lit", 0);
            keeper.Remember(10, "open", 2);
            keeper.Remember(10, "close", 10);
            keeper.Remember(10, "late", 14);
            keeper.Remember(12, "oil", 3);
            keeper.Learned(Light(1));
            var first = new Resident(keeper).Consider(0, 1);
            check(first.Step?.Id == 1 && first.Concerns.Count == 2,
                "two overlapping watches share the opening and each coincident renewal");
        }

        foreach (long cost in new long[] { 1, 2 })
        {
            var keeper = Keeper();
            keeper.Remember(10, "lit", 0);
            keeper.Remember(10, "open", 2);
            keeper.Remember(10, "close", 10);
            keeper.Remember(11, "signal", 0);
            keeper.Remember(12, "oil", long.MaxValue);
            keeper.Learned(Light(long.MaxValue / 2));
            keeper.Learned(new Operation(2, "send", 1).Change(11, "signal", 1).Change(12, "oil", -cost));
            var first = new Resident(keeper).Consider(0, 1);
            check(cost == 1 ? first.Step?.Id == 1 : first.Step == null && first.Reason == "no_joint_window",
                "a final unit fits but an extra withdrawal cannot wrap the joint cost");
        }
    }

    static Operation Light(long cost) => new Operation(1, "light", 2).Change(10, "lit", 1)
        .Lasts(10, "lit", 4).Change(12, "oil", -cost);

    static Background Keeper()
    {
        var keeper = new Background(1, "keeper");
        keeper.Care("passage");
        keeper.Experienced("passage", "lit", 1);
        keeper.AssociateTime("passage", 10, "open", "close");
        keeper.Care("notice");
        keeper.Experienced("notice", "signal", new QuantityRange(1, null));
        keeper.ExpectTime(0, 14);
        return keeper;
    }
}
