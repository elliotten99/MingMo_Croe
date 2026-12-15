using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.Decisions
{
    // One read-only projection per existing work obligation, never one copy per
    // resulting slice. Only the domain owner can certify a transfer or retention.
    // A null holder means unresolved, not cancelled. No proportional inheritance.
    public sealed class SplitWorkDuty
    {
        public DecisionReadPoint AsOf { get; set; }
        public DecisionReadPoint AssignedAt { get; set; }
        public string AssignmentFact { get; set; } = "";
        public string Issuer { get; set; } = "";
        public string RequestIntentId { get; set; } = "";
        public string BusinessKey { get; set; } = "";
        public string Region { get; set; } = "";
        public long Affected { get; set; }
        public string Coverage { get; set; } = "";
        public long SourceRevision { get; set; }
        public string SourceSlice { get; set; } = "";
        public string SplitFact { get; set; } = "";
        public ContactParty Holder { get; set; }
        public string PermissionScope { get; set; } = "";
        public int? PerformedHours { get; set; }
        public int AgreedHours { get; set; }
        public int? ReservedHours { get; set; }
    }

    public static class SplitCommitment
    {
        public const string AssignmentTopic = "work_duty_assignment";

        // Only for a confirmed, still binding work duty, not a personal goal or
        // an unanswered request. Supply ALL current claims for this business key
        // from the same committed read. No source actor state is copied.
        public static DecisionResult Select(CommittedDecisionContext reader, ResidentRefinement split,
            BilateralRequest original, IEnumerable<SplitWorkDuty> claims,
            CommittedDecisionNotice receipt, CommittedDecisionNotice consent, DecisionOpportunity work)
        {
            DecisionResult Hold(string reason) => new DecisionResult(null, reason, Array.Empty<CandidateEvaluation>());
            if (reader == null || split == null || original == null || claims == null || work == null)
                throw new ArgumentNullException();
            if (original.Requester.Kind != DecisionActorKind.Group || split.Affected <= 0 ||
                split.Projection.Revision <= split.SourceRevision || !reader.HasCommit(original.Intent.ReadAt))
                return Hold("unproven_split_origin");
            var rows = claims.Where(x => x.BusinessKey == original.BusinessKey).Take(2).ToArray();
            if (rows.Length != 1) return Hold("duty_holder_unresolved");
            var duty = rows[0];
            if (!reader.ReadAt.Same(duty.AsOf) || !reader.HasCommit(duty.AssignedAt) ||
                duty.AssignedAt.Version <= original.Intent.ReadAt.Version || duty.AssignedAt.Day < original.Intent.CreatedDay ||
                duty.RequestIntentId != original.Intent.Id || duty.Coverage != split.Projection.CensusOrFlow ||
                duty.Region != split.Projection.Region || duty.Affected != split.Affected ||
                duty.SourceRevision != split.SourceRevision || duty.SourceSlice != split.SourceSlice ||
                duty.SplitFact != split.Fact || string.IsNullOrWhiteSpace(duty.AssignmentFact) ||
                string.IsNullOrWhiteSpace(duty.Issuer) || string.IsNullOrWhiteSpace(duty.PermissionScope))
                return Hold("duty_provenance_unproven");
            if (duty.Holder == null || !duty.Holder.Matches(reader) || reader.ActorKind != DecisionActorKind.Group ||
                reader.Address == original.Respondent.Address || reader.ActorId == original.Respondent.ActorId)
                return Hold("duty_holder_unresolved");

            if (!duty.PerformedHours.HasValue || !duty.ReservedHours.HasValue) return Hold("performance_unknown");
            long remaining = (long)duty.AgreedHours - duty.PerformedHours.Value - duty.ReservedHours.Value;
            if (duty.AgreedHours <= 0 || duty.AgreedHours > original.Intent.WorkHours ||
                duty.PerformedHours.Value < 0 || duty.ReservedHours < 0 || remaining < 0)
                return Hold("invalid_work_balance");
            if (remaining == 0) return Hold(duty.ReservedHours == 0 ? "duty_completed" : "duty_already_reserved");

            if (!reader.Knows(receipt) || receipt.Commit.Version < duty.AssignedAt.Version ||
                receipt.Notice.SentDay < duty.AssignedAt.Day || receipt.Notice.Response != "assigned" ||
                receipt.Notice.Source != duty.Issuer || receipt.Notice.Topic != AssignmentTopic ||
                receipt.Notice.SubjectId != duty.AssignmentFact || receipt.Notice.ReferenceId != duty.BusinessKey)
                return Hold("assignment_not_known");

            if (!reader.Knows(consent) || consent.Commit.Version < duty.AssignedAt.Version ||
                consent.Notice.SentDay < duty.AssignedAt.Day || consent.Notice.Source != original.Respondent.Address ||
                consent.Notice.Topic != "consent_reply" || consent.Notice.SubjectId != duty.AssignmentFact ||
                consent.Notice.Response != "accepted" || consent.Notice.ThroughDay < reader.DecisionDay)
                return Hold("assignment_consent_unknown");

            // Do not upgrade trust, grant consent or inherit an older actor's
            // private knowledge. The current actor must pass the regular solver.
            if (work.Action != original.Intent.Action || work.PlaceId != original.Intent.PlaceId ||
                work.TargetId != original.Respondent.ActorId || work.BusinessKey != duty.BusinessKey ||
                work.WorkHours <= 0 || work.WorkHours > remaining || work.ThroughDay > original.Intent.ThroughDay ||
                work.MinimumStamina < original.Intent.MinimumStamina ||
                (original.Intent.Capability.Length != 0 &&
                    (work.Capability != original.Intent.Capability || work.MinimumSkill < original.Intent.MinimumSkill)) ||
                work.PermissionScope != duty.PermissionScope || work.RequiredNoticeId != receipt.Notice.Id ||
                work.NoticeTopic != AssignmentTopic || work.NoticeSource != duty.Issuer ||
                work.NoticeSubjectId != duty.AssignmentFact || work.NoticeReferenceId != duty.BusinessKey ||
                work.ConsentAddress != original.Respondent.Address || work.ConsentSubjectId != duty.AssignmentFact)
                return Hold("outside_assigned_work");
            var choice = reader.Select(reader.ReadAt, new[] {work});
            return choice.Intent != null && !choice.Intent.BasisIds.Contains(consent.Notice.Id)
                ? Hold("assignment_consent_superseded") : choice;
        }
    }
}
