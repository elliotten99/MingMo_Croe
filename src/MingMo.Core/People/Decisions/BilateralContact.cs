using System;
using System.Linq;

namespace MingMo.Core.People.Decisions
{
    public sealed class ContactParty
    {
        public ContactParty(string actorId, string address, DecisionActorKind kind)
        {
            if (string.IsNullOrWhiteSpace(actorId) || !PersonDecision.HasDecisionAddress(new PersonDecisionContext {
                ActorId = actorId, Address = address, ActorKind = kind }))
                throw new ArgumentException("A contact party must have a valid scoped personal or group address.");
            ActorId = actorId; Address = address; Kind = kind;
        }
        public string ActorId { get; }
        public string Address { get; }
        public DecisionActorKind Kind { get; }
        internal bool Matches(CommittedDecisionContext context) => ActorId == context.ActorId &&
            Address == context.Address && Kind == context.ActorKind;
    }

    public sealed class BilateralRequest
    {
        public BilateralRequest(PersonActionIntent intent, ContactParty requester, ContactParty respondent)
        {
            if (intent?.ReadAt == null || requester == null || respondent == null ||
                intent.ActorId != requester.ActorId || intent.ActorKind != requester.Kind || intent.ActorAddress != requester.Address ||
                intent.TargetId != respondent.ActorId || requester.ActorId == respondent.ActorId ||
                requester.Address == respondent.Address || string.IsNullOrWhiteSpace(intent.BusinessKey))
                throw new ArgumentException("A request requires distinct parties and an actual bound proposal.");
            Intent = intent; Requester = requester; Respondent = respondent;
        }
        public PersonActionIntent Intent { get; }
        public ContactParty Requester { get; }
        public ContactParty Respondent { get; }
        public string BusinessKey => Intent.BusinessKey;
    }

    public sealed class ResponseTerms
    {
        public string ReplyPlace { get; set; } = "";
        public int AcceptUtility { get; set; }
        public int RefuseUtility { get; set; }
        public int AcceptRisk { get; set; }
        public int WorkHours { get; set; }
        public int MinimumStamina { get; set; }
        public string Capability { get; set; } = "";
        public int MinimumSkill { get; set; }
        public string PermissionScope { get; set; } = "";
    }

    public static class BilateralContact
    {
        public const string RequestTopic = "counterparty_request";
        public const string ReplyTopic = "consent_reply";
        public const string AcceptAction = "accept_request";
        public const string RefuseAction = "refuse_request";

        // A caller supplies the counterparty's own costs and checked options at
        // this cut. Issuing a request leaves no acceptance and consumes no labor.
        public static DecisionResult Respond(CommittedDecisionContext recipient, BilateralRequest request,
            CommittedDecisionNotice delivery, DecisionReadPoint termsAt, ResponseTerms terms,
            PlayerDecisionCommand command = null)
        {
            if (recipient == null || request == null || terms == null) throw new ArgumentNullException();
            if (!request.Respondent.Matches(recipient) || !IsRequest(recipient, request, delivery))
                return Empty("request_not_known_to_recipient");
            if (recipient.DecisionDay > request.Intent.ThroughDay)
                return Empty("request_expired");
            if (string.IsNullOrWhiteSpace(terms.ReplyPlace))
                return Empty("no_response_channel");
            var n = delivery.Notice;
            DecisionOpportunity Option(string action, int utility) => new DecisionOpportunity {
                Id = request.Intent.Id + (action == RefuseAction ? "/0-refuse" : "/1-accept"),
                Action = action, TargetId = request.Requester.ActorId,
                BusinessKey = request.BusinessKey, GoalId = request.Intent.GoalId,
                PlaceId = terms.ReplyPlace, Approach = "answer_received_request",
                FromDay = n.ReceivedDay, ThroughDay = Math.Min(n.ThroughDay, request.Intent.ThroughDay),
                Utility = utility, Cadence = DecisionCadence.Deliberation, RequiredNoticeId = n.Id,
                NoticeSource = n.Source, NoticeTopic = n.Topic, NoticeSubjectId = n.SubjectId, NoticeReferenceId = n.ReferenceId
            };
            var accept = Option(AcceptAction, terms.AcceptUtility);
            accept.Risk = terms.AcceptRisk; accept.WorkHours = terms.WorkHours; accept.MinimumStamina = terms.MinimumStamina;
            accept.Capability = terms.Capability; accept.MinimumSkill = terms.MinimumSkill; accept.PermissionScope = terms.PermissionScope;
            return recipient.Select(termsAt, new[] { accept, Option(RefuseAction, terms.RefuseUtility) }, command);
        }

