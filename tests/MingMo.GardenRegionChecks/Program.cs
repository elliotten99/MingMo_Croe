using MingMo.Core;
using MingMo.Core.Continuity;

internal static class GardenRegionChecks
{
    const string Option="v5/garden", Storm="sichuan", Other="middle_yangtze";
    const long Day=World.SecondsPerDay, Hour=3600;

    static Record Flag(long enabled=1) => new Record{ Numbers={["enabled"]=enabled} };
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    static void Reject(string key,Record flag)
    {
        var options=new WorldOptions();
        options.Parameters.Add(key,flag);
        try { Game.OpenWorld(options); }
        catch(ArgumentException){return;}
        throw new InvalidOperationException("Accepted invalid "+key);
    }

    static void Switches()
    {
        var o=new WorldOptions{StartYear=1627};
        var plain=Game.OpenWorld(o);
        Check(!plain.ReadWorldDay().Rows.Keys.Any(k=>k.StartsWith("garden/")),"implicit opening seed");
        o.Parameters.Add(Option+"/"+Other,Flag());
        o.Parameters.Add(Option+"/"+Storm,Flag());
        o.Parameters.Add(Option,Flag(0));
        var local=Game.OpenWorld(o);
        var selected=local.ReadWorldDay().Rows.Keys.Where(k=>k.StartsWith("garden/")).ToHashSet();
        Check(selected.SetEquals(new[]{"garden/"+Other,"garden/"+Storm}),"regional opt-in");
        Check(plain.Conservation().N("grain")==local.Conservation().N("grain"),"trial supplied grain");
        o.Parameters[Option]=Flag();
        o.Parameters[Option+"/"+Storm]=Flag(0);
        var all=Game.OpenWorld(o).ReadWorldDay().Rows;
        foreach(string id in Geography.Create(o).Regions.Keys)
            Check(all.ContainsKey("garden/"+id)==(id!=Storm),"regional opt-out "+id);
        Reject(Option+"/absent",Flag());
        Reject(Option+"/",Flag());
        Reject(Option,Flag(2));
        Reject(Option+"/"+Storm,new Record{Numbers={["enabled"]=1,["seed_stock"]=1}});
        Console.WriteLine("PASS explicit regional and global requests, overrides and input validation");
    }

    static void Balance(World w,long grain)
    {
        var totals=w.Conservation();
        Check(totals.N("grain")+totals.N("consumed")-totals.N("produced")==grain,
            "world grain at "+w.ElapsedSeconds);
    }

    static void Audit(World w,Opening opening,long initial)
    {
        Balance(w,initial);
        var state=w.State;
        var batch=state.Batches[state.Month];
        var rows=state.Domains[World.DayFrame].Rows;
        var facts=batch.Facts["garden"].ToDictionary(f=>f.Subject);
        Check(facts.Count==opening.Regions.Count,"missing monthly plot");
        long seed=0,harvest=0,meals=0,stored=0;
        foreach(string id in opening.Regions.Keys)
        {
            var p=rows["garden/"+id];
            var a=state.Accounts[id];
            var f=facts[id];
            var soil=rows["soil/"+id];
            var water=batch.Facts["environment"].Single(x=>x.Subject==id && x.Topic=="region_environment_settled");
            var main=batch.Facts["sowing"].Single(x=>x.Subject==id && x.Topic=="sowing_cycle");
            Check(f.Basis==$"garden/{id}/{w.Day}" && f.N("harvest_today")==p.N("harvest_today") &&
                p.N("seed_total")==a.N("garden_seed_used") && p.N("harvest_total")==a.N("garden_produced") &&
                p.N("stock")==a.N("garden_stock") && p.N("eaten_total")==a.N("garden_eaten") &&
                p.N("stock")+p.N("eaten_total")==p.N("harvest_total"),"local custody "+id);
            Check(main.N("cycle_area")+p.N("area")<=batch.Land[id].N("grain_land_units") &&
                p.N("area")<=batch.Land[id].N("unaffected_land_units")/p.N("area_divisor") &&
                soil.N("grain")==batch.Regions[id].Produced+p.N("harvest_today") &&
                soil.N("garden_grain")==p.N("harvest_today"),"land and soil "+id);
            foreach(string key in new[]{"need","used"})
                Check(water.N("water_"+key)==water.N("grain_period_water_"+key)+water.N("fiber_period_water_"+key)+
                    water.N("bast_period_water_"+key)+p.N("month_"+key),"water "+key+" "+id);
            seed+=p.N("seed_total");
            harvest+=p.N("harvest_total");
            meals+=p.N("eaten_total");
            stored+=p.N("stock");
        }
        var totals=w.Conservation();
        Check(totals.N("garden_seed_used")==seed && totals.N("garden_produced")==harvest &&
            totals.N("garden_stock")==stored && totals.N("garden_eaten")==meals,"regional sums");
        Console.WriteLine($"D{w.Day} regions={facts.Count} seed={seed} harvest={harvest} meals={meals} stored={stored}");
    }

