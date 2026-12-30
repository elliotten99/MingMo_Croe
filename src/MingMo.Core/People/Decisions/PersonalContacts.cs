using System;
using System.Globalization;

namespace MingMo.Core.People.Decisions
{
    // An introduction tells one listener whom they could ask about one
    // matter. Neither a reciprocal relationship nor consent follows.
    public static class PersonalContacts
    {
        public const string LeadTopic = "personal_introduction";
        internal const string AskAction = "ask_contact";

        public static KnownMethod Ask(CommittedDecisionContext observer, ContactParty target,
            CommittedDecisionNotice lead, string matter, string expectedEffect, string place, int hours)
        {
            if (observer == null || target == null || observer.ActorKind != DecisionActorKind.Person ||
                target.Kind != DecisionActorKind.Person || target.ActorId == observer.ActorId ||
                target.Address == observer.Address || !observer.Knows(lead) ||
                string.IsNullOrWhiteSpace(matter) || string.IsNullOrWhiteSpace(expectedEffect) ||
                string.IsNullOrWhiteSpace(place) || hours <= 0) return null;
            var n = lead.Notice;
            if (n.Topic != LeadTopic || !PersonDecision.IsPersonAddress(n.Source) ||
                n.Source == observer.Address || n.SubjectId != target.ActorId ||
                n.Response != target.Address || n.ReferenceId != matter ||
                n.ThroughDay < observer.DecisionDay) return null;
            var copy = new CommittedDecisionNotice(lead.Commit, DecisionCutoff.Copy(n));
            return new KnownMethod {
                Id = "ask/" + n.Id, SourceId = n.Id, Action = AskAction, TargetId = target.ActorId,
                PlaceId = place, Hours = hours, Effect = expectedEffect,
                Introduction = copy, IntroducedEffect = expectedEffect
            };
        }

        internal static bool Available(KnownMethod m, CommittedDecisionContext observer)
        {
            var lead = m.Introduction;
            if (lead == null) return m.Action != AskAction;
            return observer != null && observer.Knows(lead) && lead.Notice.ThroughDay >= observer.DecisionDay &&
                m.TargetId == lead.Notice.SubjectId && m.Action == AskAction && m.SourceId == lead.Notice.Id &&
                m.Id == "ask/" + lead.Notice.Id && m.Effect == m.IntroducedEffect && m.Hours > 0;
        }

        internal static void Bind(DecisionOpportunity option, DecisionNotice lead)
        {
            option.RequiredNoticeId = lead.Id;
            option.NoticeSource = lead.Source;
            option.NoticeTopic = lead.Topic;
            option.NoticeSubjectId = lead.SubjectId;
            option.NoticeReferenceId = lead.ReferenceId;
            option.ThroughDay = lead.ThroughDay;
            option.BusinessKey = option.Id + "/" + option.FromDay.ToString(CultureInfo.InvariantCulture);
        }
    }
}
