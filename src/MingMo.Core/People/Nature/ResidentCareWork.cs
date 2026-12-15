using System;
using System.Collections.Generic;

namespace MingMo.Core.People.Nature
{
    public sealed class ResidentWorkAvailability
    {
        public bool AtWorkSite { get; }
        public long AvailableHours { get; }
        public long CareHours { get; }
        public string CareReceipt { get; }
        public string WorkBasis { get; }
        public int ExecutionDay { get; }
        public int LastCommittedDay { get; }

        internal ResidentWorkAvailability(bool atWorkSite, long availableHours, long careHours, string careReceipt,
            string workBasis, int executionDay, int lastCommittedDay)
        {
            AtWorkSite = atWorkSite;
            AvailableHours = availableHours;
            CareHours = careHours;
            CareReceipt = careReceipt;
            WorkBasis = workBasis;
            ExecutionDay = executionDay;
            LastCommittedDay = lastCommittedDay;
        }
    }

    public static class ResidentCareWork
    {
        public const string PerformedTopic = "resident_birth_care_performed";

        // Source-kind check only. ReadWindow still verifies the holder,
        // authorization, custody, committed time and remaining physical hours.
        public static bool HasHourlyCareSource(Fact completed) => completed != null &&
            completed.Topic == PerformedTopic && completed.N("work_hours", -1) > 0 &&
            !completed.Numbers.ContainsKey("worker_months") &&
            !string.IsNullOrWhiteSpace(completed.S("work_basis"));

        // Read the existing holder's shift after confirmed placement changes.
        // The owner supplies the complete same-shift care ledger and separately
        // measured non-care charges. Null is unknown, not an empty ledger.
        // This limited path supports one bound care assignment. An unresolved
        // assignment or multiple receipts cannot authorize new work.
        // This projection never changes an obligation,
        // releases a payment, or charges a household or public office.
        public static ResidentWorkAvailability Read(ResidentPlacement resident, string custodyBasis, string region,
            int day, string workBasis, long heldWorkHours, long nonCareOccupiedHours,
            GroupLifeEvent birth, Fact assignment, IReadOnlyList<Fact> committedCareForShift) =>
            ReadWindow(resident, custodyBasis, region, day, day, workBasis, day, day, heldWorkHours,
                nonCareOccupiedHours, birth, assignment, committedCareForShift);

        // Both charges are cumulative within this one authorized window and are
        // drawn from the same physical work budget. A new window starts fresh.
        public static ResidentWorkAvailability ReadWindow(ResidentPlacement resident, string custodyBasis,
            string region, int executionDay, int lastCommittedDay, string workBasis, int fromDay,
            int throughWorkDay, long heldWorkHours, long nonCareOccupiedHours, GroupLifeEvent birth,
            Fact assignment, IReadOnlyList<Fact> committedCareForWindow)
        {
            if (resident == null || string.IsNullOrWhiteSpace(custodyBasis) || string.IsNullOrWhiteSpace(region) ||
                fromDay <= 0 || executionDay < fromDay || executionDay > throughWorkDay ||
                lastCommittedDay <= 0 || lastCommittedDay > executionDay || executionDay - lastCommittedDay > 1 ||
                resident.LastChangedDay > lastCommittedDay || string.IsNullOrWhiteSpace(workBasis) ||
                heldWorkHours < 0 || nonCareOccupiedHours < 0 || nonCareOccupiedHours > heldWorkHours)
                return null;

            ResidentWorkAvailability Result(bool atWorkSite, long available, long care, string receipt) =>
                new ResidentWorkAvailability(atWorkSite, available, care, receipt, workBasis, executionDay, lastCommittedDay);
            if (!resident.Alive || resident.TransitTicket.Length != 0 || resident.LastRegion != region)
                return Result(false, 0, 0, "");

            long remaining = heldWorkHours - nonCareOccupiedHours;
            if (committedCareForWindow == null || committedCareForWindow.Count > 1) return null;
            if (committedCareForWindow.Count == 0)
                return assignment == null ? Result(true, remaining, 0, "") : null;
            var carePerformed = committedCareForWindow[0];
            // A settled social worker-month never carries a private work-hour
            // charge, even if a caller attaches an hour-looking value to it.
            if (!HasHourlyCareSource(carePerformed)) return null;

            if (CommittedGroupLife.ReadBirthCareHousehold(birth, resident, custodyBasis, assignment) == null ||
                carePerformed.Subject != resident.Person ||
                string.IsNullOrWhiteSpace(carePerformed.Basis) || carePerformed.Basis == assignment.Basis ||
                carePerformed.N("day", -1) < fromDay || carePerformed.N("day", -1) > lastCommittedDay ||
                assignment.N("day", -1) > carePerformed.N("day", -1) ||
                carePerformed.S("region") != region || carePerformed.S("household") != resident.Household ||
                carePerformed.S("dependent") != assignment.Subject || carePerformed.S("assignment") != assignment.Basis ||
                carePerformed.S("work_basis") != workBasis || !carePerformed.Refs.Contains(assignment.Basis) ||
                !carePerformed.Refs.Contains(workBasis) || !carePerformed.Refs.Contains(custodyBasis))
                return null;

            long used = carePerformed.N("work_hours");
            if (used > remaining) return null;
            return Result(true, remaining - used, used, carePerformed.Basis);
        }
    }
}
