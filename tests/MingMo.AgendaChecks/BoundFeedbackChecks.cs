using MingMo.Core.People.Decisions;

static class BoundFeedbackChecks
{
    public static void Run()
    {
        DecisionReadPoint Cut(int day, string branch = "main") =>
            new("village", branch + "/" + day, day, day, DecisionReadPhase.DayClosed);
        CommittedDecisionContext Bind(DecisionReadPoint cut, DecisionReadPoint[] ancestors,
            params CommittedDecisionNotice[] receipts) => DecisionCutoff.Bind(new PersonDecisionContext {
                ActorId = "pupil", Address = "person:pupil", Resolution = "resident", Day = cut.Day + 1,
                Health = new HealthDecisionInput { PerceivedWorkHours = 2 }
            }, cut, cut, ancestors, receipts);

        var origin = Cut(3);
        var initial = new AgendaState { Owner = "pupil", Knowledge = { ["uneven"] = "saw-warp" } };
        var concerns = new[] { new PersonalConcern { Id = "learn", Cue = "uneven", Goal = "pattern", Importance = 5 } };
        var methods = new[] { new KnownMethod { Id = "inspect", Action = "inspect", TargetId = "loom",
            PlaceId = "yard", Hours = 1, SourceId = "seen-loom", Effect = "pattern" } };
        var bid = Bind(origin, Array.Empty<DecisionReadPoint>()).Think(initial, concerns, methods);
        var intent = bid.Intent ?? throw new Exception("Expected a committed inspection proposal");
        if (intent.ReadAt?.CommitId != origin.CommitId || bid.Next.Knowledge.ContainsKey("pattern"))
            throw new Exception("Proposal lost its origin or taught the pattern before inspection");

        var outcome = new PersonOutcomeEvidence { ActorId = "pupil", IntentId = intent.Id, OccurredDay = 4,
            FactId = "inspection", AuthorityAddress = "yard", Result = ObservedIntentResult.Fulfilled };
        var delivery = Cut(6);
        CommittedDecisionNotice Reply(string recipient = "person:pupil", string response = "pattern") =>
            new(delivery, new DecisionNotice { Id = "lesson", Source = "yard", Recipient = recipient,
                SentDay = 4, ReceivedDay = 6, Status = "received", Topic = "intent_outcome",
                SubjectId = outcome.FactId, ReferenceId = intent.Id, Response = response });
        void Unknown(CommittedDecisionContext reader, string reason)
        {
            var state = reader.ObserveAgenda(bid.Next, intent, outcome);
            if (state.Knowledge.ContainsKey("pattern") || !state.PendingEffects.ContainsKey(intent.Id))
                throw new Exception(reason);
        }

        var today = Cut(7);
        var lineage = new[] { origin, delivery };
        Unknown(Bind(Cut(5), new[] { origin }, Reply()), "Uncommitted delivery leaked into the previous close");
        Unknown(Bind(today, new[] { Cut(3, "other"), delivery }, Reply()), "Intent crossed a divergent origin");
        Unknown(Bind(today, new[] { origin, Cut(6, "other") }, Reply()), "Receipt crossed a divergent delivery");
        Unknown(Bind(today, lineage, Reply("person:other")), "Another resident's reply supplied knowledge");
        Unknown(Bind(today, lineage, Reply(response: "visited")), "Attendance certified an unreported effect");

        var reader = Bind(today, lineage, Reply());
        var learned = reader.ObserveAgenda(bid.Next, intent, outcome);
        if (!learned.Knowledge.TryGetValue("pattern", out var proof) || proof != "lesson" ||
            learned.PendingEffects.ContainsKey(intent.Id) || reader.Think(learned, concerns, methods).Intent != null)
            throw new Exception("A matching committed lesson did not satisfy its goal");
        Console.WriteLine("PASS committed agenda origin, delivery branch, recipient and explicit learned effect");
    }
}
