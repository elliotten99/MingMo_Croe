using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Nature;

internal static class ArrivalStatusDayChecks
{
    private const string Offer = ArrivalStatusReview.OfferTopic;
    private const string Request = "arrival_status_review_request";
    private const string Result = "arrival_status_review_result";
    private const string Work = "arrival_status_review_performed";

    private static void Require(bool condition, string why)
    {
        if (!condition) throw new InvalidOperationException(why);
    }

    internal static void Run()
    {
        var options = new WorldOptions { StartYear = 1640, Seed = 0 };
        options.Parameters.Add(World.DailyPhaseCheckpointOption, new Record { Numbers = { ["enabled"] = 1 } });
        var world = Game.OpenNew(options, Game.QualificationBaseline);
        world.AdvanceTo(330);
        var start = world.State;
        var ticket = start.FlowPools.Values.Single(t => t.Kind == "migration" && t.SettledMonth == 9 &&
            t.Origin == "nanjing" && t.Destination == "jianghuai");
        string group = "group:arrival/" + Uri.EscapeDataString(ticket.Id);
        Observation Mail(WorldState s, string topic) =>
            s.SignalPools.Values.SingleOrDefault(o => o.Topic == topic && o.Values.S("ticket") == ticket.Id);
        Fact Performed(WorldState s) => s.Batches.Values.SelectMany(b =>
            b.Facts.TryGetValue(Work, out var facts) ? facts : Enumerable.Empty<Fact>())
            .SingleOrDefault(f => f.S("ticket") == ticket.Id);
        var offer = Mail(start, Offer);
        Require(offer?.Status == "pending" && offer.Values.N("sent_day") == 330 &&
            offer.Values.N("due_day") == 331 && offer.Values.N("known_lower") == 11 &&
            offer.Values.N("verified_lower") == 12 && offer.BatchId == start.Batches[11].Id &&
            !world.View(group).Any(o => o.Id == offer.Id), "Lost or prematurely read the first changed bound.");
        var held = Game.Restore(world.Save());
        held.WithholdStatistic(offer.Id, "hold-status-offer");
        held.AdvanceTo(392);
        Require(Mail(held.State, Request) == null && Performed(held.State) == null &&
            !held.View(group).Any(o => o.Topic == Offer), "Withheld offer granted a review.");
        for (int day = 331; day <= 334; day++)
        {
            var token = world.DayPhaseToken();
            var first = world.CommitDayPhase(day, "P1", token);
            world = Game.Restore(world.Save());
            var second = world.CommitDayPhase(day, "P2", first.ResultToken);
            Require(world.CommitDayPhase(day, "P2", first.ResultToken).ResultToken == second.ResultToken,
                "P2 replay changed status correspondence.");
            var s = world.State;
            Require(world.View(group).Single(o => o.Id == offer.Id).Values.N("received_day") == 331,
                "Invalid offer handover.");
            var request = Mail(s, Request);
            if (day == 331) Require(request == null, "Read the new offer in its delivery phase.");
            else Require(request?.Values.S("offer") == offer.Id && request.Values.N("sent_day") == 332 &&
                request.Values.N("decision_day") == 332 && request.Values.N("due_day") == 333 &&
                request.Values.N("received_day") == (day == 332 ? 0 : 333) &&
                (request.Values.S("received_commit") == "") == (day == 332), "Invalid request handover.");
            Require(Performed(s) == null, "An intake spent office hours.");
        }
        world.AdvanceTo(359);
        var prior = world.State;
        var before = ResidentArrivalPresence.ReadClosedDay(prior, ticket.Id, prior.Day, prior.Batches[11].Id);
        world.AdvanceTo(360);
        var completed = world.State;
        var work = Performed(completed);
        var reply = Mail(completed, Result);
        Console.WriteLine($"D330 changed bound 12 to 11, D331 delivered, D332 request, D333 reached. " +
            $"D360 hours={work?.N("office_hours")} confirmed={work?.N("people")} reply={reply?.Status}");
        Require(before?.Lower == 11 && work?.N("evidence_day") == 359 && work.N("people") == before.Lower &&
            ResidentArrivalPresence.Read(completed, ticket.Id, 12)?.Lower == 4,
            "Confused a pre-clearing review with post-migration presence.");
        Require(work?.N("office_hours") == 1 && work.Refs.Contains(Mail(completed, Request).Id) &&
            reply?.Status == "pending" && reply.Values.N("received_day") == 0 &&
            reply.Values.S("received_commit") == "" && reply.Values.S("performed") == work.Basis,
            "Result lost its actual charged work or inherited a delivery.");
        var withheld = Game.Restore(world.Save());
        withheld.WithholdStatistic(reply.Id, "hold-status-result");
        withheld.AdvanceTo(392);
        world.AdvanceTo(392);
        Require(Mail(world.State, Result).Values.N("received_day") == 361 &&
            !withheld.View(group).Any(o => o.Topic == Result) &&
            Performed(withheld.State)?.Basis == work.Basis && Performed(world.State)?.Basis == work.Basis,
            "A withheld reply erased or repeated work.");
    }
}
