using System;
using System.Linq;
using MingMo.Core.People.Agency;

static class ChoiceChecks
{
    static void Require(bool valid, string reason)
    {
        if (!valid) throw new InvalidOperationException(reason);
    }

    public static void Run()
    {
        // A patrol can follow both signals. A bell before the lamp would be too late.
        var keeper = new LifeChoice();
        var rounds = new[] { new TimedConcern("patrol", 5, 11), new TimedConcern("bell", 3, 6),
            new TimedConcern("lamp", 2, 4) };
        foreach (var order in new[] { rounds, rounds.Reverse().ToArray() })
            Require(keeper.Decide(0, order).First == "lamp", "lost the only complete watch");
        Require(keeper.Decide(2, rounds.Take(2)).First == "bell", "forgot the next signal");

        // An appointment and safe pages. Accepting a missed appointment alone
        // cannot remove a separate objection to letting the companion wait.
        var scribe = new LifeChoice();
        var desk = new[] { new TimedConcern("pages", 4, 4), new TimedConcern("walk", 3, 4, objection: "alone") };
        scribe.Endorse("walk", "pages", Deliberation.Missed, "rain");
        Require(scribe.Decide(0, desk, "rain").First == null, "forgot companion");
        scribe.Endorse("walk", "pages", "alone", "sheltered");
        Require(scribe.Decide(0, desk, "sheltered").First == null, "invented rain");
        var risk = scribe.Decide(0, desk.Reverse(), "rain", "sheltered");
        Require(risk.First == "pages" && risk.Forgone.SequenceEqual(new[] { "walk" }), "wrong exception");
        Require(new LifeChoice().Decide(0, desk, "rain", "sheltered").First == null, "borrowed consent");

        // A plasterer waits for the wall to dry, but can clean a brush in the gap.
        var mason = new LifeChoice();
        mason.Defer("coat", 14, "drying");
        var wall = new TimedConcern("coat", 3, 17);
        Require(mason.Decide(10, new[] { wall, new TimedConcern("clean", 2, 19) }).First == "clean",
            "ignored useful work");
        var pause = mason.Decide(12, new[] { wall, new TimedConcern("carry", 4, 21) });
        Require(pause.ActiveDeferral && !pause.MechanicalIdle && pause.Delay == 2 && pause.Reason.Contains("drying"),
            "incorrect active wait");
        Require(mason.Decide(14, new[] { wall }).First == "coat", "indefinite hold");

        // Two ways to start care. A past experience only helps under its condition.
        var nurse = new LifeChoice();
        var ward = new[] { new TimedConcern("water", 2, 8), new TimedConcern("shade", 2, 8) };
        nurse.Remember("shade", "glare", "eye pain");
        var idle = nurse.Decide(0, ward);
        Require(idle.MechanicalIdle && !idle.ActiveDeferral && idle.Delay == 1, "hidden idle");
        Require(nurse.Decide(1, ward.Reverse(), "glare").First == "shade", "ignored direct experience");
        nurse.Remember("water", "thirst", "dry lips");
        nurse.Remember("water", "thirst", "dry tongue");
        Require(nurse.Decide(1, ward, "glare", "thirst").MechanicalIdle, "voted by anecdote count");
        Console.WriteLine("PASS choice: patrol, missed appointment, drying wall, care");
    }
}
