using System;
using System.Linq;
using System.Collections.Generic;

namespace MingMo.Core.People.Nature
{
    public enum ShiftEvidence { Free, PublicDuty, CareDuty, Received }

    // Ephemeral view for a single business and shift. The caller supplies
    // verified events for the exact source slice at the same committed cut.
    // A group inbox receipt alone is NOT evidence of individual delivery.
    public sealed class ResidentShiftIntersection
    {
        private const string Use = "shift_use";
        private const string Notice = "shift_seen";
        private readonly ResidentProjection source;
        private readonly ResidentProjection view;
        private readonly string business;
        private readonly int day;
        private readonly HashSet<string> events;

        private ResidentShiftIntersection(ResidentProjection source, ResidentProjection view,
            string business, int day, HashSet<string> events)
        {
            this.events = events;
            this.source = source;
            this.view = view;
            this.business = business;
            this.day = day;
        }

        public static ResidentShiftIntersection Open(ResidentProjection source, string business, int day)
        {
            if (source == null || source.Destination != "" || string.IsNullOrWhiteSpace(business) ||
                day <= 0 || source.Slices.Any(s => s.Labels.ContainsKey(Use) || s.Labels.ContainsKey(Notice)))
                throw new ArgumentException("A current local projection without another shift is required.");
            return new ResidentShiftIntersection(source, source, business, day, new HashSet<string>(StringComparer.Ordinal));
        }

        // No timer state or historical tags accumulate. Only the underlying
        // coverage survives this view; the next day needs a fresh World read.
        public ResidentProjection ProjectionAt(int atDay)
        {
            if (atDay < day) throw new ArgumentException("Cannot backdate a shift.");
            return atDay == day ? view : source;
        }

        public ResidentShiftIntersection WithEvidence(ResidentProjection at, string sliceKey,
            string eventId, string forBusiness, int shiftDay, ShiftEvidence kind, long affected)
        {
            if (!ReferenceEquals(view, at) || day != shiftDay || business != forBusiness ||
                !Enum.IsDefined(typeof(ShiftEvidence), kind))
                throw new ArgumentException("A shift event must identify this exact revision and business.");
            var slice = view.Slices.SingleOrDefault(s => s.Key == sliceKey);
            string dimension = kind == ShiftEvidence.Received ? Notice : Use;
            if (events.Contains(eventId) || slice == null || slice.Labels.ContainsKey(dimension))
                throw new ArgumentException("Unknown slice or repeated/competing evidence on one shift.");
            var result = PeopleNatureGroups.Refine(view, view.Revision, sliceKey, eventId, dimension,
                kind == ShiftEvidence.Received ? business : kind.ToString(), affected);
            return new ResidentShiftIntersection(source, result.Projection, business, day,
                new HashSet<string>(events, StringComparer.Ordinal) { eventId });
        }

        // Missing evidence cannot establish eligibility. Unrelated rights
        // remain in the input keys even when this day's work labels expire.
        public long Confirmed(int atDay, string forBusiness, string requiredQualification)
        {
            if (atDay != day || business != forBusiness || string.IsNullOrWhiteSpace(requiredQualification) ||
                requiredQualification == "qualification_unknown") return 0;
            return view.Slices.Where(s =>
                s.Labels.TryGetValue("qualification", out string skill) && skill == requiredQualification &&
                s.Labels.TryGetValue(Use, out string duty) && duty == nameof(ShiftEvidence.Free) &&
                s.Labels.TryGetValue(Notice, out string seen) && seen == business).Sum(s => s.People);
        }
    }
}
