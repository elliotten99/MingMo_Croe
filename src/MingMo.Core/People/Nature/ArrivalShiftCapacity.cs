using System;
using System.Globalization;

namespace MingMo.Core.People.Nature
{
    // Ticket-specific evidence, not additional labour to add to regional availability.
    // LOC supplies verified custody and recognition. Assignment, awareness and
    // payment still need their own authorities.
    public sealed class ArrivalShiftCapacity
    {
        public string Region { get; }
        public string Ticket { get; }
        public string Cutoff { get; }
        public string Business { get; }
        public string Qualification { get; }
        public int Day { get; }
        public long Available { get; }

        private ArrivalShiftCapacity(ResidentArrivalPresence presence, string business, int day,
            string qualification, long available)
        {
            Region = presence.Region;
            Ticket = presence.Ticket;
            Cutoff = presence.Cutoff;
            Business = business;
            Qualification = qualification;
            Day = day;
            Available = available;
        }

        public static ArrivalShiftCapacity Read(ResidentArrivalPresence presence, ResidentProjection currentShift,
            string business, int day, string qualification)
        {
            if (presence == null || day <= 0 || string.IsNullOrWhiteSpace(business))
                throw new ArgumentException("Arrival work requires a current ticket, day and business.");
            long available = 0;
            if (currentShift != null && presence.CutoffDay > 0 && presence.VerifiedDay == day - 1 &&
                currentShift.Region == presence.Region &&
                currentShift.CensusOrFlow == presence.Ticket && currentShift.Destination == "" &&
                currentShift.People == presence.HistoricalArrivals &&
                !string.IsNullOrWhiteSpace(qualification) && qualification != "qualification_unknown" && qualification != "other_residents")
            {
                foreach (var slice in currentShift.Slices)
                {
                    string Label(string key) => slice.Labels.TryGetValue(key, out var v) ? v : "";
                    if (Label("custody") == "arrived" && Label("current_cutoff") == presence.Cutoff &&
                        Label("current_group") == presence.Group && Label("current_qualification") == qualification &&
                        !string.IsNullOrWhiteSpace(Label("qualification_basis")) &&
                        Label("shift_use") == nameof(ShiftEvidence.Free) &&
                        Label("shift_day") == day.ToString(CultureInfo.InvariantCulture) &&
                        Label("shift_business") == business && !string.IsNullOrWhiteSpace(Label("shift_basis")))
                        available = checked(available + slice.People);
                }
                // Anonymous exits may all have fallen on the selected subset.
                available = Math.Max(0, available - (presence.HistoricalArrivals - presence.Lower));
            }
            return new ArrivalShiftCapacity(presence, business, day, qualification, available);
        }
    }
}
