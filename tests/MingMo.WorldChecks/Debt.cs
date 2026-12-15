using MingMo.Core;

internal static partial class WorldChecks
{
    private const string DueRow="due/settlement7";
    private const string DebtRoute="suzhou>songjiang";

    private static WorldOptions WithDebt(int due=1, long amount=7, bool duplicate=false)
    {
        var scenario=new WorldOptions{StartYear=1627};
        var terms=new Record {
            Text={["claim"]="settlement7",["from"]="suzhou",["to"]="songjiang",["route"]=DebtRoute},
            Numbers={["due_day"]=due,["silver"]=amount}
        };
        scenario.Parameters["v5/debt/letter1"]=terms;
        if(duplicate) scenario.Parameters["v5/debt/letter2"]=terms;
        return scenario;
    }

    private static void Obligation()
    {
        var w=New(WithDebt(1,7,true));
        long total=w.Conservation().N("silver");
        var opening=w.State;
        Check(opening.Domains[World.DayFrame].Rows.ContainsKey(DueRow),"unregistered opening obligation");
        long original=opening.Accounts["suzhou"].Silver, buyer=opening.Accounts["songjiang"].Silver;
        string before=w.DayPhaseToken();
        var p1=w.CommitDayPhase(1,"P1",before);
        Check(w.State.Accounts["suzhou"].Silver==original,"premature payment");
        var resume=Game.Restore(w.Save());
        Check(p1.ResultToken==resume.CommitDayPhase(1,"P1",before).ResultToken,"retry changed obligation");
        resume.CommitDayPhase(1,"P2",p1.ResultToken);
        resume.CommitDayPhase(1,"P2",p1.ResultToken);
        for(int d=1;d<=4;d++)
        {
            resume.AdvanceTo(d);
            var s=resume.State;
            var f=s.Domains[World.DayFrame];
            var r=f.Rows[DueRow];
            Check(s.Accounts["suzhou"].Silver==original-7 && s.Accounts["songjiang"].Silver==buyer+(d>=3?7:0),
                  "money spendable in two places, lost or paid twice");
            Check(resume.Conservation().N("silver")==total,"custody not part of conservation");
            Check(r.N("paid_day")== (d>=3?3:0) && r.N("sent_day")==1 && r.N("held")== (d>=3?0:7),
                  "invalid delivery clock");
            Check(r.Refs.Count==2 && r.N("funded")==7,"duplicate transport or lost evidence");
            if(d==2) resume=Game.Restore(resume.Save());
        }
        w.AdvanceTo(4);
        Check(w.StateHash()==resume.StateHash(),"recovery lost debt trail");
        var conflict=WithDebt(1,7);
        conflict.Parameters.Add("v5/debt/fraud",WithDebt(1,8).Parameters.Values.Single());
        Reject<ArgumentException>(()=>New(conflict),"conflicting principal");
        var reverse=WithDebt();
        reverse.Parameters.Values.Single().Text["from"]="songjiang";
        Reject<ArgumentException>(()=>New(reverse),"wrong direction");
        var locked=New(WithDebt(1,original+1));
        locked.AdvanceTo(3);
        Check(locked.State.Accounts["suzhou"].Silver==0 && locked.Conservation().N("silver")==total &&
            locked.State.Domains[World.DayFrame].Rows[DueRow].N("sent_day")==0,"invented credit");
        var halted=WithDebt(29,1);
        halted.Parameters["corridor_closure/songjiang:suzhou"]=new Record {Numbers={["first_month"]=2,["last_month"]=2}};
        var late=New(halted);
        late.AdvanceTo(30);
        var end=Game.Restore(late.Save());
        end.AdvanceTo(60);
        Check(end.State.Domains[World.DayFrame].Rows[DueRow].N("remaining_days")==1 &&
              end.Conservation().N("silver")==total,"closed crossing leaked funds or ran early");
        end.AdvanceTo(61);
        Check(end.State.Domains[World.DayFrame].Rows[DueRow].N("paid_day")==61,"released courier never arrived");
        late.AdvanceTo(61);
        Check(end.StateHash()==late.StateHash(),"cross-closure reloaded pursuit diverged");
    }
}
