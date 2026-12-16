using MingMo.Core;
using MingMo.Core.Continuity;

internal static partial class WorldChecks
{
    private static void CivilReviews()
    {
        var opts=new WorldOptions{StartYear=1627};
        var opening=Geography.Create(Game.PrepareNewOptions(opts,Profile));
        var w=New(opts);
        int small=0,regional=0,general=0,lastLocal=0,lastCentral=0;
        bool changed=false,received=false,applied=false;
        Check(w.ReadWorldTime().Rows["clock"].N("next_review")==7*DayLength,"first partial xun ignored");
        for(int d=1;d<=180;d++)
        {
            var lunar=HistoricalCalendar.Read(opening,(d-1)*DayLength).Lunar;
            bool local=lunar.XunEndSeconds==d*DayLength;
            bool cabinet=lunar.MonthEndSeconds==d*DayLength;
            if(local)
            {
                w.AdvanceToSecond(d*DayLength-1);
                var before=w.ReadWorldDay().Rows["clock"];
                Check(before.N("local_reviews")==regional && before.N("general_reviews")==general,"review ran before due");
                if(cabinet && lunar.MonthLength==29)
                {
                    if(small++==0)w=Game.Restore(w.Save());
                    Check(d-lastLocal==9,"small lunar month got ten days at the end");
                }
                lastLocal=d;
                regional++;
            }
            if(cabinet){general++;lastCentral=d;}
            w.AdvanceTo(d);
            var log=w.ReadWorldDay().Rows;
            var clock=log["clock"];
            Check(clock.N("local_reviews")==regional && clock.N("general_reviews")==general,"review drift");
            Check(clock.N("business_month")==d/30,"operating periods moved");
            foreach(var id in opening.Regions.Keys)
            {
                var district=log["local/"+id];
                Check(district.N("review_day")==lastLocal && district.N("general_day")==lastCentral,"inconsistent cut");
                if(local)
                {
                    var decision=log["review/"+id];
                    Check(decision.N("before")<d && decision.N("decided")==d && decision.N("starts")==d+1,
                        "preview wrote a real instruction");
                    Check(decision.N("shortfall")==district.N("window_gap") &&
                        decision.N("basis_stock")==district.N("closing_grain"),"wrong dated basis");
                    changed|=decision.S("verdict")=="revise";
                }
            }
            if(cabinet)
            {
                var state=w.State;
                foreach(var p in log.Where(p=>p.Key.StartsWith("agenda/")))
                    foreach(string message in p.Value.Refs)
                    {
                        var claim=state.SignalPools[message];
                        Check(claim.Recipient==p.Value.S("recipient") && claim.Status=="received" &&
                            claim.Values.N("post_readable_day")<=d && claim.Values.N("post_received_day")<d,
                            "undelivered or misdirected agenda");
                        received=true;
                    }
            }
            if(d%30==0)
            {
                var state=w.State;
                foreach(var c in state.Batches[d/30].Facts["polities"].Where(f=>f.Topic=="aggregate_cabinet_plan"))
                {
                    Check(c.N("civil_review_day")<d,"review awarded treasury money retroactively");
                    applied|=c.N("reviewed_requests")>0;
                }
            }
        }
        var direct=New(opts);
        direct.AdvanceTo(180);
        Check(direct.StateHash()==w.StateHash(),"branch changed on end-of-xun save");
        Check(changed && received && applied && small>0,"missing contested or adopted proposal "+
            changed+"/"+received+"/"+applied+"/"+small);
        Console.WriteLine($"civil over 180d local={regional} general={general} short_last_xun={small} posted_batches={w.State.Month}");
    }
}
