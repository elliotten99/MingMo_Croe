using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class NeedChecks
{
    static (World World, TownAudit Log) Start(TownOpening town)
    {
        var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (world, world.OpenTown(town));
    }

    static TownOpening Kitchen(bool cares = true, bool sees = true, bool allowed = true, bool knowsDraw = true)
    {
        var town = new TownOpening();
        var tenant = new Background(1, "tenant");
        tenant.ExpectTime(0, 100);
        if (cares) tenant.Care("relief");
        tenant.Experienced("relief", "dryness", 0);
        var draw = new Operation(1, "draw", 2).Change(10, "well", -2).Change(11, "cup", 2);
        var sip = new Operation(2, "sip", 1).Change(11, "cup", -2);
        if (knowsDraw) tenant.Learned(draw);
        town.Define(draw, 1);
        town.Define(sip, 1, allowed ? Authority.Unrestricted : Authority.Issue, drinker: 1, intake: 2);
        // Only the remembered method anticipates relief.
        tenant.Learned(sip.Change(1, "dryness", -1));
        town.Add(tenant, "tenant", 1, body: new Body(8, 12, 4, 2, 10, 2, 1, 1));
        town.SenseReserve(1, 7, "dryness");
        town.Add(new Background(2, "guest"), "guest", 1);
        town.Put(10, 1, "well", 4);
        town.Put(11, 1, "cup", 0);
        if (sees) town.Look(0, 1, 10);
        town.Look(0, 1, 11);
        town.Look(0, 2, 11);
        return town;
    }

    public static void Run(Action<bool, string> check)
    {
        foreach (bool split in new[] { false, true })
        {
            var (world, log) = Start(Kitchen());
            if (split)
            {
                world.AdvanceToSecond(10);
                check(log.Condition(1).Reserve == 7 && !log.Receipts.Any() &&
                    !log.Witness(1).Contains("1/dryness=1"), "the floor itself is comfortable");
                world.AdvanceToSecond(13);
                check(log.Quantity(11, "cup") == 2 && log.Condition(1).Reserve == 6 &&
                    log.Condition(1).Fraction == 3 && log.Witness(1).Last(x => x.StartsWith("1/")) == "1/dryness=1",
                    "drawing water changes the cup without relieving thirst");
                world.AdvanceToSecond(14);
                check(log.Condition(1).Reserve == 8 && log.Condition(1).Fraction == 0 &&
                    log.Quantity(11, "cup") == 0, "only a completed drink restores the reserve");
            }
            world.AdvanceToSecond(40);
            check(log.Receipts.Select(r => (r.From, r.Until)).SequenceEqual(new[]
                { (11L, 13L), (13L, 14L), (25L, 27L), (27L, 28L) }) &&
                log.Worked(1) == 6 && log.Quantity(10, "well") == 0,
                "renewed need consumes real time and the last two portions");
            check(log.Proposals.Any(d => d.At == 39 && d.Actor == 1 && d.Intent.Step == null &&
                d.Intent.Concerns.Single().Effect == "relief"), "a third need survives the empty well");
            check(log.Witness(1).Where(x => x.StartsWith("1/")).SequenceEqual(new[]
                { "1/dryness=0", "1/dryness=1", "1/dryness=0", "1/dryness=1", "1/dryness=0", "1/dryness=1" }) &&
                log.Witness(2).Contains("11/cup=2") && !log.Witness(2).Any(x => x.Contains("dryness")) &&
                log.Receipts.All(r => r.Changes.All(c => c.Property != "dryness")),
                "the guest sees the cup while the bodily sensation remains personal");
        }
        foreach (var town in new[] { Kitchen(cares: false), Kitchen(sees: false, knowsDraw: false) })
        {
            var (world, log) = Start(town);
            world.AdvanceToSecond(20);
            check(log.Witness(1).Contains("1/dryness=1") && !log.Receipts.Any(),
                "feeling a need cannot supply a preference or knowledge of the well");
        }
        {
            // The remembered drawing technique names a possible source.
            // Thirst supplies neither its current contents nor a free drink.
            var (world, log) = Start(Kitchen(sees: false));
            world.AdvanceToSecond(13);
            check(!log.Witness(1).Contains("10/well=4") && !log.Receipts.Any(),
                "an incomplete search cannot reveal the source");
            world.AdvanceToSecond(20);
            check(log.Inspections.Single() == (1L, 10L, 11L, 14L, InspectionResult.Seen) &&
                log.Witness(1).Contains("10/well=4") && log.Receipts.Select(r => (r.From, r.Until))
                    .SequenceEqual(new[] { (14L, 16L), (16L, 17L) }),
                "look for the remembered source, draw, then drink");
        }
        {
            var (world, log) = Start(Kitchen(allowed: false));
            world.AdvanceToSecond(14);
            check(log.Receipts.Last().Outcome == Result.Ineffective && log.Quantity(11, "cup") == 2 &&
                log.Condition(1).Reserve == 6 && log.Witness(1).Last(x => x.StartsWith("1/")) == "1/dryness=1",
                "denied intake leaves the drink and the unmet need");
        }
        var invalid = Kitchen();
        invalid.Put(12, 1, "dryness", 1);
        bool rejected = false;
        try { Start(invalid); }
        catch (ArgumentException) { rejected = true; }
        check(rejected, "a public item cannot masquerade as the private sensation");
        AskForHelp(check, 4);
        AskForHelp(check, 5);
    }

    static void AskForHelp(Action<bool, string> check, long workFloor)
    {
        var town = new TownOpening();
        var tenant = new Background(1, "tenant");
        tenant.ExpectTime(0, 100);
        tenant.Care("relief");
        tenant.Experienced("relief", "dryness", 0);
        tenant.Language.Recognize("tenant", 1);
        tenant.Language.Remember(2, "relief", true);
        var sip = new Operation(1, "sip", 1).Change(11, "cup", -2);
        town.Define(sip, 1, drinker: 1, intake: 2);
        tenant.Learned(sip.Change(1, "dryness", -1));
        town.Add(tenant, "tenant", 1, body: new Body(5, 8, workFloor, 2, 10, 2, 1, 1));
        town.Put(11, 1, "cup", 2);
        town.Look(0, 1, 11);
        town.SenseReserve(1, 5, "dryness");
        town.Add(new Background(2, "guest"), "guest", 1);
        var (world, log) = Start(town);
        world.AdvanceToSecond(4);
        if (workFloor == 4)
            check(log.Receipts.Single().From == 1 && log.Quantity(11, "cup") == 0 && !log.Spoken.Any(),
                "a person able to use the known method can drink without asking");
        else
            check(!log.Condition(1).CanWork && log.Condition(1).CanSpeak && !log.Receipts.Any() &&
                log.Quantity(11, "cup") == 2 &&
                log.Spoken.Single() is { At: 1, Complete: true, Kind: Saying.Ask, To: 2, Action: "relief" },
                "a person too weak to use the same method can still ask for help");
    }
}
