using System;
using MingMo.Core.People.Decisions;

namespace MingMo.Core.Continuity
{
    // Verified observations at the World cutoff. PaidBefore is the cumulative
    // posted amount on THIS job. Received is a fresh, distinct receipt only.
    public sealed class LabourCompletion
    {
        public string Worker { get; set; }
        public string Job { get; set; }
        public string Place { get; set; }
        public string Fund { get; set; }
        public int WorkDay { get; set; }
        public int WorkMask { get; set; }
        public int TravelMask { get; set; }
        public DecisionPermission Inspection { get; set; }
        public int PaymentDay { get; set; }
        public DecisionPermission Payment { get; set; }
        public string Payee { get; set; }
        public DecisionPermission Collection { get; set; }
        public long PaidBefore { get; set; }
        public long Received { get; set; }
    }

    public sealed class LabourSettlement
    {
        internal LabourSettlement(string reason, bool performed, long due, long prior, long paid, long reserved)
        {
            Reason = reason;
            Performed = performed;
            Due = due;
            Paid = paid;
            Arrears = due - prior - paid;
            Held = reserved - prior - paid;
        }
        public string Reason { get; }
        public bool Performed { get; }
        public long Due { get; }
        public long Paid { get; }
        public long Arrears { get; }
        public long Held { get; }
    }

    public static partial class LabourPlanner
    {
        public const string Inspect = "inspect_work";
        public const string Pay = "pay_wages";
        public const string Collect = "collect_wages";

        // A fixed whole-shift contract. No cash is moved here. Missing proof
        // leaves a reservation for World to resolve, never an automatic refund.
        public static LabourSettlement Settle(LabourChoice choice, LabourCompletion actual)
        {
            if (choice == null || actual == null) throw new ArgumentNullException();
            if (actual.Received < 0 || actual.PaidBefore < 0 || actual.PaidBefore > choice.Reserved)
                throw new ArgumentException("Invalid wage balance.");
            if (!choice.Accepted || actual.Job != choice.Job || actual.Worker != choice.Worker ||
                actual.WorkDay != choice.Day || actual.Place != choice.Place || actual.Fund != choice.Fund ||
                actual.WorkMask != choice.WorkMask || actual.TravelMask != choice.TravelMask ||
                !Authorized(actual.Inspection, actual.Inspection?.ActorId, Inspect, choice.Job, choice.Day))
                return new LabourSettlement("unverified_work", false, 0, 0, 0, choice.Reserved - actual.PaidBefore);

            LabourSettlement Earned(string reason, long paid = 0) =>
                new LabourSettlement(reason, true, choice.Wage, actual.PaidBefore, paid, choice.Reserved);
            long available = choice.Reserved - actual.PaidBefore;
            if (choice.Wage == actual.PaidBefore) return Earned("settled");
            if (actual.Received == 0) return Earned("unpaid");
            if (actual.Received > available) return Earned("outside_reservation");
            if (actual.PaymentDay < choice.Day ||
                !Authorized(actual.Payment, actual.Payment?.ActorId, Pay, choice.Fund, actual.PaymentDay))
                return Earned("payment_unauthorized");
            if (actual.Payee != choice.Worker &&
                !Authorized(actual.Collection, actual.Payee, Collect, choice.Worker, actual.PaymentDay))
                return Earned("collection_unauthorized");
            return Earned(actual.Received == choice.Wage - actual.PaidBefore ? "paid" : "partial", actual.Received);
        }
    }
}
