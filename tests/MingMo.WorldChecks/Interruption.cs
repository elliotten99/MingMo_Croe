using MingMo.Core;

internal static partial class WorldChecks
{
    private static Record PauseRoad(string corridor,long from,long until) => new Record {
        Text={["corridor"]=corridor},Numbers={["from"]=from,["until"]=until}
    };

    private static void Interruption()
    {
        long start=8*3600,stop=DayLength+3601,open=DayLength+14765;
        var o=WithDebt();
        o.Parameters["v5/closure/a"]=PauseRoad("songjiang:suzhou",stop,open-500);
        o.Parameters["v5/closure/b"]=PauseRoad("songjiang:suzhou",stop+501,open);
        var w=New(o);
        Record Leg() => w.ReadWorldTime().Rows["journey/"+DueRow];
        w.AdvanceToSecond(stop);
        Check(Leg().S("state")=="stopped" && Leg().N("elapsed")==stop-start,"not stopped at actual onset");
        w.AdvanceToSecond(open-1);
        Check(Leg().N("elapsed")==stop-start && Leg().N("stopped")==open-stop-1,"overlapping closure was counted twice");
        w=Game.Restore(w.Save());
        w.AdvanceToSecond(open);
        Check(Leg().S("state")=="moving" && Leg().N("elapsed")==stop-start,"closed after release");
        long due=start+2*DayLength+open-stop;
        w.AdvanceToSecond(due-1);
        Check(Leg().N("remaining")==1 && Leg().N("spendable")==0,"premature handover");
        w.AdvanceToSecond(due);
        Check(Leg().N("delivered_at")==due && Leg().N("spendable")==0 &&
            w.ReadWorldTime().Rows["posted/receive/"+DueRow].N("at")==due,"missing actual receipt");
        Check(w.State.Accounts["songjiang"].N("v5/clearing_silver")==7,"physical credit has no holder");
        var live=Game.Restore(w.Save());
        live.AdvanceTo(3);
        Check(live.ReadWorldTime().Rows["journey/"+DueRow].N("spendable")==1 &&
              live.State.Accounts["songjiang"].N("v5/clearing_silver")==0,"receipt not released at legal cut");
        var direct=New(o);
        direct.AdvanceTo(3);
        Check(live.StateHash()==direct.StateHash(),"closing changed on altered frame rate");

        var late=WithDebt();
        late.Parameters["v5/closure/later"]=PauseRoad("songjiang:suzhou",3*DayLength,4*DayLength);
        var past=New(late);
        past.AdvanceTo(5);
        Check(past.ReadWorldTime().Rows["journey/"+DueRow].N("delivered_at")==start+2*DayLength,
              "future closure changed past receipts");
        var invalid=WithDebt();
        invalid.Parameters["v5/closure/hollow"]=PauseRoad("songjiang:suzhou",10,10);
        Reject<ArgumentException>(()=>New(invalid),"empty interval");
    }
}
