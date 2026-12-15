using MingMo.Core;
using MingMo.Core.People.Nature;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;

internal static class ArrivalDayEvidenceChecks
{
    private static void Check(bool ok, string error)
    {
        if (!ok) throw new InvalidOperationException(error);
    }

    internal static void Run(string? archive)
    {
        var state = ArrivalJointPresenceChecks.Case(false);
        var ticket = state.FlowPools["fixture:a"];
        var region = ticket.Destination;
        var source = state.Batches[ticket.SettledMonth].Facts[ResidentArrivalPresence.ArrivalGroupTopic]
            .Single(f => f.S("ticket") == ticket.Id);
        source.Text["custody"] = "arrived";
        var batch = state.Batches[state.Month];
        var start = batch.OpeningBalances[region];
        start.Id = region;
        start.MigrationIn = 22;
        start.MigrationOut = 1;
        state.Day = 282;
        var account = new Account { Id = region, People = 20, MigrationIn = 22, MigrationOut = 1, Deaths = 1 };
        account.Numbers["daily_household_day"] = state.Day;
        account.Numbers["daily_household_need"] = account.Numbers["daily_household_consumed"] = 1;
        state.Accounts.Add(region, account);
        ArrivalDayEvidence Read() => ArrivalDayEvidence.Read(state, ticket.Id, state.Day, batch.Id);
        Check(Read().UnknownAtArrival == -1 && Read().Reason == "no_group_composition",
            "Missing original composition was treated as an observed zero.");
        source.Numbers["qualification/qualification_unknown"] = ticket.People;
        var unknown = Read();
        Check(unknown.UnknownAtArrival == 9 && unknown.Presence.Lower == 7 &&
            unknown.Reason == "unknown_arrival_qualification" && unknown.CurrentShift == null &&
            unknown.CarriedUpper("clerical") == 0 && unknown.ApplicationLimit == 0,
            "Unknown qualification was upgraded to a local skill or standing.");

        // A different, explicitly composed source. Arrival report and ticket
        // must agree on each category, not merely their unchanged total.
        ticket.PeopleGroups["clerical"] = 4;
        ticket.PeopleGroups["other_qualified"] = 5;
        source.Numbers.Remove("qualification/qualification_unknown");
        source.Numbers["qualification/clerical"] = 5;
        source.Numbers["qualification/other_qualified"] = 4;
        Check(Read().Reason == "no_group_composition", "Incorrect label counts passed on equal totals.");
        source.Numbers["qualification/clerical"] = 4;
        source.Numbers["qualification/other_qualified"] = 5;
        var known = Read();
        Check(known.CarriedLower("clerical") == 2 && known.CarriedUpper("clerical") == 4 &&
            known.CarriedLower("other_qualified") == 3 &&
            known.CarriedUnion("clerical", "other_qualified", "clerical") == (7L, 9L) &&
            known.Reason == "no_current_recognition" && known.CurrentShift == null,
            "Anonymous departures were assigned to both categories, or historical skills granted authority.");
        var old = ResidentArrivalIntake.OnSettlement(state.Batches[ticket.SettledMonth], ticket);
        var attempt = ArrivalDayEvidence.ReadForShift(state, ticket.Id, state.Day, batch.Id, "case", "clerical", old);
        Check(attempt.CurrentShift == null && attempt.ApplicationLimit == 0,
            "Historical arrival alone created a current shift.");
        account.People--;
        account.Deaths++;
        Check(Read().CarriedUnion("other_qualified", "clerical") == (6L, 9L) &&
            known.CarriedLower("clerical") == 2 && unknown.UnknownAtArrival == 9,
            "New loss charged more than once or changed a previous read.");
        Check(ArrivalDayEvidence.Read(state, ticket.Id, state.Day, "other").Reason == "no_verified_day",
            "Cross-cutoff receipt accepted.");
        Console.WriteLine("Controlled: source missing/contradictory rejected; 9 unknown still unknown. Labels 4/5 after two possible exits: 2..4 and 3..5, joint 7..9, then 6..9. No local qualification or shift.");

        if (archive == null) return;
        var saved = File.ReadAllText(archive);
        var world = Game.Restore(saved);
        var closed = world.State;
        const string host = "middle_yangtze", origin = "central_plains";
        Check(world.OpenDayPhase == 0 && (closed.Day == 240 || closed.Day == 331),
            "Expected a closed D240 corridor archive or D331 delivered archive.");
        FlowPool arrival;
        ArrivalVerificationContact? contact = null;
        if (closed.Day == 331)
        {
            var options = WorldSave.ReadOptions(saved);
            Check(options.StartYear == 1640 && options.Seed == 0 && closed.Month == 11, "Wrong ordinary start or cutoff.");
            // Several tickets can receive replies from the same office today.
            // Identify the unique delivered result on this route first, then
            // check its ticket chronology independently of the D240 archive.
            var receipt = closed.SignalPools.Values.Single(o => o.Topic == ArrivalVerification.ResultTopic &&
                o.Status == "received" && o.Source == "region:" + host && o.Values.N("received_day") == 331 &&
                closed.FlowPools.TryGetValue(o.Values.S("ticket"), out var route) &&
                route.Origin == origin && route.Destination == host &&
                o.Recipient == "group:arrival/" + Uri.EscapeDataString(route.Id));
            arrival = closed.FlowPools[receipt.Values.S("ticket")];
            contact = ArrivalVerificationContact.Read(closed, arrival.Id, receipt.Id);
            Check(contact != null && contact.Receipt == receipt.Id && contact.Ticket == arrival.Id &&
                contact.Region == host && contact.SentDay == 330 && receipt.Values.N("due_day") == 331 &&
                contact.ReceivedDay == 331 && contact.VerifiedDay == 331 && contact.ReportedPeople == 9 &&
                contact.People == 9 && arrival.SettledMonth == 7,
                "D331 receipt, actual verification or M7 ticket mismatch.");
        }
        else
        {
            Check(closed.Month == 8, "Wrong D240 cutoff.");
            arrival = closed.FlowPools.Values.Single(f => f.Kind == "migration" &&
                f.Origin == origin && f.Destination == host && f.SettledMonth == 8);
        }
        Check(arrival.Kind == "migration" && arrival.Status == "settled" && arrival.People == 10 &&
            arrival.Origin == origin && arrival.Destination == host &&
            closed.Batches[arrival.SettledMonth].SettledFlows.Count(id => id == arrival.Id) == 1,
            "Expected the settled ten-person central plains arrival.");
        var evidence = ArrivalDayEvidence.Read(closed, arrival.Id, closed.Day, closed.Batches[closed.Month].Id);
        Check(evidence.UnknownAtArrival == 10 && evidence.CurrentShift == null && evidence.ApplicationLimit == 0 &&
            evidence.Reason == "unknown_arrival_qualification" && evidence.Presence.VerifiedDay == closed.Day &&
            evidence.Presence.Ticket == arrival.Id && evidence.Presence.Upper == 10 &&
            evidence.Presence.Lower == (closed.Day == 331 ? 9 : 10) &&
            (contact == null || evidence.Presence.Group == contact.Group),
            "Ordinary presence, identity or unknown qualification changed.");
        Console.WriteLine($"Ordinary D{closed.Day} {arrival.Id}: source unknown {evidence.UnknownAtArrival}, " +
            $"present {evidence.Presence.Lower}..{evidence.Presence.Upper}, application {evidence.ApplicationLimit}, {evidence.Reason}.");
    }
}
