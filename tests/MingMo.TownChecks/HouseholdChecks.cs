using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class HouseholdChecks
{
    const long Day = World.SecondsPerDay;
    public static void Run(Action<bool, string> check)
    {
        SharedSupply(check);
        foreach (string mode in new[] { "kept", "confirm", "decline", "silent", "fragment" })
        {
            var town = new TownOpening();
            var guest = new Background(1, "guest");
            var hand = new Background(2, "hand");
            guest.Language.Recognize("roof", 13);
            hand.Language.Recognize("roof", 13);
            hand.Language.Learn("cover", true, true, 6);
            hand.Experienced("cover", "open", 0);
            hand.ExpectTime(10, 22);
            hand.ExpectTime(Day + 8, Day + 17);
            hand.ExpectClose(2, "thirst", 12);
            hand.ExpectClose(11, "fever", 16);
            hand.ExpectClose(12, "earnings", Day + 13);
            hand.Care("relief");
            hand.Experienced("relief", "thirst", 0);
            hand.Care("tend");
            hand.Experienced("tend", "fever", 0);
            hand.Care("earn");
            hand.Experienced("earn", "earnings", 1);
            var drink = new Operation(31, "drink", 2).Change(10, "water", -2);
            town.Define(drink, 1, drinker: 2, intake: 2, light: true);
            hand.Learned(drink.Change(2, "thirst", -1));
            var tend = new Operation(32, "cool", 4).Change(10, "water", -1).Change(11, "fever", -1);
            var earn = new Operation(33, "weave", 5).Change(12, "earnings", 1);
            var cover = new Operation(34, "patch", 6).Change(13, "open", -1);
            foreach (var op in new[] { earn, cover, tend }) { hand.Learned(op); town.Define(op, 1); }
            town.Add(guest, "guest", 1, player: true);
            town.Add(hand, "hand", 1, body: new Body(5, 12, 3, 2, 1000000, 2, 1, 1));
            town.SenseReserve(2, 6, "thirst");
            town.Put(10, 1, "water", 3);
            town.Put(11, 1, "fever", 1);
            town.Put(12, 1, "earnings", 0);
            town.Put(13, 1, "open", 1);
            foreach (long id in new long[] { 10, 11, 12, 13 }) town.Look(0, 2, id);
            if (mode != "kept") town.Occupy(2, 18, 24, false);
            var w = Game.OpenWorld(new WorldOptions());
            var a = w.OpenTown(town);
            check(w.Ask(1, 1, 2, 13, "roof", "cover", 22), "ask for help before work");
            w.AdvanceToSecond(17);
            var promise = a.Spoken.Single(s => s.Kind == Saying.Accept && s.Complete);
            check(promise.Due == 22 && a.Worked(2) == 7 && a.Condition(2).Reserve == 6 &&
                a.Quantity(10, "water") == 0 && a.Quantity(11, "fever") == 0 &&
                a.Quantity(12, "earnings") == 0 && !a.Kept.Any(),
                "actual intake, care and a promise share one opening without spending tomorrow's wages");
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(Day + 3);
            if (mode == "kept")
                check(a.Kept.Single() == promise.Id && a.Quantity(13, "open") == 0 &&
                    a.Worked(2) == 12 && !w.ReadTownHearing().Any(h => h.Kind == Saying.Clarify),
                    "an on-time repair leaves no debt to reopen");
            else
            {
                var question = w.ReadTownHearing().Single(h => h.Kind == Saying.Clarify && h.Complete);
                check(a.Receipts.Single(r => r.Operation == 34).Outcome == Result.Interrupted &&
                    a.Worked(2) == 8 && !a.Kept.Any() && a.Quantity(13, "open") == 1,
                    "unexpected absence consumes effort and the agreed date passes");
                if (mode != "silent")
                    check(w.AnswerTownRequest(2, 1, question.Id, mode != "decline"),
                        "the requester decides whether the need remains");
                w.AdvanceToSecond(Day + 5);
                if (mode == "fragment") check(w.Withdraw(2, 1), "stop after two audible parts");
                w = World.RestoreTown(w.Save(), out a);
            }
            w.AdvanceToSecond(Day + 18);
            bool late = mode == "confirm";
            check(a.Quantity(12, "earnings") == 1 && a.Worked(2) == (late || mode == "kept" ? 17 : 13) &&
                a.Quantity(13, "open") == (late || mode == "kept" ? 0 : 1) &&
                a.Kept.Count == (mode == "kept" ? 1 : 0) && a.Repairs.Count == (late ? 1 : 0),
                "work for a living and only resume a missed favour on clear confirmation: " + mode);
            if (late)
            {
                var repair = a.Receipts.Single(r => r.Attempt == a.Repairs.Single().Attempt);
                check(a.Repairs.Single().Promise == promise.Id && repair.From == Day + 13 &&
                    repair.Until == Day + 17, "recover four seconds of work without rewriting yesterday");
            }
        }
    }

    static void SharedSupply(Action<bool, string> check)
    {
        foreach (string mode in new[] { "help", "refuse", "unheard", "risk", "unproven", "arrive", "leave", "tied" })
        {
            var t = new TownOpening();
            var keeper = new Background(1, "keeper");
            var neighbour = new Background(2, "neighbour");
            keeper.Care("light");
            keeper.Experienced("light", "lit", 1);
            keeper.ExpectTime(0, 20);
            keeper.ExpectClose(31, "lit", 13);
            keeper.ExpectClose(32, "lit", 16);
            keeper.ExpectClose(33, "lit", 20);
            t.Put(40, 1, "oil", 2);
            foreach (long id in new long[] { 33, 32, 31 })
            {
                t.Put(id, 1, "lit", 0);
                var light = new Operation(id, "light", id == 31 ? 4 : 3)
                    .Change(40, "oil", -1).Change(id, "lit", 1);
                t.Define(light, 1);
                keeper.Learned(light);
                t.Look(0, 1, id);
            }
            if (mode == "risk" || mode == "unproven")
            {
                keeper.Reason(new Ground(1, 1, 31, 33, 51, true));
                keeper.Reason(new Ground(2, 1, 32, 33, 52, true));
                t.Deliver(0, 1, new ChoiceEvidence(51, 1, 31, 33, 0, 10, true).When(41, "alarm", 1));
                t.Deliver(0, 1, new ChoiceEvidence(52, 1, 32, 33, 0, 10, true).When(31, "lit", 1));
                t.Put(41, 1, "alarm", 1);
                if (mode == "risk") t.Look(0, 1, 41);
            }
            else
            {
                keeper.Language.Recognize("gate", 33);
                keeper.Language.Remember(2, "light", true);
            }
            if (mode == "leave" || mode == "tied")
            {
                keeper.Language.Remember(3, "light", true);
                t.Add(new Background(3, "other"), "other", 1);
                if (mode == "leave") t.Travel(3, 1, 25, 1);
            }
            neighbour.Language.Recognize("gate", 33);
            neighbour.Language.Learn("light", mode != "refuse", true, 5);
            neighbour.Experienced("light", "lit", 1);
            neighbour.ExpectTime(0, 20);
            var spare = new Operation(50, "hang lantern", 5).Change(42, "lantern", -1).Change(33, "lit", 1);
            neighbour.Learned(spare);
            t.Put(42, 1, "lantern", 1);
            t.Define(spare, 1);
            t.Add(keeper, "keeper", 1, masked: mode == "unheard" ? new[] { 1 } : Array.Empty<int>());
            t.Add(neighbour, "neighbour", 1);
            t.Look(0, 1, 40);
            if (mode == "arrive") t.Travel(2, 0, 1, 1);
            t.Look(mode == "arrive" ? 1 : 0, 2, 33);
            t.Look(mode == "arrive" ? 1 : 0, 2, 42);
            var w = Game.OpenWorld(new WorldOptions());
            var a = w.OpenTown(t);
            w.AdvanceToSecond(9);
            var choice = a.Proposals.First(p => p.Actor == 1).Intent;
            if (mode == "risk")
                check(choice.Reason == "accepted_risk" && choice.AtRisk.Single() == 33 &&
                    a.Quantity(40, "oil") == 0 && a.Quantity(33, "lit") == 0,
                    "two witnessed exceptions permit the same explicit loss without duplicating oil");
            else
                check(choice.Reason == "no_joint_window" && a.Quantity(40, "oil") == 2 &&
                    a.Worked(1) == (mode == "help" ? 1 : 0) && !a.Kept.Any(),
                    "only a heard assent changes the plan, never the physical result: " + mode);
            if (mode == "tied") check(!a.Spoken.Any(), "no selection by helper identity");
            if (mode == "help" || mode == "arrive" || mode == "leave")
            {
                w = World.RestoreTown(w.Save(), out a);
                w.AdvanceToSecond(16);
                check(a.Kept.Count == 1 && a.Worked(1) == 7 && a.Worked(2) == 5 &&
                    a.Quantity(40, "oil") == 0 && a.Quantity(42, "lantern") == 0 &&
                    new long[] { 31, 32, 33 }.All(id => a.Quantity(id, "lit") == 1),
                    "the neighbour's own choice and supply free both remaining lights");
            }
        }
    }
}
