using MingMo.Core.People.Decisions;
using System.Text.Json;

static class FeedbackChecks
{
    public static void Run()
    {
        var actor = new PersonDecisionContext { ActorId = "a", Address = "person:a", Day = 4,
            Resolution = "resident", Health = new HealthDecisionInput { PerceivedWorkHours = 2 } };
        var initial = new AgendaState { Knowledge = { ["curiosity"] = "seen-wheel" } };
        var concerns = new[] { new PersonalConcern { Id = "learn", Cue = "curiosity", Goal = "pattern", Importance = 7 } };
        KnownMethod Ask(string who) => new KnownMethod { Id = who, Action = "ask", TargetId = who,
            PlaceId = "yard", Effect = "pattern", Hours = 1, SourceId = "met-" + who };
        var repertoire = new[] { Ask("b"), Ask("c") };
        AgendaDecision Decide(AgendaState state) => PersonalAgenda.Think(actor, state, concerns, repertoire);
        var bid = Decide(initial);
        var work = bid.Intent;
        var outcome = new PersonOutcomeEvidence { ActorId = actor.ActorId, IntentId = work.Id,
            AuthorityAddress = "yard", OccurredDay = 4, FactId = "visit", Result = ObservedIntentResult.Failed };
        var note = new DecisionNotice { Id = "reply", Topic = "intent_outcome", Recipient = actor.Address,
            Source = outcome.AuthorityAddress, Status = "received", SentDay = 4, ReceivedDay = 6,
            SubjectId = outcome.FactId, ReferenceId = work.Id };
        actor.Notices = new[] { note };
        AgendaState Read() => PersonalAgenda.Observe(actor, bid.Next, work, outcome);
        actor.Day = 5;
        if (Decide(Read()).Intent.Id != Decide(bid.Next).Intent.Id) throw new Exception("Future reply");
        actor.Day = 6;
        note.ReferenceId = "different";
        if (Decide(Read()).Intent.TargetId != work.TargetId) throw new Exception("Unrelated reply");
        note.ReferenceId = work.Id;
        actor.Notices = new[] { note, new DecisionNotice { Id = "early", Topic = note.Topic,
            Recipient = actor.Address, Source = note.Source, Status = "received", SentDay = 4, ReceivedDay = 5,
            SubjectId = outcome.FactId, ReferenceId = "unrelated" } };
        var learned = Read();
        var saved = JsonSerializer.Deserialize<AgendaState>(JsonSerializer.Serialize(learned));
        var revised = Decide(saved);
        if (revised.Intent.TargetId == work.TargetId || revised.Intent.GoalId != work.GoalId ||
            revised.Intent.Id != Decide(PersonalAgenda.Observe(actor, learned, work, outcome)).Intent.Id ||
            initial.Knowledge.ContainsKey("pattern")) throw new Exception("Failure erased the goal, or replay diverged");
        outcome.Result = ObservedIntentResult.Fulfilled;
        if (Read().Knowledge.ContainsKey("pattern")) throw new Exception("A visit is not proof of learning");
        var pending = Read();
        var confirmation = new DecisionNotice {
            Id = "lesson", Topic = note.Topic, Source = note.Source, Recipient = actor.Address,
            SentDay = 6, ReceivedDay = 7, Status = "received", SubjectId = outcome.FactId,
            ReferenceId = work.Id, Response = "pattern"
        };
        actor.Notices = new[] { note, confirmation, confirmation };
        if (Read().Knowledge.ContainsKey("pattern")) throw new Exception("Future lesson learned");
        actor.Day = 7;
        var after = PersonalAgenda.Observe(actor, pending, work, outcome);
        if (!after.Knowledge.TryGetValue("pattern", out var basis) || basis != "lesson")
            throw new Exception("Action acknowledgement swallowed later evidence or duplicate hid it");
        if (Decide(Read()).Reasons["learn"] != "satisfied" || Decide(Read()).Intent != null)
            throw new Exception("Known success did not retire desire");
        Console.WriteLine("PASS receipt delay, wrong intent, specific failure, persistence, duplicate and success");
    }
}
