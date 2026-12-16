using System;
using System.Linq;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.Decisions
{
    // A next-day application, never a reservation. World supplies one closed
    // snapshot and its own branch stamp. A worker-month or a regional trial is
    // not evidence for this holder. Unknown occupancy or choice stays unknown.
    public static class ArrivalWorkDecision
    {
        public static (PersonActionIntent Intent, string Reason, long ApplicationLimit) Read(
            WorldState closed, string ticketId, string business, string qualification,
            ResidentProjection currentShift, DecisionReadPoint cut = null)
        {
            (PersonActionIntent, string, long) Hold(string reason) => (null, reason, 0);
            if (closed == null || closed.Day <= 0 || closed.Day == int.MaxValue ||
                string.IsNullOrWhiteSpace(ticketId)) return Hold("no_closed_arrival_cut");

            var terms = ArrivalWorkContact.Read(closed, ticketId, business, qualification, currentShift);
            if (terms.ApplicationLimit <= 0) return Hold(terms.Reason);
            if (cut == null || cut.Day != closed.Day || cut.Phase != DecisionReadPhase.DayClosed)
                return Hold("no_current_decision_cut");
            var offer = terms.Offer;
            var letter = offer.Notice;
            bool daily = CommittedDelivery.Dated(letter.Values);
            var offered = daily ? CommittedDelivery.ReadOffer(closed, letter, ticketId, closed.Day) :
                closed.Batches[letter.SourceMonth].Facts.Values.SelectMany(rows => rows).Single(row =>
                row.Topic == Livelihood.AddressedWorkOffer.Topic && row.Basis == offer.OfferId &&
                row.Subject == offer.Region);
            if (offered.N("terms_version") != 1 || offered.S("response") != "" ||
                offer.PriorReceiptId.Length != 0 || letter.Values.S("response") != "" ||
                letter.Values.N("terms_version") != 1)
                return Hold("not_an_open_first_shift");

            // Keep the whole population as the denominator. Mask the evidence
            // outside the exact intersection BEFORE the anonymous exit bound.
            // Do not subtract those exits separately for each remaining slice.
            bool CanApply(ResidentSlice slice)
            {
                string Label(string key) => slice.Labels.TryGetValue(key, out var s) ? s : "";
                return Label("choice") == "trial" && Label("shift_held_hours") == "0" &&
                    Label("shift_commit") == cut.CommitId && Label("shift_world") == cut.WorldKey &&
                    Label("work") == "" && Label("pay_basis") == "" &&
                    (Label("task") == "" || Label("task") == letter.Values.S("task")) &&
                    Label("task_eligibility") != "denied";
            }
            var willing = new ResidentProjection(currentShift.Region, currentShift.Destination,
                currentShift.CensusOrFlow, currentShift.People, currentShift.Slices.Select(slice =>
                    CanApply(slice) ? slice : new ResidentSlice(slice.People, slice.Labels
                        .Where(k => k.Key != "shift_basis").ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal))),
                currentShift.Revision);
            var admitted = ArrivalWorkContact.Read(closed, ticketId, business, qualification, willing);
            if (admitted.ApplicationLimit <= 0) return Hold("no_confirmed_uncommitted_choice");

            int day = closed.Day + 1;
            long hours = checked(admitted.ApplicationLimit * letter.Values.N("hours_per_applicant"));
            if (hours <= 0 || hours > int.MaxValue || hours > offer.AvailableHours)
                return Hold("unrepresentable_shift_hours");
            int sentDay = daily ? (int)letter.Values.N("sent_day") : closed.Batches[letter.SourceMonth].CutoffExclusive;
            int receivedDay = daily ? (int)letter.Values.N("received_day") : closed.Batches[letter.ReceivedMonth].CutoffExclusive;
            string receivedCommit = daily ? letter.Values.S("received_commit") : closed.Batches[letter.ReceivedMonth].Id;
            if (sentDay <= 0 || sentDay >= receivedDay ||
                string.IsNullOrWhiteSpace(receivedCommit) || cut.Version != cut.Day)
                return Hold("no_committed_delivery_cut");
            var at = receivedDay == cut.Day ? cut : new DecisionReadPoint(cut.WorldKey,
                receivedCommit, receivedDay, receivedDay, DecisionReadPhase.DayClosed);
            var ancestors = at == cut ? Array.Empty<DecisionReadPoint>() : new[] {at};
            var notice = new CommittedDecisionNotice(at, new DecisionNotice {
                Id = letter.Id, Source = letter.Source, Recipient = letter.Recipient,
                Topic = letter.Topic, SubjectId = offer.OfferId, ReferenceId = offer.BusinessKey,
                SentDay = sentDay, ReceivedDay = receivedDay,
                Status = letter.Status, ThroughDay = day
            });
            var owner = new ContactParty(offer.Holder, letter.Recipient, DecisionActorKind.Group);
            // The shift subset saw this exact posting. Its own proposed
            // hours cap the choice, not the recipient group's total headcount.
            var actor = new PersonDecisionContext {
                ActorId = owner.ActorId, ActorKind = owner.Kind, Address = owner.Address,
                Day = day, Resolution = "arrival_group",
                Health = new HealthDecisionInput { PerceivedWorkHours = (int)hours },
                Permissions = new[] {new DecisionPermission {
                    Id = offer.WorkerStandingId, ActorId = owner.ActorId, TargetId = offer.Payer,
                    Scope = WageWorkDecision.RequestAction, FromDay = day, ThroughDay = day
                }}
            };
            var job = new DecisionOpportunity {
                Id = offer.OfferId, BusinessKey = offer.BusinessKey, Action = WageWorkDecision.RequestAction,
                TargetId = offer.Payer, PlaceId = offer.Region, Approach = "apply_for_shift",
                FromDay = day, ThroughDay = day, WorkHours = (int)hours,
                RequiredPermissionId = offer.WorkerStandingId, PermissionScope = WageWorkDecision.RequestAction,
                RequiredNoticeId = letter.Id, NoticeTopic = letter.Topic, NoticeSource = letter.Source,
                NoticeSubjectId = offer.OfferId, NoticeReferenceId = offer.BusinessKey
            };
            var right = closed.Batches[closed.Month].Facts.Values.SelectMany(rows => rows)
                .Single(row => row.Topic == Livelihood.AddressedWorkOffer.StandingTopic &&
                    row.Subject == offer.Region && row.S("ticket") == ticketId && row.S("business_key") == business);
            var choice = DailyWorkDecision.Select(actor, cut, owner, cut, day, right.S("shift_basis"),
                hours, new[] {job}, ancestors, new[] {notice},
                new[] {new CommittedMatterRevision(letter.Source, business, offer.OfferId, 1)});
            return choice.Intent == null ? Hold(choice.Reason) : (choice.Intent, "", admitted.ApplicationLimit);
        }
    }
}
