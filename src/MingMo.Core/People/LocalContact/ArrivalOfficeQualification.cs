using System;
using System.Linq;
using System.Globalization;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.LocalContact
{
    // Internal supporting material for an existing review, never a queue rank,
    // exam admission, permission to publish, or claim against staff or funds.
    public sealed class ArrivalOfficeQualification
    {
        public string Reason { get; }
        public long? ReportedLower { get; }
        public bool CanReconcile => Reason == "" && ReportedLower > 0;

        private ArrivalOfficeQualification(string reason, long? lower = null)
        {
            Reason = reason;
            ReportedLower = lower;
        }

        private static string Key(params string[] parts) => string.Join("/", parts.Select(Uri.EscapeDataString));

        private static Observation Encounter(WorldState closed, ResidentArrivalPresence presence, int day)
        {
            const string topic = Decisions.ArrivalVerification.OwnArrivalTopic;
            var ticket = closed.FlowPools[presence.Ticket];
            var office = "region:" + presence.Region;
            var actor = "group:arrival/" + Uri.EscapeDataString(ticket.Id);
            string id = Key("stat",ticket.SettledMonth.ToString(CultureInfo.InvariantCulture),office,actor,topic,ticket.Id);
            if (!closed.SignalPools.TryGetValue(id, out var n) || n.Id != id || n.Topic != topic ||
                n.Source != office || n.Recipient != actor || n.SourceMonth != ticket.SettledMonth ||
                n.BatchId != closed.Batches[ticket.SettledMonth].Id || n.Status != "received" ||
                n.DueMonth <= n.SourceMonth || n.ReceivedMonth < n.DueMonth || n.ReceivedMonth > closed.Month ||
                !closed.Batches.TryGetValue(n.ReceivedMonth, out var inbox) || inbox.CutoffExclusive > closed.Day ||
                inbox.ReachedStatistics.Count(k => k == id) != 1 ||
                !closed.Known.TryGetValue(Key(actor,topic,office,ticket.Id), out var copy) ||
                copy.Id != id || WorldSave.Digest(copy) != WorldSave.Digest(n)) return null;
            var v = n.Values;
            return v.S("ticket") == ticket.Id && v.S("group") == presence.Group && v.S("region") == presence.Region &&
                v.S("observation_key") == ticket.Id && v.S("business_key") == ticket.Id &&
                v.Refs.Contains(ticket.Id) && v.Refs.Contains(presence.Group) && v.N("people") == ticket.People &&
                v.N("through_month") >= (day - 1L) / 30 + 1 ? n : null;
        }

        // This is a contact gate only. World must separately establish a
        // legitimate live need, actual handling capacity and non-duplication.
        public static bool MayInquire(WorldState closed, string ticketId, string region, int day)
        {
            if (closed == null || day < 1 || day != closed.Day + 1L || string.IsNullOrWhiteSpace(ticketId) ||
                string.IsNullOrWhiteSpace(region) || !closed.FlowPools.TryGetValue(ticketId, out var ticket) ||
                ticket.Destination != region || !closed.Batches.TryGetValue(closed.Month, out var cut) ||
                !closed.Jurisdictions.TryGetValue(region, out var j) || j.Region != region ||
                string.IsNullOrWhiteSpace(j.Controller) || j.ControllerSince > ticket.SettledMonth ||
                !closed.Domains.TryGetValue("public", out var offices) ||
                !offices.Rows.TryGetValue(region, out var office) || office.S("controller") != j.Controller)
                return false;
            var knowledge = ArrivalQualificationContact.OfficeRecord(closed, ticketId, "region:" + region);
            if (knowledge.Reason != "" || !knowledge.ReportedLower.HasValue)
                return false;
            var present = ResidentArrivalPresence.ReadClosedDay(closed, ticketId, closed.Day, cut.Id);
            return present != null && knowledge.ReportedLower.Value > ticket.People - present.Lower &&
                Encounter(closed, present, day) != null;
        }

        // A retransmission references the sender's original filing. The
        // latest filing still needs its own completed delivery to this office.
        private static bool OriginalFiling(WorldState closed, Observation request)
        {
            string initial = request.Values.S("original_request");
            if (initial == request.Id) return true;
            return request.Values.Numbers.ContainsKey("sent_day") && request.Values.Refs.Contains(initial) &&
                closed.SignalPools.TryGetValue(initial, out var first) && first.Id == initial &&
                first.Source == request.Source && first.Recipient == request.Recipient && first.Topic == request.Topic &&
                first.Values.S("ticket") == request.Values.S("ticket") && first.Values.S("original_request") == initial &&
                first.Values.S("encounter") == request.Values.S("encounter") &&
                first.Values.N("sent_day") > 0 && first.Values.N("sent_day") < request.Values.N("sent_day");
        }

        // World provides the count after the ordinary verification, including
        // any losses through execution. Its existing priority and budget gates
        // must still be applied independently at the actual time of use.
        public static ArrivalOfficeQualification Read(WorldState closed, string ticketId, string requestId,
            string hostReceipt, long verifiedPeople)
        {
            if (closed == null || string.IsNullOrWhiteSpace(ticketId) || string.IsNullOrWhiteSpace(requestId) ||
                string.IsNullOrWhiteSpace(hostReceipt) || verifiedPeople <= 0 ||
                !closed.FlowPools.TryGetValue(ticketId, out var ticket) ||
                !closed.SignalPools.TryGetValue(requestId, out var request) || request.Id != requestId ||
                !closed.Batches.TryGetValue(closed.Month, out var cut))
                return new ArrivalOfficeQualification("no_verified_request");

            string region = ticket.Destination;
            if (!closed.Jurisdictions.TryGetValue(region, out var j) || j.Region != region ||
                string.IsNullOrWhiteSpace(j.Controller) || j.ControllerSince > request.SourceMonth ||
                !closed.Domains.TryGetValue("public", out var offices) ||
                !offices.Rows.TryGetValue(region, out var office) || office.S("controller") != j.Controller)
                return new ArrivalOfficeQualification("no_current_authority");

            var presence = ResidentArrivalPresence.ReadClosedDay(closed, ticketId, closed.Day, cut.Id);
            var review = ResidentArrivalReview.Verify(closed, presence, request, hostReceipt);
            var encounter = review == null ? null : Encounter(closed, presence, checked(closed.Day + 1));
            if (encounter == null || review.Encounter != encounter.Id || verifiedPeople > review.People ||
                request.Values.N("through_month") != encounter.Values.N("through_month") ||
                !OriginalFiling(closed, request) ||
                (!request.Values.Numbers.ContainsKey("sent_day") &&
                    (!closed.Batches.TryGetValue(request.SourceMonth, out var sent) || request.BatchId != sent.Id)) ||
                encounter.ReceivedMonth >= request.SourceMonth || j.ControllerSince > ticket.SettledMonth ||
                !closed.Known.TryGetValue(Key(request.Recipient,request.Topic,request.Source,ticketId), out var known) ||
                known.Id != requestId || WorldSave.Digest(known) != WorldSave.Digest(request))
                return new ArrivalOfficeQualification("no_verified_request");

            // PublicWorks.Perform excludes the registrar's separate duties.
            if (office.N("registrar_backlog") < 0 || office.N("backlog") <= office.N("registrar_backlog") ||
                office.N("slots") < 0 || office.N("slots") >= 4)
                return new ArrivalOfficeQualification("no_open_selection_need");

            var knowledge = ArrivalQualificationContact.OfficeRecord(closed, ticketId, request.Recipient);
            if (knowledge.Receipt != hostReceipt)
                return new ArrivalOfficeQualification("no_current_local_report");
            if (!knowledge.ReportedLower.HasValue || knowledge.Reason != "")
                return new ArrivalOfficeQualification(knowledge.Reason);

            // Intersect once. Exits and people outside this application can
            // all have come from the historical qualified subset.
            long lower = Math.Max(0, knowledge.ReportedLower.Value - (ticket.People - verifiedPeople));
            return new ArrivalOfficeQualification(lower == 0 ? "no_proven_overlap" : "", lower);
        }
    }
}
