using MingMo.Core.People.Decisions;

static class MatterExperienceChecks
{
    public static void Run()
    {
        const string carrier = "zhou", delivery = "zhou:delivered-cloth", repair = "zhou:repaired-cart";
        DecisionReadPoint Cut(int day) => new("town", "close-" + day, day, day, DecisionReadPhase.DayClosed);
        CommittedDecisionContext Reader(int day, params CommittedDecisionNotice[] notices)
        {
            var cut = Cut(day);
            return DecisionCutoff.Bind(new PersonDecisionContext {
                ActorId = "seller", Address = "person:seller", Resolution = "resident", Day = day + 1,
                Health = new HealthDecisionInput { PerceivedWorkHours = 2 }
            }, cut, cut, Enumerable.Range(1, day - 1).Select(Cut), notices);
        }

        var initial = new AgendaState { Owner = "seller", Knowledge = { ["open-orders"] = "ledger" } };
        AgendaDecision CheckOrder(int day, AgendaState state, string effect) => Reader(day).Think(state,
            new[] { new PersonalConcern { Id = effect, Cue = "open-orders", Goal = effect, Importance = 5 } },
            new[] { new KnownMethod { Id = "check-" + effect, SourceId = "ledger", Action = "check-order",
                TargetId = carrier, PlaceId = "market", Hours = 1, Effect = effect } });

        // Both orders were fulfilled in every comparison. Only the seller's
        // received confirmations vary at the same decision cut.
        var cart = CheckOrder(1, initial, repair);
        var cloth = CheckOrder(2, cart.Next, delivery);
        PersonOutcomeEvidence Outcome(AgendaDecision bid) => new() {
            ActorId = "seller", IntentId = bid.Intent.Id, FactId = "order-" + bid.Intent.GoalId,
            AuthorityAddress = "market", OccurredDay = bid.Intent.CreatedDay, Result = ObservedIntentResult.Fulfilled
        };
        CommittedDecisionNotice Receipt(AgendaDecision bid) => new(Cut(4), new DecisionNotice {
            Id = "confirmed-" + bid.Intent.GoalId, Topic = "intent_outcome", Source = "market",
            Recipient = "person:seller", SentDay = bid.Intent.CreatedDay, ReceivedDay = 4, Status = "received",
            ReferenceId = bid.Intent.Id, SubjectId = Outcome(bid).FactId, Response = bid.Intent.GoalId
        });
        var goal = new PersonalConcern { Id = "next-order", Cue = "open-orders", Goal = "new-load:requested", Importance = 8 };
        var ask = new KnownMethod { Id = "ask-zhou", Action = "request-carriage", SourceId = "ledger",
            TargetId = carrier, PlaceId = "market", Hours = 1, Requires = new[] { delivery }, Effect = goal.Goal };
        AgendaDecision Consider(params CommittedDecisionNotice[] notices)
        {
            var reader = Reader(5, notices);
            var known = reader.ObserveAgenda(cloth.Next, cart.Intent, Outcome(cart));
            known = reader.ObserveAgenda(known, cloth.Intent, Outcome(cloth));
            return reader.Think(known, new[] { goal }, new[] { ask });
        }

        var unseen = Consider();
        var unrelated = Consider(Receipt(cart));
        if (unseen.Intent != null || unrelated.Intent != null || unseen.Reasons[goal.Id] != "no_method" ||
            unrelated.Reasons[goal.Id] != "no_method" || !unrelated.Next.Knowledge.ContainsKey(repair) ||
            unrelated.Next.Knowledge.ContainsKey(delivery))
            throw new Exception("A hidden delivery or unrelated repair opened the carriage request");
        var relevant = Consider(Receipt(cloth));
        if (relevant.Intent?.TargetId != carrier || !relevant.Basis.Contains(Receipt(cloth).Notice.Id) ||
            relevant.Next.Knowledge.ContainsKey(goal.Goal))
            throw new Exception("Relevant experience must support a request without completing it");

        ask.ConsentAddress = "person:zhou";
        ask.ConsentSubjectId = "new-load";
        var unsigned = Consider(Receipt(cloth));
        if (unsigned.Intent != null || unsigned.Reasons[goal.Id] != "unavailable")
            throw new Exception("A past delivery granted consent for a different load");
        Console.WriteLine("PASS prior performance requires personal receipt and the same matter, never new consent");
    }
}