        // Only the requester's own committed reply can serve as a subsequent
        // consent prerequisite. The original respondent's intent is insufficient.
        public static CommittedDecisionNotice ProjectReply(CommittedDecisionContext requester, BilateralRequest request,
            PersonActionIntent answer, CommittedDecisionNotice reply)
        {
            if (requester == null || request == null || answer?.ReadAt == null || reply == null ||
                !request.Requester.Matches(requester) || !requester.HasCommit(request.Intent.ReadAt) ||
                !requester.HasCommit(answer.ReadAt) || !requester.Knows(reply))
                return null;
            var response = ResponseFor(request, answer);
            if (response.Length == 0 || !ReplyMatches(requester, request, reply.Notice, answer.Id,
                    response, answer.CreatedDay, answer.ThroughDay))
                return null;
            return reply;
        }

        // Capture only at the point where Respond actually emitted this intent.
        // The responsible domain may persist the row beside its real reply.
        public static Record CaptureAnswer(BilateralRequest request, PersonActionIntent answer, CommittedDecisionNotice requestDelivery)
        {
            if (request == null || answer?.ReadAt == null || requestDelivery == null ||
                !IsRequestEnvelope(request, requestDelivery.Notice) ||
                requestDelivery.Notice.Status != "received" || requestDelivery.Notice.ReceivedDay != requestDelivery.Commit.Day ||
                requestDelivery.Commit.WorldKey != answer.ReadAt.WorldKey || requestDelivery.Commit.Version > answer.ReadAt.Version ||
                requestDelivery.Commit.Version == answer.ReadAt.Version && !requestDelivery.Commit.Same(answer.ReadAt) ||
                requestDelivery.Notice.ReceivedDay > answer.CreatedDay ||
                !answer.BasisIds.Contains(requestDelivery.Notice.Id)) return null;
            string response = ResponseFor(request, answer);
            if (response.Length == 0) return null;
            var record = new Record();
            record.Text["request_intent"] = request.Intent.Id;
            record.Text["request_receipt"] = requestDelivery.Notice.Id;
            record.Text["business_key"] = request.BusinessKey;
            record.Text["answer_intent"] = answer.Id;
            record.Text["response"] = response;
            record.Text["source"] = answer.ActorAddress;
            record.Text["recipient"] = request.Requester.Address;
            record.Text["answer_world"] = answer.ReadAt.WorldKey;
            record.Text["answer_commit"] = answer.ReadAt.CommitId;
            record.Numbers["answer_version"] = answer.ReadAt.Version;
            record.Numbers["answer_day"] = answer.ReadAt.Day;
            record.Numbers["answer_phase"] = (int)answer.ReadAt.Phase;
            record.Numbers["created_day"] = answer.CreatedDay;
            record.Numbers["through_day"] = answer.ThroughDay;
            return record;
        }

        // The domain supplies the archived row from the batch that actually
        // issued the reply. Current permissions are read only for fulfillment.
        public static DecisionResult ProceedRecorded(CommittedDecisionContext requester, BilateralRequest request,
            Record archivedAnswer, DecisionReadPoint emittedAt, CommittedDecisionNotice reply,
            DecisionReadPoint opportunityAt, DecisionOpportunity action, PlayerDecisionCommand command = null)
        {
            if (action == null || request == null || requester == null) throw new ArgumentNullException();
            if (archivedAnswer == null || reply == null || !request.Requester.Matches(requester) ||
                !requester.HasCommit(request.Intent.ReadAt) || !requester.HasCommit(emittedAt) || !requester.Knows(reply) ||
                emittedAt.Day != reply.Notice.SentDay || emittedAt.Version > reply.Commit.Version ||
                archivedAnswer.S("request_intent") != request.Intent.Id || archivedAnswer.S("business_key") != request.BusinessKey ||
                archivedAnswer.S("source") != request.Respondent.Address || archivedAnswer.S("recipient") != request.Requester.Address ||
                string.IsNullOrWhiteSpace(archivedAnswer.S("request_receipt")) ||
                archivedAnswer.S("request_receipt") != reply.Notice.PriorReceiptId ||
                archivedAnswer.S("response") != "accepted" || string.IsNullOrWhiteSpace(archivedAnswer.S("answer_intent")))
                return Empty("no_matching_accepted_reply");
            long day = archivedAnswer.N("answer_day"), created = archivedAnswer.N("created_day"),
                through = archivedAnswer.N("through_day"), version = archivedAnswer.N("answer_version"),
                phase = archivedAnswer.N("answer_phase", -1);
            if (day < 1 || day > int.MaxValue || created < day || created > int.MaxValue || through < created ||
                through > request.Intent.ThroughDay || version < request.Intent.ReadAt.Version || version > emittedAt.Version ||
                phase < (int)DecisionReadPhase.P1Committed || phase > (int)DecisionReadPhase.DayClosed ||
                string.IsNullOrWhiteSpace(archivedAnswer.S("answer_world")) || string.IsNullOrWhiteSpace(archivedAnswer.S("answer_commit")))
                return Empty("no_matching_accepted_reply");
            var read = new DecisionReadPoint(archivedAnswer.S("answer_world"), archivedAnswer.S("answer_commit"),
                version, (int)day, (DecisionReadPhase)phase);
            if (!requester.HasCommit(read) ||
                !ReplyMatches(requester, request, reply.Notice, archivedAnswer.S("answer_intent"), "accepted", (int)created, (int)through))
                return Empty("no_matching_accepted_reply");
            return SelectPerformance(requester, request, opportunityAt, action, command);
        }

