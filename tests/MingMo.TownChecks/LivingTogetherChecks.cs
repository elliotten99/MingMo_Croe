using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class LivingTogetherChecks
{
    const long Day = World.SecondsPerDay;

    public static void Run(Action<bool, string> check)
    {
        Courtesy(check);
        SecondRequest(check);
        UnknownMaterials(check);
        Meaning(check);
    }

    // Two neighbours and a visitor. No one starts with an instruction to
    // repair the shutter. Only the occupant has a standing interest in it.
    static void Courtesy(Action<bool, string> check)
    {
        foreach (bool call in new[] { false, true })
        foreach (bool reverse in new[] { true, false })
        {
            var t = new TownOpening();
            var tenant = new Background(1, "tenant");
            var neighbour = new Background(2, "neighbour");
            foreach (var p in new[] { tenant, neighbour })
            {
                p.ExpectTime(0, 7 * Day);
                p.Experienced("shelter", "draught", 0);
                p.Language.Recognize("shutter", 10);
            }
            tenant.Care("shelter");
            tenant.Language.Remember(2, "shelter", true);
            neighbour.Language.Learn("shelter", true, true, 7);
            neighbour.Care("warmth");
            neighbour.Experienced("warmth", "embers", 1);
            neighbour.ExpectClose(11, "embers", 11);
            neighbour.Language.Recognize("stove", 11);
            neighbour.Language.Learn("leave", false, true, 2);
            if (!reverse) t.Add(tenant, "tenant", 1);
            t.Add(neighbour, "neighbour", 1);
            if (reverse) t.Add(tenant, "tenant", 1);
            t.Add(new Background(3, "visitor"), "visitor", 1, player: true);
            var tend = new Operation(1, "tend", 8).Change(11, "embers", 1);
            var square = new Operation(2, "square", 4).Change(10, "aligned", 1);
            var fasten = new Operation(3, "fasten", 3).Require(10, "aligned", 1).Change(10, "draught", -1);
            foreach (var op in new[] { tend, square, fasten })
            {
                t.Define(op, 1);
                neighbour.Learned(op);
            }
            t.Put(10, 1, "draught", 1);
            t.Put(10, 1, "aligned", 0);
            t.Put(11, 1, "embers", 0);
            t.Look(0, 2, 11);
            t.Look(0, 1, 10);
            t.Look(0, 2, 10);
            // Later the same gap returns during the tenant's absence.
            t.Travel(1, 2 * Day - 1, 3 * Day, 1);
            foreach (long at in new[] { Day, 2 * Day })
            {
                t.Change(at, 10, "aligned", 0);
                t.Change(at, 10, "draught", 1);
                t.Look(at, 1, 10);
                t.Look(at, 2, 10);
            }
            t.Look(3 * Day, 1, 10);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var log = w.OpenTown(t);
            w.AdvanceToSecond(6);
            check(log.Spoken.Select(s => s.Kind).SequenceEqual(new[] { Saying.Ask, Saying.Accept }) &&
                !log.Kept.Any() && log.Worked(2) == 3 && log.Quantity(10, "draught") == 1,
                "the neighbour interrupted personal work to answer, without completing either job");
            w.AdvanceToSecond(11);
            check(log.Quantity(11, "embers") == 1 && log.Worked(2) == 8 && !log.Kept.Any(),
                "the neighbour can keep an earlier concern and resume its paid work first");
            if (call) check(w.Ask(1, 3, 2, 11, "stove", "leave"), "a visitor may intervene");
            else w.ReadTownPage();
            w.AdvanceToSecond(18);
            check(log.Kept.Count == (call ? 0 : 1) && log.Quantity(10, "draught") == (call ? 1 : 0),
                "answering a visitor consumes time while a passive look does not");
            w.AdvanceToSecond(3 * Day);
            check(log.Kept.Count == 2 && log.Quantity(10, "draught") == 1 &&
                log.Receipts.All(r => r.From < 2 * Day) && log.Worked(2) == 22,
                "learning a favour is not a standing order to repeat it while alone");
            w.AdvanceToSecond(7 * Day);
            check(log.Proposals.Any(r => r.Actor == 2 && r.At >= 3 * Day &&
                    r.Intent.Automatic && r.Intent.Step?.Id == 2) &&
                log.Spoken.Count(s => s.Kind == Saying.Refuse) == (call ? 1 : 0) &&
                log.Kept.Count == 3 && log.Worked(2) == 29 && log.Quantity(10, "draught") == 0,
                "on reunion a fresh appeal can call on two days of personal practice");
        }
    }

    static void SecondRequest(Action<bool, string> check)
    {
        foreach (bool unheard in new[] { true, false })
        {
            var t = new TownOpening();
            var caller = new Background(1, "caller");
            caller.Care("warn");
            caller.Experienced("warn", "signal", 1);
            caller.ExpectTime(0, 2 * Day);
            caller.Language.Remember(2, "warn", true);
            caller.Language.Recognize("post", 10);
            var keeper = new Background(2, "keeper");
            keeper.Language.Recognize("post", 10);
            keeper.Language.Learn("warn", false, true, 2);
            t.Add(caller, "caller", 1, deaf: unheard);
            t.Add(keeper, "keeper", 1);
            t.Put(10, 1, "signal", 0);
            t.Look(0, 1, 10);
            t.Change(30, 10, "signal", 1);
            t.Look(30, 1, 10);
            t.Change(Day, 10, "signal", 0);
            t.Look(Day, 1, 10);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var log = w.OpenTown(t);
            w.AdvanceToSecond(Day + 10);
            check(log.Spoken.Count(s => s.Kind == Saying.Ask) == (unheard ? 2 : 1) &&
                log.Spoken.Count(s => s.Kind == Saying.Refuse) == (unheard ? 2 : 1),
                "a refusal changes the next appeal only for the person who heard it");
        }
    }

    static void UnknownMaterials(Action<bool, string> check)
    {
        foreach (string variant in new[] { "fits", "short", "denied", "unseen", "other" })
        {
            var t = new TownOpening();
            var helper = new Background(1, "helper");
            var span = new Measure("gap", "width", "mm");
            var width = new Measure("cloth", "width", "mm");
            var covered = new Measure("gap", "covered", "count");
            var sheet = new Measure("cloth", "available", "count");
            var hang = new Affordance(4, "hang", 5).Slot("surface").Slot("cloth")
                .Contact("surface", "cloth").Fit("cloth", width, "surface", span, true)
                .Require("cloth", sheet, 1).Change("cloth", sheet, -1).Change("surface", covered, 1);
            helper.Learned(hang);
            helper.Experienced("shade", covered.Key, 1);
            helper.Language.Recognize("opening", variant == "other" ? 8 : 7);
            helper.Language.Learn("shade", true, true, 5);
            helper.ExpectTime(0, 2 * Day);
            t.Add(helper, "helper", 1);
            t.Add(new Background(2, "visitor"), "visitor", 1, player: true);
            t.Define(hang, 1, Authority.Issue);
            if (variant != "denied") t.Allow(1, 4, 0, 2 * Day);
            foreach (long hole in new long[] { 7, 8 })
            {
                t.Put(hole, 1, span.Key, 30);
                t.Put(hole, 1, covered.Key, 0);
                t.Contact(20, hole, true);
                t.Look(0, 1, hole);
            }
            t.Put(20, 1, width.Key, variant == "short" ? 29 : 32);
            t.Put(20, 1, sheet.Key, 1);
            t.Look(variant == "unseen" ? Day + 10 : 0, 1, 20);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var log = w.OpenTown(t);
            w.AdvanceToSecond(2);
            check(!log.Receipts.Any() && w.Ask(1, 2, 1, 7, "opening", "shade"),
                "knowing a technique and seeing a gap alone do not create a duty");
            w.AdvanceToSecond(20);
            bool used = variant == "fits" || variant == "other";
            check(log.Spoken.Any(s => s.Complete && s.Kind == Saying.Accept) &&
                log.Quantity(20, sheet.Key) == (used ? 0 : 1) &&
                log.Quantity(7, covered.Key) == (variant == "fits" ? 1 : 0) &&
                log.Quantity(8, covered.Key) == (variant == "other" ? 1 : 0) &&
                log.Kept.Count == (variant == "fits" ? 1 : 0),
                "the helper must recognize the intended object, fit the material and have authority");
            check(log.Worked(1) == (used || variant == "denied" ? 5 : 0),
                "a withheld right costs real effort, unseen material supplies no plan");
            w.AdvanceToSecond(Day + 20);
            if (variant == "unseen")
                check(log.Quantity(7, covered.Key) == 1 && log.Kept.Count == 1,
                    "a later inspection can reopen the still unfulfilled concern");
        }
    }

    // The same words and object need not mean the same physical outcome.
    // The speaker cannot look inside the other person's interpretation.
    static void Meaning(Action<bool, string> check)
    {
        foreach (bool same in new[] { false, true })
        {
            var t = new TownOpening();
            var porter = new Background(1, "porter");
            var traveller = new Background(2, "traveller");
            foreach (var p in new[] { porter, traveller })
            {
                p.ExpectTime(0, 2 * Day);
                p.Language.Recognize("crossing", 8);
            }
            traveller.Care("open");
            traveller.Experienced("open", same ? "locked" : "obstructed", 0);
            traveller.Language.Remember(1, "open", true);
            porter.Language.Learn("open", true, true, 4);
            porter.Experienced("open", "locked", 0);
            var unlock = new Operation(1, "turn key", 4).Change(8, "locked", -1);
            porter.Learned(unlock);
            t.Define(unlock, 1);
            t.Put(8, 1, "locked", 1);
            t.Put(8, 1, "obstructed", 1);
            t.Add(porter, "porter", 1);
            t.Add(traveller, "traveller", 1);
            t.Look(0, 1, 8);
            t.Look(0, 2, 8);
            var w = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
            var log = w.OpenTown(t);
            w.AdvanceToSecond(Day + 10);
            check(log.Receipts.Single().Until == 10 && log.Worked(1) == 4 &&
                log.Quantity(8, "locked") == 0 && log.Quantity(8, "obstructed") == 1 &&
                log.Spoken.Count == 2 && log.Kept.Count == (same ? 1 : 0),
                "turning the key does not remove an obstruction the traveller cares about");
        }
    }
}
