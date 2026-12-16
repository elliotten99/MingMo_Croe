using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Nature
{
    // World supplies only received requests that match an authorized offer and verification.
    public sealed class OfficeReviewBookingRequest
    {
        public string Ticket { get; }
        public string Region { get; }
        public string Change { get; }
        public string Verification { get; }
        public string Request { get; }
        public int ReceivedMonth { get; }
        public int ThroughMonth { get; }

        public OfficeReviewBookingRequest(string ticket, string region, string change, string verification,
            string request, int receivedMonth, int throughMonth)
        {
            Ticket = ticket;
            Region = region;
            Change = change;
            Verification = verification;
            Request = request;
            ReceivedMonth = receivedMonth;
            ThroughMonth = throughMonth;
        }
    }

    public sealed class OfficeReviewBooking
    {
        public OfficeReviewBookingRequest Request { get; }
        public int BookedMonth { get; }
        public int DueMonth => checked(BookedMonth + 1);

        public OfficeReviewBooking(OfficeReviewBookingRequest request, int bookedMonth)
        {
            Request = request ?? throw new ArgumentNullException(nameof(request));
            if (bookedMonth <= 0 || bookedMonth == int.MaxValue || request.ReceivedMonth <= 0 ||
                request.ReceivedMonth > bookedMonth || request.ThroughMonth <= bookedMonth ||
                string.IsNullOrWhiteSpace(request.Region) || string.IsNullOrWhiteSpace(request.Ticket) ||
                string.IsNullOrWhiteSpace(request.Change) || string.IsNullOrWhiteSpace(request.Verification) ||
                string.IsNullOrWhiteSpace(request.Request))
                throw new ArgumentException("A booking needs a received and still actionable request.", nameof(request));
            BookedMonth = bookedMonth;
        }
    }

    public enum OfficeReviewBookingStatus { Pending, Performed, Released, Reused }

    public static class ResidentArrivalOfficeBooking
    {
        // This bounds the docket using the currently observed staffing. Only fulfillment
        // charges office time. World supplies the original ledger, including retired bookings.
        public static IReadOnlyList<OfficeReviewBooking> Reserve(string region, int month,
            long qualifiedCeiling, long publicUsed, long marketUsed,
            IEnumerable<OfficeReviewBookingRequest> requests, IEnumerable<OfficeReviewBooking> existing)
        {
            var result = new List<OfficeReviewBooking>();
            if (month <= 0 || month == int.MaxValue || string.IsNullOrWhiteSpace(region) ||
                qualifiedCeiling < 0 || publicUsed < 0 || marketUsed < 0 || publicUsed > qualifiedCeiling ||
                marketUsed > qualifiedCeiling - publicUsed) return result;

            long remaining = qualifiedCeiling - publicUsed - marketUsed;
            var cases = new HashSet<(string Ticket, string Change)>();
            var due = new HashSet<(string Ticket, string Change)>();
            var requestIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var old in existing.Where(b => b.Request.Region == region))
            {
                var key = (old.Request.Ticket, old.Request.Change);
                cases.Add(key);
                requestIds.Add(old.Request.Request);
                if (old.DueMonth == month + 1 && due.Add(key)) remaining--;
            }

            foreach (var request in requests.Where(r => r != null && r.Region == region && r.ReceivedMonth > 0 &&
                         r.ReceivedMonth <= month && r.ThroughMonth > month && !string.IsNullOrWhiteSpace(r.Request) &&
                         !string.IsNullOrWhiteSpace(r.Ticket) && !string.IsNullOrWhiteSpace(r.Change) &&
                         !string.IsNullOrWhiteSpace(r.Verification))
                         .OrderBy(r => r.ReceivedMonth).ThenBy(r => r.Request, StringComparer.Ordinal)
                         .ThenBy(r => r.Ticket, StringComparer.Ordinal).ThenBy(r => r.Change, StringComparer.Ordinal))
            {
                if (remaining <= 0) break;
                var key = (request.Ticket, request.Change);
                if (cases.Contains(key) || !requestIds.Add(request.Request)) continue;
                cases.Add(key);
                result.Add(new OfficeReviewBooking(request, month));
                remaining--;
            }
            return result;
        }

        // World rechecks present authority, and matching change, and passes only actual same-region losses already posted.
        // The caller writes only Performed hours to the one existing office ledger.
        public static (OfficeReviewBookingStatus Status, ArrivalOfficeReview Review) Resolve(
            OfficeReviewBooking booking, Fact verified, ResidentArrivalPresence current, int month,
            long actualQualifiedCeiling, long publicAlreadyUsed, long marketAlreadyUsed, Fact existingReview,
            long actualDeathsSincePresence = 0)
        {
            if (month < booking.DueMonth) return (OfficeReviewBookingStatus.Pending, null);
            var request = booking.Request;
            if (verified == null || verified.Basis != request.Verification || current == null ||
                current.Ticket != request.Ticket || current.Region != request.Region ||
                (existingReview != null && (existingReview.S("change") != request.Change ||
                    existingReview.N("day", -1) != (long)booking.DueMonth * 30)) ||
                (existingReview == null && month != booking.DueMonth))
                return (OfficeReviewBookingStatus.Released, null);

            var work = ResidentArrivalOfficeReview.Plan(verified, current, month, actualQualifiedCeiling,
                publicAlreadyUsed, marketAlreadyUsed, existingReview, actualDeathsSincePresence);
            if (work == null) return (OfficeReviewBookingStatus.Released, null);
            return (work.OfficeHours == 0 ? OfficeReviewBookingStatus.Reused : OfficeReviewBookingStatus.Performed, work);
        }
    }
}
