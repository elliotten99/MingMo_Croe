using MingMo.Core.People.Decisions;

static class ScopedJudgmentChecks
{
    public static void Run()
    {
        var prior = new KnownRelationship { ActorId = "pupil", TargetId = "master", BasisId = "old-account" };
        var actor = new PersonDecisionContext {
            ActorId = prior.ActorId, Address = "person:pupil", Day = 8, Resolution = "resident",
            Health = new HealthDecisionInput { PerceivedWorkHours = 2 }, RiskAversion = 2,
            Relationships = new[] { prior }
        };
        var state = new AgendaState { Owner = actor.ActorId, Knowledge = { ["uneven"] = "cloth-sample" } };
        var goal = new PersonalConcern { Id = "learn", Cue = "uneven", Goal = "technique", Importance = 5 };
        var visit = new KnownMethod { Id = "consult", SourceId = "known-address", Action = "ask",
            TargetId = prior.TargetId, PlaceId = "shop", Hours = 1, Risk = 5, Effect = goal.Goal };
        AgendaDecision Think(int trust)
        {
            prior.Trust = trust;
            return PersonalAgenda.Think(actor, state, new[] { goal }, new[] { visit });
        }

        // Same person, different matter. Unscoped trust of +8 would turn
        // the perceived loss of 5 into a gain if added to this proposal.
        foreach (int trust in new[] { 0, 8 })
        {
            var risky = Think(trust);
            if (risky.Intent != null || risky.Reasons[goal.Id] != "deferred" || risky.Basis.Contains(prior.BasisId))
                throw new Exception("An unrelated account made an otherwise unattractive visit worthwhile");
        }

        visit.Risk = 1;
        var neutral = Think(0);
        var wary = Think(-8);
        if (neutral.Intent == null || wary.Intent?.Id != neutral.Intent.Id ||
            !neutral.Basis.Contains(visit.SourceId) || !wary.Basis.Contains(visit.SourceId) ||
            neutral.Basis.Contains(prior.BasisId) || wary.Basis.Contains(prior.BasisId) ||
            neutral.Intent.BasisIds.Contains(prior.BasisId) || wary.Intent.BasisIds.Contains(prior.BasisId))
            throw new Exception("Unscoped distrust blocked a visit or entered its evidence");
        Console.WriteLine("PASS unrelated trust neither tips the agenda decision nor supplies its basis");
    }
}
