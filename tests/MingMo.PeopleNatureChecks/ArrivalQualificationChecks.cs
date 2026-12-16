using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class ArrivalQualificationChecks
{
    static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    internal static void Run(string? archive)
    {
        var state = ArrivalJointPresenceChecks.Case(false);
        var ticket = state.FlowPools["fixture:a"];
        var source = state.Batches[ticket.SettledMonth].Facts[ResidentArrivalPresence.ArrivalGroupTopic]
            .Single(f => f.S("ticket") == ticket.Id);
        source.Text["custody"] = "arrived";
        var batch = state.Batches[state.Month];
        var start = batch.OpeningBalances[ticket.Destination];
        start.Id = ticket.Destination;
        start.MigrationIn = 22;
        start.MigrationOut = 1;
        state.Day = 282;
        var host = new Account { Id = ticket.Destination, People = 20, MigrationIn = 22, MigrationOut = 1, Deaths = 1 };
        host.Numbers["daily_household_day"] = state.Day;
        host.Numbers["daily_household_need"] = host.Numbers["daily_household_consumed"] = 1;
        state.Accounts.Add(host.Id, host);
        ArrivalQualificationEvidence Read(string role) =>
            ArrivalQualificationEvidence.Read(state, ticket.Id, state.Day, batch.Id, role);
        void Record(string label, long count)
        {
            ticket.PeopleGroups[label] = count;
            source.Numbers["qualification/" + label] = count;
        }
        source.Numbers["qualification/qualification_unknown"] = 9;
        Check(Read("clerical").Reason == "no_departure_composition", "Fallback mistaken for a census");
        Record("qualification_unknown", 9);
        Check(Read("qualification_unknown").Reason == "no_requirement" &&
            Read("qualification_unknown").ApplicationLimit == 0, "Unknown requested as a role");
        Check(Read("clerical").Reason == "unknown_arrival_qualification", "Unknown became a rejection");
        ticket.PeopleGroups.Clear();
        source.Numbers.Remove("qualification/qualification_unknown");
        Record("qualified", 9);
        var broad = Read("qualified");
        Check(broad.SourceMode == "qualification_transport" && broad.CarriedLower == 7 &&
            broad.CarriedUpper == 9 && broad.CurrentShift == null && broad.ApplicationLimit == 0 &&
            broad.Reason == "no_bound_shift", "General qualification failed to travel or fabricated a shift");
        Check(Read("clerical").Reason == "qualification_scope_unproven", "Broad qualification promoted");
        ticket.PeopleGroups.Clear();
        source.Numbers.Remove("qualification/qualified");
        Record("other_qualified", 9);
        Check(Read("clerical").Reason == "carried_label_mismatch", "Mutually exclusive role accepted");
        Record("other_qualified", 7);
        Record("clerical", 2);
        var generic = Read("qualified");
        Check(generic.CarriedLower == 7 && generic.CarriedUpper == 9 && generic.ApplicationLimit == 0 &&
            generic.Reason == "no_bound_shift" && generic.CurrentShift == null, "Shared exit or fabricated shift");
        Check(Read("clerical").Reason == "carried_presence_unproven", "Two possible exits ignored");
        Record("other_qualified", 6);
        Record("clerical", 3);
        var office = Read("clerical");
        Check(office.CarriedLower == 1 && office.CarriedUpper == 3 && office.SourceReason == "carried_match" &&
            office.ApplicationLimit == 0, "Carried role is not a current local shift");
        Check(Read("spinning").Reason == "qualification_scope_unproven", "Unsupported profession inferred");
        Console.WriteLine("Controlled: absent / unknown / insufficient scope / exclusive mismatch / uncertain / carried only passed.");
        if (archive == null) return;
        var saved = File.ReadAllText(archive);
        var options = WorldSave.ReadOptions(saved);
        var world = Game.Restore(saved);
        var closed = world.State;
        bool Enabled(string key) => options.Parameters.TryGetValue(key, out var p) && p.N("enabled") == 1;
        Check(world.OpenDayPhase == 0 && closed.Day == 331 && options.StartYear == 1640 && options.Seed == 0 &&
            !Enabled("population_composition") && !Enabled("qualification_transport"), "Wrong frozen ordinary archive");
        var tickets = closed.FlowPools.Values.Where(f => f.Kind == "migration" && f.Status == "settled").ToArray();
        var route = tickets.Single(f => f.Origin == "central_plains" && f.Destination == "middle_yangtze" &&
            f.SettledMonth == 7);
        var reads = tickets.Select(t => ArrivalQualificationEvidence.Read(closed,t.Id,closed.Day,
            closed.Batches[closed.Month].Id,"clerical")).ToArray();
        var arrival = reads.Single(r => r.Presence?.Ticket == route.Id);
        Check(route.StartMonth == 6 && route.People == 10 && arrival.UnknownAtArrival == 10 &&
            arrival.Presence.Lower == 9 && arrival.Presence.Upper == 10 &&
            arrival.SourceReason == "no_departure_composition" && arrival.ApplicationLimit == 0 &&
            tickets.All(t => t.PeopleGroups.Count == 0), "Ordinary custody evidence changed");
        Console.WriteLine($"Ordinary D331: both composition switches off. Settled tickets {tickets.Length}, " +
            $"missing departure partition {reads.Count(r => r.SourceReason == "no_departure_composition")}, " +
            $"unverified {reads.Count(r => r.UnknownAtArrival < 0)}. M6→7 ten unknown, present 9..10, no application.");
    }
}
