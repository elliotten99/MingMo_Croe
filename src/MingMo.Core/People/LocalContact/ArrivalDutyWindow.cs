using System;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.LocalContact
{
    // Read-only capacity gate for a single region and a single committed staffing cut.
    // World supplies the ordered, verified cases and owns all holds, work and dispositions.
    // A queue position is NOT a held staff unit. No prior-month surplus is transferable.
    public static class ArrivalDutyWindow
    {
        public enum Outcome { Wait, Reserve, Perform, Release, Reused }

        // The cut must include settled public and market work, not just a staff forecast.
        // protectedHours includes all outstanding senior commitments and earlier holds
        // in this pass, excluding this request. The unit is an existing roster slot,
        // not a fresh allocation for each day of its period.
        public static (Outcome Action, string Reason, long Hours) Evaluate(
            int day, int month, OfficeReviewBookingRequest request, Observation received,
            Jurisdiction current, Observation offer, Batch staffing, long usableCapacity,
            long protectedHours, bool held, bool alreadyDisposed, bool presenceConfirmed)
        {
            if (day < 1 || month < 1 || request == null || usableCapacity < 0 || protectedHours < 0)
                throw new ArgumentException("Invalid office review window.");
            if (alreadyDisposed) return (Outcome.Reused, "already_disposed", 0);

            var unavailable = held ? Outcome.Release : Outcome.Wait;
            if (request.ReceivedMonth <= 0 || request.ReceivedMonth > month || month > request.ThroughMonth ||
                string.IsNullOrWhiteSpace(request.Ticket) || string.IsNullOrWhiteSpace(request.Change) ||
                string.IsNullOrWhiteSpace(request.Verification) || string.IsNullOrWhiteSpace(request.Region) ||
                string.IsNullOrWhiteSpace(request.Request) || received == null ||
                received.Id != request.Request || received.Topic != "arrival_status_review_request" ||
                received.Source != "group:arrival/" + Uri.EscapeDataString(request.Ticket) ||
                received.Recipient != "region:" + request.Region || received.Status != "received" ||
                received.ReceivedMonth != request.ReceivedMonth || received.SourceMonth > received.ReceivedMonth ||
                received.Values.S("region") != request.Region || received.Values.N("through_month") != request.ThroughMonth ||
                !received.Values.Refs.Contains(request.Verification) ||
                received.Values.S("ticket") != request.Ticket || received.Values.S("change") != request.Change ||
                string.IsNullOrWhiteSpace(received.Values.S("received_commit")) ||
                received.Values.N("sent_day") < 1 || received.Values.N("due_day") <= received.Values.N("sent_day") ||
                received.Values.N("received_day") < received.Values.N("due_day") ||
                received.Values.N("received_day") >= day)
                return (unavailable, "request_not_actionable", 0);
            if (current == null || current.Region != request.Region || offer == null ||
                offer.Topic != Decisions.ArrivalStatusReview.OfferTopic || string.IsNullOrWhiteSpace(offer.Id) ||
                offer.Source != received.Recipient || offer.Recipient != received.Source ||
                offer.SourceMonth <= 0 || offer.Status != "received" || offer.ReceivedMonth <= offer.SourceMonth ||
                offer.ReceivedMonth > received.SourceMonth || current.ControllerSince > offer.SourceMonth ||
                offer.Id != received.Values.S("offer") || !offer.Values.Refs.Contains(request.Verification) ||
                offer.Values.S("ticket") != request.Ticket || offer.Values.S("change") != request.Change ||
                offer.Values.N("through_month") != request.ThroughMonth || current.Controller != offer.Values.S("controller") ||
                string.IsNullOrWhiteSpace(current.Controller) || current.Controller != received.Values.S("controller"))
                return (unavailable, "authority_changed", 0);
            if (!presenceConfirmed) return (unavailable, "presence_or_change_unproven", 0);
            if (staffing == null || staffing.Month != month || staffing.CutoffExclusive != day ||
                string.IsNullOrWhiteSpace(staffing.Id) || !staffing.Regions.TryGetValue(request.Region, out var staff) ||
                staff == null || staff.QualifiedServiceWorkers < 0 || staff.QualifiedServiceWorkers > staff.QualifiedWorkers)
                return (unavailable, "no_current_staffing_cut", 0);

            long ceiling = Math.Min(usableCapacity, staff.QualifiedServiceWorkers);
            staffing.OfficeHoursUsed.TryGetValue(request.Region, out long civil);
            staffing.EconomyOfficeHoursUsed.TryGetValue(request.Region, out long market);
            if (civil < 0 || market < 0 || civil >= ceiling || market >= ceiling - civil ||
                protectedHours >= ceiling - civil - market)
                return (unavailable, "no_uncommitted_shift", 0);

            // On execution, recheck the same inputs with the current cut and this
            // case's own hold excluded. Only Perform can charge the office ledger.
            return held ? (Outcome.Perform, "", 1L) : (Outcome.Reserve, "", 0L);
        }
    }
}
