using MingMo.Core;

internal static partial class WorldChecks
{
    private static void WorkTime()
    {
        var p=new WorldOptions{StartYear=1627};
        const string site="middle_yangtze";
        p.Parameters["v5/canal/"+site]=new Record {Numbers={["damage"]=30,["deadline_day"]=40,["effective_day"]=5}};
        var w=New(p);
        w.AdvanceTo(4);
        long morning=4*DayLength;
        long silver=w.Conservation().N("silver");
        var names=w.ReadWorldDay().Rows.Keys.Where(n=>n.StartsWith("local/")).Select(n=>n[6..]).ToArray();
        foreach(int t in new[]{1,25199,25200,28800,28801,35999,36000,43200,46799,46800,46801,61199,61200,68399,68400,75599})
        {
            w.AdvanceToSecond(morning+t);
            var view=w.ReadWorldTime().Rows;
            Check(w.Conservation().N("silver")==silver,"intraday work lost silver");
            long elapsed=Math.Clamp(t-28800,0,14400)+Math.Clamp(t-46800,0,14400);
            foreach(var id in names)
            {
                Check(view.TryGetValue("labour/"+id,out var work),"missing common labour interval "+id);
                Check(work.N("elapsed")==elapsed && work.N("remaining")==28800-elapsed,"meal or shift boundary");
                Check(work.N("farm_seconds")==elapsed*work.N("farm") &&
                    work.N("industry_seconds")==elapsed*work.N("industry"),"unearned work");
                Check(work.N("farm")+work.N("industry")+work.N("field_prep")+work.N("reserved")<=work.N("capacity"),
                    "a shift was sold twice");
                Check(work.N("farm_seconds")>=0 && work.N("industry_seconds")>=0,"negative work");
                if(t<28800)Check(!work.Numbers.ContainsKey("farm"),"prematurely exposed a planned shift");
            }
            bool present=view.TryGetValue("shift/canal/"+site,out var shift);
            Check(present==(t>=25200),"shift revealed too soon or not activated");
            if(present)
            {
                Check(shift.N("elapsed")==Math.Clamp(t-36000,0,32400) &&
                      shift.N("earned")== (t<68400 ? 0:1),"canal verification occured outside its shift");
                Check(!w.ReadWorldDay().Rows["canal/"+site].Numbers.ContainsKey("earned"),"published an unclosed day");
            }
            if(t==46801 || t==68400)w=Game.Restore(w.Save());
        }
        w.AdvanceTo(5);
        var single=New(p);single.AdvanceTo(5);
        Check(single.StateHash()==w.StateHash(),"shift segmentation changed the world");
        var receipt=w.ReadWorldDay().Rows["canal/"+site];
        Check(receipt.N("earned_at")==morning+68400 && receipt.N("earned")==1 && receipt.N("paid")==0,
            "earned wage is distinct from payment");
    }
}
