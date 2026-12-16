using MingMo.Core;

static class OutdoorChecks
{
    const string Site="middle_yangtze", Home="central_plains";
    static void Check(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException(reason);
    }

    static long At(int day,int hour)=>(day-1L)*World.SecondsPerDay+hour*3600;
    static void Front(WorldOptions o,string id,string source,long start,long end,string kind="gale")
    {
        o.Parameters["v5/weather/"+source]=new Record {
            Text={["region"]=id,["kind"]=kind},
            Numbers={["from"]=start,["until"]=end,["rain_per_hour"]=kind=="rain"?1:0}};
    }

    static World Canal(Action<WorldOptions> fronts=null,bool remote=false,int release=3)
    {
        var o=new WorldOptions();
        var probe=o.Parameters["v5/canal/"+Site]=new Record { Numbers={["damage"]=30,["deadline_day"]=40} };
        if(remote)probe.Text["origin"]=Home;
        else
        {
            probe.Numbers["effective_day"]=release;
            probe.Numbers["care"]=probe.Numbers["handover"]=1;
        }
        fronts?.Invoke(o);
        return Game.OpenNew(o,Game.WorldBaseline);
    }

    static Record Shift(World w)=>w.ReadWorldTime().Rows["shift/canal/"+Site];
    static Record Order(World w)=>w.ReadWorldDay().Rows["canal/"+Site];
    static Record Local(World w,string id=Site)=>w.ReadWorldDay().Rows["local/"+id];

    static void LocalCrew()
    {
        long start=At(3,18);
        var clear=Canal();
        var wet=Canal(o=>{
            Front(o,Site,"rain",start,At(3,19),"rain");
            Front(o,Site,"gust",start+45,At(3,20));
            Front(o,Site,"late",At(4,11),At(4,19));
        });
        long cash=wet.Conservation().N("silver");
        clear.AdvanceToSecond(start-1);
        wet.AdvanceToSecond(start-1);
        Check(Shift(clear).N("elapsed")==28799 && Shift(wet).N("elapsed")==28799 &&
            Shift(wet).S("state")=="working" && Shift(wet).N("weather_stopped_seconds")==0,
            "A forecast changed the morning shift");
        wet.AdvanceToSecond(start+60);
        var stopped=Shift(wet);
        Check(stopped.N("elapsed")==28800 && stopped.N("remaining")==3600 &&
            stopped.N("weather_stopped_seconds")==60 && stopped.S("state")=="stopped",
            "Overlapping observations must pause a canal worker exactly once");
        var replay=Game.Restore(wet.Save());
        wet.AdvanceToSecond(At(3,19));
        Check(Shift(wet).N("earned")==0 && Shift(wet).N("remaining")==3600,"Unfinished shift certified");
        wet.AdvanceTo(3);
        var partial=Order(wet);
        Check(partial.N("worked_day")==0 && partial.N("pay_day")==0 && partial.N("used_kits")==0 &&
            partial.N("held_kits")==1 && partial.N("wage_held")==1 && partial.N("earned")==0 &&
            Local(wet).N("canal_care")==1,"Unfinished order lost its holds");
        wet.AdvanceToSecond(At(4,11)-1);
        Check(Shift(wet).N("remaining")==1 && Shift(wet).N("travel")==10800,"Incorrect restart");
        wet.AdvanceToSecond(At(4,11));
        Check(Shift(wet).S("state")=="awaiting_verification" && Shift(wet).N("earned")==0 &&
            Shift(wet).N("weather_stopped_seconds")==3600,"Late gust touched finished work");
        wet.AdvanceToSecond(At(4,19));
        Check(Shift(wet).N("earned")==1 && Shift(wet).N("elapsed")==32400,"Missed earned wage");
        wet.AdvanceTo(4);
        var done=Order(wet);
        Check(done.N("finished_at")==At(4,11) && done.N("earned_at")==At(4,19) &&
            done.N("worked_day")==4 && done.N("used_kits")==1 && done.N("paid")==0 &&
            Local(wet).N("canal_shift")==1 && Local(wet).N("canal_care")==1 &&
            wet.State.Accounts[Site].SectorStock["timber"]==1,"Repeated kit or unbooked replacement");
        clear.AdvanceTo(6);
        wet.AdvanceTo(6);
        Check(Order(clear).N("water_day")==6 && Order(wet).N("water_day")==0 &&
            Order(wet).N("inspected_day")==5 && Order(wet).N("paid_day")==5,"Canal flow ignored late work");
        wet.AdvanceTo(7);
        replay.AdvanceTo(7);
        Check(Order(wet).N("water_day")==7 && Order(wet).N("paid")==1 && wet.Conservation().N("silver")==cash &&
            replay.StateHash()==wet.StateHash(),"Delayed water, payroll or replay diverged");
        Console.WriteLine("PASS local storm, repeat care, escrow, inspection, water arrival D6 -> D7, replay");
    }

