using System;

namespace MingMo.Core.Continuity
{
    // A household order has no evidenced resale price. Try another silver
    // only after an explicit price refusal and an actual production gap.
    public static class Piecework
    {
        internal static (long Rate,string Reason) Target(Fact prior)
        {
            if (prior == null) return (1, "initial_trial");
            long rate = prior.N("unit_wage"), hired = prior.N("hire_units");
            long capacity = prior.N("additional_capacity");
            if (rate <= 0 || hired < 0 || capacity < hired)
                throw new InvalidOperationException("Invalid previous spinning result.");
            if (capacity == 0) return (1, "regular_supply");
            if (prior.S("group_response") == "below_floor" && hired < capacity &&
                prior.N("conditional_workers") > hired)
                return (rate == long.MaxValue ? rate : rate + 1, "unfilled_after_refusal");
            return hired > 0 ? (rate, "retain_paid_rate") : (1, "no_pay_evidence");
        }

        public static (long Rate,string Reason) Quote(Fact prior, long budget, long units)
        {
            if (units <= 0 || budget <= 0) return (0, "unfunded");
            var target = Target(prior);
            // Preserve the last productive crew before paying a premium.
            // Insufficient cash at the minimum rate shrinks the actual order.
            long keep = Math.Min(units, Math.Max(1, prior?.N("hire_units") ?? 0));
            long limit = Math.Max(1, budget / keep);
            return target.Rate <= limit ? target : (limit, "cash_limit");
        }

        // One worker may earn one piece. The group's target is to afford a
        // precautionary food unit and preserve a recently confirmed wage.
        public static long Floor(long paidRate, long observedFoodPrice) =>
            Math.Max(1, Math.Max(paidRate, observedFoodPrice));
    }
}
