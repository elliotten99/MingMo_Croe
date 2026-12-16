using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Decisions
{
    public static class ArrivalVerification
    {
        public const string OwnArrivalTopic = "arrival_encounter";
        public const string RequestAction = "request_arrival_verification";
        public const string ResultTopic = "arrival_verification_result";

        public const string InquiryTopic = "arrival_qualification_inquiry";
        public const string InquiryAction = "request_arrival_qualification_check";

        // World authenticates the issuer, continuing controller, invitation and prior
        // delivery against one branch. Neither the office's roster nor its private
        // assessment belongs in this choice. This reply asks for a check only.
        public static DecisionResult SelectInquiry(PersonDecisionContext actor, DecisionReadPoint cut,
            string ticketId, string region, Observation invitation, Observation encounter,
            DecisionReadPoint encounterAt)
        {
            if (actor == null || cut == null) throw new ArgumentNullException();
            if (actor.ActorKind != DecisionActorKind.Group || actor.PlayerControlled ||
                string.IsNullOrWhiteSpace(ticketId) || string.IsNullOrWhiteSpace(region) ||
                actor.ActorId != "arrival/" + Uri.EscapeDataString(ticketId) || actor.Address != "group:" + actor.ActorId ||
                cut.Phase != DecisionReadPhase.DayClosed || (long)cut.Day + 1 != actor.Day)
                return Hold("arrival_inquiry_actor_unproven");

            string office = "region:" + region;
            bool Addressed(Observation n, string topic) =>
                n?.Values != null && n.Topic == topic && n.Status == "received" &&
                n.Source == office && n.Recipient == actor.Address && !string.IsNullOrWhiteSpace(n.Id) &&
                n.Values.S("ticket") == ticketId && n.Values.S("observation_key") == ticketId &&
                n.Values.S("region") == region && n.Values.S("response") == "";
            if (!Addressed(encounter, OwnArrivalTopic) || encounterAt == null ||
                encounterAt.WorldKey != cut.WorldKey || encounterAt.Phase != DecisionReadPhase.DayClosed ||
                encounterAt.Day >= cut.Day || encounterAt.Version >= cut.Version ||
                encounter.SourceMonth <= 0 || encounter.DueMonth <= encounter.SourceMonth ||
                encounter.ReceivedMonth < encounter.DueMonth || encounter.ReceivedMonth * 30L != encounterAt.Day ||
                encounter.Values.S("business_key") != ticketId || string.IsNullOrWhiteSpace(encounter.Values.S("group")) ||
                !encounter.Values.Refs.Contains(ticketId) || !encounter.Values.Refs.Contains(encounter.Values.S("group")))
                return Hold("arrival_encounter_not_received");
            if (!Addressed(invitation, InquiryTopic) || invitation.Id == encounter.Id ||
                invitation.Values.S("group") != encounter.Values.S("group") ||
                string.IsNullOrWhiteSpace(invitation.Values.S("controller")))
                return Hold("arrival_inquiry_not_received");

            var terms = invitation.Values;
            string business = terms.S("business_key");
            long sent = terms.N("sent_day"), due = terms.N("due_day"), through = terms.N("through_day");
            long window = encounter.Values.N("through_month");
            string expected = "arrival-qualification-case/" + Uri.EscapeDataString(ticketId) + "/" +
                invitation.SourceMonth.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (sent <= encounterAt.Day || business != expected || invitation.SourceMonth != (sent - 1) / 30 + 1 ||
                due <= sent || due > cut.Day || terms.N("received_day") != cut.Day ||
                terms.S("received_commit") != cut.CommitId || through < actor.Day || through > int.MaxValue ||
                window < 1 || window > int.MaxValue / 30 || window * 30 < actor.Day)
                return Hold("arrival_inquiry_outside_window");

            var own = new CommittedDecisionNotice(encounterAt, new DecisionNotice {
                Id = encounter.Id, Source = office, Recipient = actor.Address, Status = encounter.Status,
                Topic = OwnArrivalTopic, SubjectId = ticketId, ReferenceId = ticketId,
                SentDay = encounter.SourceMonth * 30, ReceivedDay = encounterAt.Day, ThroughDay = (int)window * 30
            });
            var question = new CommittedDecisionNotice(cut, new DecisionNotice {
                Id = invitation.Id, Source = office, Recipient = actor.Address, Status = invitation.Status,
                Topic = InquiryTopic, SubjectId = ticketId, ReferenceId = business,
                SentDay = (int)sent, ReceivedDay = cut.Day, ThroughDay = (int)through
            });
            var context = DecisionCutoff.Bind(actor, cut, cut, new[] {encounterAt}, new[] {own, question});
            return context.Select(cut, new[] {new DecisionOpportunity {
                Id = InquiryAction, Action = InquiryAction, BusinessKey = business, TargetId = office,
                PlaceId = region, Approach = "ask_to_check_own_arrival_qualification",
                FromDay = actor.Day, ThroughDay = (int)through,
                RequiredNoticeId = invitation.Id, NoticeTopic = InquiryTopic, NoticeSource = office,
                NoticeSubjectId = ticketId, NoticeReferenceId = business,
                AdditionalNotice = new DecisionNoticeRequirement(encounter.Id, office, OwnArrivalTopic, ticketId, ticketId)
            }});
        }

        // The World supplies the actual scoped encounter and present limit. This
        // selection is only a request and carries no registration or reception right.
        public static DecisionResult Select(PersonDecisionContext actor, DecisionReadPoint cut,
            string arrivalTicket, string localOffice, string host, long presentLower, int throughDay,
            IEnumerable<DecisionReadPoint> committedAncestors, IEnumerable<CommittedDecisionNotice> received,
            bool requestPending = false)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (actor.ActorKind != DecisionActorKind.Group || actor.PlayerControlled ||
                string.IsNullOrWhiteSpace(arrivalTicket) || string.IsNullOrWhiteSpace(localOffice) ||
                localOffice == actor.Address || string.IsNullOrWhiteSpace(host) || presentLower < 0)
                throw new ArgumentException("Arrival verification requires a local group and one actual ticket.");

            var notices = received.ToArray();
            var context = DecisionCutoff.Bind(actor, cut, cut, committedAncestors, notices);

            if (presentLower == 0 || actor.Day > throughDay)
                return Hold("no_proven_current_arrival");
            var own = notices.Where(row => Matches(context, row, arrivalTicket, localOffice)
                    && row.Notice.Topic == OwnArrivalTopic && row.Notice.Response.Length == 0)
                .OrderByDescending(row => row.Commit.Version).ThenBy(row => row.Notice.Id, StringComparer.Ordinal)
                .FirstOrDefault();
            if (own == null)
                return Hold("arrival_encounter_not_received");

            var result = notices.Where(row => Matches(context, row, arrivalTicket, localOffice)
                    && row.Notice.Topic == ResultTopic && row.Commit.Version > own.Commit.Version
                    && row.Notice.SentDay >= own.Notice.ReceivedDay
                    && (row.Notice.Response == "verified" || row.Notice.Response == "insufficient_evidence"))
                .OrderByDescending(row => row.Commit.Version).ThenBy(row => row.Notice.Id, StringComparer.Ordinal)
                .FirstOrDefault();
            if (result != null)
                return Hold(result.Notice.Response == "verified" ? "arrival_verified" : "awaiting_arrival_evidence");
            if (requestPending)
                return Hold("arrival_verification_pending");

            return context.Select(cut, new[] { new DecisionOpportunity {
                Id = RequestAction, BusinessKey = arrivalTicket, Action = RequestAction,
                TargetId = localOffice, PlaceId = host, Approach = "verify_own_arrival_ticket",
                FromDay = actor.Day, ThroughDay = Math.Min(throughDay, own.Notice.ThroughDay),
                RequiredNoticeId = own.Notice.Id, NoticeTopic = OwnArrivalTopic,
                NoticeSource = localOffice, NoticeSubjectId = arrivalTicket, NoticeReferenceId = arrivalTicket
            } });
        }

        internal static bool Matches(CommittedDecisionContext context, CommittedDecisionNotice row,
            string arrivalTicket, string localOffice) =>
            context.Knows(row) && row.Notice.Source == localOffice && row.Notice.SubjectId == arrivalTicket &&
            row.Notice.ReferenceId == arrivalTicket && row.Notice.ThroughDay >= context.DecisionDay;

        private static DecisionResult Hold(string reason) =>
            new DecisionResult(null, reason, Array.Empty<CandidateEvaluation>());
    }
}
