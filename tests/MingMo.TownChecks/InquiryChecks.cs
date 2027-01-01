using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class InquiryChecks
{
    public static void Run(Action<bool, string> check)
    {
        foreach (var mode in new[] { "firm", "frayed", "absent", "too late", "interrupted", "player" })
        {
            var t = new TownOpening();
            var person = new Background(51, "ferryman");
            person.Care("safe");
            person.Experienced("safe", "tied", 1);
            person.ExpectTime(0, 100);
            var tie = new Operation(71, "tie", 4).Require(22, "sound", 1).Change(21, "tied", 1);
            person.Learned(tie);
            if (mode == "too late") person.ExpectClose(21, "tied", 6);
            if (mode == "interrupted") t.Occupy(51, 2, 9, false);
            t.Define(tie, 13);
            t.Put(21, 13, "tied", 0);
            t.Put(22, mode == "absent" ? 14 : 13, "sound", 1);
            if (mode == "frayed") t.Change(2, 22, "sound", 0);
            t.Put(23, 13, "hidden", 42);
            t.Add(person, "ferry", 13, player: mode == "player");
            t.Add(new Background(52, "guest"), "guest", 13, player: mode != "player");
            t.Look(0, 51, 21);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var a = w.OpenTown(t);
            if (mode == "player")
            {
                check(!w.TryTownWork(1, 51, 71) && w.ReadTownObjects().Order().SequenceEqual(new long[] { 21, 22 }),
                    "knowing what to examine is distinct from knowing its condition");
                check(w.InspectTown(2, 51, 22) && !w.InspectTown(3, 51, 21) && !w.InspectTown(4, 51, 23) &&
                    !w.Ask(5, 51, 52, 21, "boat", "safe"), "one attention span");
            }
            w.AdvanceToSecond(2);
            check(!a.Witness(51).Any(x => x.StartsWith("22/")) && !a.Receipts.Any(),
                "no knowledge, work or habit before paying for the look");
            w = World.RestoreTown(w.Save(), out a);
            if (mode == "player")
            {
                check(w.Withdraw(2, 51) && w.InspectTown(6, 51, 22) && w.InspectTown(6, 51, 22),
                    "withdraw an unfinished look and start a new one");
                w.AdvanceToSecond(5);
                check(w.ReadTownPage().Contains("22/sound=1") && !w.InspectTown(7, 51, 23) &&
                    !w.TryTownWork(6, 51, 71) && w.TryTownWork(7, 51, 71), "use only the result actually seen");
            }
            w.AdvanceToSecond(20);
            bool done = mode is "firm" or "player" or "interrupted";
            check(a.Quantity(21, "tied") == (done ? 1 : 0) && !a.Witness(52).Any(s => s.StartsWith("22/")),
                "inspection can lead to action but cannot disclose the result to the bystander");
            check(a.Inspections.Count == (mode == "too late" ? 0 : mode is "player" or "interrupted" ? 2 : 1),
                "no repeated searches without evidence");
            if (done)
                check(a.Receipts.Single().From == (mode == "firm" ? 3 : mode == "player" ? 5 : 12),
                    "start work only after a full look");
            if (mode == "absent") check(a.Inspections.Single().Outcome == InspectionResult.NotFound,
                "the method is not proof the rope is here");
            if (mode == "frayed") check(a.Witness(51).Contains("22/sound=0"), "condition at completion");
        }
    }
}
