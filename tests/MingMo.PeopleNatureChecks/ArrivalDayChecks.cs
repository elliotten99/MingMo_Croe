using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class ArrivalDayChecks
{
    private const string Region = "middle_yangtze";

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    internal static void Run(string? archive)
    {
        const string ticket = "fixture:a";
        var state = ArrivalJointPresenceChecks.Case(false);
        var batch = state.Batches[9];
        var start = batch.OpeningBalances[Region];
        // M8 lost one of the original 18 to travel and gained a different four.
        // M9 posted one death, so 20 remain, and the ticket's lower bound is 7.
        start.Id = Region;
        start.MigrationIn = 22;
        start.MigrationOut = 1;
        var account = new Account { Id = Region, People = 20, MigrationOut = 1, MigrationIn = 22, Deaths = 1 };
        state.Accounts.Add(Region, account);
        state.Day = 282;
        account.Numbers["daily_household_need"] = account.Numbers["daily_household_consumed"] = 1;
        ResidentArrivalPresence? Read() => ResidentArrivalPresence.ReadClosedDay(state, ticket, state.Day, batch.Id);
        var original = ResidentArrivalPresence.Read(state, ticket, 9);
        Require(original.Lower == 7 && original.CutoffDay == 270 && Read() == null,
            "A missing day posting was mistaken for verified constant presence.");
        account.Numbers["daily_household_day"] = 282;
        var current = Read();
        Require(current?.VerifiedDay == 282 && current.CutoffDay == 270 && current.Cutoff == batch.Id &&
            current.Lower == 7 && current.Upper == 9 && original.VerifiedDay == 270,
            "Monthly exit charged twice or historical cutoff was rewritten.");
        Require(ResidentArrivalPresence.ReadClosedDay(state, ticket, 283, batch.Id) == null &&
            ResidentArrivalPresence.ReadClosedDay(state, ticket, 282, "other/branch") == null,
            "Future day or wrong batch passed.");
        var projection = ResidentArrivalIntake.OnSettlement(state.Batches[7], state.FlowPools[ticket]);
        foreach (var (key, value) in new[] { ("current_group", original.Group), ("current_cutoff", batch.Id),
            ("current_qualification", "clerical"), ("qualification_basis", "fixture/recognized"),
            ("shift_use", "Free"), ("shift_day", "283"), ("shift_business", "test"), ("shift_basis", "fixture/free") })
            projection = PeopleNatureGroups.Refine(projection, projection.Revision, projection.Slices.Single().Key,
                "fixture/" + key, key, value, projection.People).Projection;
        long Capacity(ResidentArrivalPresence evidence) =>
            ArrivalShiftCapacity.Read(evidence, projection, "test", 283, "clerical").Available;
        Require(Capacity(original) == 0 && Capacity(current!) == 7, "Old month authorized a later shift without day evidence.");
        account.People--;
        Require(Read() == null, "A disappearing resident had no corresponding exit.");
        account.Deaths++;
        Require(Read()?.Lower == 6, "New anonymous death was missed.");
        account.MigrationOut++;
        account.Births++;
        Require(Read()?.Lower == 5 && Capacity(Read()!) == 5 && original.Lower == 7,
            "Equal net population masked an exit or a retry charged it twice.");
        account.MigrationIn--;
        account.People--;
        Require(Read() == null, "A reversed cumulative counter was accepted.");
        account.MigrationIn++;
        account.People++;
        state.Day = 283;
        Require(Read() == null, "A day increment without a matching close was accepted.");
        Console.WriteLine("Controlled D270 -> D282: monthly lower 7 unchanged; additional death 6, outward move with birth 5, D283 capacity 5; stale monthly proof 0. Missing close, wrong batch, future day, imbalance and reversed counter blocked.");

        if (archive == null) return;
        var world = Game.Restore(File.ReadAllText(archive));
        var before = world.State;
        Require(before.Day == 240, "Expected frozen D240.");
        var actual = before.FlowPools.Values.Single(f => f.Kind == "migration" && f.Origin == "central_plains" &&
            f.Destination == Region && f.SettledMonth == before.Month);
        var month = ResidentArrivalPresence.Read(before, actual.Id, before.Month);
        world.AdvanceTo(241);
        var hash = world.StateHash();
        var after = world.State;
        var day = ResidentArrivalPresence.ReadClosedDay(after, actual.Id, 241, month.Cutoff);
        Require(day?.VerifiedDay == 241 && day.CutoffDay == 240 && day.Group == month.Group &&
            day.Lower == month.Lower && day.Upper == month.Upper && month.Lower == actual.People &&
            day.HistoricalQualification["qualification_unknown"] == actual.People,
            "A real next-day read lost custody, changed the cut or certified a skill.");
        Console.WriteLine($"Ordinary D240 -> D241: {actual.Id} lower {month.Lower} -> {day!.Lower}, verified {day.VerifiedDay}, batch day {day.CutoffDay}. No individual qualification inferred.");
        after.Accounts[Region].People--;
        Require(ResidentArrivalPresence.ReadClosedDay(after, actual.Id, 241, month.Cutoff) == null &&
            world.StateHash() == hash, "Detached invalid day passed or altered World.");
    }
}
