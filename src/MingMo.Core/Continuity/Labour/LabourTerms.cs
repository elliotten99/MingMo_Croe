using System.Collections.Generic;
using MingMo.Core.People.Decisions;

namespace MingMo.Core.Continuity
{
    // A World read for ONE day. Bit zero is the first slot. FreeMask excludes
    // other work, travel, illness and prior holds except the named care below.
    // A person must represent a distinct, identified member of the real pool.
    public sealed class LabourPerson
    {
        public string Id { get; set; }
        public string Place { get; set; }
        public int ArrivedDay { get; set; } = 1;
        public int FreeMask { get; set; }
        public bool WillWork { get; set; }
        public long MinimumWage { get; set; }
    }

    public sealed class CareDuty
    {
        public string Recipient { get; set; }
        public string Place { get; set; }
        public string Carer { get; set; }
        public int Mask { get; set; }
        public string Replacement { get; set; }
        // World has verified both parties' agreement for this recipient and period.
        public bool HandedOver { get; set; }
    }

    // Cash in hand. Deductions are disjoint. Never put promised receipts here.
    public sealed class LabourFund
    {
        public string Id { get; set; }
        public long Cash { get; set; }
        public long Frozen { get; set; }
        public long Due { get; set; }
        public long Reserve { get; set; }
    }

    // One addressed opportunity per (vacancy, worker). World supplies viable
    // routes, actual station/material availability and terms known at the cut.
    public sealed class LabourOffer
    {
        public string Job { get; set; }
        public string Worker { get; set; }
        public string Place { get; set; }
        public string Fund { get; set; }
        public int ReceivedDay { get; set; }
        public int ThroughDay { get; set; } = int.MaxValue;
        public DecisionNotice Receipt { get; set; }
        public bool Open { get; set; } = true;
        // Worker can turn down one addressed offer and still compare others.
        public bool Declined { get; set; }
        public string RequiredScope { get; set; } = "";
        public DecisionPermission Proof { get; set; }
        public int ShiftMask { get; set; } = int.MaxValue;
        public int WorkSlots { get; set; }
        public int TravelSlots { get; set; }
        public long Wage { get; set; }
        // Only lower this for an agreed credit component of the contract.
        public long? MinimumAdvance { get; set; }
        public long Cost { get; set; }
        public long KnownArrears { get; set; }
    }

    public sealed class LabourChoice
    {
        internal LabourChoice(int day, LabourOffer offer, string reason, int work = 0, int travel = 0,
            long reserved = 0)
        {
            Day = day;
            Job = offer.Job;
            Worker = offer.Worker;
            Place = offer.Place;
            Fund = offer.Fund;
            Wage = offer.Wage;
            Reason = reason;
            WorkMask = work;
            TravelMask = travel;
            Reserved = reserved;
        }

        public int Day { get; }
        public string Job { get; }
        public string Worker { get; }
        public string Place { get; }
        public string Fund { get; }
        public long Wage { get; }
        public string Reason { get; }
        public bool Accepted => WorkMask != 0;
        public int WorkMask { get; }
        public int TravelMask { get; }
        public long Reserved { get; }
    }

    public sealed class CareAllocation
    {
        internal CareAllocation(CareDuty duty, string carer, int mask)
        {
            Recipient = duty.Recipient;
            Mask = duty.Mask;
            Carer = mask == 0 ? "" : carer;
            CoveredMask = mask;
        }

        public string Recipient { get; }
        public string Carer { get; }
        public int Mask { get; }
        public int CoveredMask { get; }
        public int UncoveredMask => Mask & ~CoveredMask;
    }

    public sealed class LabourPlan
    {
        internal LabourPlan(List<LabourChoice> choices, List<CareAllocation> care)
        {
            Choices = choices.AsReadOnly();
            Care = care.AsReadOnly();
        }
        public IReadOnlyList<LabourChoice> Choices { get; }
        public IReadOnlyList<CareAllocation> Care { get; }
    }
}
