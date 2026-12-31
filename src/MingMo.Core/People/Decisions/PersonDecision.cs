using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MingMo.Core.People.Decisions
{
    // This value is a proposal only. Settlement must resolve the actor, resource
    // owner, real permission, capacity, timing and independent consent again.
    public sealed class PersonActionIntent
    {
        internal PersonActionIntent(string id, PersonDecisionContext context, DecisionOpportunity opportunity,
            int throughDay, IReadOnlyList<string> basisIds, WageFoodConfirmation confirmation)
        {
            Id = id; ActorId = context.ActorId; TargetId = opportunity.TargetId; Action = opportunity.Action;
            ActorKind = context.ActorKind;
            ActorAddress = context.Address;
            OpportunityId = opportunity.Id; Approach = opportunity.Approach; PlaceId = opportunity.PlaceId;
            GoalId = opportunity.GoalId; Cadence = opportunity.Cadence;
            Capability = opportunity.Capability;
            MinimumSkill = opportunity.MinimumSkill;
            MinimumStamina = opportunity.MinimumStamina;
            BusinessKey = opportunity.BusinessKey.Length == 0 ? opportunity.Id : opportunity.BusinessKey;
            ReadAt = context.ReadAt;
            PriorPurchase = confirmation?.PurchaseId ?? "";
            PriorPurchaseBusinessKey = confirmation?.PriorBusinessKey ?? "";
            if (confirmation != null) Approach = "confirmed_owned_stock";
            CreatedDay = context.Day; ThroughDay = throughDay; Resolution = context.Resolution;
            BasisIds = Array.AsReadOnly(basisIds.ToArray()); WorkHours = opportunity.WorkHours;
        }

        public string Id { get; }
        public string ActorId { get; }
        public DecisionActorKind ActorKind { get; }
        public string ActorAddress { get; }
        public string TargetId { get; }
        public string Action { get; }
        public string OpportunityId { get; }
        public string Approach { get; }
        public string GoalId { get; }
        public DecisionCadence Cadence { get; }
        public string BusinessKey { get; }
        public DecisionReadPoint ReadAt { get; }
        public string PriorPurchase { get; }
        public string PriorPurchaseBusinessKey { get; }
        public string PlaceId { get; }
        public int CreatedDay { get; }
        public int ThroughDay { get; }
        public string Resolution { get; }
        public IReadOnlyList<string> BasisIds { get; }
        public int WorkHours { get; }
        public string Capability { get; }
        public int MinimumSkill { get; }
        public int MinimumStamina { get; }
    }

    public sealed class CandidateEvaluation
    {
        internal CandidateEvaluation(string opportunityId, string reason, long score)
        { OpportunityId = opportunityId; Reason = reason; Score = score; }
        public string OpportunityId { get; }
        public string Reason { get; }
        public long Score { get; }
    }

    public sealed class DecisionResult
    {
        internal DecisionResult(PersonActionIntent intent, string reason, IEnumerable<CandidateEvaluation> evaluations)
        { Intent = intent; Reason = reason; Evaluations = Array.AsReadOnly(evaluations.ToArray()); }
        public PersonActionIntent Intent { get; }
        public string Reason { get; }
        public IReadOnlyList<CandidateEvaluation> Evaluations { get; }
    }

    public static class PersonDecision
    {
        public const string RulesVersion = "person-intent/2";
        private static readonly StringComparer Ids = StringComparer.Ordinal;

        public static DecisionResult Select(PersonDecisionContext c, IEnumerable<DecisionOpportunity> opportunities,
            PlayerDecisionCommand command = null)
        {
            if (c == null) throw new ArgumentNullException(nameof(c));
            if (opportunities == null) throw new ArgumentNullException(nameof(opportunities));
            if (c.Day < 1 || string.IsNullOrWhiteSpace(c.ActorId) || !HasDecisionAddress(c) ||
                string.IsNullOrWhiteSpace(c.Resolution))
                throw new ArgumentException("Decision cutoff requires actor, address, day and source resolution.", nameof(c));
            if (c.PlayerControlled && command == null)
                return new DecisionResult(null, "player_command_required", Array.Empty<CandidateEvaluation>());
            if (command != null && (!c.PlayerControlled || c.ActorKind != DecisionActorKind.Person || command.ActorId != c.ActorId ||
                string.IsNullOrWhiteSpace(command.ControllerId) || string.IsNullOrWhiteSpace(command.OpportunityId)))
                return new DecisionResult(null, "player_command_unbound", Array.Empty<CandidateEvaluation>());
            var options = opportunities.OrderBy(o => o.Id, Ids).ToArray();
            if (options.Any(o => string.IsNullOrWhiteSpace(o.Id)) ||
                options.Select(o => o.Id).Distinct(Ids).Count() != options.Length)
                throw new ArgumentException("Opportunity IDs must be nonempty and unique.", nameof(opportunities));
            var evaluated = new List<CandidateEvaluation>();
            PersonActionIntent chosen = null;
            long bestScore = long.MinValue;
            foreach (var option in options)
            {
                if (command != null && command.OpportunityId != option.Id) continue;
                var result = Evaluate(c, option, command, out var intent);
                evaluated.Add(result);
                if (intent != null && result.Score > bestScore)
                { chosen = intent; bestScore = result.Score; }
            }
            return new DecisionResult(chosen, chosen != null ? "selected" :
                evaluated.Count == 1 && command != null ? evaluated[0].Reason : "no_feasible_opportunity", evaluated);
        }

        private static CandidateEvaluation Evaluate(PersonDecisionContext c, DecisionOpportunity o,
            PlayerDecisionCommand command, out PersonActionIntent intent)
        {
            intent = null;
            CandidateEvaluation Reject(string reason) => new CandidateEvaluation(o.Id, reason, 0);
            if (string.IsNullOrWhiteSpace(o.Action) || string.IsNullOrWhiteSpace(o.TargetId) ||
                string.IsNullOrWhiteSpace(o.PlaceId) || string.IsNullOrWhiteSpace(o.Approach) ||
                o.FromDay < 1 || c.Day < o.FromDay || c.Day > o.ThroughDay)
                return Reject("outside_opportunity_window");
            if (!DecisionSchedule.IsSingleCadence(o.Cadence) ||
                (command == null && (c.AllowedCadences & o.Cadence) == 0))
                return Reject("not_scheduled_at_this_cutoff");
            int through = o.ThroughDay;
            var basis = new List<string>();
            var home = c.Household;
            bool duty = home.ObligationId.Length > 0 && c.Day <= home.DutyThroughDay;
            bool fulfilsDuty = duty && o.FulfilledHouseholdObligation == home.ObligationId && o.PlaceId == home.HomeId;
            if (duty && home.MustRemainHome && o.PlaceId != home.HomeId) return Reject("household_duty_at_home");
            if (o.WorkHours < 0 || o.MinimumStamina < 0 ||
                o.WorkHours > c.Health.PerceivedWorkHours || o.MinimumStamina > c.Health.PerceivedStamina)
                return Reject("perceived_work_limit");
            if (o.MinimumSkill < 0 || (o.Capability.Length == 0 && o.MinimumSkill != 0) ||
                (o.Capability.Length > 0 && (!c.Skills.TryGetValue(o.Capability, out var skill) || skill < o.MinimumSkill)))
                return Reject("capability_unavailable");
            if (c.DailyWorkBasis.Length > 0)
            {
                basis.Add(c.DailyWorkBasis);
                through = Math.Min(through, c.Day);
            }
            string permit = string.IsNullOrEmpty(o.RequiredPermissionId) ? null : o.RequiredPermissionId;
            if ((permit != null && o.PermissionScope.Length == 0) ||
                (o.PermissionScope.Length > 0 && !Scope(c, o.PermissionScope, o.TargetId, permit, basis, ref through)))
                return Reject("permission_unavailable");
            if (command != null && (string.IsNullOrWhiteSpace(command.PermissionId) ||
                !Scope(c, "control:" + command.ControllerId, o.Id, command.PermissionId, basis, ref through)))
                return Reject("player_not_authorized");

            if (o.RequiredNoticeId.Length > 0 || o.NoticeTopic.Length > 0 || o.NoticeSource.Length > 0 ||
                o.NoticeSubjectId.Length > 0 || o.NoticeReferenceId.Length > 0)
            {
                var notice = ReadRequiredNotice(c, o.RequiredNoticeId, o.NoticeSource, o.NoticeTopic,
                    o.NoticeSubjectId.Length == 0 ? o.Id : o.NoticeSubjectId, o.NoticeReferenceId);
                if (notice == null) return Reject("required_notice_unknown");
                basis.Add(notice.Id); through = Math.Min(through, notice.ThroughDay);
            }
            var additional = o.AdditionalNotice;
            if (additional != null)
            {
                // The second proof is independent and must be in this committed
                // read. A date-only or unbound envelope does not qualify.
                if (c.ReadAt == null || !basis.Contains(o.RequiredNoticeId) || additional.Id == o.RequiredNoticeId)
                    return Reject("additional_notice_unknown");
                var notice = ReadRequiredNotice(c, additional.Id, additional.Source, additional.Topic,
                    additional.SubjectId, additional.ReferenceId);
                if (notice == null) return Reject("additional_notice_unknown");
                basis.Add(notice.Id); through = Math.Min(through, notice.ThroughDay);
            }
            if (o.ConsentAddress.Length > 0 || o.ConsentSubjectId.Length > 0)
            {
                if (!(IsPersonAddress(o.ConsentAddress) || HasPrefix(o.ConsentAddress, "group:")) || o.ConsentSubjectId.Length == 0)
                    return Reject("counterparty_consent_unknown");
                var response = c.Notices.Where(n => Delivered(c, n) && n.Source == o.ConsentAddress &&
                    n.Topic == "consent_reply" && n.SubjectId == o.ConsentSubjectId &&
                    (n.Response == "accepted" || n.Response == "refused"))
                    .OrderByDescending(n => n.SentDay).ThenByDescending(n => n.Response == "refused")
                    .ThenBy(n => n.Id, Ids).FirstOrDefault();
                // A newer expired response cannot restore superseded permission.
                if (response == null || response.ThroughDay < c.Day) return Reject("counterparty_consent_unknown");
                if (response.Response == "refused") return Reject("counterparty_refused");
                basis.Add(response.Id); through = Math.Min(through, response.ThroughDay);
            }

            var commitment = c.Commitment;
            bool continuing = commitment != null && commitment.Id.Length > 0 && c.Day <= commitment.ThroughDay;
            bool sameGoal = continuing && commitment.GoalId.Length > 0 && commitment.GoalId == o.GoalId;
            if (continuing && commitment.OpportunityId != o.Id && commitment.IncompatibleActionIds.Contains(o.Id))
                return Reject("existing_commitment");
            if (sameGoal && commitment.FailedMethods.Any(f => f.OpportunityId == o.Id))
                return Reject("known_method_failure");
            var relationship = c.Relationships.Where(r => r.ActorId == c.ActorId && r.TargetId == o.TargetId &&
                    (r.DeliveredContact == null || c.ReadAt != null))
                .OrderBy(r => r.BasisId, Ids).FirstOrDefault();
            long score = (long)o.Utility - (long)o.Risk * c.RiskAversion + (relationship?.Trust ?? 0);
            if (relationship != null && relationship.BasisId.Length > 0) basis.Add(relationship.BasisId);
            if (fulfilsDuty) { score += home.CarePriority; basis.Add(home.ObligationId); }
            if (continuing && (sameGoal || commitment.OpportunityId == o.Id))
            {
                score += commitment.ContinuationPriority;
                basis.Add(commitment.Id);
                if (sameGoal) basis.AddRange(commitment.FailedMethods.Select(f => f.OutcomeId));
            }
            var confirmation = o.Confirmation;
            if (confirmation != null && confirmation.Applies(c, o))
            {
                basis.Add(confirmation.ReceiptId);
                basis.Add(confirmation.PurchaseId);
            }
            else confirmation = null;
            var basisIds = basis.Distinct(Ids).OrderBy(k => k, Ids).ToArray();
            intent = new PersonActionIntent(StableId(c, o, through, basisIds), c, o, through, basisIds, confirmation);
            return new CandidateEvaluation(o.Id, "feasible", score);
        }

        internal static bool IsPersonAddress(string address) =>
            HasPrefix(address, "person:");

        private static DecisionNotice ReadRequiredNotice(PersonDecisionContext actor, string id, string source,
            string topic, string subject, string reference)
        {
            if (source.Length == 0 || topic.Length == 0) return null;
            var matches = actor.Notices.Where(n => n.Id == id && Delivered(actor, n) &&
                n.Source == source && n.Topic == topic && n.SubjectId == subject &&
                (reference.Length == 0 || n.ReferenceId == reference)).Take(2).ToArray();
            return matches.Length == 1 && matches[0].ThroughDay >= actor.Day ? matches[0] : null;
        }

        private static bool HasPrefix(string address, string prefix) =>
            address != null && address.StartsWith(prefix, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(address.Substring(prefix.Length));

        internal static bool HasDecisionAddress(PersonDecisionContext c)
        {
            if (c.ActorKind == DecisionActorKind.Person) return IsPersonAddress(c.Address);
            if (c.ActorKind != DecisionActorKind.Group || !HasPrefix(c.Address, "group:")) return false;
            return c.Address == (HasPrefix(c.ActorId, "group:") ? c.ActorId : "group:" + c.ActorId);
        }

        internal static bool Delivered(PersonDecisionContext c, DecisionNotice n) =>
            n.Id.Length > 0 && n.Recipient == c.Address && n.Status == "received" &&
            n.SentDay >= 1 && n.ReceivedDay >= n.SentDay && n.ReceivedDay <= c.Day;

        private static bool Scope(PersonDecisionContext c, string scope, string target, string id, List<string> basis, ref int through)
        {
            var right = c.Permissions.Where(p => p.Id.Length > 0 && p.ActorId == c.ActorId &&
                p.Scope == scope && p.TargetId == target && (id == null || p.Id == id) &&
                p.FromDay >= 1 && p.FromDay <= c.Day && c.Day <= p.ThroughDay)
                .OrderByDescending(p => p.ThroughDay).ThenBy(p => p.Id, Ids).FirstOrDefault();
            if (right == null) return false;
            basis.Add(right.Id); through = Math.Min(through, right.ThroughDay); return true;
        }

        internal static string StableId(PersonDecisionContext c, DecisionOpportunity o, int through, IEnumerable<string> basis)
        {
            // Preserve IDs for unconditioned terms. A distinct frame prevents a
            // receipt for a different minimum from authorizing a reassignment.
            string version = RulesVersion;
            if (o.Capability.Length != 0 || o.MinimumSkill != 0 || o.MinimumStamina != 0)
                version += "/conditions/" + o.MinimumStamina.ToString(CultureInfo.InvariantCulture) + "/" +
                    o.MinimumSkill.ToString(CultureInfo.InvariantCulture) + "/" + o.Capability;
            var keys = new[] { version, c.ActorId, o.Id, o.Action, o.TargetId, o.PlaceId, o.Approach,
                c.Resolution, c.Day.ToString(CultureInfo.InvariantCulture), through.ToString(CultureInfo.InvariantCulture),
                o.WorkHours.ToString(CultureInfo.InvariantCulture), o.GoalId,
                ((int)o.Cadence).ToString(CultureInfo.InvariantCulture),
                ((int)c.ActorKind).ToString(CultureInfo.InvariantCulture), o.BusinessKey,
                c.ReadAt?.WorldKey ?? "", c.ReadAt?.CommitId ?? "" }.Concat(basis);
            var framed = string.Concat(keys.Select(k => k.Length.ToString(CultureInfo.InvariantCulture) + ":" + k));
            using (var sha = SHA256.Create())
                return "person-intent/" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(framed))).Replace("-", "").ToLowerInvariant();
        }
    }
}
