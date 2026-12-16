using System;

namespace MingMo.Core.Continuity
{
    // A day receipt labels the civil day just worked, not the midnight
    // starting the following day. Eligibility is committed at that close.
    // Only a simulated birth has a birthday. Less precise evidence retains
    // an interval; local admission waits through its last possible day.
    public readonly struct CohortDate
    {
        public int FirstDay { get; }
        public int MatureDay { get; }
        public int MaturityMonths { get; }
        internal int Anchor { get; }
        private readonly string basis;

        private CohortDate(string source, int months, int anchor, int first, int last)
        {
            if (first < 1 || last < first) throw new ArgumentException("Invalid age interval");
            basis = source;
            MaturityMonths = months;
            Anchor = anchor;
            FirstDay = first;
            MatureDay = last;
        }

        private static DateTime Origin(Opening opening, int months)
        {
            if (months < 1 || months > 1200) throw new ArgumentOutOfRangeException(nameof(months));
            return HistoricalCalendar.Read(opening, 0).Gregorian.Value;
        }

        // Add once to the original date, never month by month. Gregorian
        // month-end clamping takes a leap day to Feb 28 in a common year.
        private static int Anniversary(Opening opening, int day, int months)
        {
            if (day < 1) throw new ArgumentOutOfRangeException(nameof(day));
            var origin = Origin(opening, months);
            return (origin.AddDays(day - 1).AddMonths(months) - origin).Days + 1;
        }

        public static CohortDate Birth(Opening opening, int day, int months)
        {
            int last = Anniversary(opening, day, months);
            return new CohortDate("observed_birth", months, day, last, last);
        }

        // The existing synthetic CDF supplies a one-month age band. Map
        // BOTH ends of its possible birth month. A shorter source month
        // cannot produce an extra late birthday in a longer target month.
        public static CohortDate OpeningBand(Opening opening, int band, int months)
        {
            if (band < 1 || band > months) throw new ArgumentOutOfRangeException(nameof(band));
            var origin = Origin(opening, months);
            var first = origin.AddMonths(band - 1 - months);
            var last = first.AddMonths(1).AddDays(-1);
            return new CohortDate("synthetic_uniform_opening", months, band,
                (first.AddMonths(months) - origin).Days + 1, (last.AddMonths(months) - origin).Days + 1);
        }

        // An untagged arrival imputed to the dependent share is still a
        // dependent at the close. No individual history can be inferred.
        public static CohortDate UnknownArrival(Opening opening, int day, int months) =>
            new CohortDate("unknown_arrival_conservative_wait", months, day, checked(day + 1),
                Anniversary(opening, day, months));

        internal DependentCohort Bind(DependentCohort c)
        {
            c.AgeBasis = basis;
            c.BirthDay = basis == "observed_birth" ? Anchor : 0;
            c.AgeAnchor = Anchor;
            c.AgeMonths = MaturityMonths;
            c.FirstMaturityDay = FirstDay;
            c.MatureDay = MatureDay;
            // Compatibility index for the 30-day ledger only. It never
            // determines a birthday or overrides the daily admission test.
            c.DueMonth = (MatureDay - 1) / 30 + 1;
            return c;
        }

        internal static void Check(Opening opening, DependentCohort c)
        {
            var actual = c.AgeBasis == "observed_birth" ? Birth(opening, c.BirthDay, c.AgeMonths) :
                c.AgeBasis == "synthetic_uniform_opening" ? OpeningBand(opening, c.AgeAnchor, c.AgeMonths) :
                UnknownArrival(opening, c.AgeAnchor, c.AgeMonths);
            if (actual.basis != c.AgeBasis || actual.MatureDay != c.MatureDay || actual.FirstDay != c.FirstMaturityDay ||
                c.DueMonth != (actual.MatureDay - 1) / 30 + 1)
                throw new InvalidOperationException("Age window disagrees with original evidence");
        }

        private static string AnchorKey(DependentCohort c) => c.AgeBasis switch
        {
            "synthetic_uniform_opening" => "opening_age_band",
            "observed_birth" => "birth_day",
            "unknown_arrival_conservative_wait" => "age_arrival_day",
            _ => throw new ArgumentException("Unknown age evidence")
        };

        internal static void Write(DependentCohort c, Record row)
        {
            if (c.MatureDay == 0) return; // Four earlier profiles have month precision only.
            row.Numbers.Add(AnchorKey(c), c.AgeAnchor);
            row.Numbers.Add("maturity_months", c.AgeMonths);
            row.Numbers.Add("first_maturity_day", c.FirstMaturityDay);
            row.Numbers.Add("mature_day", c.MatureDay);
        }

        internal static void Read(DependentCohort c, Record row)
        {
            if (!row.Numbers.ContainsKey("mature_day") && !row.Numbers.ContainsKey("birth_day") &&
                !row.Numbers.ContainsKey("first_maturity_day")) return;
            c.AgeAnchor = checked((int)row.N(AnchorKey(c)));
            c.BirthDay = checked((int)row.N("birth_day"));
            c.AgeMonths = checked((int)row.N("maturity_months"));
            c.FirstMaturityDay = checked((int)row.N("first_maturity_day"));
            c.MatureDay = checked((int)row.N("mature_day"));
            if (c.AgeAnchor < 1 || c.AgeMonths < 1 || c.AgeMonths > 1200 ||
                c.FirstMaturityDay < 1 || c.FirstMaturityDay > c.MatureDay ||
                c.DueMonth != (c.MatureDay - 1) / 30 + 1 ||
                (c.AgeBasis == "observed_birth" ? c.BirthDay <= 0 || c.BirthDay >= c.MatureDay ||
                    c.FirstMaturityDay != c.MatureDay : row.Numbers.ContainsKey("birth_day")))
                throw new ArgumentException("Invalid dated age cohort");
        }
    }
}
