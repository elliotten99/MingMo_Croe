using System;

namespace MingMo.Core.People.Living
{
    // One consumable bodily reserve. Rates are numerators per elapsed second;
    // resting saves part of the basal cost but never supplies a drink.
    public sealed class Body
    {
        private readonly long units;
        private readonly long maximum;
        private readonly long restingRate;
        private readonly long workingRate;

        public Body(long reserve, long capacity, long workFloor, long speakFloor,
            long denominator, long basal, long labor, long rest)
        {
            if (capacity <= 0 || denominator <= 0 || reserve < 0 || reserve > capacity)
                throw new ArgumentOutOfRangeException(nameof(reserve));
            if (speakFloor <= 0 || workFloor <= speakFloor || workFloor > capacity)
                throw new ArgumentOutOfRangeException(nameof(workFloor));
            if (basal <= 0 || labor <= 0 || rest < 0 || rest >= basal)
                throw new ArgumentOutOfRangeException(nameof(basal));

            Denominator = denominator;
            WorkFloor = workFloor;
            SpeakFloor = speakFloor;
            maximum = checked(capacity * denominator);
            units = checked(reserve * denominator);
            restingRate = checked(basal - rest);
            workingRate = checked(basal + labor);
        }

        private Body(Body prior, long remaining)
        {
            Denominator = prior.Denominator;
            WorkFloor = prior.WorkFloor;
            SpeakFloor = prior.SpeakFloor;
            maximum = prior.maximum;
            units = remaining;
            restingRate = prior.restingRate;
            workingRate = prior.workingRate;
        }

        public long Denominator { get; }
        public long WorkFloor { get; }
        public long SpeakFloor { get; }
        public long Capacity => maximum / Denominator;
        public long Reserve => units / Denominator;
        public long Fraction => units % Denominator;
        public bool CanWork => Reserve >= WorkFloor;
        public bool CanSpeak => Reserve >= SpeakFloor;
        public bool Alive => units > 0;

        // Floor equality still permits the activity. A crossing is observed on
        // the first whole second strictly below that floor, or at zero for life.
        public long? Boundary(bool working)
        {
            if (!Alive || (working && !CanWork)) return null;
            long floor = CanWork ? WorkFloor : CanSpeak ? SpeakFloor : 0;
            long last = floor == 0 ? 1 : checked(floor * Denominator);
            return checked((units - last) / (working ? workingRate : restingRate) + 1);
        }

        public Body Elapse(long seconds, bool working)
        {
            if (seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (seconds == 0) return this;
            if (working && !CanWork) throw new InvalidOperationException("Cannot work at this reserve");
            if (!Alive) return this;
            long duration = Math.Min(seconds, Boundary(working).Value);
            long rate = working ? workingRate : restingRate;
            return new Body(this, duration > units / rate ? 0 : checked(units - duration * rate));
        }

        // Call only with an actual intake already resolved by the world.
        public Body Drink(long amount)
        {
            if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            if (!Alive || amount == 0) return this;
            long room = checked(maximum - units);
            return new Body(this, amount > room / Denominator ? maximum : checked(units + amount * Denominator));
        }
    }
}
