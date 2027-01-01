using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.People.Living
{
    public sealed partial class TownOpening
    {
        internal readonly Dictionary<(long From, long To), long> Passages =
            new Dictionary<(long, long), long>();

        public void Passage(long from, long to, long seconds)
        {
            if (from <= 0 || to <= 0 || from == to || seconds <= 0)
                throw new ArgumentException("Expected a directed journey with a positive duration");
            Passages.Add((from, to), seconds);
        }
    }

    public enum WalkResult { Arrived, Missing, Interrupted, Exhausted, Withdrawn, Died }

    public sealed partial class TownAudit
    {
        public long Walked(long person) => town.Walked(person);
        public long? Place(long person)
        {
            var p = town.Person(person);
            return p.Away || p.Body?.Alive == false ? (long?)null : p.Place;
        }

        public IReadOnlyList<(long Person, long Origin, long Destination, long From, long Until, WalkResult Outcome)>
            Walks => town.Walks.ToArray();
    }

    internal sealed partial class Town
    {
        sealed class Walk
        {
            internal long Origin, Destination, From, Duration;
            internal bool Exists;
            internal long End => Duration > long.MaxValue - From ? long.MaxValue : From + Duration;
        }

        readonly Dictionary<(long From, long To), long> passages = new Dictionary<(long, long), long>();
        readonly HashSet<(long Person, long At)> forcedDepartures = new HashSet<(long, long)>();
        readonly Dictionary<long, Walk> walking = new Dictionary<long, Walk>();
        readonly Dictionary<long, long> walked = new Dictionary<long, long>();
        internal readonly List<(long Person, long Origin, long Destination, long From, long Until, WalkResult Outcome)>
            Walks = new List<(long, long, long, long, long, WalkResult)>();

        internal long Walked(long person) => walked.TryGetValue(person, out long amount) ? amount : 0;

        void RegisterPassages(TownOpening input)
        {
            foreach (var entry in input.Passages) passages.Add(entry.Key, entry.Value);
            foreach (var trip in input.Journeys) forcedDepartures.Add((trip.Person, trip.From));
        }

        bool StartWalking(Inhabitant person, long now, long destination)
        {
            if (person.Away || person.Work != null || Speaking(person.Id) || Busy(person, now) ||
                person.Body?.CanWork == false || person.Player && pendingAction != null ||
                destination <= 0 || destination == person.Place ||
                !(person.Mind.WayTo(person.Place, destination) is long believed) || believed <= 0) return false;

            bool exists = passages.TryGetValue((person.Place, destination), out long seconds);
            walking.Add(person.Id, new Walk { Origin = person.Place, Destination = destination,
                From = now, Duration = exists ? seconds : believed, Exists = exists });
            person.Away = true;
            person.Dirty = false;
            person.Review = null;
            return true;
        }

        // The clock reads active journeys directly. Once withdrawn, a walk
        // has no scheduled callback that could move its traveller later.
        // Departure can change whom a bystander can ask or answer. The
        // first second actually spent away is observable even on a long
        // advance. A withdrawal at the same instant has no such effect.
        long NextWalk(long now) => walking.Count == 0 ? long.MaxValue :
            walking.Values.Min(w => w.From == now ? checked(now + 1) : w.End);

        bool StopWalking(Inhabitant p, long now)
        {
            if (!walking.TryGetValue(p.Id, out var walk)) return false;
            if (now > walk.From) reunited.Add(p.Id);
            FinishWalk(p, walk, now, WalkResult.Withdrawn);
            return true;
        }

        // The preceding interval was spent on the road. Settle before
        // departures and inspections at this boundary take effect.
        void WalkAt(long now)
        {
            if (walking.Count == 0) return;
            foreach (var pair in walking.ToArray())
            {
                var p = people[pair.Key];
                var walk = pair.Value;
                walked[p.Id] = checked(Walked(p.Id) + (now - start));
                p.Watched.Clear();
                if (p.Body?.Alive == false)
                    FinishWalk(p, walk, now, WalkResult.Died);
                else if (now - walk.From >= walk.Duration)
                    FinishWalk(p, walk, now, walk.Exists ? WalkResult.Arrived : WalkResult.Missing);
                else if (p.Body?.CanWork == false)
                    FinishWalk(p, walk, now, WalkResult.Exhausted);
                else if (Busy(p, now) || forcedDepartures.Contains((p.Id, now)))
                    FinishWalk(p, walk, now, WalkResult.Interrupted);
            }
        }

        void FinishWalk(Inhabitant p, Walk walk, long now, WalkResult outcome)
        {
            walking.Remove(p.Id);
            Walks.Add((p.Id, walk.Origin, walk.Destination, walk.From, now, outcome));
            if (outcome == WalkResult.Died) return;
            p.Away = false;
            p.Dirty = true;
            if (outcome == WalkResult.Arrived)
            {
                p.Mind.ResumeAt(walk.Origin, walk.Destination, null);
                p.Place = walk.Destination;
                OnArrival(p, now);
            }
            else if (outcome == WalkResult.Missing)
                p.Mind.FailedWay(walk.Origin, walk.Destination);
        }
    }
}