        public static DecisionResult Proceed(CommittedDecisionContext requester, BilateralRequest request,
            PersonActionIntent answer, CommittedDecisionNotice reply, DecisionReadPoint opportunityAt,
            DecisionOpportunity action, PlayerDecisionCommand command = null)
        {
            if (action == null || request == null || requester == null) throw new ArgumentNullException();
            var known = ProjectReply(requester, request, answer, reply);
            if (known == null || known.Notice.Response != "accepted") return Empty("no_matching_accepted_reply");
            return SelectPerformance(requester, request, opportunityAt, action, command);
        }

        private static DecisionResult SelectPerformance(CommittedDecisionContext requester, BilateralRequest request,
            DecisionReadPoint opportunityAt, DecisionOpportunity action, PlayerDecisionCommand command)
        {
            if (action.BusinessKey != request.BusinessKey || action.TargetId != request.Respondent.ActorId ||
                action.ConsentAddress != request.Respondent.Address || action.ConsentSubjectId != request.BusinessKey ||
                action.ThroughDay > request.Intent.ThroughDay)
                return Empty("performance_outside_original_request");
            return requester.Select(opportunityAt, new[] { action }, command);
        }

        private static string ResponseFor(BilateralRequest request, PersonActionIntent answer)
        {
            if (answer.ActorId != request.Respondent.ActorId || answer.ActorAddress != request.Respondent.Address ||
                answer.ActorKind != request.Respondent.Kind || answer.TargetId != request.Requester.ActorId ||
                answer.BusinessKey != request.BusinessKey) return "";
            if (answer.Action == AcceptAction && answer.OpportunityId == request.Intent.Id + "/1-accept") return "accepted";
            if (answer.Action == RefuseAction && answer.OpportunityId == request.Intent.Id + "/0-refuse") return "refused";
            return "";
        }

        private static bool ReplyMatches(CommittedDecisionContext requester, BilateralRequest request, DecisionNotice n,
            string answerId, string expected, int created, int through) =>
            n.Source == request.Respondent.Address && n.Recipient == request.Requester.Address &&
            n.Topic == ReplyTopic && n.ReferenceId == answerId && n.SubjectId == request.BusinessKey &&
            n.Response == expected && n.SentDay >= created && n.SentDay <= through &&
            n.ThroughDay <= request.Intent.ThroughDay && n.ThroughDay >= requester.DecisionDay;

        private static bool IsRequest(CommittedDecisionContext recipient, BilateralRequest request, CommittedDecisionNotice delivery)
        {
            if (delivery == null || !recipient.HasCommit(request.Intent.ReadAt) || !recipient.Knows(delivery))
                return false;
            return IsRequestEnvelope(request, delivery.Notice);
        }

        private static bool IsRequestEnvelope(BilateralRequest request, DecisionNotice n) =>
            n.Source == request.Requester.Address && n.Recipient == request.Respondent.Address &&
                n.Topic == RequestTopic && n.ReferenceId == request.Intent.Id && n.SubjectId == request.BusinessKey &&
                n.SentDay >= request.Intent.CreatedDay && n.SentDay <= request.Intent.ThroughDay;

        private static DecisionResult Empty(string reason) =>
            new DecisionResult(null, reason, Array.Empty<CandidateEvaluation>());
    }
}
