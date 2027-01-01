using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // Reopen a suspended choice when a route ceases to fit, including
        // its preparation and any credit for actual effort. Completion on
        // the deadline still fits. Timed routes already report their slots.
        void ReviewChoice(long now, long until,
            List<(Aim Aim, Route Route, long Until, long Remaining)> ways,
            IReadOnlyDictionary<long, long> starts)
        {
            if (!timeSensitive)
                foreach (var way in ways)
                {
                    long last = Math.Min(until, way.Until) - way.Remaining;
                    if (last >= now) RevisitAt(now, last + 1);
                }

            // Even before an individual route closes, starting it may
            // cease to leave room for the other concerns. Within this
            // free stretch JointWork's ordinary routes can only lose
            // feasible first acts: moving the first route earlier leaves
            // every later placement possible. Temporary work and renewals
            // do not have this property and return null from JointWork.
            if (starts == null || starts.Count == 0) return;
            var open = starts.Where(p => p.Value == now).Select(p => p.Key).ToArray();
            if (open.Length == 0) return;
            long low = now, high = Math.Min(until, reconsider ?? until);
            while (high - low > 1)
            {
                long at = low + (high - low) / 2;
                var later = JointWork.Starts(at, ways, free, seen, validUntil);
                if (open.All(id => later.TryGetValue(id, out long start) && start == at))
                    low = at;
                else high = at;
            }
            RevisitAt(now, high);
        }
    }
}
