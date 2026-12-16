using System;
using System.Globalization;

namespace MingMo.Core.Continuity
{
    internal static partial class ProductionClock
    {
        private static readonly int Shift = World.ProductiveSeconds(World.SecondsPerDay);

        // Whole person-days remain the public settlement unit. Partial work
        // stays attached to its own task. Never round each stop separately.
        private static long Seconds(Record row, string key) =>
            checked(row.N(key + "_days") * Shift + row.N(key + "_remainder"));

        private static void StoreSeconds(Record row, string key, long seconds)
        {
            if (seconds < 0) throw new InvalidOperationException("Negative effective work time");
            row.Numbers[key + "_days"] = seconds / Shift;
            if (seconds % Shift != 0) row.Numbers[key + "_remainder"] = seconds % Shift;
        }

        private static void CountExposedWork(Record old, Record row, int elapsed, long field, long establish,
            long farm, long target, long assigned)
        {
            void Accumulate(string task, long seconds) => StoreSeconds(row, task,
                checked((elapsed == 0 ? 0 : Seconds(old, task)) + seconds));
            checked
            {
                long available = Shift - row.N("weather_farm_lost");
                long shop = Shift - row.N("weather_industry_lost");
                Accumulate("prod_land", field * available);
                Accumulate("prod_establish", establish * available);
                Accumulate("prod_farm", farm * available);
                Accumulate("prod_farm_short", Math.Max(0, target * Shift - farm * available));
                Accumulate("prod_industry", assigned * shop);
                Accumulate("prod_candidate", row.N("prod_candidate") * shop);
                if (!WorkshopReconciles(row))
                    throw new InvalidOperationException("Unreconciled workshop availability");
            }
        }

        internal static bool WorkshopReconciles(Record row) =>
            Seconds(row, "prod_industry") == checked(Seconds(row, "prod_work") +
                Seconds(row, "prod_held") + Seconds(row, "prod_candidate"));

        // Preserve the day-only keys for uninterrupted work. The optional
        // suffix sorts after '/' so reverse iteration still resumes oldest first.
        private static string Group(int seconds, string kind)
        {
            string days = (seconds / Shift).ToString("D2", CultureInfo.InvariantCulture);
            string part = seconds % Shift == 0 ? "" : "~" + (seconds % Shift).ToString("D5", CultureInfo.InvariantCulture);
            return Wip + days + part + "/" + kind;
        }

        private static int Age(string key)
        {
            int days = int.Parse(key.Substring(Wip.Length, 2), CultureInfo.InvariantCulture);
            int part = key[Wip.Length + 2] == '~' ?
                int.Parse(key.Substring(Wip.Length + 3, 5), CultureInfo.InvariantCulture) : 0;
            return checked(days * Shift + part);
        }

        private static string Kind(string key) => key.Substring(key.IndexOf('/', Wip.Length) + 1);
    }
}
