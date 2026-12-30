using MingMo.Core.People.Decisions;

static class PrivateThoughtChecks
{
    public static void Run()
    {
        var actor = new PersonDecisionContext { ActorId = "a", Address = "person:a", Day = 9,
            Resolution = "resident", Health = new HealthDecisionInput { PerceivedWorkHours = 1 } };
        var interests = new[]
        {
            new PersonalConcern { Id = "compare", Cue = "unfamiliar", Goal = "identified", Importance = 1, Hesitation = 1 },
            new PersonalConcern { Id = "trace", Cue = "curved-stroke", Goal = "rehearsed", Importance = 1 }
        };
        var methods = new[]
        {
            new KnownMethod { Id = "recall", Action = "compare_from_memory", TargetId = "glyph/east",
                SourceId = "old-reading", PlaceId = "home", Hours = 1, Effect = "glyph/east:identified" },
            new KnownMethod { Id = "finger", Action = "trace_in_air", TargetId = "glyph/east",
                SourceId = "prior-practice", PlaceId = "home", Hours = 1, Effect = "glyph/east:rehearsed" }
        };
        var seen = new AgendaState { Owner = actor.ActorId, Knowledge = { ["glyph/east:unfamiliar"] = "saw-glyph" } };
        AgendaDecision Think() => PersonalAgenda.Think(actor, seen, PersonalAgenda.Notice(seen, interests), methods);

        var idle = Think();
        if (idle.Reasons.Count != 1 || idle.Reasons["compare:glyph/east"] != "deferred" ||
            idle.Intent != null || idle.Plan.Count != 0 || idle.Next.PendingEffects.Count != 0)
            throw new InvalidOperationException("Noticing an unfamiliar character forced action despite hesitation");

        // Same reader and hour. Only the observation of a particular stroke changes.
        seen.Knowledge["glyph/east:curved-stroke"] = "noticed-curve";
        var privatePractice = Think();
        if (privatePractice.Intent?.Action != "trace_in_air" || privatePractice.Intent.WorkHours != 1 ||
            privatePractice.Intent.PlaceId != "home" || !privatePractice.Basis.Contains("noticed-curve") ||
            !privatePractice.Next.WaitingSince.ContainsKey("compare:glyph/east") ||
            privatePractice.Next.Knowledge.ContainsKey("glyph/east:rehearsed") ||
            privatePractice.Next.Knowledge.ContainsKey("glyph/east:identified"))
            throw new InvalidOperationException("Private practice should leave identification open and prove no result");
        Console.WriteLine("PASS curiosity can stop at a thought or prompt a private practice proposal");
    }
}
