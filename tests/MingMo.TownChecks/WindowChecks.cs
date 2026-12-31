using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class WindowChecks
{
    static (World Time, TownAudit Audit) Open(TownOpening t)
    {
        var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (world, world.OpenTown(t));
    }

    static TownOpening Setup(string property, long initial, string effect, Operation action,
        long from = 0, Authority authority = Authority.Unrestricted, Body body = null)
    {
        var opening = new TownOpening();
        var actor = new Background(1, "worker");
        actor.Care(effect);
        actor.Experienced(effect, property, 0);
        actor.ExpectTime(from, from + 100);
        actor.Learned(action);
        opening.Add(actor, "worker", 1, body: body);
        opening.Put(10, 1, property, initial);
        opening.Look(0, 1, 10);
        if (body != null) opening.Define(action, 1, authority, 1, 1);
        else opening.Define(action, 1, authority);
        return opening;
    }

    public static void Run(Action<bool,string> check)
    {
        // The same worker and estimate yield the same action with either real close.
        foreach (long due in new long[] { 4, 5 })
        {
            var t = Setup("water", 1, "drink", new Operation(6,"sip",5).Change(10,"water",-1),
                body: new Body(7,10,5,2,100,2,1,1));
            t.Track(new CompletionWindow(8,1,6,10,"water",0,due));
            t.Add(new Background(2,"witness"),"witness",1,player:true);
            t.Add(new Background(3,"away"),"away",2);
            t.InspectWindow(3,2,8);
            t.InspectWindow(6,2,8);
            t.InspectWindow(6,3,8);
            var (w,a) = Open(t);
            w.AdvanceToSecond(3);
            check(a.ClosedWindows.Count == 0 && a.Proposals.Single(x => x.Actor == 1).Intent.Step.Id == 6,
                "no early loss or leaked close");
            w.AdvanceToSecond(due);
            var outcome = a.ClosedWindows.Single();
            check(outcome.At == due && outcome.Lost == (due == 4) && w.ReadTownPage().Count == 0,
                "finish at deadline counts; record is not delivered automatically");
            w.AdvanceToSecond(7);
            check(a.Condition(1).Reserve == 7 && a.Worked(1) == 5 && a.Quantity(10,"water") == 0 &&
                a.ClosedWindows.Single() == outcome && outcome.Attempt.HasValue == (due == 5),
                "late drink has a real effect without undoing a loss");
            check(w.ReadTownPage().Single() == (due == 4 ? "window/8=lost" : "window/8=met") &&
                a.Witness(3).Count == 0 && !a.Witness(1).Any(x => x.StartsWith("window/")),
                "separate on-site inspection");
        }
        {
            var t = Setup("unsigned", 1, "release", new Operation(7,"seal",4).Change(10,"unsigned",-1),
                authority: Authority.Issue);
            t.Allow(1,7,0,4);
            t.Track(new CompletionWindow(1,1,7,10,"unsigned",0,4));
            var (w,a) = Open(t);
            w.AdvanceToSecond(4);
            check(a.Worked(1) == 4 && a.Receipts.Single().Outcome == Result.Ineffective &&
                a.ClosedWindows.Single().Lost, "seal attempted at authority expiry issued nothing");
        }
        {
            var t = Setup("gap", 1, "cover", new Operation(8,"patch",3).Change(10,"gap",-1));
            t.Change(5,10,"gap",1);
            t.Track(new CompletionWindow(1,1,8,10,"gap",0,5));
            t.Track(new CompletionWindow(2,1,8,10,"gap",0,5,true));
            var (w,a) = Open(t);
            w.AdvanceToSecond(5);
            check(!a.ClosedWindows.Single(x => x.Id == 1).Lost && a.ClosedWindows.Single(x => x.Id == 2).Lost &&
                a.ClosedWindows.All(x => x.Attempt.HasValue), "roof was patched but reopened before rain");
        }
        {
            const long day = World.SecondsPerDay;
            var t = Setup("silt", 1, "clear", new Operation(9,"dredge",6).Change(10,"silt",-1), day-4);
            t.Occupy(1,day-2,day+2,false);
            t.Track(new CompletionWindow(1,1,9,10,"silt",0,day));
            var (w,a) = Open(t);
            w.AdvanceToSecond(day+10);
            check(a.Receipts.First().Outcome == Result.Interrupted && a.Worked(1)==6 &&
                a.ClosedWindows.Single().Lost && a.ClosedWindows.Single().At == day &&
                a.Quantity(10,"silt")==0, "night interruption misses release but clearing resumes");
        }
    }
}
