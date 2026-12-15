using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class DailyArrivalVerificationChecks
{
    private const string Host = "middle_yangtze";
    private const string Result = "arrival_verification_result";
    private const string Work = "arrival_work_assessment";

    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    internal static void Run(string output)
    {
        void Archive(string name, string save)
        {
            if (output == null) return;
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, name + ".mms"), save);
        }
        var options = new WorldOptions { StartYear = 1640, Seed = 0 };
        options.Parameters[World.DailyPhaseCheckpointOption] = new Record { Numbers = { ["enabled"] = 1 } };
        var live = Game.OpenNew(options);
        live.AdvanceTo(330);
        var closed = live.State;
        var ticket = closed.Batches[7].SettledFlows.Select(id => closed.FlowPools[id]).Single(flow =>
            flow.Kind == "migration" && flow.Destination == Host && flow.Origin == "central_plains");
        string address = "group:arrival/" + Uri.EscapeDataString(ticket.Id);
        bool Same(Record row) => row.S("ticket") == ticket.Id;
        var result = closed.SignalPools.Values.Single(o => o.Topic == Result && Same(o.Values));
        var performed = closed.Batches[11].Facts["arrival_verification_performed"].Single(Same);
        var ordinary = live.Save();
        Archive("D330-pending", ordinary);
        var withheld = Game.Restore(ordinary);
        Check(withheld.Save() == ordinary && ticket.People == 10 && result.Status == "pending" &&
            result.Recipient == address && result.Values.N("sent_day") == 330 &&
            result.Values.N("due_day") == 331 && result.Values.S("verification") == performed.Basis &&
            !live.View(address).Any(o => o.Id == result.Id), "Expected one original completed case and pending mail.");
        withheld.WithholdStatistic(result.Id, "only-this-arrival-verification-receipt");

        var p1 = live.CommitDayPhase(331, "P1", live.DayPhaseToken());
        var pending = live.Save();
        Archive("D331-open", pending);
        live = Game.Restore(pending);
        Check(live.Save() == pending && live.Day == 330 && live.OpenDayPhase == 331 &&
            !live.View(address).Any(o => o.Id == result.Id), "P1 learned today's uncommitted mail.");
        var p2 = live.CommitDayPhase(331, "P2", p1.ResultToken);
        var received = live.Save();
        Archive("D331-delivered", received);
        live = Game.Restore(received);
        Check(live.CommitDayPhase(331, "P2", p1.ResultToken).ResultToken == p2.ResultToken &&
            live.Save() == received, "P2 retry repeated the return.");
        withheld.AdvanceTo(331);
        var contact = ArrivalVerificationContact.Read(live.State, ticket.Id, result.Id);
        Check(contact != null && contact.ReceivedDay == 331 && contact.SentDay == 330 &&
            contact.ReportedPeople == performed.N("people") && contact.Ticket == ticket.Id &&
            live.View(address).Single(o => o.Topic == Result).Id == result.Id &&
            !withheld.View(address).Any(o => o.Topic == Result) &&
            ArrivalVerificationContact.Read(withheld.State, ticket.Id, result.Id) == null,
            "Actual knowledge does not match the delivered case.");
        IEnumerable<Record> WorkRows(WorldState s) => s.Domains["public"].Rows.Where(e =>
            e.Key.StartsWith(Work + "/", StringComparison.Ordinal) && Same(e.Value)).Select(e => e.Value);
        Check(!WorkRows(live.State).Any(), "The actor read a result in its delivery cut.");
        live.AdvanceTo(332);
        withheld.AdvanceTo(332);
        var assessed = WorkRows(live.State).Single();
        Check(assessed.S("receipt") == result.Id && assessed.N("day") == 332 && assessed.N("read_day") == 331 &&
            assessed.N("reported_people") == contact.ReportedPeople && assessed.N("present_lower") == contact.People &&
            assessed.N("unknown_at_arrival") == ticket.People && assessed.N("addressed_offer") == 0 &&
            assessed.S("work_reason") == "no_bound_payee" && assessed.N("application_limit", -1) == 0 &&
            assessed.S("action") == "wait" && !WorkRows(withheld.State).Any(),
            "An arrival or another group's offer became credentials, standing, or paid work.");
        Archive("D332-assessed", live.Save());
        Archive("D332-held", withheld.Save());
        Console.WriteLine($"1640/0 D330 verified {contact.ReportedPeople}, D331 reached, D332 work " +
            $"{assessed.S("work_reason")}, unknown {assessed.N("unknown_at_arrival")}, limit 0. P1/P2 reload stable.");

        Observation[] For(WorldState s, string topic) => s.SignalPools.Values
            .Where(o => o.Topic == topic && Same(o.Values)).ToArray();
        live.AdvanceTo(360);
        withheld.AdvanceTo(360);
        var next = live.State;
        var cut = withheld.State;
        string Offer(WorldState s) => For(s, "arrival_status_review_offer").Single().Id;
        Check(Offer(next) == Offer(cut) && !WorkRows(next).Any() &&
            next.Batches[12].Facts[Work].Count(Same) == 1 &&
            !next.Batches[12].ReachedStatistics.Contains(result.Id) &&
            cut.SignalPools[result.Id].Status == "withheld" && !withheld.View(address).Any(o => o.Topic == Result),
            "Monthly close redelivered, repeated the read, or used the group's inbox to issue a host fact.");
        live.AdvanceTo(390);
        withheld.AdvanceTo(390);
        bool HasRetry(World w) => For(w.State, "arrival_verification_request").Any(o => o.SourceMonth == 13);
        Check(!HasRetry(live) && HasRetry(withheld), "The actual reply did not suppress a redundant petition.");
        live.AdvanceTo(391);
        withheld.AdvanceTo(391);
        var normalRequest = For(live.State, "arrival_status_review_request").Single();
        Check(normalRequest.Values.N("decision_day") == 391 && normalRequest.Values.Refs.Contains(result.Id) &&
            !For(withheld.State, "arrival_status_review_request").Any(),
            "An issued host offer alone was sufficient for a change request.");
        live.AdvanceTo(420);
        withheld.AdvanceTo(420);
        var end = live.State;
        var denied = withheld.State;
        static IEnumerable<Fact> Cases(WorldState s, string topic) => s.Batches.Values.SelectMany(b =>
            b.Facts.GetValueOrDefault(topic) ?? Enumerable.Empty<Fact>());
        Check(Cases(end, "arrival_verification_performed").Count(Same) == 1 &&
            Cases(denied, "arrival_verification_performed").Count(Same) == 1 &&
            Cases(end, "arrival_status_review_performed").Single(Same).N("office_hours") == 1 &&
            !Cases(denied, "arrival_status_review_performed").Any(Same) &&
            end.Batches[14].OfficeHoursUsed[Host] == denied.Batches[14].OfficeHoursUsed[Host] + 1 &&
            live.Conservation().Numbers.SequenceEqual(withheld.Conservation().Numbers),
            "Case resolution did not reconcile with the current shared office allocation.");
        Archive("D420-delivered", live.Save());
        Archive("D420-held", withheld.Save());
        Console.WriteLine("Same D330 save, only receipt withheld. D360 host sends both. D390 retry 0/1, " +
            "D391 change request 1/0, D420 extra office hour 1/0, no duplicate verification or physical delta.");
    }
}
