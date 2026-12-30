using System;
using System.Collections.Generic;

namespace MingMo.Core.People.Decisions
{
    public enum DecisionActorKind { Person, Group }

    // Read-only to the solver. The caller supplies a cutoff projection, never a global ledger.
    public sealed class PersonDecisionContext
    {
        public string ActorId { get; set; } = "";
        public DecisionActorKind ActorKind { get; set; }
        public string Address { get; set; } = "";
        public int Day { get; set; }
        public string Resolution { get; set; } = "";
        public DecisionReadPoint ReadAt { get; internal set; }
        internal string DailyWorkBasis { get; set; } = "";
        internal Func<string, DecisionReadPoint, bool> ReceiptCommittedAt { get; set; }
        public DecisionCadence AllowedCadences { get; set; } = DecisionCadence.All;
        public bool PlayerControlled { get; set; }
        public HouseholdDecisionInput Household { get; set; } = new HouseholdDecisionInput();
        public HealthDecisionInput Health { get; set; } = new HealthDecisionInput();
        public IReadOnlyList<KnownRelationship> Relationships { get; set; } = Array.Empty<KnownRelationship>();
        public IReadOnlyList<DecisionPermission> Permissions { get; set; } = Array.Empty<DecisionPermission>();
        public IReadOnlyDictionary<string,int> Skills { get; set; } = new Dictionary<string,int>();
        public IReadOnlyList<DecisionNotice> Notices { get; set; } = Array.Empty<DecisionNotice>();
        public DecisionCommitment Commitment { get; set; }
        public int RiskAversion { get; set; }

        // Legacy relationships have no matter key. Keep all actual
        // duties, receipts and constraints, without carrying a general
        // opinion of somebody into an unrelated personal project.
        internal PersonDecisionContext ForAgenda()
        {
            if (Relationships.Count == 0) return this;
            var view = (PersonDecisionContext)MemberwiseClone();
            view.Relationships = Array.Empty<KnownRelationship>();
            return view;
        }
    }

    public sealed class HouseholdDecisionInput
    {
        public string HomeId { get; set; } = "";
        public string ObligationId { get; set; } = "";
        public int DutyThroughDay { get; set; }
        public bool MustRemainHome { get; set; }
        public int CarePriority { get; set; }
    }

    public sealed class HealthDecisionInput
    {
        public int PerceivedWorkHours { get; set; }
        public int PerceivedStamina { get; set; }
    }

    public sealed class KnownRelationship
    {
        public string ActorId { get; set; } = "";
        public string TargetId { get; set; } = "";
        public int Trust { get; set; }
        public string BasisId { get; set; } = "";
        internal ContactRelationship DeliveredContact { get; set; }
    }

    public sealed class DecisionPermission
    {
        public string Id { get; set; } = "";
        public string ActorId { get; set; } = "";
        public string Scope { get; set; } = "";
        public string TargetId { get; set; } = "";
        public int FromDay { get; set; }
        public int ThroughDay { get; set; }
    }

    public sealed class DecisionNotice
    {
        public string Id { get; set; } = "";
        public string Source { get; set; } = "";
        public string Recipient { get; set; } = "";
        public string Topic { get; set; } = "";
        public string SubjectId { get; set; } = "";
        public int SentDay { get; set; }
        public int ReceivedDay { get; set; }
        public int ThroughDay { get; set; }
        public string Status { get; set; } = "";
        public string Response { get; set; } = "";
        public string ReferenceId { get; set; } = "";
        public string PriorReceiptId { get; set; } = "";
    }

    public sealed class DecisionNoticeRequirement
    {
        public DecisionNoticeRequirement(string id, string source, string topic, string subjectId, string referenceId)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(topic) ||
                string.IsNullOrWhiteSpace(subjectId) || string.IsNullOrWhiteSpace(referenceId))
                throw new ArgumentException("An independent notice requires its complete evidence identity.");
            Id = id; Source = source; Topic = topic; SubjectId = subjectId; ReferenceId = referenceId;
        }

        public string Id { get; }
        public string Source { get; }
        public string Topic { get; }
        public string SubjectId { get; }
        public string ReferenceId { get; }
    }

    public sealed class DecisionCommitment
    {
        public string Id { get; set; } = "";
        public string GoalId { get; set; } = "";
        public string OpportunityId { get; set; } = "";
        public int ThroughDay { get; set; }
        public int ContinuationPriority { get; set; }
        public IReadOnlyList<string> IncompatibleActionIds { get; set; } = Array.Empty<string>();
        public IReadOnlyList<MethodFailure> FailedMethods { get; set; } = Array.Empty<MethodFailure>();
    }

    // Offered and reachable targets come from the calling domain. All numbers are
    // subjective choice inputs or prerequisites for a proposed action.
    public sealed class DecisionOpportunity
    {
        public string Id { get; set; } = "";
        public string GoalId { get; set; } = "";
        public DecisionCadence Cadence { get; set; } = DecisionCadence.Routine;
        public string BusinessKey { get; set; } = "";
        public WageFoodConfirmation Confirmation { get; set; }
        public string Action { get; set; } = "";
        public string TargetId { get; set; } = "";
        public string PlaceId { get; set; } = "";
        public string Approach { get; set; } = "";
        public int FromDay { get; set; }
        public int ThroughDay { get; set; }
        public int Utility { get; set; }
        public int Risk { get; set; }
        public int WorkHours { get; set; }
        public int MinimumStamina { get; set; }
        public string Capability { get; set; } = "";
        public int MinimumSkill { get; set; }
        public string RequiredPermissionId { get; set; } = "";
        public string PermissionScope { get; set; } = "";
        public string FulfilledHouseholdObligation { get; set; } = "";
        public string RequiredNoticeId { get; set; } = "";
        public string NoticeTopic { get; set; } = "";
        public string NoticeSource { get; set; } = "";
        public string NoticeSubjectId { get; set; } = "";
        public string NoticeReferenceId { get; set; } = "";
        public DecisionNoticeRequirement AdditionalNotice { get; set; }
        public string ConsentAddress { get; set; } = "";
        public string ConsentSubjectId { get; set; } = "";
    }

    public sealed class PlayerDecisionCommand
    {
        public string ControllerId { get; set; } = "";
        public string ActorId { get; set; } = "";
        public string OpportunityId { get; set; } = "";
        public string PermissionId { get; set; } = "";
    }
}
