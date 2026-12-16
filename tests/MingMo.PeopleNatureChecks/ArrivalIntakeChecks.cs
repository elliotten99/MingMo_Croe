using System.Text.Json;
using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class ArrivalIntakeChecks
{
    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    internal static void Run(string witness)
    {
        using var raw = JsonDocument.Parse(File.ReadAllText(witness));
        var root = raw.RootElement;
        Check(root.GetProperty("rules").GetString() == "c611b3ea62f22cb8f87ebe3391571d250006aec5d9b31dbda4f066308253b058",
            "The original d4f3b644 simulator receipt is required.");
        var experiment = root.GetProperty("experiment");
        Check(experiment.GetProperty("fork").GetInt32() == 150 &&
            experiment.GetProperty("corridor").GetString() == "central_plains:middle_yangtze",
            "The original D150 same-save corridor comparison is required.");
        var options = new JsonSerializerOptions { IncludeFields = true };
        foreach (var (arm, settledMonth, amount, total) in new[] { ("control", 7, 10, 28), ("cut", 8, 5, 5) })
        {
            var path = experiment.GetProperty(arm);
            var ticket = path.GetProperty("relevant").Deserialize<FlowPool[]>(options)!.Single(f =>
                f.Kind == "migration" && f.Status == "settled" && f.Origin == "central_plains" &&
                f.Destination == "middle_yangtze" && f.SettledMonth == settledMonth);
            var actual = path.GetProperty("facts").EnumerateArray().Single(f =>
                f.GetProperty("Month").GetInt32() == settledMonth + 1 &&
                f.GetProperty("Fact").GetProperty("Topic").GetString() == "group_pressure" &&
                f.GetProperty("Fact").GetProperty("Subject").GetString() == ticket.Destination);
            var pressure = actual.GetProperty("Fact").Deserialize<Fact>(options)!;
            string suffix = "/life/" + Uri.EscapeDataString(ticket.Destination) +
                "/arrival/" + Uri.EscapeDataString(ticket.Id);
            string arrivalRef = pressure.Refs.Single(r => r.EndsWith(suffix, StringComparison.Ordinal));
            // The off-line export names the actual settlement cutoff in the
            // pressure reference. This supplies only that exact batch edge.
            var settled = new Batch { Id = arrivalRef[..^suffix.Length], Month = settledMonth,
                SettledFlows = new List<string> { ticket.Id } };
            var next = ResidentArrivalIntake.AtNextCutoff(settled, ticket, settledMonth + 1, pressure);
            Check(ticket.PeopleGroups.Count == 0 && ticket.People == amount &&
                pressure.N("actual_migration_in") == total && pressure.N("newcomers_unassessed") == total &&
                next.EntireTicketInUnassessedIntake && next.ReviewRequestLimit == amount &&
                next.Group.Slices.Sum(s => s.People) == amount &&
                next.Group.Slices.All(s => s.Labels["qualification"] == "qualification_unknown" &&
                    s.Labels["custody"] == "arrived" && s.Labels["host_assessment"] == "unassessed"),
                "Real arrival or membership was misread.");
            pressure.Numbers["newcomers_unassessed"]--;
            var partial = ResidentArrivalIntake.AtNextCutoff(settled, ticket, settledMonth + 1, pressure);
            Check(!partial.EntireTicketInUnassessedIntake &&
                partial.Group.Slices.All(s => !s.Labels.ContainsKey("host_assessment")),
                "A partial district marginal was applied to a ticket.");
            pressure.Numbers["newcomers_unassessed"]++;
            pressure.Refs.Remove(arrivalRef);
            Check(!ResidentArrivalIntake.AtNextCutoff(settled, ticket, settledMonth + 1, pressure)
                .EntireTicketInUnassessedIntake, "Unlinked pressure was applied to a ticket.");
            Console.WriteLine($"{arm} M{settledMonth} actual arrival {amount}; M{settledMonth + 1} local intake {total}; " +
                $"ticket review limit {next.ReviewRequestLimit}; qualification unknown; partial and unlinked host partition rejected");
        }
    }
}
