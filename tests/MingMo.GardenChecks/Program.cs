using System.Reflection;
using MingMo.Core;
using MingMo.Core.Continuity;

internal static partial class GardenChecks
{
    const string Site="jianghuai", Plot="garden/"+Site, Option="v5/garden/"+Site;
    static readonly FieldInfo Closed=typeof(World).GetField("state",BindingFlags.NonPublic|BindingFlags.Instance);
    static WorldState State(World w)=>(WorldState)Closed.GetValue(w);
    static Record Row(World w,string key)=>State(w).Domains[World.DayFrame].Rows[key];
    static Record Garden(World w)=>Row(w,Plot);
    static Record Local(World w)=>Row(w,"local/"+Site);
    static void Check(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException(reason);
    }

    static WorldOptions Scenario(bool enabled=true)
    {
        var o=WholeWorld.Prepare(new WorldOptions {StartYear=1627});
        if(enabled)o.Parameters.Add(Option,new Record {Numbers={["enabled"]=1}});
        return o;
    }

    static World New(WorldOptions o)=>Game.OpenNew(o,Game.WorldBaseline);

    static void Capture(string path)
    {
        using var file=new StreamWriter(new FileStream(path,FileMode.CreateNew));
        foreach(string profile in new[]{Game.LegacyBaseline,Game.CurrentBaseline,Game.QualificationBaseline,
            Game.EmploymentBaseline,Game.WorldBaseline})
        {
            var w=Game.OpenNew(profile==Game.WorldBaseline?Scenario(false):new WorldOptions{StartYear=1627},profile);
            foreach(int day in new[]{0,30,60,120})
            {
                w.AdvanceTo(day);
                file.WriteLine($"{profile} {day} {w.StateHash()}");
            }
        }
    }

    static void CheckDay(World w,Record initial)
    {
        var end=w.Conservation();
        Check(end.N("grain")+end.N("consumed")-end.N("produced")==initial.N("grain"),"world grain at D"+w.Day);
        Check(end.N("people")+end.N("deaths")-end.N("births")==initial.N("people") &&
            initial.N("silver")==end.N("silver"),"silver or people at D"+w.Day);
        var local=Local(w);
        long reserved=local.N("canal_today")+local.N("public_today")+local.N("service_today")+local.N("diet_workers")+
            local.N("prod_industry")+local.N("prod_prep")+local.N("prod_farm")+local.N("garden_workers");
        Check(reserved<=local.N("house_work_cap"),"regional labour at D"+w.Day);
        var meal=w.ReadDailyHouseholdRation(Site);
        Check(meal.N("consumed")==meal.N("regional_grain")+meal.N("garden_grain")+meal.N("fresh_fish")+
            meal.N("salted_fish")+meal.N("meat")+meal.N("beneficiary_grain")+meal.N("wage_grain")+meal.N("relief_grain"),
            "daily meal at D"+w.Day);
        if(!State(w).Domains[World.DayFrame].Rows.TryGetValue(Plot,out var p))return;
        Check(p.N("workers")==local.N("garden_workers") && p.N("workers")>=0 &&
            p.N("worked_today")+p.N("stopped_today")==p.N("workers")*World.ProductiveSeconds(World.SecondsPerDay),
            "plot shifts at D"+w.Day);
        Check(p.N("used_today")<=local.N("water_used") && p.N("need_today")<=local.N("water_need"),"water");
        Check(p.N("eaten_today")==meal.N("garden_grain") && p.N("harvest_total")==p.N("stock")+p.N("eaten_total"),
            "crop stock or meal source");
        if(p.N("eaten_today")>0)Check(meal.Refs.Contains("garden/"+Site+"/"+State(w).Accounts[Site].N("garden_lot_day")),
            "missing source receipt");
        if(w.Day%30!=0)return;
        var b=State(w).Batches[w.Day/30];
        var field=b.Facts["environment"].Single(f=>f.Topic=="field_work" && f.Subject==Site);
        var water=b.Facts["environment"].Single(f=>f.Topic=="region_environment_settled" && f.Subject==Site);
        foreach(var key in new[]{"need","used"})
            Check(water.N("water_"+key)==water.N("grain_period_water_"+key)+water.N("fiber_period_water_"+key)+
                water.N("bast_period_water_"+key)+p.N("month_"+key),"double-crop water use");
        var land=b.Land[Site];
        Check(field.N("cycle_area")+p.N("area")<=land.N("grain_land_units") &&
            p.N("area")<=land.N("unaffected_land_units")/20,"land or cycle overlap");
        var soil=Row(w,"soil/"+Site);
        Check(soil.N("grain")==b.Regions[Site].Produced+p.N("harvest_today") &&
            soil.N("stock")+soil.N("eroded_total")+soil.N("removed_total")+soil.N("cultivated_total")==
            soil.N("capacity")+soil.N("restored_total"),"soil or harvest");
    }

    static void Panel(bool enabled,int through)
    {
        var w=New(Scenario(enabled));
        var initial=w.Conservation();
        long missed=0,idle=0,work=0,main=0;
        Console.WriteLine("day arm grain need eaten missed cap zero_days farm_days main_total world_zero plot_state area seed output stock meals water work_seconds");
        for(int d=1;d<=through;d++)
        {
            w.AdvanceTo(d);
            CheckDay(w,initial);
            var row=Local(w);
            missed+=row.N("need")-row.N("eaten");
            if(row.N("house_work_cap")==0)idle++;
            work+=row.N("prod_farm");
            main+=row.N("prod_grain_posted");
            if(d%30!=0 && d!=through)continue;
            var p=enabled?Garden(w):new Record();
            int zero=State(w).Domains[World.DayFrame].Rows.Count(x=>x.Key.StartsWith("local/") &&
                x.Value.N("closed_people")>0 && x.Value.N("house_work_cap")==0);
            Console.WriteLine($"{d} {(enabled?"on":"off")} {row.N("closing_grain")} {row.N("need")} {row.N("eaten")} "+
                $"{missed} {row.N("house_work_cap")} {idle} {work} {main} {zero} {p.S("state","-")} {p.N("area")} "+
                $"{p.N("seed_total")} {p.N("harvest_total")} {p.N("stock")} {p.N("eaten_total")} {p.N("water_used")} {p.N("work_seconds")}");
        }
        Console.WriteLine("hash "+w.StateHash());
    }

    static void Main(string[] args)
    {
        if(args.Length==2 && args[0]=="capture"){Capture(args[1]);return;}
        if(args.Length==3 && args[0]=="panel" && (args[1]=="on" || args[1]=="off")){Panel(args[1]=="on",int.Parse(args[2]));return;}
        if(args.Length==1 && args[0]=="losses"){Losses();return;}
        if(args.Length!=0)throw new ArgumentException("Use capture <path>, losses or panel on|off <days>");
        Switches();
        Trial();
        Losses();
    }
}
