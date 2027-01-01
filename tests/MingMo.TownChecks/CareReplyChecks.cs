using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

internal static class CareReplyChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (string mode in new[] { "offer", "last oil", "agree", "decline", "before", "during", "finished",
            "paired", "paired last", "one more" })
        {
            bool pause = mode == "before" || mode == "during";
            bool counter = mode == "agree" || mode == "decline";
            bool paired = mode == "paired" || mode == "paired last";
            bool scarce = mode == "last oil" || mode == "paired last" || mode == "one more";
            long end = mode == "finished" ? 22 : mode == "one more" ? 62 : 42;
            long stock = paired ? (scarce ? 4 : 5) : mode == "last oil" || mode == "finished" ? 2 : 3;
            long due = counter || mode == "finished" ? 21 : paired ? 35 : 33;
            var t = new TownOpening();
            var guest = new Background(1, "guest");
            guest.Language.Recognize("canvas", 11);
            var keeper = new Background(2, "keeper");
            keeper.ExpectTime(0, 64);
            keeper.Care("watch");
            keeper.Experienced("watch", "lit", 1);
            keeper.AssociateTime("watch", 10, "begin", "end");
            keeper.Experienced("treat", "dry", 1);
            keeper.Language.Learn("treat", true, true, 11);
            keeper.Language.Learn("paint", false, true, 1);
            keeper.Language.Recognize("canvas", 11);
            var light = new Operation(31, "light", 2).Change(10, "lit", 1).Lasts(10, "lit", 20)
                .Change(12, "oil", -1);
            var treat = new Operation(32, "treat", 11).Change(11, "dry", 1).Change(12, "oil", -1);
            foreach (var op in new[] { light, treat }) { keeper.Learned(op); t.Define(op, 1); }
            t.Put(10, 1, "lit", 0);
            t.Put(10, 1, "begin", 2);
            t.Put(10, 1, "end", end);
            t.Put(11, 1, "dry", 0);
            t.Put(12, 1, "oil", stock);
            if (paired)
            {
                keeper.Care("warmth");
                keeper.Experienced("warmth", "warm", 1);
                keeper.AssociateTime("warmth", 13, "begin", "end");
                var heat = new Operation(33, "heat", 2).Change(13, "warm", 1).Lasts(13, "warm", 20)
                    .Change(12, "oil", -1);
                keeper.Learned(heat);
                t.Define(heat, 1);
                t.Put(13, 1, "warm", 0);
                t.Put(13, 1, "begin", 4);
                t.Put(13, 1, "end", 44);
                t.Look(0, 2, 13);
                t.Track(new ConditionWindow(2, 13, "warm", 1, 4, 44));
            }
            if (mode == "one more")
            {
                t.Change(5, 12, "oil", 1);
                t.Look(5, 2, 12);
            }
            t.Add(keeper, "watch", 1);
            t.Add(guest, "boat", 1, player: true);
            foreach (long id in new long[] { 10, 11, 12 }) t.Look(0, 2, id);
            t.Track(new ConditionWindow(1, 10, "lit", 1, 2, end));
            var w = Game.OpenWorld(new WorldOptions());
            var log = w.OpenTown(t);
            w.AdvanceToSecond(pause ? mode == "before" ? 15 : 18 : paired ? 4 : 2);
            check(log.Quantity(10, "lit") == 1, "the lamp is still alight when the caller speaks");
            if (pause)
            {
                check(w.Ask(1, 1, 2, 11, "canvas", "paint"), "even a refusal takes three seconds");
                w.AdvanceToSecond(21);
                check(log.Spoken.Count == 1 && log.Worked(2) == 3, "a reply cannot displace the renewal");
                w = World.RestoreTown(w.Save(), out log);
            }
            else
            {
                check(w.Ask(1, 1, 2, 11, "canvas", "treat", due),
                    "the favour uses the same oil as the watch");
                w.AdvanceToSecond(paired ? 12 : 10);
                var reply = log.Spoken.Last();
                if (counter)
                {
                    check(reply.Kind == Saying.Counter && reply.Due == 33,
                        "a continuous eleven-second favour needs the opening after the lamp");
                    check(w.AnswerTownRequest(2, 1, reply.Id, mode == "agree"), "the caller decides on the later time");
                    w.AdvanceToSecond(12);
                    w = World.RestoreTown(w.Save(), out log);
                }
                else check(scarce ? reply.Kind == Saying.Refuse :
                    reply.Kind == Saying.Accept && reply.Due == due,
                    "protect only the oil needed during the known watch: " + mode);
            }
            if (mode == "one more")
            {
                w.AdvanceToSecond(23);
                check(log.Quantity(10, "lit") == 1 && log.Quantity(12, "oil") == 0 && !log.Kept.Any(),
                    "even if the whole watch is unaffordable, the next known renewal is still possible");
                continue;
            }
            w.AdvanceToSecond(44);
            bool served = !scarce && !pause && mode != "decline";
            var lights = log.Receipts.Where(r => r.Operation == 31 || r.Operation == 33).ToArray();
            check(log.ClosedConditions.Count == (paired ? 2 : 1) && log.ClosedConditions.All(c => !c.Lost) &&
                lights.Length == (paired ? 4 : end == 22 ? 1 : 2) &&
                lights.All(r => r.Outcome == Result.Done) && lights.Last().Until == (paired ? 24 : end - 20),
                "the lamp stays lit through the last required instant: " + mode);
            if (pause)
                check(log.Spoken.Last().Kind == Saying.Refuse && log.Spoken.Last().At == 22,
                    "the original request is reconsidered once the renewal finishes");
            check(log.Kept.Count == (served ? 1 : 0) && log.Quantity(11, "dry") == (served ? 1 : 0) &&
                log.Quantity(12, "oil") == stock - lights.Length - log.Kept.Count &&
                log.Worked(2) == lights.Length * 2 + (served ? 11 : 0),
                "stock and effort follow actual work only: " + mode);
        }
    }
}
