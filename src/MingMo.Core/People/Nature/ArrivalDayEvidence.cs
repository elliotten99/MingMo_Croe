using System;
using System.Linq;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core.People.Nature
{
    // Historical membership, current presence and authority for a particular
    // shift are separate. This read grants neither standing nor knowledge.
    public sealed class ArrivalDayEvidence
    {
        public string Reason { get; }
        public ResidentArrivalPresence Presence { get; }
        public ResidentProjection CurrentShift { get; }
        public long ApplicationLimit { get; }
        // -1 means no reconciled source. An actual unknown label is counted.
        public long UnknownAtArrival { get; }

        private ArrivalDayEvidence(string reason, ResidentArrivalPresence presence = null,
            long unknown = -1, ResidentProjection shift = null, long limit = 0)
        {
            Reason = reason;
            Presence = presence;
            UnknownAtArrival = unknown;
            CurrentShift = shift;
            ApplicationLimit = limit;
        }

        // Margins refer to people carrying a historical label, not to the
        // skill's current validity. Union before bounding: one anonymous
        // departure cannot be debited to each constituent of a shared duty.
        public (long Lower, long Upper) CarriedUnion(params string[] labels)
        {
            if (UnknownAtArrival < 0 || labels == null || labels.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("A reconciled arrival and explicit labels are required.");
            long members = labels.Distinct(StringComparer.Ordinal).Sum(key =>
                Presence.HistoricalQualification.TryGetValue(key, out long count) ? count : 0L);
            return (Math.Max(0, members - (Presence.HistoricalArrivals - Presence.Lower)),
                Math.Min(members, Presence.Upper));
        }

        public long CarriedLower(string qualification) => CarriedUnion(qualification).Lower;
        public long CarriedUpper(string qualification) => CarriedUnion(qualification).Upper;

        public static ArrivalDayEvidence Read(WorldState closed, string ticketId,
            int expectedDay, string expectedBatchId)
        {
            var present = ResidentArrivalPresence.ReadClosedDay(closed, ticketId, expectedDay, expectedBatchId);
            if (present == null) return new ArrivalDayEvidence("no_verified_day");

            var ticket = closed.FlowPools[ticketId];
            var batch = closed.Batches[ticket.SettledMonth];
            var source = batch.Facts[ResidentArrivalPresence.ArrivalGroupTopic]
                .Single(f => f.S("ticket") == ticketId);
            const string prefix = "qualification/";
            if (source.Topic != ResidentArrivalPresence.ArrivalGroupTopic || source.S("custody") != "arrived" ||
                source.Numbers.Keys.Count(k => k.StartsWith(prefix, StringComparison.Ordinal)) !=
                    present.HistoricalQualification.Count ||
                present.HistoricalQualification.Any(kv => source.N(prefix + kv.Key, -1) != kv.Value))
                return new ArrivalDayEvidence("no_group_composition", present);

            present.HistoricalQualification.TryGetValue("qualification_unknown", out long unknown);
            string reason = present.Lower == 0 ? "no_confirmed_presence" :
                unknown == present.HistoricalArrivals ? "unknown_arrival_qualification" : "no_current_recognition";
            return new ArrivalDayEvidence(reason, present, unknown);
        }

        // A caller with a separate, evidenced shift must still pass the existing
        // addressed offer, local recognition, delivery, custody and hours checks.
        // Do not cap it again by CarriedLower: local recognition is separate and
        // the shift contact already bounds the jointly eligible subset once.
        public static ArrivalDayEvidence ReadForShift(WorldState closed, string ticketId, int expectedDay,
            string expectedBatchId, string business, string qualification, ResidentProjection currentShift)
        {
            var actual = Read(closed, ticketId, expectedDay, expectedBatchId);
            if (actual.UnknownAtArrival < 0 || actual.Presence.Lower == 0) return actual;
            if (currentShift == null)
                return new ArrivalDayEvidence("no_bound_shift", actual.Presence, actual.UnknownAtArrival);
            var scope = ArrivalWorkContact.Read(closed, ticketId, business, qualification, currentShift);
            return scope.ApplicationLimit > 0
                ? new ArrivalDayEvidence("", actual.Presence, actual.UnknownAtArrival, currentShift, scope.ApplicationLimit)
                : new ArrivalDayEvidence(scope.Reason, actual.Presence, actual.UnknownAtArrival);
        }
    }
}
