using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class MutualAidChecks
{
    static (World, TownAudit) Open(bool player, bool willing = true, bool masked = false, bool knows = true)
    {
        var t = new TownOpening();
        var guest = new Background(1, "guest");
        guest.ExpectTime(0, 100);
        guest.Experienced("relief", "thirst", 0);
        guest.Care("relief");
        guest.Experienced("fill", "portion", 3);
        guest.Language.Recognize("bowl", 10);
        guest.Language.Remember(2, "fill", true);
        var take = new Operation(20, "sip", 2).Change(10, "portion", -3);
        t.Define(take, 1, drinker: 1, intake: 3, light: true);
        if (knows) guest.Learned(take.Change(1, "thirst", -1));
        t.Add(guest, "guest", 1, body: new Body(5, 12, 6, 2, 100, 2, 1, 1));
        t.SenseReserve(1, 6, "thirst");
        t.Put(10, 1, "portion", 0);
        t.Put(11, 1, "spring", 3);
        t.Look(0, 1, 10);
        var host = new Background(2, "host");
        host.ExpectTime(0, 100);
        host.Language.Learn("fill", willing, true, 4);
        host.Language.Recognize("bowl", 10);
        host.Experienced("fill", "portion", 3);
        var draw = new Operation(21, "draw", 4).Change(11, "spring", -3).Change(10, "portion", 3);
        t.Define(draw, 1);
        host.Learned(draw);
        t.Add(host, "host", 1, player, masked: masked ? new[] { 1 } : Array.Empty<int>());
        t.Look(0, 2, 10);
        t.Look(0, 2, 11);
        var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (w, w.OpenTown(t));
    }

    public static void Run(Action<bool, string> check)
    {
        // A person sees the result in either case. Only the change they
        // actually caused can support their future reliance on this method.
        foreach (bool personal in new[] { true, false })
        {
            var worker = new Background(5, "reader");
            worker.Care("read");
            worker.Experienced("read", "light", 1);
            worker.ExpectTime(0, 4 * World.SecondsPerDay);
            worker.Learned(new Operation(40, "open shutter", 3).Change(30, "light", 1));
            var mind = new Resident(worker);
            for (int day = 0; day < 3; day++)
            {
                mind.Notice(30, "light", 0);
                var intent = mind.Consider(day * World.SecondsPerDay, 2);
                if (day == 2) check(intent.Automatic == personal, "another source of light cannot prove one's method");
                mind.Notice(30, "light", 1, own: personal ? intent : null);
                mind.Feedback(intent, day + 1, day, 2, true);
            }
        }
        foreach (var variant in new[] { "accept", "refuse", "unknown" })
        {
            var (w, a) = Open(false, variant != "refuse", knows: variant != "unknown");
            w.AdvanceToSecond(10);
            if (variant == "unknown")
            {
                check(!a.Spoken.Any() && !a.Receipts.Any(), "no inferred request without a known use");
                continue;
            }
            check(a.Spoken.Count == 2 && a.Spoken[0].Action == "fill" && a.Spoken[0].Target == 10 &&
                a.Spoken[0].Speaker == 1 && !a.Witness(2).Any(s => s.Contains("thirst")),
                "ask for a prerequisite without disclosing a private sensation");
            if (variant == "refuse")
            {
                check(a.Spoken.Last().Kind == Saying.Refuse && !a.Receipts.Any() && a.Quantity(11, "spring") == 3,
                    "unwilling host can decline without changing stock");
                continue;
            }
            check(a.Kept.Single() == a.Spoken.Last().Id && a.Quantity(10, "portion") == 3 &&
                !a.Condition(1).CanWork, "a helper can keep their word without relieving thirst");
            w.AdvanceToSecond(12);
            check(a.Condition(1).CanWork && a.Quantity(10, "portion") == 0 && a.Quantity(11, "spring") == 0 &&
                a.Receipts.Select(c => c.Actor).SequenceEqual(new long[] { 2, 1 }),
                "guest independently uses the prepared portion after witnessing the change");
        }
        {
            var (w, a) = Open(true, masked: true);
            w.AdvanceToSecond(3);
            var fragment = w.ReadTownHearing().Single();
            check(!fragment.Complete && fragment.Action == null && !w.AnswerTownRequest(9, 2, fragment.Id, true),
                "a missing middle cannot be inferred from the host audit");
        }
        {
            var (w, a) = Open(true);
            w.AdvanceToSecond(2);
            var part = w.ReadTownHearing().Single();
            check(!part.Complete && !w.AnswerTownRequest(7, 2, part.Id, true), "wait for the question");
            w.AdvanceToSecond(3);
            var heard = w.ReadTownHearing().Single();
            var branch = w.Save();
            check(heard.Complete && !part.Complete && heard.Target == 10 && w.AnswerTownRequest(7, 2, heard.Id, true) &&
                !w.Ask(7, 2, 1, 10, "bowl", "fill") && !w.TryTownWork(8, 2, 21),
                "an answer uses personal hearing and occupies the speaker");
            var fork = Game.Restore(branch);
            check(fork.AnswerTownRequest(7, 2, heard.Id, false), "the player can instead refuse");
            fork = World.RestoreTown(fork.Save(), out var other);
            fork.AdvanceToSecond(15);
            check(other.Spoken.Last().Kind == Saying.Refuse && !other.Kept.Any() && !other.Receipts.Any(),
                "no one acts for the refusing player");
            w.AdvanceToSecond(4);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(6);
            long method = w.ReadTownMethods().Single().Id;
            check(!a.Kept.Any() && !a.Receipts.Any() && !w.TryTownWork(8, 1, 20) &&
                !w.TryTownWork(8, 2, 20) && w.TryTownWork(8, 2, method), "only one's own known method");
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(8);
            check(w.Withdraw(8, 2) && w.Withdraw(8, 2) && a.Worked(2) == 2 && a.Quantity(11, "spring") == 3,
                "stopping a player mid-action retains its real cost");
            w = World.RestoreTown(w.Save(), out a);
            check(w.TryTownWork(8, 2, method) && w.TryTownWork(9, 2, method) && !w.Withdraw(8, 1),
                "retry does not restart a withdrawn action");
            w.AdvanceToSecond(9);
            w = World.RestoreTown(w.Save(), out a);
            w.AdvanceToSecond(12);
            check(a.Kept.Single() == a.Spoken.Last().Id && a.Condition(1).CanWork && a.Worked(2) == 4 &&
                a.Worked(1) == 2 && a.Receipts.Count == 3 && a.Quantity(11, "spring") == 0 &&
                !w.ReadTownPage().Any(x => x.Contains("thirst")),
                "the player finishes the remaining work and the guest can act without revealing their body");
        }
    }
}
