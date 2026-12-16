using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core.People.Decisions
{
    public static class ArrivalStatusReview
    {
        public const string OfferTopic = "arrival_status_review_offer";
        public const string RequestAction = "request_arrival_status_review";

        public const string ReviewWithQualification = "ask_to_review_arrival_status_and_qualification";

        // The World supplies one observed change of this verified ticket and
        // owns the request ledger scoped to that change.
        public static DecisionResult Select(PersonDecisionContext actor, DecisionReadPoint cut,
            string arrivalTicket, string localOffice, string host, string changeId, long presentLower, long verifiedLower, int throughDay,
            IEnumerable<DecisionReadPoint> committedAncestors, IEnumerable<CommittedDecisionNotice> received,
            bool requestPending = false, bool requestAlreadyRecorded = false)
            => SelectCore(actor, cut, arrivalTicket, localOffice, host, changeId, presentLower, verifiedLower,
                throughDay, committedAncestors, received, requestPending, requestAlreadyRecorded, null, "");

        // Only the headcount disclosed by this delivered letter can inform the group's
        // choice. A later confirmation can disclose less than the office's original count.
        // World authenticates the envelope and checks actual presence again on execution.
        public static DecisionResult SelectReceived(PersonDecisionContext actor, DecisionReadPoint cut,
            string arrivalTicket, string localOffice, string host, string changeId, long presentLower,
            Observation verifiedResult, int throughDay, IEnumerable<DecisionReadPoint> committedAncestors,
            IEnumerable<CommittedDecisionNotice> received, bool requestPending = false, bool requestAlreadyRecorded = false,
            string continuingController = "", ArrivalQualificationSupplement supplement = null)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            var v = verifiedResult?.Values;
            if (v == null || string.IsNullOrWhiteSpace(arrivalTicket) ||
                actor.Address != "group:arrival/" + Uri.EscapeDataString(arrivalTicket) ||
                actor.Address != "group:" + actor.ActorId || localOffice != "region:" + host ||
                verifiedResult.Source != localOffice || verifiedResult.Recipient != actor.Address ||
                verifiedResult.Status != "received" || verifiedResult.Topic != ArrivalVerification.ResultTopic ||
                string.IsNullOrWhiteSpace(verifiedResult.Id) || v.S("ticket") != arrivalTicket ||
                v.S("region") != host || v.S("business_key") != arrivalTicket ||
                v.S("observation_key") != arrivalTicket || v.S("response") != "verified" ||
                string.IsNullOrWhiteSpace(v.S("verification")) || !v.Refs.Contains(v.S("verification")) ||
                !v.Numbers.TryGetValue("people", out long reported) || reported <= 0 ||
                !v.Numbers.TryGetValue("through_month", out long through) || through <= 0 || through > int.MaxValue / 30)
                return Hold("arrival_verification_not_received");
            return SelectCore(actor, cut, arrivalTicket, localOffice, host, changeId, presentLower, reported,
                Math.Min(throughDay, (int)through * 30), committedAncestors, received, requestPending,
                requestAlreadyRecorded, verifiedResult, continuingController, supplement);
        }

        private static DecisionResult SelectCore(PersonDecisionContext actor, DecisionReadPoint cut,
            string arrivalTicket, string localOffice, string host, string changeId, long presentLower, long verifiedLower,
            int throughDay, IEnumerable<DecisionReadPoint> committedAncestors, IEnumerable<CommittedDecisionNotice> received,
            bool requestPending, bool requestAlreadyRecorded, Observation resultLetter, string continuingController,
            ArrivalQualificationSupplement supplement = null)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (actor.ActorKind != DecisionActorKind.Group || actor.PlayerControlled ||
                string.IsNullOrWhiteSpace(arrivalTicket) || string.IsNullOrWhiteSpace(localOffice) ||
                localOffice == actor.Address || string.IsNullOrWhiteSpace(host) ||
                string.IsNullOrWhiteSpace(changeId) || presentLower < 0 || verifiedLower < 0)
                throw new ArgumentException("Status review requires a local group, ticket and observed change.");

            var notices = received.ToArray();
            var context = DecisionCutoff.Bind(actor, cut, cut, committedAncestors, notices);
            if (requestAlreadyRecorded) return Hold("arrival_status_review_already_requested");
            if (requestPending) return Hold("arrival_status_review_pending");
            if (presentLower == 0 || actor.Day > throughDay)
                return Hold("no_proven_current_arrival");
            if (verifiedLower == 0 || presentLower == verifiedLower)
                return Hold("no_proven_arrival_status_change");

            var verified = notices.Where(row => ArrivalVerification.Matches(context, row, arrivalTicket, localOffice)
                    && (resultLetter == null || row.Notice.Id == resultLetter.Id &&
                        (!resultLetter.Values.Numbers.ContainsKey("received_day") ||
                            row.Commit.Day == resultLetter.Values.N("received_day") &&
                            row.Commit.CommitId == resultLetter.Values.S("received_commit")))
                    && row.Notice.Topic == ArrivalVerification.ResultTopic && row.Notice.Response == "verified")
                .GroupBy(row => row.Notice.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First().Notice, StringComparer.Ordinal);
            if (verified.Count == 0) return Hold("arrival_verification_not_received");

            var offer = notices.Where(row => context.Knows(row) && row.Notice.Source == localOffice &&
                    row.Notice.SubjectId == arrivalTicket && row.Notice.ReferenceId == changeId &&
                    row.Notice.ThroughDay >= context.DecisionDay && row.Notice.Topic == OfferTopic &&
                    row.Notice.Response.Length == 0 &&
                    verified.TryGetValue(row.Notice.PriorReceiptId, out var result) &&
                    row.Notice.SentDay >= result.SentDay)
                .OrderBy(row => row.Commit.Version).ThenBy(row => row.Notice.Id, StringComparer.Ordinal)
                .Select(row => row.Notice).FirstOrDefault();
            if (offer == null) return Hold("arrival_status_review_offer_not_received");
            var basis = verified[offer.PriorReceiptId];

            // The same invitation can carry one ancillary question, never a second
            // claim or a work permit. World confirms continuity of the issuing office
            // against the controller disclosed in the invitation. A carried lower
            // bound is historical: it cannot stand for today's available workers.
            var terms = resultLetter?.Values;
            bool askQualification = terms != null && !string.IsNullOrWhiteSpace(continuingController) &&
                terms.S("controller") == continuingController &&
                terms.Numbers.TryGetValue("carried_qualified_lower", out var lower) &&
                lower > 0 && lower <= verifiedLower &&
                !string.IsNullOrWhiteSpace(terms.S("qualification_check")) &&
                terms.S("qualification_check") != terms.S("verification") &&
                terms.S("qualification_check") != arrivalTicket &&
                terms.Refs.Contains(terms.S("qualification_check"));

            if (supplement != null && resultLetter != null && supplement.Original == resultLetter.Id &&
                supplement.Controller == continuingController && supplement.ReceivedDay < actor.Day &&
                supplement.Lower <= verifiedLower) askQualification = true;

            return context.Select(cut, new[] { new DecisionOpportunity {
                Id = RequestAction, BusinessKey = changeId, Action = RequestAction,
                TargetId = localOffice, PlaceId = host, Approach = askQualification
                    ? ReviewWithQualification : "ask_to_review_changed_arrival_status",
                FromDay = actor.Day, ThroughDay = Math.Min(throughDay, Math.Min(basis.ThroughDay, offer.ThroughDay)),
                RequiredNoticeId = offer.Id, NoticeTopic = OfferTopic, NoticeSource = localOffice,
                NoticeSubjectId = arrivalTicket, NoticeReferenceId = changeId,
                AdditionalNotice = resultLetter == null ? null : new DecisionNoticeRequirement(
                    basis.Id, localOffice, ArrivalVerification.ResultTopic, arrivalTicket, arrivalTicket)
            } });
        }

        private static DecisionResult Hold(string reason) =>
            new DecisionResult(null, reason, Array.Empty<CandidateEvaluation>());
    }
}
