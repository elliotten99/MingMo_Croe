using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class PromiseChecks
{
    const long Day = World.SecondsPerDay;

    static (World Time, TownAudit Log) Open(bool canAct = false)
    {
        var t = new TownOpening();
        var worker = new Background(1,"maker");
        worker.Language.Recognize("窗",5);
        worker.Language.Learn("装上",true,true,20);
        t.Add(new Background(2,"guest"),"guest",1,player:true);
        t.Add(new Background(3,"visitor"),"visitor",2);
        if (canAct)
        {
            t.Put(5,1,"fitted",0);
            var attach = new Operation(12,"装上",20).Change(5,"fitted",1);
            t.Define(attach,1);
            worker.Care("light");
            worker.Experienced("light","fitted",1);
            worker.ExpectTime(0,60);
            worker.Learned(attach);
            t.Look(0,1,5);
        }
        t.Add(worker,"worker",1);
        var w=Game.OpenWorld(new WorldOptions { StartYear=1627 });
        return (w, w.OpenTown(t));
    }

    public static void Run(Action<bool,string> check)
    {
        var (a, nearby) = Open();
        var (b, unknown) = Open();
        bool called = a.Ask(1,2,3,5,"窗","装上");
        bool addressed = b.Ask(1,2,900,5,"窗","装上");
        a.AdvanceToSecond(6);
        b.AdvanceToSecond(6);
        check(called && addressed && a.ReadTownPage().SequenceEqual(b.ReadTownPage()) &&
            nearby.Spoken.Count==1 && unknown.Spoken.Count==1,
            "a call alone cannot reveal who exists elsewhere");
        var (atMidnight, log) = Open();
        atMidnight.AdvanceToSecond(Day-6);
        atMidnight.Ask(1,2,1,5,"窗","装上");
        atMidnight.AdvanceToSecond(Day+3);
        check(log.Spoken.Count==2 && log.Spoken.Last().Complete && log.Spoken.Last().Kind==Saying.Accept,
            "a newly completed undertaking at midnight has not waited overnight");
        atMidnight.AdvanceToSecond(2*Day+3);
        check(log.Spoken.Count==3 && log.Spoken.Last().Kind==Saying.Clarify,
            "an unresolved undertaking survives to the next day");
        var (w, audit) = Open(true);
        w.Ask(1,2,1,5,"窗","装上");
        w.AdvanceToSecond(6);
        w.Ask(2,2,1,5,"窗","装上");
        w.AdvanceToSecond(12);
        check(audit.Spoken.Count(x=>x.Kind==Saying.Accept && x.Complete)==2 && audit.Kept.Count==0,
            "the repeated words still took time");
        w.AdvanceToSecond(Day+5);
        check(audit.Worked(1)==20 && audit.Quantity(5,"fitted")==1 &&
            audit.Spoken.Count==4 && audit.Kept.Count==1,"one unchanged request, one physical effect");
    }
}
