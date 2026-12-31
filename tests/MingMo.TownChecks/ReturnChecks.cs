using MingMo.Core;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

static class ReturnChecks
{
    public static void Run(Action<bool,string> check)
    {
        foreach (bool damaged in new[]{false,true})
        {
            var seed = new TownOpening();
            var resident = new Background(1,"repair");
            resident.Care("seal");
            resident.Experienced("seal","hole",0);
            var mend = new Operation(2,"mend",9).Require(4,"paste",1).Change(4,"hole",-1);
            resident.Learned(mend);
            resident.ExpectTime(0,16);
            seed.Put(4,1,"hole",1);
            seed.Put(4,1,"paste",1);
            seed.Define(mend,1);
            seed.Add(resident,"repair",1);
            seed.Look(0,1,4);
            seed.Travel(1,4,11,1);
            if (damaged)
            {
                seed.Change(6,4,"paste",0);
                seed.Change(9,4,"paste",1);
            }
            seed.Track(new CompletionWindow(1,1,2,4,"hole",0,16));
            var w=Game.OpenWorld(new WorldOptions { StartYear=1627 });
            var a=w.OpenTown(seed);
            w.AdvanceToSecond(12);
            check(a.Worked(1)==5 && a.Receipts.Single().Outcome==Result.Interrupted &&
                a.Proposals.Single(x=>x.At==11).Intent.Step?.Id==2,"personal effort permits a narrow resumption");
            w.AdvanceToSecond(16);
            check(a.Quantity(4,"hole")== (damaged?1:0) && a.ClosedWindows.Single().Lost==damaged,
                "unseen damage changes progress, not the choice to resume");
            w.AdvanceToSecond(20);
            check(a.Quantity(4,"hole")==0 && a.Worked(1)==(damaged?13:9),
                "paid effort cannot reconstruct vanished physical progress");
        }
    }
}
