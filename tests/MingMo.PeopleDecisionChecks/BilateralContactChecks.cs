using System;
using System.Linq;
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.People.Decisions;

internal static class BilateralContactChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var a = new ContactParty("a", "person:a", DecisionActorKind.Person);
        var b = new ContactParty("b", "person:b", DecisionActorKind.Person);
        var first = Stamp(44);
        var receivedRequest = Stamp(46);
        var emittedReply = Stamp(47);
        var receivedReply = Stamp(48);
        var didWork = Stamp(49);
        var receivedPerformance = Stamp(50);
        var original = Choice(a, first, 45, 8).Select(first, new[] { Option("ask", "b", 12) }).Intent;
        var request = new BilateralRequest(original, a, b);
        var letter = Note(receivedRequest, "issued", a.Address, b.Address, BilateralContact.RequestTopic,
            request.BusinessKey, original.Id, 45);
        var terms = new ResponseTerms { ReplyPlace = "same-town", WorkHours = 6, AcceptUtility = 6, RefuseUtility = 1 };
        var waitingReceiver = Choice(b, receivedRequest, 47, 8, new[] { first });
        check(BilateralContact.Respond(waitingReceiver, request, letter, receivedRequest, terms).Intent == null,
            "same-place presence and unreceived request do not imply a reply or consent");
        var officeLetter = Note(receivedRequest, "office-told", a.Address, "region:same-town",
            BilateralContact.RequestTopic, request.BusinessKey, original.Id, 45);
        check(BilateralContact.Respond(Choice(b, receivedRequest, 47, 8, new[] { first }, officeLetter),
            request, officeLetter, receivedRequest, terms).Intent == null,
            "a district or office message cannot act as the person's private request");
        var willingReceiver = Choice(b, receivedRequest, 47, 8, new[] { first }, letter);
        var busyReceiver = Choice(b, receivedRequest, 47, 2, new[] { first }, letter);
        var yes = BilateralContact.Respond(willingReceiver, request, letter, receivedRequest, terms).Intent;
        var no = BilateralContact.Respond(busyReceiver, request, letter, receivedRequest, terms).Intent;
        check(yes?.Action == BilateralContact.AcceptAction && no?.Action == BilateralContact.RefuseAction &&
            yes.ActorId == b.ActorId && no.ActorId == b.ActorId && no.BusinessKey == request.BusinessKey,
            "the receiver with time accepts, while the same request at the same cut can be independently refused");
        var outOfTime = Stamp(55);
        check(BilateralContact.Respond(Choice(b, outOfTime, 56, 8, new[] { first, receivedRequest }, letter),
            request, letter, outOfTime, terms).Reason == "request_expired",
            "a delivered request still cannot be answered after its original window");
        var duplicateCut = DecisionCutoff.Bind(new PersonDecisionContext { ActorId = b.ActorId, Address = b.Address,
            Resolution = "scoped", Day = 47, Health = new HealthDecisionInput { PerceivedWorkHours = 8 } },
            receivedRequest, receivedRequest, new[] { first }, new[] { letter, letter });
        check(BilateralContact.Respond(duplicateCut, request, letter, receivedRequest, terms).Intent?.Id == yes.Id,
            "a duplicate copy of the same request does not change the response");
        terms.ReplyPlace = "";
        check(BilateralContact.Respond(willingReceiver, request, letter, receivedRequest, terms).Intent == null,
            "no legal reply channel means no invented refusal or agreement");

        var acceptance = Note(receivedReply, "accepted-delivered", b.Address, a.Address, BilateralContact.ReplyTopic,
            request.BusinessKey, yes.Id, 47, "accepted");
        var refusal = Note(receivedReply, "refused-delivered", b.Address, a.Address, BilateralContact.ReplyTopic,
            request.BusinessKey, no.Id, 47, "refused");
        acceptance.Notice.PriorReceiptId = refusal.Notice.PriorReceiptId = letter.Notice.Id;
        var beforeReply = Choice(a, receivedRequest, 47, 8, new[] { first }, acceptance);
        check(BilateralContact.ProjectReply(beforeReply, request, yes, acceptance) == null,
            "the other person's answer intent does not enter the requester's choice before receipt");
        var replyLineage = new[] { first, receivedRequest, emittedReply };
        var next = Choice(a, receivedReply, 49, 8, replyLineage, acceptance);
        var negative = Choice(a, receivedReply, 49, 8, replyLineage, refusal);
        var execute = Option("go", "b", 4);
        execute.ConsentAddress = b.Address; execute.ConsentSubjectId = request.BusinessKey; execute.BusinessKey = request.BusinessKey;
        check(BilateralContact.ProjectReply(next, request, yes, acceptance) != null &&
            BilateralContact.ProjectReply(next, request, no, acceptance) == null &&
            BilateralContact.ProjectReply(negative, request, no, refusal) != null &&
            BilateralContact.Proceed(next, request, yes, acceptance, receivedReply, execute).Intent != null &&
            BilateralContact.Proceed(negative, request, no, refusal, receivedReply, execute).Intent == null,
            "only the matching committed positive reply satisfies consent, and a delivered refusal prevents execution intent");
        var savedAnswer = BilateralContact.CaptureAnswer(request, yes, letter);
        var savedRefusal = BilateralContact.CaptureAnswer(request, no, letter);
        var json = new JsonSerializerOptions { IncludeFields = true };
        var restored = JsonSerializer.Deserialize<Record>(JsonSerializer.Serialize(savedAnswer, json), json);
        var signed = BilateralContact.ProceedRecorded(next, request, restored, emittedReply, acceptance, receivedReply, execute).Intent;
        check(signed?.Id == BilateralContact.Proceed(next, request, yes, acceptance, receivedReply, execute).Intent?.Id &&
            signed?.BasisIds.Contains(acceptance.Notice.Id) == true &&
            BilateralContact.ProceedRecorded(negative, request, savedRefusal, emittedReply, refusal, receivedReply, execute).Intent == null &&
            BilateralContact.ProceedRecorded(beforeReply, request, restored, emittedReply, acceptance, receivedRequest, execute).Intent == null,
            "archived response round trip preserves the same affordance, while refusal and in-transit consent leave it closed");
        var wrongMail = Note(receivedReply, "wrong-invitation", b.Address, a.Address, BilateralContact.ReplyTopic,
            request.BusinessKey, yes.Id, 47, "accepted");
        wrongMail.Notice.PriorReceiptId = "another-invitation";
        check(BilateralContact.ProceedRecorded(Choice(a, receivedReply, 49, 8, replyLineage, wrongMail),
            request, restored, emittedReply, wrongMail, receivedReply, execute).Intent == null,
            "another invitation receipt cannot authorize a matching-looking archived reply");
        execute.PermissionScope = "sign_current_register";
        check(BilateralContact.ProceedRecorded(next, request, restored, emittedReply, acceptance, receivedReply, execute).Intent == null,
            "a prior assent cannot replace current authority to sign");
        execute.PermissionScope = "";

        var actual = new ContactPerformanceEvidence { FactId = "actual-one-basket", OccurredAt = didWork,
            BusinessKey = request.BusinessKey, RequestIntentId = request.Intent.Id, RequesterId = a.ActorId, RespondentId = b.ActorId,
            AuthorityAddress = "office:clearing", ActualUnits = 1, Status = ContactPerformance.Fulfilled };
        var resultA = Note(receivedPerformance, "work-a", actual.AuthorityAddress, a.Address,
            ContactRelationships.OutcomeTopic, request.BusinessKey, actual.FactId, 49, "fulfilled");
        var resultB = Note(receivedPerformance, "work-b", actual.AuthorityAddress, b.Address,
            ContactRelationships.OutcomeTopic, request.BusinessKey, actual.FactId, 49, "fulfilled");
        var lineage = new[] { first, receivedRequest, receivedReply, didWork };
        var readerA = Choice(a, receivedPerformance, 51, 8, lineage, resultA);
        var readerB = Choice(b, receivedPerformance, 51, 8, lineage, resultB);
        var onlyA = ContactRelationships.Apply(readerA, request, actual, resultA, null, 2, 1, 5);
        check(onlyA?.Trust == 2 && onlyA.ForDecision(readerA).TargetId == b.ActorId &&
            onlyA.ForDecision(readerB) == null &&
            ContactRelationships.Apply(readerB, request, actual, resultA, null, 2, 1, 5) == null,
            "the first recipient updates one direction while the other remains unknown");
        var independentlyB = ContactRelationships.Apply(readerB, request, actual, resultB, null, 1, 1, 5);
        check(independentlyB?.Trust == 1 && independentlyB.ForDecision(readerB).TargetId == a.ActorId &&
            ContactRelationships.Apply(readerA, request, actual, resultA, onlyA, 2, 1, 5).Trust == 2,
            "the other direction can later recognize its own receipt and replay does not add trust");
        var before = Choice(a, receivedPerformance, 51, 8, lineage);
        var changed = Choice(a, receivedPerformance, 51, 8, lineage, relationships: new[] { onlyA.ForDecision(readerA) });
        var choiceSet = new[] { Option("return", b.ActorId, 4), Option("another", "c", 5) };
        check(before.Select(receivedPerformance, choiceSet).Intent.TargetId == "c" &&
            changed.Select(receivedPerformance, choiceSet).Intent.TargetId == b.ActorId,
            "a personally received fulfillment changes a later real choice of partner");
        var sourceOnly = Choice(a, didWork, 50, 8, new[] {first, receivedRequest, receivedReply});
        var historicalProjection = onlyA.ForDecision(sourceOnly);
        var beforeDelivery = Choice(a, didWork, 50, 8, new[] {first, receivedRequest, receivedReply},
            relationships: historicalProjection == null ? Array.Empty<KnownRelationship>() : new[] {historicalProjection});
        check(beforeDelivery.Select(didWork, choiceSet).Intent.TargetId == "c",
            "a later-known relationship cannot change an earlier choice even if the underlying work already happened");

        var cachedRelation = onlyA.ForDecision(readerA);
        var alternateDelivery = new DecisionReadPoint(receivedPerformance.WorldKey, "different-delivery",
            receivedPerformance.Version, receivedPerformance.Day, DecisionReadPhase.DayClosed);
        PersonDecisionContext Carry(DecisionReadPoint readAt, string address, params DecisionPermission[] rights) =>
            new PersonDecisionContext { ActorId = a.ActorId, ActorKind = a.Kind, Address = address,
                Day = readAt.Day + 1, Resolution = "scoped", Relationships = new[] {cachedRelation}, Permissions = rights };
        DecisionResult Rebind(DecisionReadPoint readAt, string address, DecisionReadPoint[] ancestors,
            DecisionOpportunity[] alternatives, params DecisionPermission[] rights) => DecisionCutoff.Bind(
                Carry(readAt, address, rights), readAt, readAt, ancestors, Array.Empty<CommittedDecisionNotice>())
                .Select(readAt, alternatives);
        check(Rebind(receivedPerformance, a.Address, lineage, choiceSet).Intent.TargetId == b.ActorId &&
            Rebind(didWork, a.Address, new[] {first, receivedRequest, receivedReply}, choiceSet).Intent.TargetId == "c" &&
            Rebind(alternateDelivery, a.Address, lineage, choiceSet).Intent.TargetId == "c" &&
            Rebind(receivedPerformance, "person:other-address", lineage, choiceSet).Intent.TargetId == "c" &&
            PersonDecision.Select(Carry(receivedPerformance, a.Address), choiceSet).Intent.TargetId == "c",
            "a cached relationship cannot authorize early, alternate-branch, other-address or unbound knowledge");

        var delegated = Option("delegated-survey", b.ActorId, 4);
        delegated.PermissionScope = "district_survey";
        var signature = Option("reserved-signature", b.ActorId, 20);
        signature.PermissionScope = "district_sign";
        var scopedChoices = new[] {delegated, signature, Option("independent", "c", 5)};
        var commission = new DecisionPermission { Id = "appointed-to-survey", ActorId = a.ActorId,
            Scope = "district_survey", TargetId = b.ActorId, FromDay = 51, ThroughDay = 51 };
        var legallyDelegated = Rebind(receivedPerformance, a.Address, lineage, scopedChoices, commission).Intent;
        check(Rebind(receivedPerformance, a.Address, lineage, scopedChoices).Intent.TargetId == "c" &&
            legallyDelegated?.OpportunityId == "delegated-survey" && legallyDelegated.BasisIds.Contains(commission.Id) &&
            Rebind(Stamp(51), a.Address, lineage.Append(receivedPerformance).ToArray(), scopedChoices, commission)
                .Intent.TargetId == "c",
            "a real relationship cannot grant or extend a delegated task or allow reserved signoff");

        var otherIntent = Choice(a, first, 45, 8).Select(first, new[] {Option("another-deal", b.ActorId, 5)}).Intent;
        var otherRequest = new BilateralRequest(otherIntent, a, b);
        var newerWork = Stamp(51);
        var newerDelivery = Stamp(52);
        var latestDelivery = Stamp(53);
        var newerActual = new ContactPerformanceEvidence { FactId = "actual-another-basket", OccurredAt = newerWork,
            BusinessKey = otherRequest.BusinessKey, RequestIntentId = otherIntent.Id, RequesterId = a.ActorId,
            RespondentId = b.ActorId, AuthorityAddress = actual.AuthorityAddress, ActualUnits = 1,
            Status = ContactPerformance.Fulfilled };
        var nextReceipt = Note(newerDelivery, "next-work-a", actual.AuthorityAddress, a.Address,
            ContactRelationships.OutcomeTopic, otherRequest.BusinessKey, newerActual.FactId, 51, "fulfilled");
        var nextLineage = lineage.Concat(new[] {receivedPerformance, newerWork}).ToArray();
        var recent = ContactRelationships.Apply(Choice(a, newerDelivery, 53, 8, nextLineage, nextReceipt),
            otherRequest, newerActual, nextReceipt, onlyA, 1, 1, 5);
        var alias = new ContactPerformanceEvidence { FactId = actual.FactId, OccurredAt = actual.OccurredAt,
            BusinessKey = otherRequest.BusinessKey, RequestIntentId = otherIntent.Id, RequesterId = actual.RequesterId,
            RespondentId = actual.RespondentId, AuthorityAddress = actual.AuthorityAddress, ActualUnits = actual.ActualUnits,
            Status = ContactPerformance.Fulfilled };
        var repeated = Note(latestDelivery, "old-work-again", actual.AuthorityAddress, a.Address,
            ContactRelationships.OutcomeTopic, otherRequest.BusinessKey, alias.FactId, 52, "fulfilled");
        var lateRead = Choice(a, latestDelivery, 54, 8, nextLineage.Append(newerDelivery).ToArray(), repeated);
        check(recent?.Trust == 3 && ContactRelationships.Apply(lateRead, otherRequest, alias, repeated,
                onlyA, 1, 1, 5).Trust == 2 && ContactRelationships.Apply(lateRead, otherRequest, alias, repeated,
                recent, 1, 1, 5).Trust == 3,
            "a late second business receipt for the same actual performance does not increase a directional relationship");

        actual.Status = ContactPerformance.Unfulfilled;
        actual.ActualUnits = 0;
        var failureA = Note(receivedPerformance, "failure-a", actual.AuthorityAddress, a.Address,
            ContactRelationships.OutcomeTopic, request.BusinessKey, actual.FactId, 49, "unfulfilled");
        var failureB = Note(receivedPerformance, "failure-b", actual.AuthorityAddress, b.Address,
            ContactRelationships.OutcomeTopic, request.BusinessKey, actual.FactId, 49, "unfulfilled");
        var failedA = Choice(a, receivedPerformance, 51, 8, lineage, failureA);
        var failedB = Choice(b, receivedPerformance, 51, 8, lineage, failureB);
        check(ContactRelationships.Apply(failedA, request, actual, failureA, null, 2, 1, 5) == null,
            "an unattributed failure or endorsement alone creates no familiarity");
        actual.ResponsibleActorId = b.ActorId;
        check(ContactRelationships.Apply(failedA, request, actual, failureA, null, 2, 1, 5)?.Trust == -1 &&
            ContactRelationships.Apply(failedB, request, actual, failureB, null, 2, 1, 5) == null,
            "personally received accountable failure changes only the affected direction");

        var g1 = new ContactParty("wage:a:textile_workers", "group:wage:a:textile_workers", DecisionActorKind.Group);
        var g2 = new ContactParty("local-workers", "group:local-workers", DecisionActorKind.Group);
        var groupIntent = Choice(g1, first, 45, 8).Select(first, new[] { Option("bill", g2.ActorId, 5) }).Intent;
        var groupRequest = new BilateralRequest(groupIntent, g1, g2);
        var groupActual = new ContactPerformanceEvidence { FactId = "actual-group", OccurredAt = didWork,
            BusinessKey = groupRequest.BusinessKey, RequestIntentId = groupRequest.Intent.Id, RequesterId = g1.ActorId, RespondentId = g2.ActorId,
            AuthorityAddress = "office:clearing", ActualUnits = 0, Status = ContactPerformance.Fulfilled };
        var groupNote = Note(receivedPerformance, "group-outcome", groupActual.AuthorityAddress, g1.Address,
            ContactRelationships.OutcomeTopic, groupRequest.BusinessKey, groupActual.FactId, 49, "fulfilled");
        var groupRead = Choice(g1, receivedPerformance, 51, 8, lineage, groupNote);
        check(ContactRelationships.Apply(groupRead, groupRequest, groupActual, groupNote, null, 1, 1, 5) == null,
            "L1 does not store a relationship without performed group business");
        groupActual.ActualUnits = 1;
        var groupLink = ContactRelationships.Apply(groupRead, groupRequest, groupActual, groupNote, null, 1, 1, 5);
        check(groupLink?.ForDecision(groupRead)?.TargetId == g2.ActorId && groupLink.ForDecision(readerA) == null,
            "L1 relationship tracks only fulfilled group-level business, never member familiarity");
    }

    private static DecisionReadPoint Stamp(int day) => new DecisionReadPoint("contact-test", "day/" + day,
        day, day, DecisionReadPhase.DayClosed);

    private static CommittedDecisionContext Choice(ContactParty actor, DecisionReadPoint point, int day, int hours,
        DecisionReadPoint[] ancestors = null, CommittedDecisionNotice notice = null, KnownRelationship[] relationships = null)
    {
        var c = new PersonDecisionContext { ActorId = actor.ActorId, ActorKind = actor.Kind, Address = actor.Address,
            Day = day, Resolution = "scoped", Health = new HealthDecisionInput { PerceivedWorkHours = hours },
            Relationships = relationships ?? Array.Empty<KnownRelationship>() };
        return DecisionCutoff.Bind(c, point, point, ancestors ?? Array.Empty<DecisionReadPoint>(),
            notice == null ? Array.Empty<CommittedDecisionNotice>() : new[] { notice });
    }

    private static DecisionOpportunity Option(string id, string to, int utility) => new DecisionOpportunity {
        Id = id, Action = "propose_help", TargetId = to, Approach = "on_own_terms", PlaceId = "same-town",
        FromDay = 45, ThroughDay = 55, Utility = utility, BusinessKey = "contact/" + id };

    private static CommittedDecisionNotice Note(DecisionReadPoint point, string id, string from, string to,
        string topic, string subject, string reference, int sent, string response = "") =>
        new CommittedDecisionNotice(point, new DecisionNotice { Id = id, Source = from, Recipient = to, Status = "received",
            Topic = topic, SubjectId = subject, ReferenceId = reference, SentDay = sent, ReceivedDay = point.Day,
            ThroughDay = 55, Response = response });
}
