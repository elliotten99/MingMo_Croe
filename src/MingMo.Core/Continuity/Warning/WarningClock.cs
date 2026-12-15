using System;
using System.IO;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // One synthetic outdoor shift prepares one temporary place. The old
    // resident roster stays intact. Only the following day's incremental
    // overflow can meet the displaced group, before that hold expires.
    internal static class WarningClock
    {
        internal const string Post = "warning/post/", Work = "warning/work/";
        internal const int Lifetime = 30;
        private static readonly long Cost = World.ProductiveSeconds(World.SecondsPerDay);

        internal static bool Enabled(WorldOptions options)
        {
            if (!options.Parameters.TryGetValue("v5/warning", out var policy)) return true;
            if (policy == null || policy.Refs.Count != 0 || policy.Text.Count != 0 || policy.Numbers.Count != 1 ||
                policy.N("enabled", -1) < 0 || policy.N("enabled") > 1)
                throw new ArgumentException("Expected v5/warning enabled switch");
            return policy.N("enabled") == 1;
        }

        internal static void Reserve(Record work, Record local, Record places)
        {
            long room = places?.N("available") ?? 0;
            long free = HouseholdShifts.Left(local);
            long workers = Math.Min(free, room);
            work.Numbers["day"] = local.N("day");
            work.Numbers["room"] = room;
            work.Numbers["free"] = free;
            work.Numbers["workers"] = workers;
            work.Text["decision"] = places == null ? "unmeasured" : room == 0 ? "full" :
                workers == 0 ? "no_crew" : "prepare";
            if (workers == 0) return;
            local.Numbers["warning_today"] = workers;
            places.Numbers["warning_preparing"] = workers;
            places.Numbers["available"] -= workers;
        }

        internal static void Attend(Record work, long elapsed, long lost, long finish)
        {
            long crew = work.N("workers");
            work.Numbers["worked"] = checked(crew * (elapsed - lost));
            work.Numbers["stopped"] = checked(crew * lost);
            if (crew > 0 && elapsed - lost == Cost) work.Numbers["finished_at"] = finish;
        }

        // Settlement has just re-counted live places after losses, arrivals,
        // registered moves and reservations for passengers. A present adult
        // can leave or die before handover. Do not replace them with arrivals.
        internal static void Handover(Record places, Record work, Record vital)
        {
            places.Numbers.Remove("warning_held");
            places.Numbers.Remove("warning_preparing");
            if (work == null || work.N("workers") == 0) return;
            long complete = work.N("finished_at") > 0 ? work.N("workers") : 0;
            long stayed = Math.Max(0, complete - vital.N("outgoing") - vital.N("deaths"));
            long held = Math.Min(places.N("available"), stayed);
            work.Numbers["expired"] = complete - held;
            work.Numbers["held"] = held;
            if (held == 0) return;
            places.Numbers["warning_held"] = held;
            places.Numbers["available"] -= held;
        }

        // Anonymous placements have no foresight about exactly which
        // residents will be exposed. Apply the measured fraction to them
        // as well, rounding avoided contacts down. Never offset crowding.
        internal static void Shelter(Record health, long held)
        {
            if (held == 0) return;
            long present = Math.Min(held, health.N("eligible"));
            long protectedShare = (long)((BigInteger)present * health.N("flood_share") /
                Math.Max(1, health.N("eligible")));
            health.Numbers["warning_places"] = held;
            health.Numbers["warning_avoided"] = protectedShare;
            health.Numbers["flood_share"] -= protectedShare;
        }

        internal static void Validate(Record work, Record local, Record places)
        {
            long crew = local.N("warning_today"), held = places?.N("warning_held") ?? 0;
            if (work == null && crew == 0 && held == 0) return;
            if (work == null || work.Refs.Count == 0 || work.N("day") != local.N("day") ||
                work.N("received_at") <= 0 || work.N("received_at") >= work.N("decision_at") ||
                crew != work.N("workers") || crew < 0 || crew != Math.Min(work.N("room"), work.N("free")) ||
                work.N("worked") < 0 || work.N("stopped") < 0 ||
                checked(work.N("worked") + work.N("stopped")) != checked(crew * Cost) ||
                (work.N("finished_at") > 0 ? crew : 0) != held + work.N("expired") || held < 0 || work.N("expired") < 0 ||
                held != work.N("held") || (work.N("finished_at") > 0) != (crew > 0 && work.N("stopped") == 0))
                throw new InvalidDataException("Unbalanced warning response");
        }
    }
}