    // Controlled opening with a storage deficit, two ordinary kits and
    // a single actual appropriation. Nothing is injected after opening.
    static World Building(out string site,bool storm,string saved=null)
    {
        var o = Game.PrepareNewOptions(new WorldOptions { HistoryEnabled=false, Relief=true },Game.WorldBaseline);
        o.Parameters["building_assets"] = new Record { Numbers={["enabled"]=1} };
        var opening = Geography.Create(o);
        foreach (var route in opening.Routes.Keys) o.BlockedRoutes.Add(route);
        string id = site = opening.Polities["ming"].Seat;
        opening.Regions[id].Grain=500000;
        opening.Regions[id].Numbers["asset/granary/opening"]=0;
        if(storm)
        {
            Front(o,id,"last",At(121,16)-1,At(121,17));
            Front(o,id,"after",At(133,8)+2,At(133,16));
            Front(o,id,"full",At(135,8),At(135,16));
        }
        OpeningEvidence.Apply(opening);
        DomainPlan Grant(MonthInput input)
        {
            var p=Polities.Plan(input);
            // One credit for the concurrent care call leaves two for the building crew.
            if(input.Month==1)p.Policies.Add(new Policy {Kind="relief", Purpose="recovery_service", Region=id,
                Polity="ming", Limit=3, Basis="test/appropriation",StartMonth=1,EndMonth=1});
            return p;
        }
        DomainState Store(Opening opening)
        {
            var p=PublicWorks.Initial(opening);
            foreach(string kind in new[]{"building_material","tools"})
            {
                p.Row("recovery/"+id).Numbers[kind]=2;
                var lots=p.Row("public_store/"+id+"/"+kind);
                lots.Refs.Add("local/test-kit");
                lots.Numbers["local/test-kit"]=2;
            }
            return p;
        }
        DomainPlan Roster(MonthInput i)
        {
            var p=PublicWorks.Plan(i);
            if(i.Month==4 && p.State.Rows.TryGetValue("asset_office/"+id,out var job))
                p.State.Rows[id].Numbers["public_labor"]=job.N("prior_calls")+2;
            return p;
        }
        var rules=new[]{
            new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("history","history/1",History.Initial,History.Plan),
            new DomainRule("polities","polities/2",Polities.Initial,Grant),
            new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan),
            new DomainRule("public","public/1",Store,Roster)};
        foreach(var rule in rules)rule.ImplementationId=SourceIdentity.Sha256+"/qa-outdoor";
        return saved==null?new World(opening,o,rules):World.Load(saved,opening,o,rules);
    }

    static void SiteCrew()
    {
        var clear=Building(out var id,false);
        var wet=Building(out _,true);
        string asset=id+"/granary";
        long cut=At(121,16)-1;
        clear.AdvanceToSecond(cut);
        wet.AdvanceToSecond(cut);
        var job=wet.State.Domains["public"].Rows["asset_office/"+id];
        string key="works/"+job.S("project"),fund=job.S("funding_pool");
        Record View(World w)=>w.ReadWorldTime().Rows[key];
        Check(View(wet).N("elapsed")==57598 && View(wet).S("state")=="stopped" &&
            View(wet).N("weather_stopped_seconds")==0 && View(clear).N("elapsed")==57598,
            "Storm onset must hold the crew only from this instant");
        wet.AdvanceToSecond(cut+1);
        Check(View(wet).N("elapsed")==57598 && View(wet).N("weather_stopped_seconds")==2,
            "The final second cost two person-seconds");
        var replay=Building(out _,true,wet.Save());
        wet.AdvanceTo(132);
        var row=wet.ReadWorldDay().Rows["project/"+id];
        Check(row.N("work_days")==23 && row.N("work_remainder")==28798 && row.N("finished_day")==0 &&
            row.N("issued_units")==1 && Local(wet,id).N("project_days")==24,"Lost the residual shift or roster");
        wet.AdvanceToSecond(At(133,8)+1);
        Check(View(wet).N("elapsed")==24*28800-1 && View(wet).S("state")=="building",
            "Last crew member finished early");
        wet.AdvanceToSecond(At(133,8)+2);
        Check(View(wet).S("state")=="inspection_due" && View(wet).N("elapsed")==24*28800 &&
            View(wet).N("weather_stopped_seconds")==2,"Storm reclaimed installed work");
        clear.AdvanceToSecond(At(133,18));
        wet.AdvanceToSecond(At(133,18));
        Check(clear.State.Assets[asset].Sound==1 && wet.State.Assets[asset].Sound==0 &&
            wet.State.AssetFundingUsed[fund]==1,"Early commissioning or a second debit");
        wet.AdvanceToSecond(At(134,18));
        Check(wet.State.Assets[asset].Sound==1 && wet.State.AssetFundingUsed[fund]==1 &&
            wet.State.Domains["public"].Rows["public_store/"+id+"/tools"].N("local/test-kit")==1,
            "Inspection did not use exactly one kit");
        wet.AdvanceTo(135);
        var hold=wet.ReadWorldDay().Rows["project/"+id];
        Check(hold.S("reason")=="weather" && hold.N("work_days")==24 && hold.N("issued_units")==2 &&
            hold.N("weather_stopped_seconds")==57602 && Local(wet,id).N("project_today")==2 &&
            wet.State.AssetFundingUsed[fund]==2,"Full closure failed to hold the roster and the second kit");
        wet.AdvanceTo(148);
        replay.AdvanceTo(148);
        Check(wet.State.Assets[asset].NewCompleted==2 && wet.State.AssetFundingUsed[fund]==2 &&
            wet.StateHash()==replay.StateHash(),"Final site delivery or replay duplicated the grant");
        Console.WriteLine("PASS two person-seconds, exact finish, inspection D133 -> D134, full-day hold, kits and replay");
    }

    static void AcrossMonth()
    {
        var w=Canal(o=>Front(o,Site,"long",At(30,10)+2,At(31,11)),release:30);
        w.AdvanceTo(30);
        var start=Order(w);
        Check(start.N("worked_seconds")==2 && start.N("weather_stopped_seconds")==32398 &&
            start.N("wage_held")==1 && start.N("held_kits")==1,"Month-end erased partial work");
        var resumed=Game.Restore(w.Save());
        resumed.AdvanceToSecond(At(31,7)-1);
        var view=resumed.ReadWorldTime().Rows;
        Check(!view.ContainsKey("shift/canal/"+Site) && view["works/canal/"+Site].N("remaining")==32398,
            "Hidden receipt or early roster after the month boundary");
        resumed.AdvanceToSecond(At(31,11));
        Check(Shift(resumed).N("elapsed")==2 && Shift(resumed).S("state")=="working",
            "Assembly, midnight or storm end earned work");
        resumed.AdvanceToSecond(At(31,11)+1);
        Check(Shift(resumed).N("elapsed")==3 && Shift(resumed).N("weather_stopped_seconds")==35998,
            "Work did not resume inside the same shift");
        resumed.AdvanceTo(33);
        w.AdvanceTo(33);
        var done=Order(w);
        Check(done.N("shift_count")==3 && done.N("finished_at")==At(32,10)+3598 &&
            done.N("paid_day")==33 && done.N("used_kits")==1 && resumed.StateHash()==w.StateHash(),
            "Month crossing duplicated the contract, shift or receipt");
        Console.WriteLine("PASS month-end hold, overnight receipt, same-shift restart and three bookings");
    }

    static void RemoteCrew()
    {
        var opening=Geography.Create(Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline));
        int outward=opening.Routes.Values.Single(e=>e.Origin==Home && e.Destination==Site).TravelDays;
        int back=opening.Routes.Values.Single(e=>e.Origin==Site && e.Destination==Home).TravelDays;
        int day=4+back+outward;
        var wet=Canal(o=>Front(o,Site,"site",At(day,10),At(day,19)),true);
        var away=Canal(o=>Front(o,Home,"home",At(day,10),At(day,19)),true);
        wet.AdvanceTo(day);
        away.AdvanceTo(day);
        Check(Order(away).N("worked_day")==day && Order(wet).N("worked_day")==0 &&
            Order(wet).N("weather_stopped_seconds")==32400 && Local(wet,Home).N("canal_shift")==1,
            "Worker followed the weather at home or vanished from the roster");
        wet.AdvanceTo(day+1);
        Check(Order(wet).N("worked_day")==day+1 && Order(wet).N("return_day")==0 &&
            Local(wet).N("canal_office")==1,"No supervision or early return");
        wet.AdvanceTo(day+2+back);
        Check(Order(wet).N("paid_day")==day+2+back && Order(wet).N("paid")==1,
            "Remote wage moved before the worker returned");
        Console.WriteLine("PASS remote site weather, supervision, return trip and wage");
    }

    static void Main(string[] args)
    {
        if(args.Length==0 || args.Contains("local"))LocalCrew();
        if(args.Length==0 || args.Contains("remote"))RemoteCrew();
        if(args.Length==0 || args.Contains("month"))AcrossMonth();
        if(args.Length==0 || args.Contains("project"))SiteCrew();
    }
}
