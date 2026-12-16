using System;
using System.Globalization;

namespace MingMo.Core.Continuity
{
    // A read-only projection of the world clock. No independently advancing state.
    public sealed class CalendarReading
    {
        public long ElapsedSeconds { get; }
        public long ContinuousDay => ElapsedSeconds / HistoricalCalendar.SecondsPerDay + 1;
        public int SecondOfDay => (int)(ElapsedSeconds % HistoricalCalendar.SecondsPerDay);
        public string DoubleHour => "子丑寅卯辰巳午未申酉戌亥"[(SecondOfDay + 3600) / 7200 % 12].ToString();
        public DateTime? Gregorian { get; }
        public LunarReading Lunar { get; }
        public SolarTermWindow SolarTerm { get; }

        internal CalendarReading(long seconds, DateTime? date, LunarReading lunar, SolarTermWindow term)
        {
            ElapsedSeconds = seconds;
            Gregorian = date;
            Lunar = lunar;
            SolarTerm = term;
        }
    }

    public sealed class LunarReading
    {
        public int Year { get; }
        public int Month { get; }
        public bool IsLeapMonth { get; }
        public int Day { get; }
        public int MonthLength { get; }
        public int Xun => (Day - 1) / 10 + 1;
        public int XunDays => Xun == 3 ? MonthLength - 20 : 10;
        public long XunEndSeconds { get; }
        public long MonthEndSeconds { get; }

        internal LunarReading(int label, int day, int length, long midnight)
        {
            Year = Math.Abs(label) / 100;
            Month = Math.Abs(label) % 100;
            IsLeapMonth = label < 0;
            Day = day;
            MonthLength = length;
            XunEndSeconds = midnight + (Math.Min(Xun * 10, length) - day + 1) * HistoricalCalendar.SecondsPerDay;
            MonthEndSeconds = midnight + (length - day + 1) * HistoricalCalendar.SecondsPerDay;
        }
    }

    public sealed class SolarTermWindow
    {
        public string Name { get; }
        public DateTime Start { get; }
        public DateTime EndExclusive { get; }

        internal SolarTermWindow(string name, DateTime start, DateTime end)
        {
            Name = name;
            Start = start;
            EndExclusive = end;
        }
    }

    public static partial class HistoricalCalendar
    {
        public const string Version = "mingmo.calendar/1";
        internal const int SecondsPerDay = 86400;
        private const string Terms = "冬至小寒大寒立春雨水惊蛰春分清明谷雨立夏小满芒种夏至小暑大暑立秋处暑白露秋分寒露霜降立冬小雪大雪";

        private static DateTime Epoch(Opening opening)
        {
            if (opening == null) throw new ArgumentNullException(nameof(opening));
            return new DateTime(opening.StartYear, opening.StartMonth, 1);
        }

        private static DateTime Decode(int key) => new DateTime(key / 10000, key / 100 % 100, key % 100);
        private static bool Covered(DateTime date) => date.Year >= 1627 && date.Year <= 1644;

        // Each table includes a preceding boundary and one final guard.
        private static int AtOrBefore(int[] starts, int key)
        {
            int i = Array.BinarySearch(starts, key);
            return i >= 0 ? i : ~i - 1;
        }

