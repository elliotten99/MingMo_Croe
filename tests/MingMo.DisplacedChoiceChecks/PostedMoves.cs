using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class PostedMoves
{
    // A synthetic shock to the existing opening. Only World can produce a
    // quotation, move a resident, record travel or settle an arrival.
    internal static void Check()
    {
        const string source = "songjiang";
        var options = Game.PrepareNewOptions(new WorldOptions { StartYear = 1640, HistoryEnabled = false }, Game.WorldBaseline);
        options.Parameters["building_assets"] = new Record { Numbers = { ["enabled"] = 1 } };
        var opening = Geography.Create(options);
        // Controlled food surplus so that existing vacant beds can be offered.
        opening.Regions["suzhou"].Grain = 600;
        foreach (string family in new[] { "waterworks", "public_service", "granary" })
            opening.Regions[source].Numbers["asset/" + family + "/exposure_bp"] = 0;
        OpeningEvidence.Apply(opening);
        DomainPlan Loss(MonthInput input)
        {
            var plan = History.Plan(input);
            if (input.Month == 1) plan.Modifiers.Add(new Modifier { Key = "test/loss", Target = source,
                Channel = "infrastructure_shock_bp", Source = "test/physical", Value = 10000, StartMonth = 2, EndMonth = 2 });
            return plan;
        }
        var rules = new DomainRule[] {
            new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new("history","history/1",History.Initial,Loss),
            new("polities","polities/2",Polities.Initial,Polities.Plan),
            new("economy","economy/1",Economy.Initial,Economy.Plan),
            new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        };
        foreach (var rule in rules) rule.ImplementationId = SourceIdentity.Sha256 + "/housing-shock";
        var world = new World(opening, options, rules);
        var people = world.Conservation().N("people");
        world.AdvanceTo(90);
        var state = world.State;
        var batch = state.Batches[3];
        foreach (var o in state.SignalPools.Values.Where(s => s.Topic == "regional_offer" && s.Recipient == "region:" + source && s.SourceMonth == 1))
            Console.WriteLine($"{o.Source} {o.Status} M{o.ReceivedMonth} D{o.Values.N("post_readable_day")} offered {o.Values.N("host_places")} room {o.Values.N("housing_room")}");
        var evidence = batch.Facts["economy"].Single(f => f.Subject == source && f.Topic == "displaced_group_choice");
        var tickets = batch.PostedFlows.Select(id => state.FlowPools[id]).Where(f =>
            f.Origin == source && f.Purpose == "housing_displacement").ToArray();
        Console.WriteLine($"D90 {evidence.S("choice")} target={evidence.S("target")} options={evidence.Refs.Count} " +
            $"demand={evidence.N("demand")} proposed={evidence.N("proposed")} posted={tickets.Sum(t => t.People)}");
        var shelter = batch.Facts["economy"].Single(f => f.Topic == "regional_shelter_balance" && f.Subject == source);
        var exposed = PeopleNatureGroups.FromHousing(batch.Id, shelter).Slices.Single(s => s.Labels["housing"] == "unsheltered");
        if (evidence.N("group_people") != exposed.People || evidence.N("demand") > exposed.People ||
            tickets.Length == 0 || tickets.Sum(t => t.People) > evidence.N("proposed") ||
            tickets.Any(t => t.Status != "in_transit" || t.Destination != evidence.S("target") ||
                !evidence.Refs.Contains(t.Basis) || PeopleNatureGroups.FromTransit(t).People != t.People ||
                ResidentArrivalPresence.Read(state, t.Id, 3) != null ||
                state.SignalPools[t.Basis].Values.N("post_readable_day") > 60))
            throw new Exception("Departure lacked a real invitation or changed the group in custody.");
        if (state.Accounts.Values.Sum(a => a.People + a.Deaths - a.Births) +
            state.FlowPools.Values.Where(t => t.Status == "in_transit" && t.Kind == "migration").Sum(t => t.People) != people)
            throw new Exception("Travelers must leave the resident census.");
        world.AdvanceTo(120);
        var arrived = world.State;
        if (tickets.Any(t => arrived.FlowPools[t.Id].Status != "settled" ||
            ResidentArrivalIntake.OnSettlement(arrived.Batches[4], arrived.FlowPools[t.Id]).People != t.People))
            throw new Exception("Displaced residents failed to reach their host.");
        Console.WriteLine($"D120 {tickets.Sum(t => t.People)} actually settled.");
    }
}
