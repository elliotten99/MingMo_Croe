using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Decisions
{
    public sealed class WageWorkOfferRevision : CommittedMatterRevision
    {
        public WageWorkOfferRevision(string issuer, string businessKey, string offerId, int version, string supersedesOfferId = "")
            : base(issuer, businessKey, offerId, version, supersedesOfferId) { }

        public string OfferId => SubjectId;
        public string SupersedesOfferId => SupersedesSubjectId;
    }

    public static class WageWorkDecision
    {
        internal const string DeclineAction = "decline_paid_work";
        public const string RequestAction = "accept_paid_work";
        public const string OfferTopic = "group_paid_work_offer";
        public const string OutcomeTopic = "group_paid_work_outcome";
        public const string RenewalApproach = "renew_paid_work";

        // A regional shift invitation can be answered before that shift has a
        // labour pool. The caller supplies the holder's current trial policy
        // (zero if disabled) and only the still-live RegionalShiftOffer terms.
        // No hours are promised. World rechecks willingness, standing, capacity,
        // funding and receipt of this answer at actual execution.
        public static DecisionResult ProposeTrial(PersonDecisionContext actor, DecisionReadPoint cut,
            string earningsHolder, CommittedDecisionNotice offer, string region,
            long trialLimit, long offeredHours, long unitWage) =>
            unitWage == 1 ? Trial(actor,cut,earningsHolder,offer,region,trialLimit,offeredHours,unitWage)
                : Hold("invalid_regional_shift_terms");

        // Variable prices are read from the same addressed posting, never
        // supplied by an independent quote or another actor's mailbox.
        internal static DecisionResult ProposePostedTrial(PersonDecisionContext actor, DecisionReadPoint cut,
            string earningsHolder, CommittedDecisionNotice offer, string region, long trialLimit, Observation post, long floor)
        {
            var n = offer?.Notice;
            var t = post?.Values;
            if (n == null || t == null || post.Id != n.Id || post.Topic != n.Topic ||
                post.Status != "received" || post.Source != n.Source || post.Recipient != n.Recipient ||
                t.S("recipient") != earningsHolder || t.S("business_key") != n.ReferenceId ||
                t.S("task") != PrivateEmployment.Task || t.N("received_day") != n.ReceivedDay ||
                t.N("sent_day") != n.SentDay || t.N("valid_until") != n.ThroughDay)
                return Hold("invalid_regional_shift_terms");
            return Trial(actor,cut,earningsHolder,offer,region,trialLimit,t.N("hours"),t.N("unit_wage"),floor);
        }

        private static DecisionResult Trial(PersonDecisionContext actor, DecisionReadPoint cut,
            string earningsHolder, CommittedDecisionNotice offer, string region,
            long trialLimit, long offeredHours, long unitWage, long floor = 1)
        {
            if (actor == null || cut == null) throw new ArgumentNullException();
            if (actor.ActorKind != DecisionActorKind.Group || actor.PlayerControlled ||
                string.IsNullOrWhiteSpace(region) || earningsHolder != WageGroupCustody.HolderId(region) ||
                actor.ActorId != earningsHolder || actor.Address != "group:" + earningsHolder)
                return Hold("wage_payee_unproven");
            if (trialLimit <= 0) return Hold("trial_not_authorized");
            var notice = offer?.Notice;
            if (notice == null || notice.Topic != OfferTopic || notice.Source != "region:" + region ||
                string.IsNullOrWhiteSpace(notice.Id) || string.IsNullOrWhiteSpace(notice.SubjectId) ||
                notice.ReferenceId != notice.SubjectId || notice.Response != "" ||
                offeredHours <= 0 || unitWage <= 0)
                return Hold("invalid_regional_shift_terms");
            // Same-day responses cannot read an unclosed delivery. Leave at
            // least one day for the return journey; actual travel can take more.
            if (cut.Phase != DecisionReadPhase.DayClosed || (long)cut.Day + 1 != actor.Day ||
                notice.ReceivedDay != cut.Day || notice.SentDay >= notice.ReceivedDay ||
                actor.Day >= notice.ThroughDay)
                return Hold("outside_trial_reply_window");
            var context = DecisionCutoff.Bind(actor, cut, cut, Array.Empty<DecisionReadPoint>(), new[] {offer});
            if (!context.Knows(offer)) return Hold("trial_offer_not_known");
            return context.Select(cut, new[] {new DecisionOpportunity {
                Id = notice.SubjectId, BusinessKey = notice.ReferenceId,
                Action = unitWage < floor ? DeclineAction : RequestAction,
                TargetId = notice.Source, PlaceId = region,
                Approach = unitWage < floor ? "below_floor" : "conditional_trial",
                FromDay = actor.Day, ThroughDay = notice.ThroughDay, WorkHours = 0,
                RequiredNoticeId = notice.Id, NoticeTopic = OfferTopic, NoticeSource = notice.Source,
                NoticeSubjectId = notice.SubjectId, NoticeReferenceId = notice.ReferenceId
            }});
        }

        // The economic reader must supply a lawful earnings holder, the actual
        // hours still free at this cutoff, and only funded work opportunities.
        // The World still owns labour reservation, settlement and business keys.
        public static DecisionResult Select(PersonDecisionContext actor, DecisionReadPoint cut,
            string earningsHolder, long availableWorkHours, IEnumerable<DecisionOpportunity> opportunities,
            IEnumerable<DecisionReadPoint> committedAncestors, IEnumerable<CommittedDecisionNotice> received,
            IEnumerable<string> unavailableBusinessKeys, IEnumerable<WageWorkOfferRevision> offerRevisions = null)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (actor.ActorKind != DecisionActorKind.Group || actor.PlayerControlled || availableWorkHours < 0)
                throw new ArgumentException("Paid work requires the applicable group scope and its free hours.");
            if (string.IsNullOrWhiteSpace(earningsHolder) || actor.ActorId != earningsHolder ||
                actor.Address != "group:" + earningsHolder)
                return Hold("wage_payee_unproven");
            if (availableWorkHours == 0) return Hold("no_free_group_work_hours");

            var notices = received.ToArray();
            var context = DecisionCutoff.Bind(actor, cut, cut, committedAncestors, notices);
            var known = notices.Where(context.Knows).Select(row => row.Notice)
                .GroupBy(n => n.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var unavailable = new HashSet<string>(unavailableBusinessKeys, StringComparer.Ordinal);
            var heads = CommittedMatter.ReadKnown(known.Values, OfferTopic, offerRevisions);
            var closed = new HashSet<string>(known.Values.Where(n =>
                    (n.Response == "paid" || n.Response == "refused") && ConfirmsKnownOffer(n, known) &&
                    (n.ThroughDay >= actor.Day || n.Response == "paid" &&
                        heads.ContainsKey((n.Source, n.ReferenceId))))
                .Select(n => n.ReferenceId), StringComparer.Ordinal);

            var eligible = opportunities.Where(o => o.Action == RequestAction && o.WorkHours > 0 &&
                    o.WorkHours <= availableWorkHours && o.NoticeTopic == OfferTopic &&
                    !string.IsNullOrWhiteSpace(o.BusinessKey) && !unavailable.Contains(o.BusinessKey) &&
                    !closed.Contains(o.BusinessKey) &&
                    known.TryGetValue(o.RequiredNoticeId, out var offer) &&
                    offer.Topic == OfferTopic && offer.Source == o.NoticeSource && offer.SubjectId == o.Id &&
                    offer.ReferenceId == o.BusinessKey && offer.ThroughDay >= actor.Day &&
                    (!heads.TryGetValue((offer.Source, o.BusinessKey), out var head) || head.Allows(offer.SubjectId, "", actor.Day)) &&
                    (o.Approach != RenewalApproach || CanRenew(offer, actor.Day, known)))
                .OrderBy(o => known[o.RequiredNoticeId].ReceivedDay)
                .ThenBy(o => o.RequiredNoticeId, StringComparer.Ordinal)
                .GroupBy(o => o.BusinessKey, StringComparer.Ordinal)
                .Select(g => g.First()).ToArray();
            return eligible.Length == 0 ? Hold("no_eligible_paid_work") : context.Select(cut, eligible);
        }

        private static bool CanRenew(DecisionNotice offer, int day, IReadOnlyDictionary<string, DecisionNotice> known) =>
            known.TryGetValue(offer.PriorReceiptId, out var outcome) && outcome.ThroughDay >= day &&
            outcome.Response == "paid" && outcome.Source == offer.Source && outcome.ReferenceId != offer.ReferenceId &&
            offer.SentDay >= outcome.SentDay && ConfirmsKnownOffer(outcome, known);

        private static bool ConfirmsKnownOffer(DecisionNotice outcome, IReadOnlyDictionary<string, DecisionNotice> known) =>
            outcome.Topic == OutcomeTopic && known.TryGetValue(outcome.PriorReceiptId, out var offer) &&
            offer.Topic == OfferTopic && outcome.Source == offer.Source && outcome.Recipient == offer.Recipient &&
            outcome.SubjectId == offer.SubjectId && outcome.ReferenceId == offer.ReferenceId &&
            outcome.SentDay >= offer.ReceivedDay;

        private static DecisionResult Hold(string reason) =>
            new DecisionResult(null, reason, Array.Empty<CandidateEvaluation>());
    }
}
