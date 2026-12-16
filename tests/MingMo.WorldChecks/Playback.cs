using MingMo.Core;

internal static partial class WorldChecks
{
    private static void Playback()
    {
        var world=New(new WorldOptions{StartYear=1627});
        var driver=new WorldPlayback(world);
        var initial=world.StateHash();
        Check(driver.Paused && driver.Tick(TimeSpan.FromHours(1))==0 && world.StateHash()==initial,"paused world changed");
        Reject<ArgumentException>(()=>new WorldPlayback(Game.OpenNew(new WorldOptions())),"no V5 clock");
        Reject<ArgumentOutOfRangeException>(()=>driver.Resume(0),"invalid speed");
        Reject<ArgumentOutOfRangeException>(()=>driver.Tick(TimeSpan.FromTicks(-1)),"negative host time");
        driver.Resume(7);
        driver.Tick(TimeSpan.FromTicks(1_000_000));
        Check(driver.FractionTicks==7_000_000 && world.ElapsedSeconds==0 && world.StateHash()==initial,"invented subsecond");
        driver.Pause();
        driver.Tick(TimeSpan.MaxValue);
        Check(driver.FractionTicks==7_000_000,"lost fraction while paused");
        driver.Resume(3);
        driver.Tick(TimeSpan.FromMilliseconds(100));
        Check(world.ElapsedSeconds==1 && driver.FractionTicks==0,"speed changed duration retroactively");
        driver.Resume(86400);
        // 31 seconds of host time at one day per second of simulation.
        long ticks=TimeSpan.FromSeconds(31).Ticks;
        var random=new Random(426);
        while(ticks>0)
        {
            long step=Math.Min(ticks,random.Next(2,2_400_000));
            long before=world.ElapsedSeconds;
            long accepted=driver.Tick(TimeSpan.FromTicks(step),20000);
            Check(accepted==world.ElapsedSeconds-before && accepted<=20000,"unbounded frame work");
            ticks-=step;
        }
        driver.Pause();
        var stopped=world.ElapsedSeconds;
        Check(driver.Tick(TimeSpan.FromHours(3))==0 && world.ElapsedSeconds==stopped,"advanced during pause");
        driver.Resume(1);
        while(driver.PendingSeconds>0)driver.Tick(TimeSpan.Zero,100000);
        var comparison=New(new WorldOptions{StartYear=1627});
        comparison.AdvanceToSecond(31*DayLength+1);
        Check(world.StateHash()==comparison.StateHash() && world.Save()==comparison.Save(),"real frame rate changed outcome");

        driver.Resume(300000);
        driver.Tick(TimeSpan.FromSeconds(1),1800);
        Check(driver.PendingSeconds==298200,"budget discarded world time");
        driver.Pause();
        Check(driver.Tick(TimeSpan.Zero)==0 && driver.PendingSeconds==298200,"pending debt lost while paused");
        driver.Resume(86400);
        driver.Tick(TimeSpan.Zero);
        comparison.AdvanceToSecond(comparison.ElapsedSeconds+300000);
        Check(comparison.StateHash()==world.StateHash(),"catch up ignored intermediate work");
        var frozen=world.StateHash();
        Reject<ArgumentOutOfRangeException>(()=>driver.Tick(TimeSpan.MaxValue),"out of range host input");
        Check(world.StateHash()==frozen && driver.PendingSeconds==0 && driver.FractionTicks==0,"overflow altered time");
        comparison.AdvanceToSecond(comparison.ElapsedSeconds+1);
        world.AdvanceToSecond(world.ElapsedSeconds+1);
        Reject<InvalidOperationException>(()=>driver.Tick(TimeSpan.Zero),"detached playback");
    }
}
