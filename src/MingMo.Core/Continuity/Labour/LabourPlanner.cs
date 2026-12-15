using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;

namespace MingMo.Core.Continuity
{
    // Pure proposals against one cut. World rechecks and charges the real
    // slots and funds once. Never run separate competitions on the same pool.
    public static partial class LabourPlanner
    {
        private static readonly StringComparer Ids = StringComparer.Ordinal;

        public static LabourPlan Plan(int day, IEnumerable<LabourPerson> people,
            IEnumerable<LabourOffer> offers, IEnumerable<LabourFund> funds,
            IEnumerable<CareDuty> care = null)
        {
            if (day < 1) throw new ArgumentOutOfRangeException(nameof(day));
            var residents = people.ToDictionary(p => p.Id, Ids);
            if (residents.Values.Any(p => string.IsNullOrWhiteSpace(p.Id) || p.FreeMask < 0 || p.MinimumWage < 0))
                throw new ArgumentException("Invalid worker or daily capacity.", nameof(people));
            var free = residents.Values.Where(p => p.ArrivedDay > 0 && p.ArrivedDay <= day &&
                !string.IsNullOrWhiteSpace(p.Place)).ToDictionary(p => p.Id, p => p.FreeMask, Ids);
            var duties = AllocateCare(care ?? Array.Empty<CareDuty>(), residents, free);
            var money = funds.ToDictionary(f => f.Id, Spendable, Ids);
            var addressed = offers.ToDictionary(o => (o.Job, o.Worker));
            var filled = new HashSet<string>(Ids);
            var hired = new HashSet<string>(Ids);
            var choices = new List<LabourChoice>();

            // One ordinary fixed shift per worker. Higher expected take-home
            // pay first, ordinal tie break. Failed bids leave fallback jobs open.
            foreach (var o in addressed.Values.OrderByDescending(Net).ThenBy(o => o.Job, Ids)
                .ThenBy(o => o.Worker, Ids))
            {
                var decision = Evaluate(o);
                choices.Add(decision);
                if (!decision.Accepted) continue;
                filled.Add(o.Job);
                hired.Add(o.Worker);
                money[o.Fund] -= decision.Reserved;
            }
            return new LabourPlan(choices, duties);

            LabourChoice Evaluate(LabourOffer o)
            {
                LabourChoice Decline(string reason) => new LabourChoice(day, o, reason);
                if (!o.Open) return Decline("withdrawn");
                if (!free.TryGetValue(o.Worker, out int available)) return Decline("absent");
                var person = residents[o.Worker];
                if (!Known(day, o)) return Decline("terms_unknown");
                if (o.RequiredScope != "" && !Authorized(o.Proof, o.Worker, o.RequiredScope, o.Job, day))
                    return Decline("proof_missing");
                if (o.Declined || !person.WillWork || Net(o) < person.MinimumWage) return Decline("refused");
                if (hired.Contains(o.Worker)) return Decline("other_work");
                if (filled.Contains(o.Job)) return Decline("filled");
                if (person.Place != o.Place && o.TravelSlots == 0) return Decline("no_journey");
                if (!Window(o, available, out int work, out int travel)) return Decline("no_window");
                if (!money.TryGetValue(o.Fund, out long balance) || balance < (o.MinimumAdvance ?? o.Wage))
                    return Decline("insufficient_cash");
                return new LabourChoice(day, o, "accepted", work, travel, Math.Min(o.Wage, balance));
            }
        }

        private static long Spendable(LabourFund f)
        {
            if (string.IsNullOrWhiteSpace(f.Id) || f.Cash < 0 || f.Frozen < 0 || f.Due < 0 || f.Reserve < 0)
                throw new ArgumentException("Invalid payroll funds.");
            long liquid = Math.Max(0, f.Cash - f.Frozen);
            return Math.Max(0, Math.Max(0, liquid - f.Due) - f.Reserve);
        }

        private static long Net(LabourOffer o)
        {
            if (string.IsNullOrWhiteSpace(o.Job) || string.IsNullOrWhiteSpace(o.Worker) ||
                string.IsNullOrWhiteSpace(o.Place) || string.IsNullOrWhiteSpace(o.Fund) ||
                o.WorkSlots <= 0 || o.TravelSlots < 0 || o.ShiftMask < 0 || o.Wage < 0 ||
                o.MinimumAdvance < 0 || o.MinimumAdvance > o.Wage || o.Cost < 0 || o.KnownArrears < 0)
                throw new ArgumentException("Invalid job terms.");
            // Conservative local expectation: discount the next offer by this
            // worker's known outstanding balance with this employer, up to wage.
            return Math.Max(0, o.Wage - o.KnownArrears) - o.Cost;
        }

