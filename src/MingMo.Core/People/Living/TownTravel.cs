using System;
using System.Collections.Generic;

namespace MingMo.Core.People.Living
{
    public sealed partial class TownOpening
    {
        internal readonly List<(long Person, long From, long Until, long Destination, string Role)> Journeys =
            new List<(long, long, long, long, string)>();

        // An externally observed absence, not an instruction to adopt a method.
        public void Travel(long person, long from, long until, long destination, string role = null)
        {
            if (person <= 0 || destination <= 0 || from < 0 || until <= from ||
                role != null && string.IsNullOrWhiteSpace(role)) throw new ArgumentException("Invalid journey");
            foreach (var trip in Journeys)
                if (trip.Person == person && trip.From < until && from < trip.Until)
                    throw new ArgumentException("Overlapping journeys");
            Journeys.Add((person, from, until, destination, role));
        }
    }

    internal sealed partial class Town
    {
        // Effects and words earned on the preceding interval belong to the
        // old site. At a boundary, arrivals precede departures and all new
        // inspections use the resulting position.
        readonly List<Action> arrivalsHere = new List<Action>();
        readonly List<Action> departures = new List<Action>();
        readonly List<Action> inspections = new List<Action>();

        void InspectAt(long at, Action look) => Schedule(at, () => inspections.Add(look));

        void RegisterTrips(TownOpening input)
        {
            foreach (var trip in input.Journeys)
            {
                var p = people[trip.Person];
                Schedule(trip.From, () => departures.Add(() =>
                {
                    if (p.Body?.Alive == false) return;
                    p.Away = true;
                    p.Watched.Clear();
                    p.Dirty = false;
                    p.Review = null;
                }));
                Schedule(trip.Until, () => arrivalsHere.Add(() =>
                {
                    if (p.Body?.Alive == false) return;
                    p.Mind.ResumeAt(p.Place, trip.Destination, trip.Role);
                    p.Place = trip.Destination;
                    p.Away = false;
                    p.Dirty = true;
                }));
            }
        }

        void Relocate()
        {
            foreach (var enter in arrivalsHere) enter();
            foreach (var leave in departures) leave();
            foreach (var look in inspections) look();
            arrivalsHere.Clear();
            departures.Clear();
            inspections.Clear();
        }
    }
}
