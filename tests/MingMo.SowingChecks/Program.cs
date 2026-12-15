using System.Reflection;
using MingMo.Core;
using MingMo.Core.Continuity;

internal static class SowingChecks
{
    const string Option="v5/sowing", Site="southeast", Plot="sowing/"+Site;
    const int Day=World.SecondsPerDay, Noon=12*3600, Close=17*3600;

    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    static WorldOptions Scenario(int? enabled=1)
    {
        var o=WholeWorld.Prepare(new WorldOptions {StartYear=1627});
        if(enabled!=null)o.Parameters.Add(Option,new Record {Numbers={["enabled"]=enabled.Value}});
        return o;
    }

    static World New(WorldOptions options)=>Game.OpenNew(options,Game.WorldBaseline);
    static Record Live(World w)=>w.ReadWorldTime().Rows[Plot];

    static void Balanced(World w,long opening)
    {
        var t=w.Conservation();
        Check(t.N("grain")+t.N("consumed")-t.N("produced")==opening,"world grain at "+w.ElapsedSeconds);
    }

    static void Clock()
    {
        var w=New(Scenario());
        var initial=w.Conservation().N("grain");
        Check(w.ReadWorldDay().Rows.ContainsKey(Plot),"explicit V5 sowing missing");
        Check(!New(Scenario(null)).ReadWorldDay().Rows.ContainsKey(Plot) &&
            !New(Scenario(0)).ReadWorldDay().Rows.ContainsKey(Plot),"sowing leaked into baseline");
        Check(New(Scenario(null)).Conservation().N("grain")==initial,"opening grain supplied");
        w.AdvanceToSecond(Noon-1);
        Check(Live(w).N("held")==0 && Live(w).N("seed_total")==0,"premature reservation");
        w.AdvanceToSecond(Noon);
        var held=Live(w);
        Check(held.N("held")>0 && held.N("held")<=held.N("free") && held.N("area")==0 &&
            held.N("seed_total")==0 && held.N("reserve_at")==Noon,"missing physical reservation");
        Balanced(w,initial);
        var resumed=Game.Restore(w.Save());
        resumed.AdvanceToSecond(Close-1);
        Check(Live(resumed).N("held")==held.N("held") && Live(resumed).N("area")==0 &&
            Live(resumed).N("work_today")>0,"early planting");
        resumed.AdvanceToSecond(Close);
        var planted=Live(resumed);
        Check(planted.N("used_today")>0 && planted.N("held")==0 && planted.N("settled_at")==Close &&
            planted.N("used_today")+planted.N("released_today")==held.N("held") &&
            planted.N("work_today")<=resumed.ReadWorldTime().Rows["labour/"+Site].N("farm_seconds"),
            "labour or seed not settled");
        Balanced(resumed,initial);
        resumed=Game.Restore(resumed.Save());
        resumed.AdvanceTo(30);
        resumed=Game.Restore(resumed.Save());
        resumed.AdvanceTo(31);
        w.AdvanceTo(31);
        Check(w.StateHash()==resumed.StateHash(),"interrupted reservation altered month");
        Balanced(w,initial);
    }