    static void Main()
    {
        Switches();
        var options=new WorldOptions{StartYear=1627};
        options.Parameters.Add(Option,Flag());
        options.Parameters.Add("v5/sowing",Flag());
        options.Parameters.Add("v5/weather/local_gale",new Record
        {
            Text={["region"]=Storm,["kind"]="gale"},
            Numbers={["from"]=39*Day+8*Hour,["until"]=39*Day+12*Hour,["rain_per_hour"]=0}
        });
        var opening=Geography.Create(options);
        var w=Game.OpenWorld(options);
        long initial=w.Conservation().N("grain");
        w.AdvanceToSecond(30*Day+12*Hour-1);
        Check(w.Conservation().N("garden_seed_used")==0,"early seed");
        w.AdvanceToSecond(30*Day+12*Hour);
        Balance(w,initial);
        var rows=w.ReadWorldTime().Rows;
        int started=0,outside=0;
        foreach(var cfg in opening.Regions.Values)
        {
            string id=cfg.Id;
            var p=rows["garden/"+id];
            var sow=rows["sowing/"+id];
            long seed=p.N("seed_today");
            if(p.S("state")=="outside_window")
            {
                Check(seed==0 && p.N("workers")==0 && Enumerable.Range(2,2).Any(m=>
                    !cfg.GrowingMonths.Contains(SeasonalWindow.At(opening,m).Season)),"calendar "+id);
                outside++;
            }
            if(seed==0)continue;
            Check(seed<=p.N("seed_free") && p.N("prior_water_use")>0 && p.N("workers")>0 &&
                p.N("forecast_gap")>0 && p.N("basis_day")==30 && p.N("main_cut")>p.N("last_day") &&
                rows["region/"+id].N("grain")==p.N("seed_after_meal")-seed-sow.N("held"),"seed source "+id);
            started++;
        }
        Check(started>=2 && outside>0,"no concurrent starts or seasonal exclusions");
        Console.WriteLine($"PASS local eligibility, {started} simultaneous starts and {outside} outside calendar");
        w.AdvanceToSecond(39*Day+10*Hour);
        rows=w.ReadWorldTime().Rows;
        var stopped=rows["garden/"+Storm];
        var working=rows["garden/"+Other];
        Check(stopped.N("workers")>0 && stopped.N("worked_today")==0 &&
            stopped.N("stopped_today")==2*Hour*stopped.N("workers") &&
            working.N("worked_today")>0 && working.N("stopped_today")==0,"regional interruption");
        var resumed=Game.Restore(w.Save());
        resumed.AdvanceToSecond(39*Day+15*Hour);
        var back=resumed.ReadWorldTime().Rows["garden/"+Storm];
        Check(back.N("worked_today")==2*Hour*back.N("workers") &&
            back.N("stopped_today")==4*Hour*back.N("workers"),"lost hours made up");
        resumed.AdvanceTo(60);
        w.AdvanceTo(60);
        Check(w.StateHash()==resumed.StateHash(),"mid-shift reload changed the month");
        Console.WriteLine("PASS regional work stoppage, resumption and save replay");
        Audit(w,opening,initial);
        w.AdvanceTo(90);
        Audit(w,opening,initial);
        rows=w.ReadWorldDay().Rows;
        foreach(string id in new[]{Storm,Other})
        {
            var p=rows["garden/"+id];
            Check(p.N("harvest_today")>0 && p.N("water_used")>0 && p.N("lot_work_bp")>0 &&
                p.N("harvest_today")==p.N("potential")*p.N("lot_work_bp")*p.N("lot_water_bp")/100000000 &&
                p.N("eaten_today")==0,"unbacked harvest "+id);
            Console.WriteLine($"{id} area={p.N("area")} seed={p.N("seed_total")} harvest={p.N("harvest_today")} lost_seconds={p.N("lost_seconds")}");
        }
        var served=new HashSet<string>();
        for(int day=91;day<=120;day++)
        {
            w.AdvanceTo(day);
            foreach(string id in new[]{Storm,Other})
            {
                var meal=w.ReadDailyHouseholdRation(id);
                if(meal.N("garden_grain")==0)continue;
                Check(meal.Refs.Contains($"garden/{id}/90"),"meal from another region "+id);
                served.Add(id);
            }
        }
        Check(served.Count==2,"missing local meals");
        Audit(w,opening,initial);
        Console.WriteLine("PASS local harvest, meal references, soil, water, land and grain ledgers");
    }
}
