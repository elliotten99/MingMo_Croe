using System;
using System.Numerics;

namespace MingMo.Core
{
    // The host supplies *elapsed* time (e.g. Stopwatch, never local wall clock).
    // Only World can commit changes. Playback state is host-local: a saved
    // world always opens at exactly the last committed second, without catching
    // up for unobserved wall time, frame load or the duration of a pause.
    public sealed class WorldPlayback
    {
        private readonly World simulation;
        private long observedSecond;
        public bool Paused { get; private set; }=true;
        public int Speed { get; private set; }=1;
        public long PendingSeconds { get; private set; }
        public int FractionTicks { get; private set; }

        public WorldPlayback(World world)
        {
            simulation=world ?? throw new ArgumentNullException(nameof(world));
            if(!world.ContinuousClock)throw new ArgumentException("World playback needs a continuous clock.",nameof(world));
            observedSecond=world.ElapsedSeconds;
        }

        public void Pause() => Paused=true;

        public void Resume(int worldSecondsPerHostSecond=1)
        {
            if(worldSecondsPerHostSecond<1)throw new ArgumentOutOfRangeException(nameof(worldSecondsPerHostSecond));
            Speed=worldSecondsPerHostSecond;
            Paused=false;
        }

        // A frame budget can defer expensive days. Deferred seconds retain
        // their original conversion and remain queued at the new speed.
        // Return only the number of seconds actually processed.
        public long Tick(TimeSpan elapsed,long budgetSeconds=long.MaxValue)
        {
            if(simulation.ElapsedSeconds!=observedSecond)
                throw new InvalidOperationException("A different driver advanced this world. Bind a fresh playback.");
            if(elapsed<TimeSpan.Zero)throw new ArgumentOutOfRangeException(nameof(elapsed));
            if(budgetSeconds<0)throw new ArgumentOutOfRangeException(nameof(budgetSeconds));
            if(Paused)return 0;
            var ticks=(BigInteger)elapsed.Ticks*Speed+FractionTicks;
            var seconds=BigInteger.DivRem(ticks,TimeSpan.TicksPerSecond,out var remainder)+PendingSeconds;
            long limit=(long)int.MaxValue*World.SecondsPerDay-observedSecond;
            if(seconds>limit || (seconds==limit && !remainder.IsZero))
                throw new ArgumentOutOfRangeException(nameof(elapsed));
            FractionTicks=(int)remainder;
            PendingSeconds=(long)seconds;
            long through=Math.Min(PendingSeconds,budgetSeconds);
            if(through==0)return 0;
            try
            {
                simulation.AdvanceToSecond(observedSecond+through);
                return through;
            }
            finally
            {
                // A failed later settlement need not roll back earlier days.
                PendingSeconds-=simulation.ElapsedSeconds-observedSecond;
                observedSecond=simulation.ElapsedSeconds;
            }
        }
    }
}
