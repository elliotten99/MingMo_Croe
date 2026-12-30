using MingMo.Core.People.Decisions;

static class IntroductionChecks
{
    public static void Run()
    {
        const string matter = "repair-loom", effect = "loom:technique";
        var a = new ContactParty("a", "person:a", DecisionActorKind.Person);
        var b = new ContactParty("b", "person:b", DecisionActorKind.Person);
        var other = new ContactParty("d", "person:d", DecisionActorKind.Person);
        var introduced = new DecisionReadPoint("town", "intro", 4, 4, DecisionReadPhase.DayClosed);
        var fork = new DecisionReadPoint("town", "alternate", 4, 4, DecisionReadPhase.DayClosed);
        var expired = new DecisionReadPoint("town", "late", 11, 11, DecisionReadPhase.DayClosed);
        var lead = new CommittedDecisionNotice(introduced, new DecisionNotice {
            Id = "recommend-b", Topic = PersonalContacts.LeadTopic, Source = "person:c", Recipient = a.Address,
            SubjectId = b.ActorId, ReferenceId = matter, Response = b.Address, Status = "received",
            SentDay = 3, ReceivedDay = 4, ThroughDay = 10
        });

        CommittedDecisionContext Read(ContactParty who, DecisionReadPoint cut, int day, int hours,
            CommittedDecisionNotice note = null) => DecisionCutoff.Bind(new PersonDecisionContext {
                ActorId = who.ActorId, Address = who.Address, ActorKind = who.Kind, Day = day,
                Resolution = "resident", Health = new HealthDecisionInput { PerceivedWorkHours = hours }
            }, cut, cut, cut.Version > introduced.Version ? new[] { introduced } : Array.Empty<DecisionReadPoint>(),
                note == null ? Array.Empty<CommittedDecisionNotice>() : new[] { note });

        KnownMethod Ask(CommittedDecisionContext observer, ContactParty to, string subject = matter) =>
            PersonalContacts.Ask(observer, to, lead, subject, effect, "yard", 1);
        var informed = Read(a, introduced, 5, 1, lead);
        if (Ask(Read(a, introduced, 5, 1), b) != null || Ask(Read(a, fork, 5, 1, lead), b) != null ||
            Ask(Read(a, expired, 11, 1, lead), b) != null || Ask(informed, other) != null ||
            Ask(informed, b, "buy-loom") != null)
            throw new InvalidOperationException("Unreceived, divergent, expired or unrelated introduction");

        var ask = Ask(informed, b) ?? throw new InvalidOperationException("Missing introduced contact");
        var state = new AgendaState { Owner = a.ActorId, Knowledge = { ["loom:uneven"] = "sample" } };
        var concerns = PersonalAgenda.Notice(state, new[] {
            new PersonalConcern { Id = "craft", Cue = "uneven", Goal = "technique", Importance = 7 }
        });
        if (informed.Think(state, concerns, Array.Empty<KnownMethod>()).Intent != null)
            throw new InvalidOperationException("A concern invented a contact");
        var plan = informed.Think(state, concerns, new[] { ask });
        if (plan.Intent?.TargetId != b.ActorId || plan.Intent.GoalId != effect ||
            !plan.Intent.BasisIds.Contains(lead.Notice.Id) || plan.Next.Knowledge.ContainsKey(effect))
            throw new InvalidOperationException("Introduction must support an enquiry without supplying an answer");

        var privateView = new AgendaState { Knowledge = { ["loom:uneven"] = "their-sample" } };
        foreach (var unavailable in new[] { Read(a, fork, 5, 1, lead), Read(a, expired, 11, 1, lead),
            Read(other, introduced, 5, 1, lead) })
            if (unavailable.Think(privateView, concerns, new[] { ask }).Intent != null)
                throw new InvalidOperationException("A retained suggestion bypassed expiry, ownership or branch checks");
        if (plan.Intent.ThroughDay != 10 || plan.Intent.BusinessKey == lead.Notice.Id)
            throw new InvalidOperationException("The invitation lost its deadline or shared its source key");

        var request = new BilateralRequest(plan.Intent, a, b);
        var arrival = new DecisionReadPoint("town", "request", 5, 5, DecisionReadPhase.P2Committed);
        var letter = new CommittedDecisionNotice(arrival, new DecisionNotice {
            Id = "question", Topic = BilateralContact.RequestTopic, Source = a.Address, Recipient = b.Address,
            SubjectId = request.BusinessKey, ReferenceId = plan.Intent.Id, Status = "received",
            SentDay = 5, ReceivedDay = 5, ThroughDay = plan.Intent.ThroughDay
        });
        var terms = new ResponseTerms { ReplyPlace = "yard", WorkHours = 2, AcceptUtility = 5, RefuseUtility = 1 };
        PersonActionIntent Respond(int hours, CommittedDecisionNotice received) =>
            BilateralContact.Respond(Read(b, arrival, 5, hours, received), request, letter, arrival, terms).Intent;
        if (Respond(2, null) != null) throw new InvalidOperationException("An undelivered question got a reply");
        var yes = Respond(2, letter);
        var no = Respond(1, letter);
        if (yes?.Action != BilateralContact.AcceptAction || no?.Action != BilateralContact.RefuseAction ||
            yes.ActorId != b.ActorId || no.ActorId != b.ActorId || !yes.BasisIds.Contains(letter.Notice.Id) ||
            plan.Next.Knowledge.ContainsKey(effect) || state.Knowledge.ContainsKey(effect))
            throw new InvalidOperationException("The respondent's time governs assent, not the requester's knowledge");
        Console.WriteLine("PASS scoped introduction, evidenced question, independent response and no assumed learning");
    }
}