        public static CalendarReading Read(Opening opening, long seconds)
        {
            if (seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            var origin = Epoch(opening);
            if (seconds > (DateTime.MaxValue.Ticks - origin.Ticks) / TimeSpan.TicksPerSecond)
                return new CalendarReading(seconds, null, null, null);
            var date = origin.AddTicks(seconds * TimeSpan.TicksPerSecond);
            if (!Covered(date)) return new CalendarReading(seconds, date, null, null);
            int key = date.Year * 10000 + date.Month * 100 + date.Day;
            int m = AtOrBefore(MonthStarts, key);
            var start = Decode(MonthStarts[m]);
            var lunar = new LunarReading(MonthLabels[m], (date.Date - start).Days + 1,
                (Decode(MonthStarts[m + 1]) - start).Days, seconds - seconds % SecondsPerDay);
            int q = AtOrBefore(TermStarts, key);
            var term = new SolarTermWindow(Terms.Substring(q % 24 * 2, 2),
                Decode(TermStarts[q]), Decode(TermStarts[q + 1]));
            return new CalendarReading(seconds, date, lunar, term);
        }

        // Clock labels have no system time zone. Reject implicit rounding or offset conversion.
        public static long ToElapsedSeconds(Opening opening, DateTime date)
        {
            long ticks = date.Ticks - Epoch(opening).Ticks;
            if (ticks < 0 || ticks % TimeSpan.TicksPerSecond != 0 || date.Kind != DateTimeKind.Unspecified)
                throw new ArgumentOutOfRangeException(nameof(date));
            return ticks / TimeSpan.TicksPerSecond;
        }

        public static long FromLunar(Opening opening, int year, int month, bool isLeapMonth, int day, int secondOfDay=0)
        {
            if (year < 1626 || year > 1644) throw new ArgumentOutOfRangeException(nameof(year));
            if (month < 1 || month > 12) throw new ArgumentOutOfRangeException(nameof(month));
            if (secondOfDay < 0 || secondOfDay >= SecondsPerDay) throw new ArgumentOutOfRangeException(nameof(secondOfDay));
            int label = (year * 100 + month) * (isLeapMonth ? -1 : 1);
            int m = Array.IndexOf(MonthLabels, label);
            if (m < 0) throw new ArgumentException("Month outside calendar or invalid leap month");
            var start = Decode(MonthStarts[m]);
            if (day < 1 || day > (Decode(MonthStarts[m + 1]) - start).Days)
                throw new ArgumentOutOfRangeException(nameof(day));
            var date = start.AddDays(day - 1).AddSeconds(secondOfDay);
            if (!Covered(date)) throw new ArgumentOutOfRangeException(nameof(day));
            return ToElapsedSeconds(opening, date);
        }

        private static string Iso(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public static Record ReadRecord(Opening opening, long seconds)
        {
            var reading = Read(opening, seconds);
            var result = new Record();
            var text = result.Text;
            var n = result.Numbers;
            text["calendar_version"] = Version;
            text["epoch_basis"] = "simulation_gregorian_month_start";
            text["regional_basis"] = "unverified";
            text["double_hour"] = reading.DoubleHour;
            n["elapsed_seconds"] = seconds;
            n["continuous_day"] = reading.ContinuousDay;
            n["second_of_day"] = reading.SecondOfDay;
            text["calendar_basis"] = reading.Lunar == null ? "outside_table" : "reconstructed_pingqi";
            if (!reading.Gregorian.HasValue) return result;
            var date = reading.Gregorian.Value;
            text["gregorian_date"] = Iso(date);
            n["gregorian_year"] = date.Year;
            n["gregorian_month"] = date.Month;
            n["gregorian_day"] = date.Day;
            var lunar = reading.Lunar;
            if (lunar == null) return result;
            n["lunar_year"] = lunar.Year;
            n["lunar_month"] = lunar.Month;
            n["leap_month"] = lunar.IsLeapMonth ? 1 : 0;
            n["lunar_day"] = lunar.Day;
            n["lunar_month_length"] = lunar.MonthLength;
            n["xun"] = lunar.Xun;
            n["xun_days"] = lunar.XunDays;
            n["xun_end_seconds"] = lunar.XunEndSeconds;
            n["lunar_month_end_seconds"] = lunar.MonthEndSeconds;
            text["solar_term"] = reading.SolarTerm.Name;
            text["solar_term_start"] = Iso(reading.SolarTerm.Start);
            text["solar_term_end_exclusive"] = Iso(reading.SolarTerm.EndExclusive);
            text["solar_term_precision"] = "day";
            text["agriculture_window"] = "candidate_only";
            return result;
        }
    }
}
