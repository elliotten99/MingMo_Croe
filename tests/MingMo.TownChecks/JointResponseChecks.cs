using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

internal static class JointResponseChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (string mode in new[] { "agree", "decline", "direct", "short", "scarce", "changed", "missed", "wait" })
        {
            var t = new TownOpening();
            var caller = new Background(1, "caller");
            var worker = new Background(2, "wright");
            worker.ExpectTime(30, mode == "short" ? 47 : 48);
            worker.Experienced("bind", "bound", 1);
            worker.Language.Learn("bind", true, true, 6);
            worker.Language.Learn("paint", false, true, 2);
            worker.ExpectClose(10, "bound", 36);
            worker.ExpectClose(11, "bound", 42);
            t.Put(13, 1, "cord", mode == "scarce" ? 2 : 3);
            for (long id = 10; id <= 12; id++)
            {
                t.Put(id, 1, "bound", 0);
                var op = new Operation(id, "tie", 6).Change(id, "bound", 1).Change(13, "cord", -1);
                t.Define(op, 1);
                worker.Learned(op);
                worker.Language.Recognize("box" + id, id);
                caller.Language.Recognize("box" + id, id);
            }
            t.Add(caller, "house", 1, player: true, masked: mode == "missed" ? new[] { 2 } : Array.Empty<int>());
            t.Add(worker, "yard", 1);
            for (long id = 10; id <= 13; id++) t.Look(0, 2, id);
            if (mode == "changed")
            {
                t.Change(21, 13, "cord", 2);
                t.Look(21, 2, 13);
            }
            var w = Game.OpenWorld(new WorldOptions());
            var log = w.OpenTown(t);
            check(w.Ask(1, 1, 2, 10, "box10", "bind"), "first request");
            w.AdvanceToSecond(6);
            check(w.Ask(2, 1, 2, 11, "box11", "bind"), "second request");
            w.AdvanceToSecond(12);
            var original = log.Spoken.Where(s => s.Kind == Saying.Accept && s.Complete).Select(s => s.Id).ToArray();
            check(original.Length == 2 && !log.Kept.Any(), "two promises before any work");
            if (mode == "wait")
            {
                w.AdvanceToSecond(30);
                check(w.Ask(3, 1, 2, 12, "box12", "paint"), "request while work is pending");
                w.AdvanceToSecond(46);
                check(log.Spoken.Last().Kind == Saying.Refuse && log.Spoken.Last().At == 42,
                    "even a refusal must leave time for existing promises");
            }
            else
            {
                check(w.Ask(3, 1, 2, 12, "box12", "bind", mode == "direct" ? 48 : 40), "third request");
                w.AdvanceToSecond(20);
                var line = log.Spoken.Last();
                if (mode == "short" || mode == "scarce")
                    check(line.Kind == Saying.Refuse, "one second or one cord short prevents a new promise");
                else if (mode == "direct")
                    check(line.Kind == Saying.Accept && line.Due == 48 && line.Parts.Count == 4,
                        "a feasible third date is stated aloud");
                else
                {
                    check(line.Kind == Saying.Counter && line.Due == 48 && line.Complete &&
                        log.Spoken.Count(s => s.Kind == Saying.Accept) == 2,
                        "the earliest joint date is only a proposal");
                    check(w.AnswerTownRequest(4, 1, line.Id, mode != "decline") == (mode != "missed"),
                        "only a fully heard proposal can be answered");
                    w.AdvanceToSecond(22);
                    w = World.RestoreTown(w.Save(), out log);
                    w.AdvanceToSecond(28);
                    check(log.Spoken.Count(s => s.Complete && s.Kind == Saying.Accept) == (mode == "agree" ? 3 : 2),
                        "a renewed request needs fresh assent after a material change");
                    if (mode == "agree")
                        check(log.Spoken.Last().Due == 48 && log.Spoken.Last().At == 24,
                            "the worker personally states the revised date");
                }
            }
            w.AdvanceToSecond(50);
            bool third = mode == "agree" || mode == "direct";
            check(log.Kept.Take(2).SequenceEqual(original) && log.Kept.Count == (third ? 3 : 2) &&
                log.Quantity(12, "bound") == (third ? 1 : 0) && log.Worked(2) == (third ? 18 : 12),
                "new words cannot erase or duplicate prior services: " + mode);
        }
        PersonalNeeds(check);
        SingleDate(check);
        AfterDeadline(check);
    }

    static void PersonalNeeds(Action<bool, string> check)
    {
        foreach (long supply in new long[] { 2, 3 })
        {
            var t = new TownOpening();
            var worker = new Background(2, "keeper");
            worker.ExpectTime(30, 48);
            worker.Experienced("warmth", "heated", 1);
            worker.Care("warmth");
            worker.ExpectClose(10, "heated", 36);
            worker.Care("supper");
            var food = new Provision(2, 1, "meals", 0, 0);
            food.Need(1, 42, 1);
            worker.DependOn(11, food, "supper");
            worker.Language.Learn("dry", true, true, 6);
            worker.Language.Recognize("cloth", 12);
            worker.Experienced("dry", "dry", 1);
            t.Put(13, 1, "fuel", supply);
            t.Look(0, 2, 13);
            foreach (var (id, property) in new[] { (10, "heated"), (11, "meals"), (12, "dry") })
            {
                var op = new Operation(id, property, 6).Change(id, property, 1).Change(13, "fuel", -1);
                t.Put(id, 1, property, 0);
                t.Define(op, 1);
                worker.Learned(op);
                t.Look(0, 2, id);
            }
            t.Add(worker, "shop", 1);
            t.Add(new Background(1, "caller"), "guest", 1, player: true);
            var w = Game.OpenWorld(new WorldOptions());
            var log = w.OpenTown(t);
            w.AdvanceToSecond(12);
            check(w.Ask(1, 1, 2, 12, "cloth", "dry", 40), "work would share the keeper's fuel");
            w.AdvanceToSecond(20);
            var response = log.Spoken.Last();
            check(supply == 3 ? response.Kind == Saying.Counter && response.Due == 48 :
                response.Kind == Saying.Refuse, "private heat and food needs both constrain the reply");
            w.AdvanceToSecond(48);
            check(log.Quantity(10, "heated") == 1 && log.Quantity(11, "meals") == 1 &&
                log.Quantity(12, "dry") == 0 && log.Quantity(13, "fuel") == supply - 2,
                "without an answer, the proposed date commits neither person");
        }
    }

    static void SingleDate(Action<bool, string> check)
    {
        foreach (string mode in new[] { "exact", "one short", "late" })
        {
            var t = new TownOpening();
            var worker = AddBinder(t, new Background(1, "caller"));
            worker.ExpectTime(8, 40);
            worker.Care("bind");
            if (mode == "late") t.Occupy(2, 10, 16, false);
            var w = Game.OpenWorld(new WorldOptions());
            var log = w.OpenTown(t);
            check(w.Ask(1, 1, 2, 10, "box", "bind", mode == "one short" ? 13 : 14), "one dated request");
            w.AdvanceToSecond(8);
            var reply = log.Spoken.Last();
            check(reply.Complete && reply.Parts.Count == 4 && (mode == "one short"
                ? reply.Kind == Saying.Counter && reply.Due == 22
                : reply.Kind == Saying.Accept && reply.Due == 14), "the spoken date takes a fourth second");
            w.AdvanceToSecond(12);
            w = World.RestoreTown(w.Save(), out log);
            w.AdvanceToSecond(25);
            check(log.Quantity(10, "bound") == 1 && log.Worked(2) == 6 &&
                (mode == "exact" ? log.Kept.SequenceEqual(new[] { reply.Id }) : !log.Kept.Any()),
                "personal work cannot turn a missed date or unanswered counter into timely service: " + mode);
        }
    }

    static Background AddBinder(TownOpening t, Background caller)
    {
        var worker = new Background(2, "keeper");
        worker.Experienced("bind", "bound", 1);
        worker.Language.Learn("bind", true, true, 6);
        worker.Language.Recognize("box", 10);
        var bind = new Operation(10, "tie", 6).Change(10, "bound", 1);
        worker.Learned(bind);
        t.Put(10, 1, "bound", 0);
        t.Define(bind, 1);
        t.Add(caller, "guest", 1, player: true);
        t.Add(worker, "shop", 1);
        t.Look(0, 2, 10);
        return worker;
    }

    static void AfterDeadline(Action<bool, string> check)
    {
        const long day = World.SecondsPerDay;
        foreach (bool sameMeaning in new[] { true, false })
        {
            var t = new TownOpening();
            var caller = new Background(1, "caller");
            caller.Language.Recognize("box", 10);
            caller.Experienced("bind", sameMeaning ? "bound" : "sealed", 1);
            var worker = AddBinder(t, caller);
            worker.ExpectTime(day + 20, day + 70);
            t.Put(10, 1, "sealed", 0);
            t.Look(0, 1, 10);
            t.Occupy(2, day + 19, day + 30, false);
            var w = Game.OpenWorld(new WorldOptions());
            var log = w.OpenTown(t);
            check(w.Ask(1, 1, 2, 10, "box", "bind", day + 26), "request a service due tomorrow");
            w.AdvanceToSecond(day + 25);
            var promise = log.Spoken.Last();
            check(promise.Kind == Saying.Accept && promise.Due == day + 26 &&
                !log.Spoken.Any(s => s.Kind == Saying.Clarify), "midnight does not make an unexpired promise late");
            w.AdvanceToSecond(day + 33);
            var question = log.Spoken.Single(s => s.Kind == Saying.Clarify);
            check(question.Reference == promise.Id && question.At >= promise.Due &&
                w.AnswerTownRequest(2, 1, question.Id, true), "only the overdue promise is reconsidered");
            w.AdvanceToSecond(day + 35);
            w = World.RestoreTown(w.Save(), out log);
            w.AdvanceToSecond(day + 60);
            check(log.Quantity(10, "bound") == 1 && log.Quantity(10, "sealed") == 0 &&
                !log.Kept.Any() && (sameMeaning ? log.Repairs.Single().Promise == promise.Id : !log.Repairs.Any()),
                "a later repair must produce the result the caller meant");
        }
    }
}
