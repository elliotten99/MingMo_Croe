using System;

namespace MingMo.Core.People.Livelihood
{
    // One completed spinning assignment. A later installment changes the cash
    // position only. Further work requires its own earned basis.
    public static class EmploymentSettlement
    {
        public static Record Calculate(Fact earned, long reservedSilver, long paymentLimit, bool cancel,
            long settled = 0, long released = 0, long newFunding = 0)
        {
            if (earned == null) throw new ArgumentNullException(nameof(earned));
            long hours = earned.N("worked_hours", -1), fiber = earned.N("fiber_used", -1);
            long output = earned.N("output_units", -1), rate = earned.N("unit_wage");
            string mode = earned.S("pay_basis", "time");
            if (hours < 0 || fiber < 0 || output < 0 || output > fiber || (hours == 0 && fiber > 0) ||
                rate <= 0 || (mode != "time" && mode != "piece") || earned.S("unit", "silver") != "silver")
                throw new InvalidOperationException("Invalid spinning performance or wage terms");
            checked
            {
                long due = (mode == "time" ? hours : output) * rate;
                if (reservedSilver < 0 || paymentLimit < 0 || settled < 0 || settled > due || newFunding < 0 ||
                    released < 0 || released > Math.Max(0, reservedSilver - due))
                    throw new InvalidOperationException("Invalid employment balance");

                // Exhaust the original reservation first. A later, separately
                // authorized cash source never increases that reservation.
                long previousDraw = Math.Min(settled, reservedSilver);
                long available = reservedSilver - previousDraw - released;
                long requested = Math.Min(paymentLimit, due - settled);
                long draw = Math.Min(available, requested);
                long supplemental = Math.Min(newFunding, requested - draw);
                long paid = draw + supplemental;
                long arrears = due - settled - paid;
                long locked = Math.Min(available - draw, arrears);
                long excess = available - draw - locked;
                long refund = cancel ? excess : 0;
                return new Record
                {
                    Text = { ["pay_basis"] = mode, ["unit"] = "silver" },
                    Numbers =
                    {
                        ["unit_wage"] = rate, ["worked_hours"] = hours, ["fiber_used"] = fiber,
                        ["output_units"] = output, ["waste_units"] = fiber - output,
                        ["reserved_silver"] = reservedSilver, ["due_silver"] = due,
                        ["paid_from_reserve"] = previousDraw + draw, ["new_funding_used"] = supplemental,
                        ["paid_silver"] = paid, ["settled_silver"] = settled + paid,
                        ["arrears_silver"] = arrears, ["locked_silver"] = locked,
                        ["unexpired_silver"] = excess - refund, ["released_silver"] = refund,
                        ["total_released_silver"] = released + refund
                    }
                };
            }
        }
    }
}
