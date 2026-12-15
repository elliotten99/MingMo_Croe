using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MingMo.Core;

internal static class ClericalArrivalShortChecks
{
    const string Origin = "jianghuai", Host = "nanjing";
    const int EndMonth = 12;

    static WorldOptions Options(long originClerical)
    {
        // Match the archived seed-27 control, including the original office
        // entry. Both arms retain the same staff/authority rules and cash.
        var options = RegisterRoleChecks.Options(false);
        options.Seed = 27;
        var composition = options.Parameters["population_composition"];
        composition.Numbers["systematic_migration_sampling"] = 1;
        composition.Numbers["initial_clerical/" + Host] = 1;
        composition.Numbers["initial_clerical/" + Origin] = originClerical;
        return options;
    }

    static bool Candidate(FlowPool flow) => flow.Kind == "migration" &&
        flow.Origin == Origin && flow.Destination == Host && flow.Status == "settled";

    static object Cut(Account a) => new
    {
        a.People, a.Silver, a.MigrationIn, a.MigrationOut, a.ClericalServiceWorkers, a.QualifiedServiceWorkers,
        clericalIn = a.N("skill_in/clerical"), qualifiedIn = a.N("skill_in/other_qualified"),
        clericalOut = a.N("skill_out/clerical"), qualifiedOut = a.N("skill_out/other_qualified")
    };

    static (WorldState state,object trace,string save) Observe(WorldOptions options)
    {
        var world = Game.Open(options);
        var frames = new List<object>();
        for (int month = 6; month <= EndMonth; month++)
        {
            world.AdvanceTo(month * 30);
            var state = world.State;
            var batch = state.Batches[month];
            var facts = batch.Facts["public"].Where(f => f.Subject == Host).ToArray();
            frames.Add(new
            {
                month, batch = batch.Id, sourceOpening = Cut(batch.OpeningBalances[Origin]),
                sourceClosing = Cut(state.Accounts[Origin]), hostOpening = Cut(batch.OpeningBalances[Host]),
                hostClosing = Cut(state.Accounts[Host]), sourceGroup = batch.Regions[Origin].ResidentGroups,
                hostGroup = batch.Regions[Host].ResidentGroups, officeHours = batch.OfficeHoursUsed.GetValueOrDefault(Host),
                clericalHours = batch.ClericalHoursUsed.GetValueOrDefault(Host), facts,
                settlementFacts = batch.Facts.GetValueOrDefault("settlement", new List<Fact>())
                    .Where(f => f.Subject == Host).ToArray(),
                outgoingSourcePeople = batch.PostedFlows.Select(id => state.FlowPools[id])
                    .Where(f => f.Origin == Origin && f.Kind == "migration").ToArray(),
                arrivingHostPeople = batch.SettledFlows.Select(id => state.FlowPools[id])
                    .Where(f => f.Destination == Host && f.Kind == "migration").ToArray()
            });
        }

        var end = world.State;
        var funds = end.FlowPools.Values.Where(f => f.Kind == "investment" && f.Destination == Host
            && (f.Purpose == "register_review" || f.Purpose == "commission_review")).ToArray();
        var trace = new
        {
            options, funds, frames, state = world.StateHash(),
            moves = end.FlowPools.Values.Where(Candidate).ToArray(),
            receipts = end.SignalPools.Values.Where(o => o.Recipient == "region:" + Host &&
                (o.Topic == "migration_arrived" || o.Topic == "investment_settled")).ToArray(),
            petitions = end.SignalPools.Values.Where(o => o.Source == "region:" + Host && o.Recipient == "polity:ming"
                && o.Topic == "regional_register_petition").ToArray()
        };
        return (end,trace,world.Save());
    }

    static void CheckTicket(WorldState state, FlowPool ticket)
    {
        if (!state.Batches[ticket.StartMonth].PostedFlows.Contains(ticket.Id)
            || !state.Batches[ticket.SettledMonth].SettledFlows.Contains(ticket.Id)
            || ticket.PeopleGroups.Values.Sum() != ticket.People)
            throw new InvalidOperationException("Ticket must account for its actual departure and arrival.");
        foreach (var group in ticket.PeopleGroups)
        {
            if (state.Accounts[Origin].N("skill_out/" + group.Key) < group.Value
                || state.Accounts[Host].N("skill_in/" + group.Key) < group.Value)
                throw new InvalidOperationException("The carried qualification is missing from an original population account.");
        }
    }

    internal static void Run(string directory)
    {
        var low = Observe(Options(0));
        var high = Observe(Options(24));
        var matches = low.state.FlowPools.Values.Where(Candidate).Select(flow =>
            (low:flow,high:high.state.FlowPools.GetValueOrDefault(flow.Id)))
            .Where(pair => pair.high != null && Candidate(pair.high) && pair.low.People == pair.high.People
                && pair.low.StartMonth == pair.high.StartMonth && pair.low.SettledMonth == pair.high.SettledMonth).ToArray();
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "low.mms"), low.save);
        File.WriteAllText(Path.Combine(directory, "high.mms"), high.save);
        var result = new
        {
            rules = SourceIdentity.Sha256, endMonth = EndMonth, low = low.trace, high = high.trace,
            sameLandedTickets = matches.Select(pair => new { pair.low, pair.high }),
            scope = "opening clerical composition only; matched actual arrivals, no attribution to a natural person"
        };
        File.WriteAllText(Path.Combine(directory, "receipt.json"),
            JsonSerializer.Serialize(result, new JsonSerializerOptions { IncludeFields = true, WriteIndented = true }));
        foreach (var pair in matches)
        {
            CheckTicket(low.state,pair.low);
            CheckTicket(high.state,pair.high);
        }
        Console.WriteLine($"P08 seed27 at M{EndMonth}: matching landed flows {matches.Length}; see actual work and payments in receipt.json.");
    }
}
