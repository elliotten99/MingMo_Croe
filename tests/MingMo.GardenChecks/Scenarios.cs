using System.Reflection;
using MingMo.Core;

internal static partial class GardenChecks
{
    const int Span=World.SecondsPerDay, Hour=3600;

    static World Detached(Action<Opening> change=null, bool freeze=false)
    {
        var options=Scenario();
        options.Shock=true;
        var opening=Geography.Create(options);
        change?.Invoke(opening);
        var rules=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)
            .Invoke(null,null);
        if(freeze)rules=rules.Select(rule=>rule.Id!="history"?rule:
            new DomainRule(rule.Id,rule.Version,rule.Initial,input=>{
                var plan=rule.Plan(input);
                if(input.Month==2)plan.Modifiers.Add(new Modifier
                {
                    Key="garden/freeze", Target="region/"+Site, Channel="freeze_water_bp",
                    Source="synthetic/garden-freezing", Value=10000, StartMonth=3, EndMonth=4
                });
                return plan;
            }){ImplementationId="garden-frost-test/1"});
        return new World(opening,options,rules);
    }

    static void Reject(WorldOptions options)
    {
        try{New(options);}
        catch(ArgumentException){return;}
        throw new InvalidOperationException("accepted unsupported garden configuration");
    }

    static void Switches()
    {
        var plain=Scenario();
        plain.Parameters[Option].Numbers["enabled"]=0;
        Check(!State(New(plain)).Domains[World.DayFrame].Rows.ContainsKey(Plot),"opt-out");
        plain.Parameters[Option].Numbers["enabled"]=2;
        Reject(plain);
        plain.Parameters[Option].Numbers["enabled"]=1;
        plain.Parameters[Option].Numbers["seed_stock"]=200;
        Reject(plain);
        var soil=Scenario();
        soil.Parameters["v5/soil"]=new Record{Numbers={["enabled"]=0}};
        Reject(soil);
        Console.WriteLine("PASS opt-out, unsupported stock and missing soil");
    }

    static void RetryAtHarvest(World w)
    {
        const int day=120;
        string basis=w.DayPhaseToken();
        var phase=w.CommitDayPhase(day,"P1",basis);
        Check(w.CommitDayPhase(day,"P1",basis).ResultToken==phase.ResultToken,"repeat P1");
        w.AdvanceToSecond((day-1L)*Span+21*Hour);
        var plot=w.ReadWorldTime().Rows[Plot];
        Check(plot.N("harvest_today")==0 && plot.N("stock")==0 && plot.N("lot_harvest")==0 &&
            plot.S("state")=="working" && plot.N("water_used")>0,"future crop on the desk");
        string cut=w.Save();
        var restored=Game.Restore(cut);
        var field=typeof(World).GetField("reservedDay",BindingFlags.NonPublic|BindingFlags.Instance);
        var proposal=(DomainState)field.GetValue(w);
        var faulty=(DomainState)typeof(WorldSave).GetMethod("Copy",BindingFlags.NonPublic|BindingFlags.Static)
            .MakeGenericMethod(typeof(DomainState)).Invoke(null,new object[]{proposal});
        faulty.Rows["local/"+Site].Numbers["need"]++;
        bool failed=false;
        field.SetValue(w,faulty);
        try { w.CommitDayPhase(day,"P2",phase.ResultToken); }
        catch(InvalidOperationException e) when(e.Message=="Actual household debit differs from P1"){failed=true;}
        finally{field.SetValue(w,proposal);}
        Check(failed && w.Save()==cut && State(w).Accounts[Site].N("garden_stock")==0,"aborted crop leaked");
        var receipt=w.CommitDayPhase(day,"P2",phase.ResultToken);
        Check(w.CommitDayPhase(day,"P2",phase.ResultToken).ResultToken==receipt.ResultToken,"repeat P2");
        restored.AdvanceTo(day);
        Check(w.StateHash()==restored.StateHash(),"retried crop differs from resumed crop");
    }

    static void Trial()
    {
        var w=New(Scenario());
        var baseline=New(Scenario(false));
        var initial=w.Conservation();
        Check(initial.N("grain")==baseline.Conservation().N("grain") && initial.N("garden_stock")==0,
            "trial supplied opening food");
        w.AdvanceTo(60);
        baseline.AdvanceTo(60);
        Check(Garden(w).N("area")==0 && Garden(w).N("seed_total")==0 &&
            Local(w).N("closing_grain")==Local(baseline).N("closing_grain"),"sowed before local uptake evidence");
        const long start=60L*Span;
        w.AdvanceToSecond(start+10*Hour);
        var morning=w.ReadWorldTime().Rows;
        var p=morning[Plot];
        long workers=p.N("workers");
        Check(workers>0 && p.S("stage")=="prepare" && p.N("worked_today")==workers*2*Hour &&
            p.N("seed_today")==0 && p.N("used_today")==0 && !p.Numbers.ContainsKey("free_at_sowing"),"preparation or material before its time");
        var labour=morning["labour/"+Site];
        Check(labour.N("capacity")==labour.N("reserved")+labour.N("farm")+labour.N("industry")+
            labour.N("field_prep")+labour.N("diet_workers")+labour.N("garden_workers")+labour.N("unused"),
            "clock labour does not reconcile");
        w.AdvanceToSecond(start+12*Hour-1);
        Check(w.Conservation().N("garden_seed_used")==0,"seed issued early");
        w.AdvanceToSecond(start+12*Hour);
        long seed=w.Conservation().N("garden_seed_used");
        Check(seed>0 && w.ReadWorldTime().Rows[Plot].N("seed_today")==seed &&
            w.Conservation().N("grain")+w.Conservation().N("consumed")-w.Conservation().N("produced")==initial.N("grain"),
            "midday seed or household debit");
        var resumed=Game.Restore(w.Save());
        w.AdvanceTo(61);
        resumed.AdvanceTo(61);
        Check(resumed.StateHash()==w.StateHash(),"duplicate seed on resume");
        CheckDay(w,initial);
        long area=Garden(w).N("area");
        for(int d=62;d<=119;d++)
        {
            w.AdvanceTo(d);
            CheckDay(w,initial);
            Check(Garden(w).N("stock")==0 && Garden(w).N("harvest_total")==0,"matured early");
        }
        RetryAtHarvest(w);
        CheckDay(w,initial);
        var batch=State(w).Batches[4];
        long harvest=Garden(w).N("harvest_total");
        Check(batch.Regions[Site].Produced==0 && harvest>seed && Garden(w).N("stock")==harvest &&
            Garden(w).N("eaten_today")==0 && Garden(w).N("water_used")>0 &&
            Row(w,"soil/"+Site).N("garden_grain")==harvest,"harvest timing, inputs or posting");
        var evidence=batch.Facts["garden"].Single();
        Check(evidence.N("harvest_today")==harvest && evidence.N("basis_day")==60 &&
            evidence.N("seed_lot")==seed && evidence.N("seed_lot")<=evidence.N("free_at_sowing") &&
            evidence.N("prior_water_use")>0 && evidence.N("crew_at_sowing")>=workers,"archived output and seed");
        baseline.AdvanceTo(120);
        Check(Local(w).N("prod_area")+area==Local(baseline).N("prod_area") &&
            Local(w).N("prod_farm_days")+Garden(w).N("month_held")<=Local(baseline).N("prod_farm_days") &&
            Local(w).N("closing_grain")+seed==Local(baseline).N("closing_grain"),
            "no actual displacement of land, labour or seed");
        int first=0;
        for(int d=121;d<=180;d++)
        {
            w.CommitDayPhase(d,"P1",w.DayPhaseToken());
            var meal=w.ReadOpenDayRation(Site);
            if(first==0 && meal.N("garden_grain_on_completion")>0)
            {
                first=d;
                w.AdvanceToSecond((d-1L)*Span+12*Hour-1);
                Check(w.Conservation().N("garden_stock")==harvest,"early meal");
                w.AdvanceToSecond((d-1L)*Span+12*Hour);
                Check(w.Conservation().N("garden_stock")==harvest-meal.N("garden_grain_on_completion"),
                    "wrong draw on household store");
                w=Game.Restore(w.Save());
            }
            w.AdvanceTo(d);
            CheckDay(w,initial);
            if(d==121)Check(Row(w,"soil/"+Site).N("fallow_area")>=area,"restored the main area too soon");
        }
        Check(first>120 && Garden(w).N("eaten_total")==harvest && Garden(w).N("stock")==0,"missing consumption");
        w.AdvanceTo(181);
        Check(Garden(w).N("area")==0 && Garden(w).S("state")=="covered","planting without need or failure to release");
        Console.WriteLine($"PASS Huai seed={seed} area={area} crew={workers} harvest={harvest} first_meal={first}, retry, clock and release");
    }

    static void Losses()
    {
        var storm=Scenario();
        storm.Parameters.Add("v5/weather/closed_harvest",new Record
        {
            Text={["region"]=Site,["kind"]="gale"},
            Numbers={["from"]=110L*Span,["until"]=120L*Span,["rain_per_hour"]=0}
        });
        var w=New(storm);
        var initial=w.Conservation();
        w.AdvanceToSecond(110L*Span+10*Hour);
        var during=w.ReadWorldTime().Rows[Plot];
        Check(during.N("workers")>0 && during.N("worked_today")==0 &&
            during.N("stopped_today")==during.N("workers")*2*Hour,"gale not interrupting real shifts");
        w.AdvanceTo(120);
        CheckDay(w,initial);
        Check(Garden(w).S("state")=="missed_reaping" && Garden(w).N("seed_total")>0 &&
            Garden(w).N("harvest_total")==0 && Garden(w).N("reap_seconds")==0,"made up a missed harvest");
        Console.WriteLine("PASS full loss at reaping with seed spent");

        var dry=Detached(freeze:true);
        var dryStart=dry.Conservation();
        dry.AdvanceTo(120);
        CheckDay(dry,dryStart);
        var row=Garden(dry);
        Check(row.S("state")=="dry" && row.N("harvest_total")==0 && row.N("seed_total")>0 &&
            row.N("water_need")>0 && row.N("water_used")==0 && row.N("work_seconds")>0,
            $"missing dry failure {row.S("state")} {row.N("water_used")}/{row.N("water_need")}");
        Console.WriteLine("PASS frozen water cannot be drawn for a crop");

        // At 87 the D61 meal leaves only the protected ration, with labour
        // still available. At zero the household has no working capacity.
        foreach(int stock in new[]{87,0})
        {
            var hungry=Detached(o=>o.Regions[Site].Grain=stock);
            var start=hungry.Conservation();
            hungry.AdvanceTo(61);
            CheckDay(hungry,start);
            var no=Garden(hungry);
            long capacity=Local(hungry).N("house_work_cap");
            Check(stock==0 ? capacity==0 : capacity>0 && no.N("seed_free")==0 &&
                  no.N("seed_after_meal")==no.N("seed_protected") && no.N("seed_protected")>0,
                  $"unexpected sowing inputs stock={stock} capacity={capacity} free={no.N("seed_free")}");
            Check(no.S("state")==(stock==0?"no_crew":"no_seed") && no.N("seed_total")==0 && no.N("workers")==0 &&
                no.N("harvest_total")==0,$"immaterial start {stock} {no.S("state")} free={no.N("seed_free")}");
            Console.WriteLine($"PASS stock={stock} result={no.S("state")}");
        }
    }
}
