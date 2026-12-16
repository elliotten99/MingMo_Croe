using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // Whole staple-equivalent units, the same scale as daily household food.
    // A group sharing departure, itinerary and arrival has one accumulator.
    // Keeping an extra fraction for each ticket would be sensitive to splits.
    internal static class TravelFood
    {
        internal const string Next = "passage_ration_points";
        private const string Fraction = "passage_fraction";
        internal const string Debit = "passage_owner/";
        internal const string Pack = "traveller_pack";

        internal static long Units(long people, long rate, long days, long carry, long denominator, out long rest)
        {
            if (people <= 0 || rate < 0 || days <= 0 || denominator <= 0 || carry < 0 || carry >= denominator)
                throw new InvalidDataException("Invalid passage ration");
            var q = BigInteger.DivRem((BigInteger)people * rate * days + carry, denominator, out var rem);
            rest = (long)rem;
            return (long)q;
        }

        // A remainder in source units becomes points of the DESTINATION
        // accumulator. Store any sub-point exactly. Only the next resident
        // meal can use the result, and no unmet whole ration is charged again.
        internal static long Credit(Account host, long scale, long remaining, long denominator)
        {
            if (denominator <= 0 || scale <= 0 || remaining < 0 || remaining >= denominator)
                throw new InvalidDataException("Unbacked arrival remainder");
            if (remaining == 0) return 0;
            string[] fraction = host.S(Fraction, "0/1").Split('/');
            if (fraction.Length != 2 ||
                !BigInteger.TryParse(fraction[0], NumberStyles.None, CultureInfo.InvariantCulture, out var a) ||
                !BigInteger.TryParse(fraction[1], NumberStyles.None, CultureInfo.InvariantCulture, out var b) ||
                b <= 0 || a < 0 || a >= b)
                throw new InvalidDataException("Unbacked fractional ration");
            var total = b * denominator;
            long points = (long)BigInteger.DivRem(a * denominator + b * remaining * scale, total, out var r);
            var common = BigInteger.GreatestCommonDivisor(r, total);
            if (r.IsZero) host.Text.Remove(Fraction);
            else host.Text[Fraction] = (r / common).ToString(CultureInfo.InvariantCulture) + "/" +
                (total / common).ToString(CultureInfo.InvariantCulture);
            host.Numbers[Next] = checked(host.N(Next) + points);
            return points;
        }

        internal static void Start(Record row, Fact pack, long people)
        {
            row.Text["passage_lead"] = pack.S("lead");
            row.Text["passage_basis"] = pack.Basis;
            row.Numbers["passage_group"] = pack.N("group");
            row.Numbers["passage_rate"] = pack.N("rate");
            row.Numbers["passage_scale"] = pack.N("denominator");
            row.Numbers["passage_day"] = row.N("sent_day");
            row.Numbers["passage_packed"] = row.Numbers["passage_stock"] = pack.N("packed");
            row.Numbers["passage_private_packed"] = row.Numbers["passage_private_stock"] = pack.N("private");
            row.Numbers["passage_initial_debt"] = row.N("nutrition_debt_total");
            if (row.N("load") != checked(people + pack.N("packed") + pack.N("private")))
                throw new InvalidOperationException("Unbacked passenger load");
        }

        internal static void Close(Record row, int day, long used, long owned, int meal, long stopped)
        {
            var n = row.Numbers;
            if (row.N("passage_day") + 1 != day || used < 0 || owned < 0 ||
                used > row.N("passage_stock") || owned > row.N("passage_private_stock"))
                throw new InvalidOperationException("Replayed or unsupported passenger debit");
            n["passage_day"] = day;
            n["passage_meal_at"] = checked((day - 1L) * World.SecondsPerDay + meal);
            n["passage_stopped_at_meal"] = stopped;
            n["passage_used"] = used;
            n["passage_private_used"] = owned;
            n["passage_stock"] -= used;
            n["passage_private_stock"] -= owned;
            n["load"] -= used + owned;
            n["passage_issued"] = checked(row.N("passage_issued") + used + owned);
            n["passage_period_used"] = checked((day % 30 == 1 ? 0 : row.N("passage_period_used")) + used + owned);
        }

        internal static void Validate(Record row, FlowPool flow, int day)
        {
            long end = row.N("arrived_day") == 0 ? day : row.N("arrived_day");
            long turns = end - row.N("sent_day");
            if (turns < 0 || row.N("passage_day") != end || row.N("nutrition_people") != flow.People ||
                row.N("passage_stock") != flow.Grain || flow.Grain < 0 || row.N("passage_private_stock") < 0 ||
                flow.Load != checked(flow.People + flow.Grain + row.N("passage_private_stock")) ||
                row.N("passage_stock") + row.N("passage_private_stock") + row.N("passage_issued") !=
                    row.N("passage_packed") + row.N("passage_private_packed") ||
                row.N("passage_used") < 0 || row.N("passage_private_used") < 0 ||
                row.N("passage_private_used") != row.Numbers.Where(p => p.Key.StartsWith(Debit,
                    StringComparison.Ordinal)).Sum(p => p.Value) ||
                row.N("passage_initial_debt") + row.N("passage_added") !=
                    row.N("nutrition_debt_total") + row.N("passage_recovered"))
                throw new InvalidDataException("Passage inventory or nutrition discrepancy");
            if (row.S("passage_lead") != flow.Id) return;
            long scale = row.N("passage_scale");
            if (scale <= 0 || row.N("passage_carry") < 0 || row.N("passage_carry") >= scale ||
                (BigInteger)turns * row.N("passage_group") * row.N("passage_rate") !=
                    (BigInteger)row.N("passage_need_total") * scale + row.N("passage_carry") ||
                row.N("passage_need_total") != row.N("passage_eaten_total") + row.N("passage_gap_total"))
                throw new InvalidDataException("Passage rate or group demand discrepancy");
        }
    }
}
