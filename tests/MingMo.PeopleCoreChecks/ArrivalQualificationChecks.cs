using MingMo.Core;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Nature;

internal static class ArrivalQualificationChecks
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void CheckOptions()
    {
        var options = new WorldOptions { StartYear = 1640, Seed = 0 };
        const string transport = "qualification_transport";
        var daily = Game.PrepareNewOptions(options);
        var profile = Game.PrepareNewOptions(options, Game.QualificationBaseline);
        Require(!daily.Parameters.ContainsKey(transport) && options.Parameters.Count == 0 &&
            profile.Parameters[transport].N("enabled") == 1 &&
            profile.Parameters[World.DailyHouseholdFoodOption].N("enabled") == 1 &&
            profile.Parameters["earned_livelihood"].N("worker_group_delivery_enabled") == 1,
            "Versioned transport changed another opening or disabled the daily clock.");
        options.Parameters[transport] = new Record { Numbers = { ["enabled"] = 0 } };
        Require(Game.PrepareNewOptions(options, Game.QualificationBaseline).Parameters[transport].N("enabled") == 0,
            "An explicit opt-out was silently lost.");
        options.Parameters["population_composition"] = new Record { Numbers = { ["enabled"] = 1 } };
        options.Parameters.Remove(transport);
        Require(Game.PrepareNewOptions(options, Game.QualificationBaseline).Parameters[transport].N("enabled") == 0,
            "A detailed census was shadowed by general qualification transport.");
        options.Parameters[transport] = new Record { Numbers = { ["enabled"] = 1 } };
        try { Game.PrepareNewOptions(options, Game.QualificationBaseline); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Two competing qualification censuses were accepted.");
    }

    private static long Count(FlowPool flow) => flow.PeopleGroups.GetValueOrDefault("qualified");

    private static IEnumerable<Record> Reads(WorldState state, string ticket) =>
        state.Domains["public"].Rows.Where(p => p.Key.StartsWith("arrival_qualification_contact/", StringComparison.Ordinal)
            && p.Value.S("ticket") == ticket).Select(p => p.Value);

    internal static void Run(string output)
    {
        CheckOptions();
        var options = new WorldOptions { StartYear = 1640, Seed = 0 };
        options.Parameters[World.DailyPhaseCheckpointOption] = new Record { Numbers = { ["enabled"] = 1 } };
        var normal = Game.OpenNew(options, Game.QualificationBaseline);
        normal.AdvanceTo(210);
        var closed = normal.State;
        var flows = closed.FlowPools.Values.Where(f => f.Kind == "migration").ToArray();
        foreach (var region in closed.Batches[7].Regions.Keys)
        {
            var account = closed.Accounts[region];
            Require(account.N("skill_out/qualified") == flows.Where(f => f.Origin == region).Sum(Count) &&
                account.N("skill_in/qualified") == flows.Where(f => f.Destination == region && f.Status == "settled").Sum(Count),
                "Source, transit and destination disagreed over qualification custody.");
        }
        Require(flows.All(f => f.PeopleGroups.Values.Sum() == f.People), "A migration lost its partition.");
        var reports = closed.SignalPools.Values.Where(o => o.Topic == "migration_arrived" && o.SourceMonth == 7 &&
            o.Status == "pending" && o.DueMonth == 8 && o.Values.Refs.Count == 1).OrderBy(o => o.Id, StringComparer.Ordinal).ToList();
        foreach (var entry in reports)
            Console.WriteLine($"D210 {entry.Source} -> {entry.Recipient} people={entry.Values.N("people")} qualified={entry.Values.N("people_group/qualified")}");
        const string recipient = "region:middle_yangtze";
        var report = reports.Single(o => o.Source == "region:southeast" && o.Recipient == recipient);
        var peer = reports.Single(o => o.Source == "region:nanjing" && o.Recipient == recipient);
        var unknown = reports.Single(o => o.Source == "region:southwest" && o.Recipient == "region:sichuan");
        var peerTicket = peer.Values.Refs.Single();
        var unknownTicket = unknown.Values.Refs.Single();
        Require(report.Values.N("sent_day") == 210 && report.Values.N("due_day") == 211 &&
            report.Values.N("people") == 8 && report.Values.N("people_group/qualified") == 1 &&
            peer.Values.N("people_group/qualified") > 0 && unknown.Values.N("people") == 8 &&
            unknown.Values.N("people_group/qualification_unknown") == 8,
            "Expected distinct, naturally settled arrivals and a next-day local handover.");
        var ticket = closed.FlowPools[report.Values.Refs.Single()];
        var source = ArrivalQualificationEvidence.Read(closed, ticket.Id, closed.Day, closed.Batches[7].Id, "qualified");
        Require(source.SourceReason == "carried_match" && source.SourceMode == "qualification_transport" &&
            source.CarriedLower == Count(ticket) && source.CurrentShift == null && source.ApplicationLimit == 0 &&
            !normal.View(report.Recipient).Any(o => o.Id == report.Id), "In-transit evidence created knowledge or a shift.");
        var save = normal.Save();
        if (output != null)
        {
            Directory.CreateDirectory(output);
            using var file = new StreamWriter(new FileStream(Path.Combine(output, "D210-pending.mms"),
                FileMode.CreateNew, FileAccess.Write));
            file.Write(save);
        }
        var held = Game.Restore(save);
        Require(held.Save() == save && Game.ReadBaseline(WorldSave.ReadOptions(save)) == Game.QualificationBaseline,
            "Checkpoint lost the qualification profile or original departure.");
        held.WithholdStatistic(report.Id, "hold-only-qualified-arrival-report");
        var p1 = normal.CommitDayPhase(211, "P1", normal.DayPhaseToken());
        normal = Game.Restore(normal.Save());
        Require(normal.OpenDayPhase == 211 && !normal.View(recipient).Any(o => o.Id == report.Id),
            "A resumed P1 learned an uncommitted local report.");
        var p2 = normal.CommitDayPhase(211, "P2", p1.ResultToken);
        string after = normal.Save();
        normal = Game.Restore(after);
        Require(normal.CommitDayPhase(211, "P2", p1.ResultToken).ResultToken == p2.ResultToken &&
            normal.Save() == after && !Reads(normal.State, ticket.Id).Any() &&
            normal.View(recipient).Single(o => o.Id == report.Id).Values.N("received_day") == 211,
            "A resumed P2 delivered twice, delivered late or read its own result.");
        normal.AdvanceTo(212);
        held.AdvanceTo(212);
        var live = normal.State;
        var other = held.State;
        var row = Reads(live, ticket.Id).Single();
        string destination = ticket.Destination;
        var received = ArrivalQualificationContact.Read(live, ticket.Id, report.Recipient, "qualified");
        Require(received.Reason == "" && row.S("receipt") == report.Id && row.N("reported_lower") == Count(ticket) &&
            row.N("read_day") == 211 && row.N("day") == 212 && !Reads(other, ticket.Id).Any() &&
            !held.View(report.Recipient).Any(o => o.Id == report.Id) &&
            !normal.View("group:arrival/" + Uri.EscapeDataString(ticket.Id)).Any(o => o.Id == report.Id),
            "Knowledge jumped actors, was withheld incorrectly, or used the wrong delivery.");
        foreach (var branch in new[] {live, other})
        {
            var independent = Reads(branch, peerTicket).Single();
            var absent = Reads(branch, unknownTicket).Single();
            Require(independent.S("receipt") == peer.Id && independent.N("reported_lower") == 1 &&
                absent.S("reason") == "unknown_arrival_qualification" &&
                !absent.Numbers.ContainsKey("reported_lower"), "Another case was overwritten or unknown became zero.");
        }
        Console.WriteLine($"D210 {ticket.Origin} pending, D211 P1/P2 + reload, D212 historical={received.ReportedLower} " +
            "held-read=0, Nanjing=1 both, Southwest unknown both.");
        normal.AdvanceTo(240);
        held.AdvanceTo(240);
        live = normal.State;
        other = held.State;
        foreach (var branch in new[] {live, other})
        {
            var month = branch.Batches[8];
            var start = month.OpeningBalances[destination];
            var society = branch.Domains["environment"].Rows["social/" + destination];
            int expected = branch == live ? 1 : 0;
            Require(month.ReachedStatistics.Count(id => id == report.Id) == expected &&
                month.ReachedStatistics.Count(id => id == peer.Id) == 1 &&
                month.Facts["arrival_qualification_contact"].Count(f => f.S("ticket") == ticket.Id) == expected &&
                !Reads(branch, ticket.Id).Any() &&
                branch.SignalPools[report.Id].Values.N("received_day") == expected * 211 &&
                branch.SignalPools[report.Id].Status == (expected == 1 ? "received" : "withheld"),
                "Monthly reporting re-issued a contact, changed its receipt, or exposed a withheld letter.");
            Require(start.N("skill_in/qualified") >= Count(ticket) &&
                society.N("seen_other_qualified_in", -1) == start.N("skill_in/qualified") &&
                month.Regions[destination].QualifiedWorkers == society.N("qualified") &&
                branch.Accounts[destination].QualifiedWorkers == live.Accounts[destination].QualifiedWorkers &&
                branch.Accounts[destination].People == live.Accounts[destination].People,
                "Missing notice erased or added real arrivals or next-period capacity.");
        }
        var regionPlan = live.Batches[8].Regions[destination];
        Console.WriteLine($"D240 receiver={report.Recipient} historical={received.ReportedLower} held-read=0 " +
            $"regional-qualified={regionPlan.QualifiedWorkers} service={regionPlan.QualifiedServiceWorkers} shift=unproved");
    }
}
