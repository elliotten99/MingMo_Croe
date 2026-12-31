using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class MonthChecks
{
    const long Day = World.SecondsPerDay;

    // No work orders. Change the actual conditions, who has seen them and
    // which speaker is present. The residents carry their own history.
    public static void Run(Action<bool,string> check)
    {
        var t = new TownOpening();
        var bell = new Background(1,"watch");
        bell.Care("warn");
        bell.Experienced("warn","alarm",1);
        bell.Language.Recognize("钟",10);
        bell.Language.Learn("鸣钟",true,true,8);
        var ring = new Operation(10,"鸣钟",8).Change(10,"alarm",1);
        bell.Learned(ring);
        t.Put(10,1,"alarm",0);
        t.Define(ring,1);
        t.Add(new Background(2,"visitor"),"visitor",1,player:true);
        t.Look(0,2,10);
        t.Travel(2,Day+1,Day*3,2);
        t.Travel(2,Day*27,Day*28,1);
        t.Look(28*Day,2,10);
        for (int d=0;d<30;d++)
        {
            long at=d*Day;
            if (d!=0) t.Change(at,10,"alarm",0);
            bell.ExpectTime(at,at+40);
            t.Look(at,1,10);
            t.Track(new CompletionWindow(100+d,1,10,10,"alarm",1,at+12,from:at));
        }
        t.Add(bell,"watch",1);
        t.Occupy(1,10*Day+3,10*Day+17,false);

        var clerk = new Background(3,"clerk");
        clerk.Care("certify");
        clerk.Experienced("certify","signature",1);
        var sign = new Operation(20,"seal",9).Change(20,"signature",1);
        clerk.Learned(sign);
        clerk.ExpectTime(Day,Day+20);
        clerk.ExpectTime(22*Day,22*Day+20);
        t.Put(20,2,"signature",0);
        t.Add(clerk,"clerk",2);
        t.Define(sign,2,Authority.Issue);
        t.Allow(3,20,22*Day,22*Day+12);
        t.Look(0,3,20);
        t.Look(22*Day,3,20);

        var cook = new Background(4,"cook");
        cook.Care("warm");
        cook.Experienced("warm","cold",0);
        cook.ExpectTime(0,Day*30);
        t.Put(30,1,"cold",1);
        t.Add(cook,"cook",1);
        t.Look(0,4,30);

        var porter = new Background(5,"porter");
        porter.Care("pass");
        porter.Experienced("pass","shut",0);
        porter.ExpectTime(0,Day*30);
        t.Put(40,2,"shut",1);
        foreach (var move in new[]{new Operation(40,"lift",2),new Operation(41,"push",2)})
        {
            move.Change(40,"shut",-1);
            porter.Learned(move);
            t.Define(move,2);
        }
        t.Add(porter,"porter",2);
        t.Look(0,5,40);
        var w=Game.OpenWorld(new WorldOptions {StartYear=1627});
        var a=w.OpenTown(t);
        w.AdvanceToSecond(1);
        check(w.Ask(31,2,1,10,"钟","鸣钟"),"request to a resident already acting");
        w.AdvanceToSecond(27*Day);
        check(w.ReadTownPage().Count(s=>s=="10/alarm=1")==1,"a watcher cannot keep watching after departure");
        w.AdvanceToSecond(30*Day);
        var attempts=a.Receipts.Where(x=>x.Actor==1).ToArray();
        check(w.ElapsedSeconds==30*Day && attempts.Count(r=>r.Outcome==Result.Done)==30 &&
              attempts.Count(r=>r.Outcome==Result.Interrupted)==2 && a.Worked(1)==240 &&
              a.Kept.Count==1,"thirty distinct occasions, a reply, an interruption and one fulfilled undertaking");
        check(a.ClosedWindows.Count==30 && a.ClosedWindows.Single(x=>x.Lost).Id==110 &&
              w.ReadTownPage().Count(s=>s=="10/alarm=1")==3,
              "only one effective loss; renewed observation cannot reveal intervening events");
        check(a.Worked(3)==18 && a.Quantity(20,"signature")==1 &&
              a.Receipts.First(r=>r.Actor==3).Outcome==Result.Ineffective,
              "actual authorization and reinspection change what succeeds");
        check(a.Worked(4)==0 && a.Proposals.Any(x=>x.Actor==4 && x.Intent.Reason=="missing_method_or_window") &&
              a.Worked(5)==0 && a.Proposals.Any(x=>x.Actor==5 && x.Intent.Reason=="undetermined"),
              "method absent and incompatible openings without grounds remain distinguishable");
        Console.WriteLine($"D30 elapsed={w.ElapsedSeconds} watch={a.Worked(1)} clerk={a.Worked(3)} lost={a.ClosedWindows.Count(x=>x.Lost)}");
    }
}