        private static bool Known(int day, LabourOffer o)
        {
            if (o.ReceivedDay < 1 || o.ReceivedDay > day || o.ThroughDay < day) return false;
            var n = o.Receipt;
            if (n == null) return true; // direct personal offer supplied by World
            var actor = new PersonDecisionContext { Address = "person:" + o.Worker, Day = day };
            return !string.IsNullOrWhiteSpace(n.Id) && n.Topic == WageWorkDecision.OfferTopic &&
                n.SubjectId == o.Job && n.Source == o.Fund && n.Response == "" &&
                n.ReceivedDay == o.ReceivedDay && day <= n.ThroughDay && PersonDecision.Delivered(actor, n);
        }

        private static bool Authorized(DecisionPermission right, string actor, string scope, string target, int day) =>
            right != null && !string.IsNullOrWhiteSpace(right.Id) && !string.IsNullOrWhiteSpace(actor) &&
            !string.IsNullOrWhiteSpace(scope) && right.ActorId == actor && right.Scope == scope &&
            right.TargetId == target && right.FromDay >= 1 && right.FromDay <= day && day <= right.ThroughDay;

        private static bool Window(LabourOffer o, int free, out int work, out int travel)
        {
            // Earliest contiguous journey followed by contiguous work within
            // the offer's window. No counting gaps as interchangeable hours.
            if ((long)o.TravelSlots + o.WorkSlots <= 31)
            {
                int trip = (int)((1U << o.TravelSlots) - 1);
                int shift = (int)((1U << o.WorkSlots) - 1) << o.TravelSlots;
                for (int i = 0; i <= 31 - o.TravelSlots - o.WorkSlots; i++)
                {
                    work = shift << i;
                    travel = trip << i;
                    if ((work & o.ShiftMask) == work && ((work | travel) & ~free) == 0) return true;
                }
            }
            work = travel = 0;
            return false;
        }

        private static List<CareAllocation> AllocateCare(IEnumerable<CareDuty> care,
            Dictionary<string, LabourPerson> people, Dictionary<string, int> free)
        {
            var duties = care.OrderBy(c => c.Recipient, Ids).ThenBy(c => c.Mask).ToArray();
            var needs = new Dictionary<string, int>(Ids);
            var result = new List<CareAllocation>();
            bool Present(string id, string place) => !string.IsNullOrWhiteSpace(id) &&
                free.ContainsKey(id) && people[id].Place == place;

            foreach (var c in duties)
            {
                if (c.Mask <= 0 || string.IsNullOrWhiteSpace(c.Carer) || string.IsNullOrWhiteSpace(c.Place) ||
                    string.IsNullOrWhiteSpace(c.Recipient) || c.Carer == c.Recipient)
                    throw new ArgumentException("Invalid care duty.");
                needs.TryGetValue(c.Recipient, out int prior);
                if ((prior & c.Mask) != 0) throw new ArgumentException("Duplicate care need.");
                needs[c.Recipient] = prior | c.Mask;
                if (Present(c.Recipient, c.Place)) free[c.Recipient] &= ~c.Mask;
            }

            // Protect the union of all original duties when testing helpers.
            // Charge the actual carer once. Releasing an entire old appointment
            // could otherwise free time still needed by another dependent.
            var promised = new Dictionary<string, int>(Ids);
            foreach (var c in duties)
            {
                promised.TryGetValue(c.Carer, out int previous);
                promised[c.Carer] = previous | c.Mask;
            }
            foreach (var c in duties)
            {
                bool here = Present(c.Recipient, c.Place);
                string carer = c.Carer;
                if (here && c.HandedOver && c.Replacement != c.Recipient && Present(c.Replacement, c.Place))
                {
                    promised.TryGetValue(c.Replacement, out int protectedMask);
                    if ((free[c.Replacement] & ~protectedMask & c.Mask) == c.Mask)
                        carer = c.Replacement;
                }
                // A missed appointment is still a hold until released. Only
                // co-presence can turn those reserved slots into care.
                free.TryGetValue(carer, out int available);
                int held = available & c.Mask;
                if (held != 0) free[carer] &= ~held;
                result.Add(new CareAllocation(c, carer, here && Present(carer, c.Place) ? held : 0));
            }
            return result;
        }
    }
}
