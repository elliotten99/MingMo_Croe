using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class ContinuityChecks
{
    static World Clock() => Game.OpenWorld(new WorldOptions { StartYear = 1627 });

    public static void Run(Action<bool, string> check)
    {
        {
            var t = new TownOpening();
            t.Put(10, 1, "level", 3);
            t.Change(1, 10, "level", 2);
            t.Change(2, 10, "level", 4);
            t.Change(3, 10, "level", 3);
            var closed = new QuantityRange(2, 4);
            var above = new QuantityRange(2, null, includeLower: false);
            var below = new QuantityRange(null, 4, includeUpper: false);
            var inside = new QuantityRange(2, 4, false, false);
            t.Track(new ConditionWindow(1, 10, "level", closed, 0, 3));
            t.Track(new ConditionWindow(2, 10, "level", above, 0, 3));
            t.Track(new ConditionWindow(3, 10, "level", below, 0, 3));
            t.Track(new ConditionWindow(4, 10, "level", inside, 0, 1));
            t.Track(new ConditionWindow(5, 10, "level", inside, 1, 1));
            t.Track(new ConditionWindow(6, 10, "level", inside, 2, 2));
            t.Track(new ConditionWindow(7, 10, "level", inside, 3, 3));
            var world = Clock();
            var audit = world.OpenTown(t);
            world.AdvanceToSecond(3);
            ConditionRecord Outcome(long id) => audit.ClosedConditions.Single(r => r.Id == id);
            check(!Outcome(1).Lost && Outcome(2).FirstUnmetAt == 1 && Outcome(3).FirstUnmetAt == 2,
                "a closed range admits both limits while strict bounds record the first equality");
            check(!Outcome(4).Lost && Outcome(5).Lost && Outcome(6).Lost && !Outcome(7).Lost,
                "quantity bounds apply at the requested point and stop at the exclusive time boundary");
        }

        foreach (bool split in new[] { false, true })
        {
            var t = new TownOpening();
            t.Add(new Background(1, "visitor"), "visitor", 1, player: true);
            t.Add(new Background(2, "neighbor"), "neighbor", 2);
            t.Add(new Background(3, "guest"), "guest", 1, blind: true);
            t.Put(10, 1, "lit", 0);
            t.Put(10, 1, "sealed", 1);
            t.Put(11, 1, "lit", 1);
            t.Change(0, 10, "lit", 1);
            t.Change(3, 10, "lit", 0);
            t.Change(5, 10, "lit", 1);
            t.Change(6, 10, "lit", 0);
            t.Change(8, 10, "lit", 1);
            t.Track(new ConditionWindow(1, 10, "lit", 1, 0, 8));
            t.Track(new ConditionWindow(2, 10, "lit", 1, 8, 8));
            t.Track(new ConditionWindow(3, 10, "lit", 1, 0, 3));
            t.Track(new ConditionWindow(4, 10, "lit", 1, 3, 3));
            t.Track(new ConditionWindow(5, 10, "lit", 0, 3, 5));
            t.Track(new ConditionWindow(6, 10, "lit", 1, 0, 0));
            t.Track(new ConditionWindow(7, 10, "lit", 1, 4, 8));
            t.Track(new ConditionWindow(8, 10, "sealed", 1, 0, 8));
            t.Track(new ConditionWindow(9, 11, "lit", 1, 0, 8));
            t.InspectCondition(7, 1, 1);
            t.Look(8, 1, 10);
            t.InspectCondition(8, 2, 1);
            t.InspectCondition(8, 3, 1);
            t.InspectCondition(9, 1, 1);
            t.InspectCondition(9, 1, 2);
            var world = Clock();
            var audit = world.OpenTown(t);
            ConditionRecord Outcome(long id) => audit.ClosedConditions.Single(r => r.Id == id);
            check(!Outcome(6).Lost && Outcome(6).At == 0, "opening point includes changes at zero");
            if (split)
            {
                for (int second = 1; second < 8; second++) world.AdvanceToSecond(second);
                check(!audit.ClosedConditions.Any(r => r.Id == 1) && world.ReadTownPage().Count == 0,
                    "an open interval has no posted result even after an interruption");
            }
            world.AdvanceToSecond(8);
            var span = Outcome(1);
            check(span.At == 8 && span.Lost && span.FirstUnmetAt == 3 &&
                !Outcome(2).Lost && Outcome(2).At == 8 && audit.Quantity(10, "lit") == 1,
                "relighting at the deadline satisfies the point but cannot repair the first gap");
            check(!Outcome(3).Lost && Outcome(4).FirstUnmetAt == 3 && !Outcome(5).Lost &&
                Outcome(7).FirstUnmetAt == 4 && !Outcome(8).Lost && !Outcome(9).Lost,
                "adjacent intervals exclude their end and sample the correct property at their start");
            check(world.ReadTownPage().Contains("10/lit=1") && !world.ReadTownPage().Contains("10/lit=0") &&
                !world.ReadTownPage().Any(x => x.StartsWith("condition/")) &&
                audit.Witness(2).Count == 0 && audit.Witness(3).Count == 0,
                "looking at a lamp reveals neither its unseen history nor the posted result");
            world.AdvanceToSecond(9);
            world.AdvanceToSecond(9);
            check(audit.ClosedConditions.Count == 9 && Outcome(1) == span &&
                world.ReadTownPage().Where(x => x.StartsWith("condition/"))
                    .SequenceEqual(new[] { "condition/1=lost", "condition/2=met" }),
                "on-site inspection discloses outcomes without the time of the interruption");
        }

        // The same completion changes the lamp in both worlds. Only a change
        // arriving in the same second can prevent a gap from opening.
        foreach (long relight in new long[] { 2, 4 })
        {
            var t = new TownOpening();
            var keeper = new Background(1, "keeper");
            var snuff = new Operation(7, "snuff", 2).Change(10, "lit", -1);
            keeper.Care("darkness");
            keeper.Experienced("darkness", "lit", 0);
            keeper.ExpectTime(0, 2);
            keeper.Learned(snuff);
            t.Add(keeper, "keeper", 1);
            t.Put(10, 1, "lit", 1);
            t.Look(0, 1, 10);
            t.Define(snuff, 1);
            t.Change(relight, 10, "lit", 1);
            t.Track(new CompletionWindow(1, 1, 7, 10, "lit", 0, 2));
            t.Track(new ConditionWindow(1, 10, "lit", 1, 0, 4));
            t.Track(new ConditionWindow(2, 10, "lit", 1, 4, 4));
            var world = Clock();
            var audit = world.OpenTown(t);
            world.AdvanceToSecond(4);
            var span = audit.ClosedConditions.Single(r => r.Id == 1);
            check(audit.Receipts.Single().Until == 2 && !audit.ClosedWindows.Single().Lost &&
                audit.Worked(1) == 2 && audit.Quantity(10, "lit") == 1 &&
                span.FirstUnmetAt == (relight == 2 ? (long?)null : 2) &&
                !audit.ClosedConditions.Single(r => r.Id == 2).Lost,
                "only the settled physical state starts an interruption, independently of completion credit");
        }

        foreach (long relight in new long[] { 4, 7 })
        {
            var t = new TownOpening();
            var keeper = new Background(1, "keeper");
            var light = new Operation(8, "light", 2).Change(10, "lit", 1).Lasts(10, "lit", 2);
            keeper.Care("visibility");
            keeper.Experienced("visibility", "lit", 1);
            keeper.ExpectTime(0, 2);
            keeper.Learned(light);
            t.Add(keeper, "keeper", 1);
            t.Put(10, 1, "lit", 0);
            t.Look(0, 1, 10);
            t.Define(light, 1);
            t.Change(relight, 10, "lit", 1);
            t.Track(new ConditionWindow(1, 10, "lit", 1, 2, 4));
            t.Track(new ConditionWindow(2, 10, "lit", 1, 2, 7));
            t.Track(new ConditionWindow(3, 10, "lit", 1, 4, 4));
            t.Track(new ConditionWindow(4, 10, "lit", 1, 7, 7));
            var world = Clock();
            var audit = world.OpenTown(t);
            world.AdvanceToSecond(7);
            ConditionRecord Outcome(long id) => audit.ClosedConditions.Single(r => r.Id == id);
            check(audit.Receipts.Single().Until == 2 && !Outcome(1).Lost && !Outcome(4).Lost &&
                Outcome(2).FirstUnmetAt == (relight == 4 ? (long?)null : 4) &&
                Outcome(3).Lost == (relight != 4),
                "expiry at the exclusive end can interrupt a longer requirement unless replaced immediately");
        }
    }
}
