using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;

namespace MingMo.Core.Continuity
{
    // One addressed worker per origin. Proposals for that worker compete
    // together, even when sent by two different districts.
    internal static class CanalShifts
    {
        internal sealed class Bid
        {
            internal Record Case, Probe;
            internal OfficeDecision Decision;
            internal RouteSpec Route;
        }

        internal static LabourPlan Select(int day, string origin, List<Bid> bids, long free, long people)
        {
            string worker = "worker/" + origin;
            var residents = new List<LabourPerson>();
            void Member(string id, bool willing) => residents.Add(new LabourPerson
                { Id = id, Place = origin, WillWork = willing, FreeMask = 15, MinimumWage = 1 });
            if (free > 0) Member(worker, true);
            var care = new List<CareDuty>();
            var duties = bids.Where(b => b.Probe.N("care") == 1).ToList();
            if (duties.Count > 0)
            {
                string helper = "helper/" + origin, dependent = "dependent/" + origin;
                if (people > 1) Member(dependent, false);
                if (people > 2 && free > 1) Member(helper, false);
                care.Add(new CareDuty { Recipient = dependent, Carer = worker, Place = origin, Mask = 3,
                    Replacement = helper, HandedOver = duties.All(x => x.Probe.N("handover") == 1) });
            }
            return LabourPlanner.Plan(day, residents, bids.Select(x => new LabourOffer
            {
                Job = x.Case.S("request"), Worker = worker, Place = "site/" + x.Case.S("site"),
                Fund = x.Case.S("fund"), Wage = x.Decision.Spend,
                ReceivedDay = (int)x.Case.N("offer_day"), WorkSlots = 3, TravelSlots = 1,
                // A refusal is specific to the addressed offer. It must not
                // eliminate a different offer for the same available worker.
                Declined = x.Probe.N("refuse") == 1
            }), bids.Select(x => new LabourFund { Id = x.Case.S("fund"), Cash = x.Decision.Spend }), care);
        }

        // Work attendance and collection are distinct. The on-site foreman
        // checks the shift. Opening the gate requires a later office decision.
        internal static LabourSettlement Verify(Record order, int day, bool collected)
        {
            int workDay = checked((int)order.N("worked_day"));
            var terms = new LabourOffer { Job = order.S("request"), Worker = order.S("worker"),
                Place = "site/" + order.S("site"), Fund = order.S("fund"), Wage = order.N("wage") };
            var choice = new LabourChoice(workDay, terms, "accepted", 14, 1, order.N("wage_held"));
            var actual = new LabourCompletion
            {
                Job = terms.Job, Worker = terms.Worker, Place = terms.Place, Fund = terms.Fund,
                WorkDay = workDay, TravelMask = (int)order.N("travel_mask"), WorkMask = (int)order.N("work_mask"),
                Inspection = new DecisionPermission { Id = order.S("shift_permission"), ActorId = order.S("foreman"),
                    Scope = LabourPlanner.Inspect, TargetId = terms.Job, FromDay = (int)order.N("released_day"), ThroughDay = workDay },
                PaymentDay = day, Payee = terms.Worker, Received = collected ? order.N("wage_held") : 0,
                Payment = new DecisionPermission { Id = order.S("payment_order"), ActorId = order.S("releaser"),
                    Scope = LabourPlanner.Pay, TargetId = terms.Fund, FromDay = (int)order.N("released_day"), ThroughDay = day }
            };
            return LabourPlanner.Settle(choice, actual);
        }
    }
}
