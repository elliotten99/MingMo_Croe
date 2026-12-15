using System.Linq;

namespace MingMo.Core.People.Nature
{
    // Departure labels describe membership in one historical partition.
    // Only a separate local recognition and a funded shift support an application.
    public sealed class ArrivalQualificationEvidence
    {
        public string SourceMode { get; }
        public string SourceReason { get; }
        public string Reason { get; }
        public long CarriedLower { get; }
        public long CarriedUpper { get; }
        public long UnknownAtArrival { get; }
        public ResidentArrivalPresence Presence { get; }
        public ResidentProjection CurrentShift { get; }
        public long ApplicationLimit { get; }

        private ArrivalQualificationEvidence(ArrivalDayEvidence evidence, string mode, string source,
            (long Lower,long Upper) carried, string reason)
        {
            SourceMode = mode;
            SourceReason = source;
            Reason = reason;
            CarriedLower = carried.Lower;
            CarriedUpper = carried.Upper;
            UnknownAtArrival = evidence.UnknownAtArrival;
            Presence = evidence.Presence;
            CurrentShift = evidence.CurrentShift;
            ApplicationLimit = evidence.ApplicationLimit;
        }

        public static ArrivalQualificationEvidence Read(WorldState closed, string ticketId, int expectedDay,
            string expectedBatchId, string requirement, string business = "", ResidentProjection currentShift = null)
        {
            var evidence = ArrivalDayEvidence.Read(closed, ticketId, expectedDay, expectedBatchId);
            if (evidence.UnknownAtArrival < 0)
                return new ArrivalQualificationEvidence(evidence, "none", evidence.Reason, (0,0), evidence.Reason);

            var labels = closed.FlowPools[ticketId].PeopleGroups;
            string mode = labels.Count == 0 ? "none" :
                labels.Keys.All(k => ResidentGroupSampling.QualificationGroups.Contains(k))
                    ? "qualification_transport" : "population_composition";
            bool requested = !string.IsNullOrWhiteSpace(requirement) &&
                requirement != "qualification_unknown" && requirement != "other_residents";
            // In the detailed partition the qualified population is the union;
            // discount anonymous exits once for the entire union. No reverse inference.
            string[] match = requirement == "qualified" && mode == "population_composition"
                ? new[] { "clerical", "other_qualified" } : new[] { requirement };
            var carried = requested ? evidence.CarriedUnion(match) : (Lower:0L, Upper:0L);
            string source = mode == "none" ? "no_departure_composition" :
                !requested ? "no_requirement" :
                evidence.UnknownAtArrival == evidence.Presence.HistoricalArrivals ? "unknown_arrival_qualification" :
                carried.Lower > 0 ? "carried_match" :
                match.Any(k => labels.TryGetValue(k, out long n) && n > 0) ? "carried_presence_unproven" :
                mode == "population_composition" && match.All(k => ResidentGroupSampling.GroupNames.Contains(k))
                    ? "carried_label_mismatch" : "qualification_scope_unproven";

            // Bounds count documented labels only. A locally acquired qualification
            // may instead be verified against the addressed shift and its own basis.
            if (currentShift != null && requested)
            {
                var shift = ArrivalDayEvidence.ReadForShift(closed, ticketId, expectedDay, expectedBatchId,
                    business, requirement, currentShift);
                return new ArrivalQualificationEvidence(shift, mode, source, carried, shift.Reason);
            }
            string reason = evidence.Presence.Lower == 0 ? "no_confirmed_presence" :
                source == "carried_match" ? "no_bound_shift" : source;
            return new ArrivalQualificationEvidence(evidence, mode, source, carried, reason);
        }
    }
}
