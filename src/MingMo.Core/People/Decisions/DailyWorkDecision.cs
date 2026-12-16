using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Decisions
{
    // The domain supplies only currently lawful options and the complete
    // authorized revision chain for each matter. This does not create rights.
    // A day window is the owner's remaining time AFTER all actual charges
    // and outstanding holds. Its unit is hours, never worker-months or people.
    public static class DailyWorkDecision
    {
        public const string Care = "provide_care";
        public const string Office = "office_duty";
        public const string CareOffer = "household_care_offer";
        public const string OfficeOffer = "office_duty_offer";

        public static DecisionResult Select(PersonDecisionContext actor, DecisionReadPoint cut,
            ContactParty owner, DecisionReadPoint windowAt, int workDay, string windowBasis,
            long? availableHours, IEnumerable<DecisionOpportunity> options,
            IEnumerable<DecisionReadPoint> ancestors, IEnumerable<CommittedDecisionNotice> received,
            IEnumerable<CommittedMatterRevision> revisions)
        {
            DecisionResult Hold(string reason) => new DecisionResult(null, reason, Array.Empty<CandidateEvaluation>());
            if (actor == null || cut == null || options == null || ancestors == null || received == null)
                throw new ArgumentNullException();
            if (owner == null || actor.ActorId != owner.ActorId || actor.ActorKind != owner.Kind ||
                actor.Address != owner.Address || actor.PlayerControlled)
                return Hold("daily_work_owner_unproven");
            if (!cut.Same(windowAt) || cut.Phase != DecisionReadPhase.DayClosed ||
                workDay != actor.Day || (long)cut.Day + 1 != workDay ||
                string.IsNullOrWhiteSpace(windowBasis) || !availableHours.HasValue || availableHours.Value < 0)
                return Hold("daily_work_window_unproven");
            if (availableHours.Value == 0) return Hold("daily_work_window_occupied");

            var notices = received.ToArray();
            var context = DecisionCutoff.Bind(actor, cut, windowAt, ancestors, notices, null,
                (int)Math.Min(int.MaxValue, availableHours.Value), windowBasis);
            var known = notices.Where(context.Knows).Select(row => row.Notice).ToArray();
            var terms = revisions?.ToArray();
            var permits = actor.Permissions.ToLookup(p => p.Id, StringComparer.Ordinal);
            var eligible = new List<DecisionOpportunity>();
            foreach (var group in options.GroupBy(o => o.NoticeTopic, StringComparer.Ordinal))
            {
                var heads = CommittedMatter.ReadKnown(known, group.Key, terms);
                foreach (var option in group)
                {
                    if (option.WorkHours <= 0 || string.IsNullOrWhiteSpace(option.RequiredPermissionId) ||
                        permits[option.RequiredPermissionId].Count() != 1 ||
                        option.PermissionScope != option.Action || string.IsNullOrWhiteSpace(option.BusinessKey) ||
                        option.NoticeReferenceId != option.BusinessKey || option.NoticeSubjectId != option.Id ||
                        !heads.TryGetValue((option.NoticeSource, option.BusinessKey), out var head) ||
                        !head.Allows(option.Id, "", workDay) || head.ReceiptId != option.RequiredNoticeId)
                        continue;
                    if (option.Action == Care)
                    {
                        var home = actor.Household;
                        if (group.Key != CareOffer || home.ObligationId != option.BusinessKey ||
                            option.FulfilledHouseholdObligation != home.ObligationId ||
                            home.HomeId != option.PlaceId || home.DutyThroughDay < workDay) continue;
                    }
                    else if (option.FulfilledHouseholdObligation.Length != 0 ||
                        !(option.Action == Office && group.Key == OfficeOffer ||
                          option.Action == WageWorkDecision.RequestAction && group.Key == WageWorkDecision.OfferTopic &&
                          option.NoticeSource == option.TargetId &&
                          option.Approach != "conditional_trial" && option.Approach != WageWorkDecision.RenewalApproach))
                        continue;
                    eligible.Add(option);
                }
            }
            // One decision, not one choice per domain. The next day must
            // re-read actual remaining time, even if a past commitment expired.
            return eligible.Count == 0 ? Hold("daily_work_terms_unproven") : context.Select(cut, eligible);
        }
    }
}
