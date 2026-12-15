using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Decisions;

internal static class ArrivalStatusReviewChecks
{
    internal static void Run(Action<bool, string> require)
    {
        const string ticket = "migration/settled/7";
        const string change = "arrival-presence/7/change/11";
        const string office = "group:arrival-desk:host";
        const string address = "group:resident-arrival:7";
        var verifiedAt = new DecisionReadPoint("world", "verified", 1, 11, DecisionReadPhase.DayClosed);
        var notifiedAt = new DecisionReadPoint("world", "offer", 2, 12, DecisionReadPhase.DayClosed);
        var now = new DecisionReadPoint("world", "now", 3, 13, DecisionReadPhase.DayClosed);
        var later = new DecisionReadPoint("world", "later", 4, 14, DecisionReadPhase.DayClosed);
        var actor = new PersonDecisionContext {
            ActorId = address, Address = address, ActorKind = DecisionActorKind.Group, Day = 13,
            Resolution = "resident_arrival_group"
        };
        CommittedDecisionNotice Notice(DecisionReadPoint at, string topic, string id, string reply = "",
            string prior = "", string recipient = address, string status = "received", int through = 15,
            string reference = ticket, string source = office) => new CommittedDecisionNotice(at, new DecisionNotice {
                Id = id, Topic = topic, Source = source, Recipient = recipient, SubjectId = ticket,
                ReferenceId = reference, Response = reply, Status = status, PriorReceiptId = prior,
                SentDay = 10, ReceivedDay = at.Day, ThroughDay = through
            });
        var verified = Notice(verifiedAt, ArrivalVerification.ResultTopic, "verified", "verified", through: 14);
        var offer = Notice(notifiedAt, ArrivalStatusReview.OfferTopic, "offer", prior: "verified", reference: change);
        DecisionResult Select(CommittedDecisionNotice[] notices, long oldLower = 2, long inPlace = 1,
            bool pending = false, bool recorded = false) =>
            ArrivalStatusReview.Select(actor, now, ticket, office, "host", change, inPlace, oldLower, 16,
                new[] { verifiedAt, notifiedAt }, notices, pending, recorded);

        var valid = new[] { verified, offer };
        var choice = Select(valid).Intent;
        require(choice?.Action == ArrivalStatusReview.RequestAction && choice.TargetId == office &&
            choice.BusinessKey == change && choice.PlaceId == "host" && choice.ThroughDay == 14 &&
            choice.BasisIds.SequenceEqual(new[] {offer.Notice.Id}),
            "received verification and linked local offer allow one bounded status review");
        require(Select(valid, oldLower: 1).Reason == "no_proven_arrival_status_change" &&
            Select(valid, oldLower: 0).Reason == "no_proven_arrival_status_change" &&
            Select(valid, inPlace: 0).Reason == "no_proven_current_arrival",
            "verification and offer cannot create a proved change or presence");
        require(new[] {
                Notice(later, ArrivalVerification.ResultTopic, "verified", "verified"),
                Notice(verifiedAt, ArrivalVerification.ResultTopic, "verified", "insufficient_evidence"),
                Notice(verifiedAt, ArrivalVerification.ResultTopic, "verified", "verified", recipient: "region:host"),
                Notice(verifiedAt, ArrivalVerification.ResultTopic, "verified", "verified", through: 12),
                Notice(verifiedAt, ArrivalVerification.ResultTopic, "verified", "verified", status: "pending")
            }.All(invalid => Select(new[] {invalid, offer}).Reason == "arrival_verification_not_received"),
            "future, insufficient, regional, expired or pending verification leaves the request unavailable");
        require(new[] {
                Notice(notifiedAt, ArrivalStatusReview.OfferTopic, "offer", prior: "other", reference: change),
                Notice(notifiedAt, ArrivalStatusReview.OfferTopic, "offer", prior: "verified", recipient: "group:elsewhere"),
                Notice(notifiedAt, ArrivalStatusReview.OfferTopic, "offer", prior: "verified", reference: "other-ticket"),
                Notice(notifiedAt, ArrivalStatusReview.OfferTopic, "offer", prior: "verified", source: "region:host"),
                Notice(notifiedAt, ArrivalStatusReview.OfferTopic, "offer", prior: "verified", status: "pending")
            }.All(invalid => Select(new[] {verified, invalid}).Reason == "arrival_status_review_offer_not_received"),
            "an unrelated or unreceived invitation cannot substitute for the direct ticket offer");

        var secondVerification = Notice(notifiedAt, ArrivalVerification.ResultTopic, "second", "verified");
        var secondOffer = Notice(notifiedAt, ArrivalStatusReview.OfferTopic, "z-offer", prior: "second", reference: change);
        var repeated = new[] { secondOffer, verified, offer, secondVerification, verified, offer };
        require(Select(repeated).Intent?.Id == choice.Id &&
            Select(repeated.Reverse().ToArray()).Intent?.Id == choice.Id &&
            Select(repeated, recorded: true).Reason == "arrival_status_review_already_requested" &&
            Select(repeated, pending: true).Reason == "arrival_status_review_pending",
            "replayed or additional receipts cannot duplicate a pending or recorded request");

        actor.Household = new HouseholdDecisionInput {
            HomeId = "elsewhere", ObligationId = "existing-care", DutyThroughDay = 13, MustRemainHome = true
        };
        require(Select(valid).Evaluations.Single().Reason == "household_duty_at_home" &&
            Select(valid).Intent == null, "a current conflicting duty can keep the group waiting");

        string holder = "arrival/" + Uri.EscapeDataString(ticket);
        string group = "group:" + holder;
        const string local = "region:host";
        var member = new PersonDecisionContext {
            ActorId = holder, Address = group, ActorKind = DecisionActorKind.Group, Day = now.Day,
            Resolution = "arrival_group"
        };
        var letter = new Observation { Id = "reply", Source = local, Recipient = group,
            Topic = ArrivalVerification.ResultTopic, Status = "received" };
        var v = letter.Values;
        v.Text["ticket"] = v.Text["business_key"] = v.Text["observation_key"] = ticket;
        v.Text["region"] = "host";
        v.Text["verification"] = "desk/record";
        v.Refs.Add("desk/record");
        v.Text["response"] = "verified";
        v.Numbers["through_month"] = 1;
        v.Numbers["received_day"] = verifiedAt.Day;
        v.Text["received_commit"] = verifiedAt.CommitId;
        var result = Notice(verifiedAt, letter.Topic, letter.Id, "verified", recipient: group, source: local);
        var proposal = Notice(notifiedAt, ArrivalStatusReview.OfferTopic, "proposal", prior: letter.Id,
            recipient: group, reference: change, source: local);
        DecisionResult Received(params CommittedDecisionNotice[] rows) =>
            ArrivalStatusReview.SelectReceived(member, now, ticket, local, "host", change, 1, letter, 16,
                new[] {verifiedAt, notifiedAt}, rows);
        require(Received(result, proposal).Reason == "arrival_verification_not_received",
            "missing reported quantity cannot be replaced with an office count");
        v.Numbers["people"] = 1;
        require(Received(result, proposal).Reason == "no_proven_arrival_status_change",
            "a capped reply matching the new bound gives the recipient no change");
        v.Numbers["people"] = 2;
        var intent = Received(result, proposal).Intent;
        require(intent?.Action == ArrivalStatusReview.RequestAction && intent.WorkHours == 0 &&
            intent.BasisIds.OrderBy(x=>x, StringComparer.Ordinal).SequenceEqual(new[]{"proposal","reply"}) &&
            Received(proposal, result, result).Intent?.Id == intent.Id,
            "only a disclosed difference justifies a review with both receipt IDs, not a work claim");
        require(Received(proposal).Intent == null && Received(result).Intent == null,
            "both received notices are necessary even with an authentic payload");
        v.Text["received_commit"] = "different";
        require(Received(result, proposal).Intent == null, "another branch cannot lend the reported count");
        v.Text["received_commit"] = verifiedAt.CommitId;
        letter.Recipient = local;
        require(Received(result, proposal).Intent == null, "an office copy is not group knowledge");
        letter.Recipient = group;
        DecisionResult Review(string controller, params CommittedDecisionNotice[] rows) =>
            ArrivalStatusReview.SelectReceived(member, now, ticket, local, "host", change, 1, letter, 16,
                new[] {verifiedAt, notifiedAt}, rows, continuingController: controller);
        v.Text["controller"] = "host-authority";
        v.Text["qualification_check"] = "desk/qualification";
        v.Numbers["carried_qualified_lower"] = 1;
        require(Review("host-authority", result, proposal).Intent?.Id == intent.Id,
            "a missing check reference leaves the ordinary review unchanged");
        v.Refs.Add("desk/qualification");
        var combined = Review("host-authority", result, proposal).Intent;
        require(combined?.Approach == ArrivalStatusReview.ReviewWithQualification &&
            combined.Id != intent.Id && combined.Action == intent.Action &&
            combined.BusinessKey == intent.BusinessKey && combined.WorkHours == 0 &&
            combined.BasisIds.SequenceEqual(intent.BasisIds) && combined.ThroughDay == intent.ThroughDay &&
            Review("host-authority", proposal, result, result).Intent?.Id == combined.Id,
            "a disclosed qualification adds one inquiry to the same case without a shift or extra entitlement");
        require(Review("", result, proposal).Intent?.Id == intent.Id &&
            Review("new-authority", result, proposal).Intent?.Id == intent.Id &&
            Review("host-authority", proposal).Intent == null &&
            Review("host-authority", result).Intent == null,
            "changed or unknown authority preserves presence review, a withheld notice cannot support either");
        v.Numbers["carried_qualified_lower"] = 3;
        require(Review("host-authority", result, proposal).Intent?.Id == intent.Id,
            "more documented qualifications than disclosed residents cannot drive an inquiry");
        v.Numbers["carried_qualified_lower"] = 1;
        v.Numbers["people"] = 1;
        require(Review("host-authority", result, proposal).Intent == null,
            "a credential alone cannot initiate a review without a change in status");
        v.Numbers["people"] = 2;
        v.Numbers["through_month"] = 0;
        require(Received(result, proposal).Intent == null, "a new offer cannot extend an invalid source term");
    }
}
