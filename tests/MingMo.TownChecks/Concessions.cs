using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class Concessions
{
    internal static void Run(Action<bool,string> check)
    {
        foreach (var (aware, warned, revoked, reverse) in new[]{
            (false,true,false,false), (true,false,false,true), (true,true,true,false),
            (true,true,true,true), (true,true,false,false), (true,true,false,true)})
        {
            var t = new TownOpening();
            var p = new Background(6,"keeper");
            p.ExpectTime(0,6);
            p.Care("warn");
            p.Care("shelter");
            p.Experienced("warn","silent",0);
            p.Experienced("shelter","open",0);
            var sound = new Operation(20,"sound",4).Change(8,"silent",-1);
            var close = new Operation(10,"close",4).Change(9,"open",-1);
            foreach (var op in reverse ? new[]{sound,close} : new[]{close,sound})
            {
                p.Learned(op);
                t.Define(op,1);
            }
            p.Reason(new Ground(22,6,20,10,12,true));
            t.Add(p,"keeper",1);
            t.Put(8,1,"silent",1);
            t.Put(9,1,"open",1);
            t.Put(7,1,"smoke",warned?1:0);
            t.Look(0,6,8);
            t.Look(0,6,9);
            if (aware) t.Look(2,6,7);
            var permit = new ChoiceEvidence(12,6,20,10,0,5,true).When(7,"smoke",1);
            var repeal = new ChoiceEvidence(12,6,20,10,0,5,true,revoked:true);
            t.Deliver(0,6,permit);
            if (revoked) t.Deliver(2,6,reverse ? permit : repeal);
            if (revoked) t.Deliver(2,6,reverse ? repeal : permit);
            t.Track(new CompletionWindow(1,6,10,9,"open",0,6));
            t.Track(new CompletionWindow(2,6,20,8,"silent",0,6));
            var w=Game.OpenWorld(new WorldOptions { StartYear=1627 });
            var a=w.OpenTown(t);
            w.AdvanceToSecond(2);
            check(a.Proposals.Single().Intent.Reason=="no_joint_window" && w.ElapsedSeconds==2 &&
                a.Worked(6)==0,"time passed while the personal exception was unproven");
            w.AdvanceToSecond(6);
            bool chose=aware && warned && !revoked;
            check(a.ClosedWindows.Single(x=>x.Id==1).Lost && a.ClosedWindows.Single(x=>x.Id==2).Lost!=chose &&
                a.Worked(6)==(chose?4:0) && a.Quantity(8,"silent")== (chose?0:1) &&
                (!chose || a.Proposals.Last().Intent.Reason=="accepted_risk"),
                "a specific known condition can justify one real loss; simultaneous retraction is final");
        }
    }
}
