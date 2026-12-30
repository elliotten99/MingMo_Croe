using MingMo.Core.People.Decisions;

static class KnowledgeChecks
{
    public static void Run()
    {
        var actor = new PersonDecisionContext { ActorId = "a", Address = "person:a", Day = 5,
            Resolution = "resident", Health = new HealthDecisionInput { PerceivedWorkHours = 3 } };
        var repair = new PersonalConcern { Id = "repair", Cue = "net/a:torn", Goal = "net/a:mended", Importance = 8 };
        var methods = new[]
        {
            new KnownMethod { Id = "splice", Action = "splice", TargetId = "net/a", PlaceId = "bank",
                SourceId = "lesson-splice", Hours = 2, Effect = repair.Goal,
                Requires = new[] { "net/a:mesh", "net/a:ends-long" } },
            new KnownMethod { Id = "patch", Action = "patch", TargetId = "net/a", PlaceId = "bank",
                SourceId = "lesson-patch", Hours = 2, Effect = repair.Goal,
                Requires = new[] { "net/a:mesh", "net/a:patch-fits" } },
            new KnownMethod { Id = "measure", Action = "measure", TargetId = "net/a", PlaceId = "bank",
                SourceId = "lesson-measure", Hours = 1, Effect = "net/a:patch-fits",
                Requires = new[] { "net/a:mesh" } }
        };
        AgendaDecision Decide(AgendaState state) => PersonalAgenda.Think(actor, state, new[] { repair }, methods);
        var seen = new AgendaState { Knowledge = {
            [repair.Cue] = "saw-tear", ["net/a:mesh"] = "counted-mesh",
            ["net/a:ends-long"] = "inspected-ends", ["net/b:patch-fits"] = "other-net" } };
        var direct = Decide(seen);
        if (!direct.Plan.SequenceEqual(new[] { "splice" }) || !direct.Basis.Contains("inspected-ends"))
            throw new InvalidOperationException("Known long ends should permit direct splicing");

        seen.Knowledge.Remove("net/a:ends-long");
        var probe = Decide(seen);
        if (!probe.Plan.SequenceEqual(new[] { "measure", "patch" }) || probe.Intent?.WorkHours != 1 ||
            probe.Intent.Action != "measure" || probe.Next.Knowledge.ContainsKey("net/a:patch-fits") ||
            probe.Basis.Contains("other-net") || !probe.Basis.Contains("counted-mesh"))
            throw new InvalidOperationException("A different net or a planned measurement supplied the fit");

        var result = new PersonOutcomeEvidence { ActorId = actor.ActorId, IntentId = probe.Intent.Id,
            AuthorityAddress = "bank", FactId = "measurement", OccurredDay = 5, Result = ObservedIntentResult.Fulfilled };
        actor.Day++;
        actor.Notices = new[] { new DecisionNotice { Id = "fit-confirmed", Topic = "intent_outcome",
            Status = "received", Source = result.AuthorityAddress, SubjectId = result.FactId,
            Recipient = actor.Address, ReferenceId = probe.Intent.Id, SentDay = 5, ReceivedDay = 6,
            Response = "net/a:patch-fits" } };
        var confirmed = PersonalAgenda.Observe(actor, probe.Next, probe.Intent, result);
        var patch = Decide(confirmed);
        if (!patch.Plan.SequenceEqual(new[] { "patch" }) || patch.Intent?.WorkHours != 2 ||
            patch.Intent.GoalId != direct.Intent.GoalId || !patch.Basis.Contains("fit-confirmed") ||
            !patch.Basis.Contains("counted-mesh") || confirmed.Knowledge.ContainsKey(repair.Goal))
            throw new InvalidOperationException("Confirmed fit should remove only the measurement step");

        var other = new PersonDecisionContext { ActorId = "b", Address = "person:b", Day = actor.Day,
            Resolution = actor.Resolution, Health = actor.Health };
        try
        {
            PersonalAgenda.Think(other, confirmed, new[] { repair }, methods);
            throw new InvalidOperationException("Another resident inherited the measured fit");
        }
        catch (ArgumentException) { }
        Console.WriteLine("PASS shared mesh knowledge, alternate repair, measured fit and personal ownership");
    }
}
