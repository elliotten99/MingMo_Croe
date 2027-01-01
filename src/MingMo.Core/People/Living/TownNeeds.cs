using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

namespace MingMo.Core.People.Living
{
    public sealed partial class TownOpening
    {
        internal readonly Dictionary<long, (long Threshold, string Property)> Needs =
            new Dictionary<long, (long, string)>();

        // The private reading is one below the chosen floor, zero otherwise.
        // Its significance and the expected effects of taking a drink belong
        // to the person's own experience.
        public void SenseReserve(long person, long threshold, string property)
        {
            if (person <= 0 || threshold <= 0 || string.IsNullOrWhiteSpace(property))
                throw new ArgumentException("Invalid reserve sense");
            Needs.Add(person, (threshold, property));
        }
    }

    internal sealed partial class Town
    {
        sealed class Need
        {
            internal Inhabitant Owner;
            internal long Threshold, Place;
            internal string Property;
            internal bool Low, CanWork;

            internal void Sense(long now, Proposal own = null)
            {
                var body = Owner.Body;
                if (!body.Alive || Owner.Away) return;
                bool low = body.Reserve < Threshold;
                if (low && CanWork && !body.CanWork) Owner.Dirty = true;
                CanWork = body.CanWork;
                // A move restores local impressions. Supply the current
                // sensation even if it hasn't changed during the journey.
                if (Place == Owner.Place && Low == low && own == null) return;
                Place = Owner.Place;
                Low = low;
                Notice(Owner, (Owner.Id, Property), low ? 1 : 0, own: own, at: now, personal: true);
            }
        }

        readonly Dictionary<long, Need> needs = new Dictionary<long, Need>();

        void RegisterNeeds(TownOpening input)
        {
            foreach (var pair in input.Needs)
            {
                var (threshold, property) = pair.Value;
                // Experience recognizes a property across objects. An item
                // bearing this label would confuse sight with a bodily sense.
                if (!people.TryGetValue(pair.Key, out var owner) || owner.Body == null ||
                    threshold > owner.Body.Capacity || Quantities.Keys.Any(k => k.Property == property))
                    throw new ArgumentException("Expected a private sense of an existing bodily reserve");
                needs.Add(owner.Id, new Need { Owner = owner, Threshold = threshold, Property = property });
            }
            SenseNeeds(0);
        }

        bool Exerting(Inhabitant p) => p.Looking.HasValue || walking.ContainsKey(p.Id) || p.Work != null && !p.Work.Process.Light;

        static bool Able(Inhabitant p, Process process) =>
            p.Body == null || (process.Light ? p.Body.CanTake : p.Body.CanWork);

        long? NeedBoundary(Inhabitant p) => needs.TryGetValue(p.Id, out var need)
            ? p.Body.Below(need.Threshold, Exerting(p)) : null;

        void SenseNeeds(long now)
        {
            foreach (var need in needs.Values) need.Sense(now);
        }

        // Called after the actual debit and intake, before personal feedback.
        void SenseIntake(Inhabitant recipient, Proposal own, long now)
        {
            if (needs.TryGetValue(recipient.Id, out var need)) need.Sense(now, own);
        }
    }
}
