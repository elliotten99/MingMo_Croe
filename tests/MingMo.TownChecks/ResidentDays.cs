using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class ResidentDays
{
    const long Day = World.SecondsPerDay;

    static (World Time, TownAudit Log) Open(TownOpening opening)
    {
        var world = Game.OpenWorld(new WorldOptions { StartYear = 1627 });
        return (world, world.OpenTown(opening));
    }

    public static void Run(Action<bool,string> check)
    {
        // A different piece of the same dimensions can serve. Only the person's
        // last observation determines the initial attempt, even if it is stale.
        foreach (var (piece, width, visible, contact, worked, after) in new[]
        {
            (12,64,false,true,7,32), (73,56,false,true,7,28),
            (73,48,false,true,7,48), (12,48,true,true,0,48), (73,64,true,false,0,64)
        })
        {
            var t = new TownOpening();
            var p = new Background(3, "keeper");
            var span = new Measure("gap","span","mm");
            var depth = new Measure("edge","thickness","mm");
            var length = new Measure("edge","width","mm");
            var slot = new Measure("gap","depth","mm");
            var rule = new Affordance(7,"fold",7).Slot("layer").Slot("frame").Contact("layer","frame")
                .Scale("layer",length,1,2).Scale("layer",depth,2,1)
                .Fit("layer",length,"frame",span,true).Fit("layer",depth,"frame",slot,false);
            p.Care("pad");
            p.Experienced("pad",depth.Key,2);
            p.ExpectTime(3,11);
            p.Learned(rule);
            t.Define(rule,1);
            t.Put(piece,1,length.Key,64);
            t.Put(piece,1,depth.Key,1);
            t.Put(10,1,span.Key,28);
            t.Put(10,1,slot.Key,3);
            t.Contact(10,piece,contact);
            t.Add(p,"keeper",1);
            t.Look(0,3,piece);
            t.Look(0,3,10);
            t.Change(1,piece,length.Key,width);
            if (visible) t.Look(2,3,piece);
            var (time,a)=Open(t);
            time.AdvanceToSecond(11);
            check(a.Worked(3)==worked && a.Quantity(piece,length.Key)==after &&
                a.Quantity(piece,depth.Key)==(after==width?1:2),"same attempt, separately measured actual fit");
            check(a.Receipts.Count==(worked==0?0:1) && (worked==0 ||
                a.Receipts.Single().Operation==7 && a.Receipts.Single().Outcome==(width==48?Result.Blocked:Result.Done)),
                "unknown failure has a cost; known poor fit produces no claim");
            if (worked>0)
                check(a.Proposals.Single(x=>x.At==3).Intent.Binding.Step.Changes.Single(c=>c.Property==length.Key)
                    .Delta==-32, "hidden replacement did not teach the observer");
        }

        // One person, seven actual days. The promise and its physical result
        // diverge. Switching needs an affirmed reason while the old way works.
        foreach (bool reverse in new[]{false,true})
        {
            var t = new TownOpening();
            var p = new Background(7,"watch");
            p.Care("air");
            p.Care("warn");
            p.Experienced("air","closed",0);
            p.Experienced("warn","silent",0);
            var pull = new Operation(11,"拉开",8).Require(5,"cord",1).Change(5,"closed",-1);
            var push = new Operation(12,"推开",8).Require(5,"bar",1).Change(5,"closed",-1);
            var call = new Operation(13,"敲钟",10).Change(4,"silent",-1);
            var ops = new[]{pull,push,call};
            foreach (var op in reverse ? ops.Reverse() : ops) { p.Learned(op); t.Define(op,1); }
            p.Reason(new Ground(1,7,12,11,2));
            t.Deliver(3*Day,7,new ChoiceEvidence(2,7,12,11,3*Day,5*Day-1));
            p.Language.Recognize("气窗",5);
            p.Language.Learn("拉开",true,true,8);
            p.ExpectClose(4,"silent",6*Day+12);
            t.Put(5,1,"bar",0);
            t.Put(5,1,"cord",1);
            t.Put(5,1,"closed",1);
            t.Put(4,1,"silent",1);
            t.Change(2*Day,5,"bar",1);
            t.Change(6*Day,5,"cord",0);
            t.Look(6*Day,7,4);
            for (int i=0;i<7;i++)
            {
                p.ExpectTime(i*Day,i*Day+20);
                if (i>0) t.Change(i*Day,5,"closed",1);
                t.Look(i*Day,7,5);
            }
            t.Add(p,"watch",1);
            t.Add(new Background(8,"visitor"),"visitor",1,player:true);
            t.Add(new Background(9,"passer"),"passer",2);
            t.Look(0,8,5);
            var (world,a)=Open(t);
            world.AdvanceToSecond(1);
            check(world.Ask(1,8,7,5,"气窗","拉开"),"player interrupted");
            world.AdvanceToSecond(7);
            check(a.Spoken.Last().Kind==Saying.Accept && a.Kept.Count==0 && a.Worked(7)==4,
                "accepted and interrupted, not yet done");
            world.AdvanceToSecond(6*Day+20);
            var actual=a.Receipts.Where(x=>x.Outcome==Result.Done).ToArray();
            var attempts=a.Proposals.Where(x=>x.Intent.Step!=null).ToArray();
            check(actual.Select(r=>r.Operation).SequenceEqual(new long[]{11,11,11,12,12,12,13,12})
                && a.Worked(7)==66 && a.Kept.Count==1,"successful substitute becomes familiar, urgent signal still possible");
            bool Auto(long d)=>attempts.Single(x=>x.At==d*Day).Intent.Automatic;
            check(!Auto(0) && !Auto(1) && Auto(2) && !Auto(3) && !Auto(4) && Auto(5),
                "day one receipt and resumption supply only one personal success");
            check(actual[6].From==6*Day && actual[7].From==6*Day+10 && a.Witness(9).Count==0 &&
                !world.ReadTownPage().Any(s=>s.StartsWith("4/")),"known closing excludes only the reverse order");
            Console.WriteLine($"D7 work={a.Worked(7)} kept={a.Kept.Count} operations={string.Join(",",actual.Select(r=>r.Operation))}");
        }
    }
}
