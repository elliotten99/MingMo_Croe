using System;
using System.Linq;

namespace MingMo.Core.People.Nature
{
    public sealed class ArrivalOfficeReview
    {
        public string Ticket { get; }
        public string Region { get; }
        public int Month { get; }
        public long People { get; }
        public long GuaranteedPresent { get; }
        public long OfficeHours { get; }
        public string Verification { get; }
        public string PriorReceipt { get; }

        internal ArrivalOfficeReview(ResidentArrivalPresence current, int month, long people,
            long guaranteedPresent, long officeHours, string verification, string priorReceipt)
        {
            Ticket = current.Ticket;
            Region = current.Region;
            Month = month;
            People = people;
            GuaranteedPresent = guaranteedPresent;
            OfficeHours = officeHours;
            Verification = verification;
            PriorReceipt = priorReceipt;
        }
    }

    public static class ResidentArrivalOfficeReview
    {
        public const string PerformedTopic = "arrival_status_review_performed";

        // The sole World owner supplies the already selected, committed
        // verification and the prior receipt for this specific change, if any.
        // Account capacity and charges are independently measured at the office.
        // Confirmed people and officer hours are different quantities. The
        // mortality delta is actual same-region loss already posted after
        // current.Cutoff. It bounds presence without attributing any death.
        public static ArrivalOfficeReview Plan(Fact verified, ResidentArrivalPresence current, int month,
            long actualQualifiedCeiling, long publicAlreadyUsed, long marketAlreadyUsed, Fact existingReview,
            long actualDeathsSincePresence = 0)
        {
            if (month <= 1 || current == null || current.AtMonth != month - 1 ||
                actualDeathsSincePresence < 0 || current.Lower <= actualDeathsSincePresence || verified == null ||
                verified.Topic != "arrival_verification_performed" || verified.Subject != current.Region ||
                verified.S("ticket") != current.Ticket || string.IsNullOrWhiteSpace(verified.Basis) ||
                !verified.Refs.Any(r => !string.IsNullOrWhiteSpace(r)) ||
                verified.N("day", -1) <= 0 || verified.N("day", -1) > (long)current.AtMonth * 30 ||
                verified.N("people", -1) <= 0 || verified.N("people") > current.HistoricalArrivals ||
                actualQualifiedCeiling < 0 || publicAlreadyUsed < 0 || marketAlreadyUsed < 0 ||
                publicAlreadyUsed > actualQualifiedCeiling || marketAlreadyUsed > actualQualifiedCeiling - publicAlreadyUsed)
                return null;

            long guaranteedPresent = current.Lower - actualDeathsSincePresence;
            long people = Math.Min(verified.N("people"), guaranteedPresent);
            if (existingReview != null)
            {
                if (existingReview.Topic != PerformedTopic || existingReview.Subject != current.Region ||
                    existingReview.S("ticket") != current.Ticket || string.IsNullOrWhiteSpace(existingReview.Basis) ||
                    !existingReview.Refs.Contains(verified.Basis) || existingReview.N("office_hours", -1) != 1 ||
                    existingReview.N("people", -1) <= 0 || existingReview.N("people") > verified.N("people") ||
                    existingReview.N("day", -1) <= verified.N("day") || existingReview.N("day", -1) > (long)month * 30)
                    return null;
                return new ArrivalOfficeReview(current, month, Math.Min(people, existingReview.N("people")), guaranteedPresent, 0,
                    verified.Basis, existingReview.Basis);
            }

            if (actualQualifiedCeiling - publicAlreadyUsed - marketAlreadyUsed < 1) return null;
            return new ArrivalOfficeReview(current, month, people, guaranteedPresent, 1, verified.Basis, "");
        }
    }
}
