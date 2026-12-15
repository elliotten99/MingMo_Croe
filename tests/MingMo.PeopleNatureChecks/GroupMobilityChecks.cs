using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class GroupMobilityChecks
{
    private const string Origin = "southwest";
    private const string Host = "sichuan";

    private static void Check(bool condition, string why)
    {
        if (!condition) throw new InvalidOperationException(why);
    }

    private static void Conservation(World world, long openingPopulation)
    {
        var state = world.State;
        long births = state.Accounts.Values.Sum(account => account.Births);
        long deaths = state.Accounts.Values.Sum(account => account.Deaths);
        long migration = state.FlowPools.Values.Where(f => f.Kind == "migration" && f.Status == "in_transit")
            .Sum(f => f.People);
        Check(state.Accounts.Values.Sum(account => account.People) + migration == openingPopulation + births - deaths,
            "Residents and real transit must reconcile distinct moves, births and deaths");
    }

    internal static void Run(int decisionMonth, string? output)
    {
        var options = new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false, Shock = false };
        DomainRule Rule(string id, string version, Func<Opening, DomainState> initial,
            Func<MonthInput, DomainPlan> plan, bool diagnostic = false) =>
            new(id, version, initial, plan)
            {
                ImplementationId = SourceIdentity.Sha256 + (diagnostic ? "/nat-mobility-witness/v1/m" + decisionMonth.ToString(System.Globalization.CultureInfo.InvariantCulture) : "")
            };
        DomainPlan SharedEconomy(MonthInput input)
        {
            // Both arms use the same production rule and the same activation
            // schedule. Prior months preserve the existing ordinary opening.
            if (input.Month >= decisionMonth)
                input.Options.Parameters[ResidentMobilityRules.Policy] = new Record { Numbers = { ["enabled"] = 1 } };
            return Economy.Plan(input);
        }
        var rules = new[]
        {
            Rule("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            Rule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            Rule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            Rule("history","history/1",History.Initial,History.Plan),
            Rule("polities","polities/2",Polities.Initial,Polities.Plan),
            Rule("economy","economy/1",Economy.Initial,SharedEconomy,true),
            Rule("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        };
        var opening = Geography.Create(options);
        var prefix = new World(opening, options, rules);
        long openingPeople = prefix.Conservation().N("people");
        prefix.AdvanceTo((decisionMonth - 2) * 30);
        string checkpoint = prefix.Save();
        string checkpointHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(checkpoint))).ToLowerInvariant();
        var good = World.Load(checkpoint, opening, options, rules);
        var late = World.Load(checkpoint, opening, options, rules);
        Check(good.Save() == checkpoint && late.Save() == checkpoint, "The interventions must share native input bytes");
        var offer = prefix.State.SignalPools.Values.Single(o => o.SourceMonth == decisionMonth - 2 &&
            o.Recipient == "region:" + Origin && o.Source == "region:" + Host && o.Topic == "regional_offer");
        Check(offer.Status == "pending" && offer.Values.N("host_places") > 0, "Choose the predeclared pending actual offer");
        late.WithholdStatistic(offer.Id, $"withhold/sichuan-offer/m{decisionMonth - 2}");
        good.AdvanceTo(decisionMonth * 30);
        late.AdvanceTo(decisionMonth * 30);
        var a = good.State;
        var b = late.State;
        Fact Decision(WorldState world) => world.Batches[decisionMonth].Facts["economy"]
            .Single(f => f.Topic == "resident_group_mobility_choice" && f.Subject == Origin);
        var baseChoice = Decision(a);
        var newChoice = Decision(b);
        Check(baseChoice.Refs.Contains(offer.Id) && !newChoice.Refs.Contains(offer.Id), "A missing offer cannot be cited");
        Check(baseChoice.N("retain_local") + baseChoice.N("wait_for_pending_food") + baseChoice.N("search") ==
              baseChoice.N("demand"), "A resident may be claimed for at most one choice");
        var sent = a.FlowPools.Values.Where(f => f.Kind == "migration" && f.Origin == Origin && f.StartMonth == decisionMonth).ToArray();
        var changed = b.FlowPools.Values.Where(f => f.Kind == "migration" && f.Origin == Origin && f.StartMonth == decisionMonth).ToArray();
        Console.WriteLine($"M{decisionMonth} source intent host={baseChoice.S("host")}/{newChoice.S("host")}, " +
            $"asked={baseChoice.N("proposed")}/{newChoice.N("proposed")}, " +
            $"sent={sent.Sum(f => f.People)}/{changed.Sum(f => f.People)}");
        Check(sent.Any(f => f.Destination == Host), "The ordinary case must actually send on this corridor");
        bool changesDeparture = !sent.Select(f => (f.Destination, f.People))
            .SequenceEqual(changed.Select(f => (f.Destination, f.People)));
        string alternate = newChoice.Refs.FirstOrDefault(s => s.Contains("/regional_offer/", StringComparison.Ordinal)) ?? "";
        if (!changesDeparture)
            Check(alternate.Length > 0 && b.SignalPools[alternate].Status == "received",
                "A stable departure after withholding needs a real alternative already delivered");
        if (decisionMonth == 8)
            Check(!changesDeparture && newChoice.S("host") == Host,
                "An older live offer may legitimately maintain the recorded M8 departure");
        foreach (var item in new[] { (State: a, Label: "control"), (State: b, Label: "withheld") })
            foreach (var fact in item.State.Batches[decisionMonth].Facts["economy"]
                         .Where(f => f.Topic == "regional_migration_admission" && f.S("origin") == Origin))
                Console.WriteLine($"{item.Label} admitted at {fact.Subject} requested={fact.N("requested")} " +
                    $"offered={fact.N("offered")} ordinary places={fact.N("local_regular_places")}");
        Console.WriteLine($"single withheld={offer.Id} alternative={alternate} changed_departure={changesDeparture}, " +
            $"prefix_sha={checkpointHash}");
        Conservation(good, openingPeople);
        Conservation(late, openingPeople);

        var originalClosings = new Dictionary<int, WorldState> { [decisionMonth] = a };
        var comparisonClosings = new Dictionary<int, WorldState> { [decisionMonth] = b };
        for (int month = decisionMonth + 1; month <= decisionMonth + 2; month++)
        {
            good.AdvanceTo(month * 30);
            late.AdvanceTo(month * 30);
            originalClosings.Add(month, good.State);
            comparisonClosings.Add(month, late.State);
        }
        Conservation(good, openingPeople);
        Conservation(late, openingPeople);
        var beforeArrival = good.State;
        var afterCutArrival = late.State;
        Check(sent.All(f => beforeArrival.FlowPools[f.Id].Status == "settled"),
            "Stable departure IDs should lead to actual arrival in the observation window");
        var beforeChoice = beforeArrival.Batches[decisionMonth + 2].Facts["economy"].SingleOrDefault(f =>
            f.Topic == "resident_group_mobility_choice" && f.Subject == Host);
        var afterChoice = afterCutArrival.Batches[decisionMonth + 2].Facts["economy"].SingleOrDefault(f =>
            f.Topic == "resident_group_mobility_choice" && f.Subject == Host);
        string Describe(IEnumerable<FlowPool> moves) => string.Join(",", moves.Select(f => $"{f.Destination}:{f.People}"));
        Console.WriteLine($"actual offer={offer.Id} places={offer.Values.N("host_places")}, " +
            $"M{decisionMonth} foreseen {baseChoice.S("choice")}:{baseChoice.S("host")}/{newChoice.S("choice")}:{newChoice.S("host")}, " +
            $"dispatch {Describe(sent)}/{Describe(changed)}, M{decisionMonth} source present {a.Accounts[Origin].People}/{b.Accounts[Origin].People}");
        Console.WriteLine($"M{decisionMonth + 2} host resources people={beforeArrival.Accounts[Host].People}/{afterCutArrival.Accounts[Host].People}, " +
            $"grain={beforeArrival.Accounts[Host].Grain}/{afterCutArrival.Accounts[Host].Grain}, " +
            $"next resident choices={beforeChoice?.S("choice")}/{afterChoice?.S("choice")}");
        string[] touched = new[] { Origin, Host, baseChoice.S("host"), newChoice.S("host") }
            .Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        bool Affects(FlowPool ticket) => touched.Contains(ticket.Origin) || touched.Contains(ticket.Destination);
        var sourceFacts = new[] { "resident_group_mobility_choice", "regional_migration_admission",
            "regional_migration_wait", "aggregate_market_choice" };
        object Trace(WorldState state, Dictionary<int, WorldState> closings) =>
            Enumerable.Range(decisionMonth, 3).Select(month =>
        {
            Batch batch = state.Batches[month];
            return new
            {
                month, opening = batch.OpeningBalances.Where(x => touched.Contains(x.Key)),
                closing = closings[month].Accounts.Where(x => touched.Contains(x.Key)),
                choices = batch.Facts["economy"].Where(f => sourceFacts.Contains(f.Topic) &&
                    (touched.Contains(f.Subject) || touched.Contains(f.S("origin")))),
                posted = batch.PostedFlows.Select(id => state.FlowPools[id]).Where(Affects),
                arrived = batch.SettledFlows.Select(id => state.FlowPools[id]).Where(Affects)
            };
        }).ToArray();
        if (output == null) return;

        var json = new JsonSerializerOptions { IncludeFields = true };
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, $"M{decisionMonth}-common.mms"), checkpoint);
        File.WriteAllText(Path.Combine(output, $"M{decisionMonth}-control.mms"), good.Save());
        File.WriteAllText(Path.Combine(output, $"M{decisionMonth}-withheld.mms"), late.Save());
        File.WriteAllText(Path.Combine(output, $"M{decisionMonth}-audit.json"), JsonSerializer.Serialize(new
        {
            prefix = checkpointHash, day = prefix.Day, registration = rules.Single(r => r.Id == "economy").ImplementationId,
            rule = SourceIdentity.Sha256, watched = touched, withheld = offer, alternate,
            dispatch = new { control = sent, cut = changed },
            control = Trace(beforeArrival, originalClosings), cut = Trace(afterCutArrival, comparisonClosings),
            controlState = good.StateHash(), cutState = late.StateHash()
        }, json));

    }
}
