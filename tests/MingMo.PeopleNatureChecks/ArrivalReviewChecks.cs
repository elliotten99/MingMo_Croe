using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class ArrivalReviewChecks
{
    private const string Ticket = "fixture:arrival", Region = "middle_yangtze", Origin = "central_plains";

    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    internal static void Run()
    {
        // Authored records exercise exactly the NativeParticipantEvidence and
        // committed-cut contracts. The reference fixture awards no services.
        var state = ArrivalPresenceChecks.Case(false);
        state.Day = 240;
        state.Accounts[Region] = new Account { Id = Region, Location = Region, People = 31, Grain = 12 };
        state.Accounts[Origin] = new Account { Id = Origin, Location = Origin, People = 20 };
        var present = ResidentArrivalPresence.Read(state, Ticket, 8)!;
        var arrival = new Observation {
            Id = "fixture:host-arrival", Topic = "migration_arrived", BatchId = state.Batches[7].Id,
            Source = "region:" + Origin, Recipient = "region:" + Region, Status = "received",
            SourceMonth = 7, DueMonth = 8, ReceivedMonth = 8
        };
        arrival.Values.Text["origin"] = Origin;
        arrival.Values.Text["destination"] = Region;
        arrival.Values.Numbers["people"] = 10;
        arrival.Values.Refs.Add(Ticket);
        state.SignalPools.Add(arrival.Id, arrival);
        var request = new Observation {
            Id = "fixture:local-request", Topic = ResidentArrivalReview.RequestTopic, BatchId = state.Batches[7].Id,
            Source = "group:arrival/" + Uri.EscapeDataString(Ticket), Recipient = "region:" + Region,
            Status = "received", SourceMonth = 7, DueMonth = 8, ReceivedMonth = 8
        };
        var terms = request.Values;
        terms.Text["ticket"] = Ticket;
        terms.Text["group"] = present.Group;
        terms.Text["region"] = Region;
        terms.Text["business_key"] = Ticket;
        terms.Text["observation_key"] = Ticket;
        terms.Text["encounter"] = "fixture:group-acknowledged-contact";
        terms.Text["intent"] = "fixture:bounded-action";
        terms.Numbers["people"] = 10;
        terms.Numbers["through_month"] = 8;
        terms.Refs.AddRange(new[] { Ticket, terms.S("encounter") });
        state.SignalPools.Add(request.Id, request);
        state.Batches[8].ReachedStatistics.Add(request.Id);

        ArrivalReviewConfirmation? Read() => ResidentArrivalReview.Verify(state, present, request, arrival.Id);
        var accepted = Read();
        Check(accepted != null && accepted.Group == present.Group && accepted.Ticket == Ticket && accepted.Region == Region &&
            accepted.People == 6 && present.Upper == 10 && accepted.Request == request.Id &&
            accepted.Encounter == terms.S("encounter") && accepted.HostArrivalNotice == arrival.Id,
            "The review must use the real same-ticket local application and known remaining lower bound.");
        Check(Read()?.Ticket == accepted!.Ticket && state.Accounts[Region].People == 31 && state.Accounts[Region].Grain == 12,
            "Re-reading a passive review changed population, food or its stable case key.");

        request.Status = "pending";
        Check(Read() == null, "A pending request was accepted.");
        request.Status = "received";
        terms.Text["encounter"] = "";
        Check(Read() == null, "An application without its own local contact was accepted.");
        terms.Text["encounter"] = "fixture:invented-but-not-in-archive-reference";
        Check(Read() == null, "An arbitrary encounter string replaced the committed contact reference.");
        terms.Text["encounter"] = "fixture:group-acknowledged-contact";
        state.Batches[8].ReachedStatistics.Remove(request.Id);
        Check(Read() == null, "The actual archive reached receipt wasn't required.");
        state.Batches[8].ReachedStatistics.Add(request.Id);
        terms.Numbers["through_month"] = 7;
        Check(Read() == null, "An expired request was accepted.");
        terms.Numbers["through_month"] = 8;
        terms.Text["group"] = "other-group";
        Check(Read() == null, "An unrelated group used the arrival.");
        terms.Text["group"] = present.Group;
        arrival.Recipient = "region:" + Origin;
        Check(Read() == null, "The originating region's copy verified local reception.");
        arrival.Recipient = "region:" + Region;
        arrival.Values.Refs.Clear();
        Check(Read() == null, "A district-only intake report verified a ticket.");
        arrival.Values.Refs.Add(Ticket);
        state.SignalPools.Remove(request.Id);
        Check(Read() == null, "An uncommitted request verified a ticket.");
        state.SignalPools.Add(request.Id, request);
        state.Batches[8].Id = "other-branch-cutoff";
        Check(Read() == null, "A different branch's same-month presence allowed approval.");
        Console.WriteLine("Requested 10, original ticket 10, current bounds 6..10, confirmed 6; no resource or population change.");
        Console.WriteLine("Pending or unbacked delivery, missing or arbitrary encounter, expiry, wrong group, host mismatch, unlinked notice, absent archive and stale branch all refused.");
    }
}