    // Detached fixtures alter one supplied opening value, never live balances.
    static World Detached(Action<Opening> configure)
    {
        var options=Scenario();
        var opening=Geography.Create(options);
        configure(opening);
        var rules=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)
            .Invoke(null,null);
        return new World(opening,options,rules);
    }

    static void Inputs()
    {
        var bad=Scenario();
        bad.Parameters[Option].Numbers["stock"]=100;
        try{ New(bad); throw new InvalidOperationException("accepted free seed"); }
        catch(ArgumentException){ }
        var start=Detached(o=>o.StartMonth=2);
        start.AdvanceTo(1);
        var inherited=Live(start);
        Check(inherited.S("origin")=="opening_unobserved" && inherited.N("opening_area")>0 &&
            inherited.N("seed_total")==0 && inherited.N("area")==0,"unobserved crop re-sown");
        Check(start.ReadWorldDay().Rows["sowing/suzhou"].S("origin")=="local","normal start misclassified");

        foreach(int stock in new[]{0,5})
        {
            var w=Detached(o=>o.Regions[Site].Grain=stock);
            var initial=w.Conservation().N("grain");
            w.AdvanceTo(1);
            var first=Live(w);
            Check(first.N("used_today")==Math.Max(0,first.N("after_meal")-first.N("protected")) &&
                (first.N("used_today")>0)==(stock>0),"seed availability");
            w.AdvanceTo(30);
            var frame=w.ReadWorldDay();
            var plot=frame.Rows[Plot];
            Check(plot.N("area")<plot.N("right") && plot.N("cycle_seed")==first.N("used_today") &&
                plot.N("area")==frame.Rows["local/"+Site].N("prod_cycle_area"),"month restored an unsown area");
            Balanced(w,initial);
            Console.WriteLine($"stock={stock} seed={plot.N("cycle_seed")} area={plot.N("area")}/{plot.N("right")}");
        }
    }

    static void Season(bool storm)
    {
        var options=Scenario();
        options.Parameters.Add("v5/garden/jianghuai",new Record{Numbers={["enabled"]=1}});
        if(storm)options.Parameters.Add("v5/weather/sowing",new Record
        {
            Text={["region"]=Site,["kind"]="gale"},
            Numbers={["from"]=13*3600,["until"]=5L*Day,["rain_per_hour"]=0}
        });
        var w=New(options);
        var initial=w.Conservation().N("grain");
        long held=0,released=0,used=0;
        for(int day=1;day<=5;day++)
        {
            w.AdvanceToSecond((day-1L)*Day+Noon);
            var booking=Live(w);
            held+=booking.N("held");
            Balanced(w,initial);
            w.AdvanceTo(day);
            Balanced(w,initial);
            var row=Live(w);
            used+=row.N("used_today");
            released+=row.N("released_today");
            Check(row.N("held")==0 && held==used+released && used==row.N("seed_total"),"duplicate lot");
        }
        Check(held>0 && (!storm || held==released && used==0),"blocked work consumed grain");
        if(!storm) { w.AdvanceTo(30); CompetingClaims(w); }
        w.AdvanceTo(61);
        var garden=w.ReadWorldDay().Rows["garden/jianghuai"];
        Check(garden.N("area")>0,"garden trial inactive");
        w.AdvanceTo(120);
        Balanced(w,initial);
        var state=w.State;
        var attempts=state.Batches[1].Facts["sowing"].Where(f=>f.Topic=="seed_lot" && f.Subject==Site).ToArray();
        Check(attempts.Sum(f=>f.N("used_today"))==used && attempts.Sum(f=>f.N("reserved_today"))==held &&
            attempts.All(f=>f.N("reserved_today")<=Math.Max(0,f.N("after_meal")-f.N("protected")-
                f.N("garden")-f.N("freight")-f.N("tagged"))),"seed provenance");
        var cut=state.Batches[4];
        foreach(var field in cut.Facts["environment"].Where(f=>f.Topic=="field_work"))
        {
            var crop=cut.Facts["sowing"].Single(f=>f.Subject==field.Subject && f.Topic=="sowing_cycle");
            Check(crop.N("cycle_area")==field.N("cycle_area") && field.N("cycle_area")<=crop.N("area") &&
                crop.N("cycle_area")+(field.Subject=="jianghuai"?garden.N("area"):0)<=
                    cut.Land[field.Subject].N("grain_land_units"),"area overlap");
        }
        var harvest=cut.Regions[Site].Produced;
        Check(Live(w).N("cycle_seed")==used && (storm ? harvest==0 : harvest>0),"retroactive harvest");
        w.AdvanceTo(121);
        Check(Live(w).N("start_day")==121 && Live(w).N("seed_total")==used+Live(w).N("used_today"),
            "carried forward spent seed");
        Console.WriteLine($"storm={storm} reserved={held} released={released} used={used} harvest={harvest}");
    }

    static void PartialShift()
    {
        var o=Scenario();
        o.Parameters.Add("v5/weather/partial",new Record
        {
            Text={["region"]=Site,["kind"]="gale"},
            Numbers={["from"]=15*3600,["until"]=Close,["rain_per_hour"]=0}
        });
        var w=New(o);
        long initial=w.Conservation().N("grain");
        w.AdvanceToSecond(15*3600-1);
        var prior=Live(w);
        Check(prior.N("stopped_today")==0 && prior.N("used_today")==0 && prior.N("released_today")==0 &&
            prior.N("work_today")==prior.N("crew")*7199,"future interruption visible");
        w.AdvanceToSecond(Close);
        var row=Live(w);
        Check(row.N("area")==prior.N("crew")/2 && row.N("released_today")>0 &&
            row.N("used_today")>0 && row.N("work_today")==row.N("stopped_today") &&
            row.N("after_meal")-row.N("used_today")==w.ReadWorldTime().Rows["region/"+Site].N("grain"),
            "partial shift or released balance");
        Balanced(w,initial);
    }

    // Force a same-day collision on detached copies of the normal day-31
    // proposal. No order, stock or title is added to the running simulation.
    static void CompetingClaims(World w)
    {
        const string id="jianghuai";
        var closed=w.State;
        w.AdvanceTo(31);
        var plan=w.ReadWorldDay();
        var local=plan.Rows["local/"+id];
        var seller=closed.Accounts[id];
        long available=local.N("grain_after_ration");
        Check(available>13 && local.N("prod_farm")>12,"collision fixture too small");
        foreach(var bucket in new[]{"restricted","unverified","business"})
            seller.Numbers["merchandise/grain/"+bucket+"/units"]=1;
        var order=plan.Row("granary/order/test");
        order.Text["seller"]=id;
        order.Numbers["dispatched_day"]=31;
        order.Numbers["held_grain"]=5;
        plan.Rows["garden/"+id].Numbers["seed_today"]=2;
        var test=typeof(World).GetMethod("SowingThrough",BindingFlags.NonPublic|BindingFlags.Instance);
        foreach(int free in new[]{0,1})
        {
            plan.Rows["granary/"+id].Numbers["reserve"]=available-10-free;
            var hold=(Record)test.Invoke(w,new object[]{closed,plan,id,Noon});
            Check(hold.N("held")==free && hold.N("free")==free && hold.N("tagged")==3 &&
                hold.N("freight")==5 && hold.N("garden")==2,"committed grain offered twice");
        }
    }

    static void Main()
    {
        Clock();
        Console.WriteLine("PASS reservation, settlement and restore");
        Inputs();
        PartialShift();
        Season(false);
        Season(true);
    }
}
