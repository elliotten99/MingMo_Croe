using MingMo.Core;
using MingMo.Core.Spatial;
using System.Text.Json;

internal static class PlaceHistoryChecks
{
    const string District="songjiang";
    const long Day=World.SecondsPerDay;

    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    // The positive control adds a temporary seat within one levy period.
    // World must still settle it, receive the reports and clear the later tax.
    static World Scenario(string forgedDomain=null,string save=null,bool nearby=false)
    {
        var options=Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
        var data=Geography.Create(options);
        if(nearby)
        {
            // Synthetic seat and rations only. Keep real routes, offices and treasury.
            data.Polities["northwest"].Seat="suzhou";
            data.Regions["suzhou"].Grain=3000;
        }
        var region=data.Regions[District];
        region.Claimants.Add("northwest");
        region.AuthorityContacts.Add("northwest");
        region.Grain=3000;
        region.Silver=1000;
        region.Numbers["initial_qualified_bp"]=5000;
        DomainPlan Civil(MonthInput input)
        {
            var plan=Polities.Plan(input);
            if(input.Month==1)
                plan.Policies.Add(new Policy{Kind="relief",Purpose="food_relief",Polity="northwest",
                    Region=District,Limit=6,StartMonth=1,EndMonth=1,Basis="controlled/public-relief"});
            return plan;
        }
        var rules=new[]{
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,PublicWorks.Plan),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Civil),
            new DomainRule("economy","1",Economy.Initial,Economy.Plan)};
        if(forgedDomain!=null)
        {
            var rule=rules.Single(r=>r.Id==forgedDomain);
            var plan=rule.Plan;
            rule.ImplementationId="unsupported/"+forgedDomain;
            rule.Plan=input=>{
                var proposed=plan(input);
                proposed.Facts.Add(new Fact{Topic="aggregate_collector_changed",Subject=District,
                    Basis="unsupported",Text={["former"]="ming",["polity"]="northwest"}});
                return proposed;
            };
        }
        return save==null?new World(data,options,rules):World.Load(save,data,options,rules);
    }

    static string Dump<T>(T value) => JsonSerializer.Serialize(value,new JsonSerializerOptions{IncludeFields=true});

    static void Reject<T>(Action action) where T:Exception
    {
        try {action();}
        catch(T){return;}
        throw new InvalidOperationException("Expected "+typeof(T).Name);
    }

    static void VerifyAll(World world,DomainState history)
    {
        var current=world.ReadWorldMap().Rows;
        var rows=history.Rows;
        int regions=0,sites=0,sea=0;
        foreach(var pair in current)
        {
            if(pair.Key.StartsWith("region/",StringComparison.Ordinal))
            {
                regions++;
                var region=rows[pair.Key];
                foreach(var role in new[]{"legal_polity","controller","collector"})
                {
                    var terms=region.Refs.Select(id=>rows[id]).Where(t=>t.S("role")==role).ToList();
                    long from=0;
                    foreach(var t in terms)
                    {
                        Check(t.N("from",-1)==from && from<=world.ElapsedSeconds,"gap or overlap "+pair.Key);
                        from=t.N("until",-1);
                    }
                    Check(from==-1 && terms.Last().S("polity")==pair.Value.S(role) &&
                        region.S(role)==pair.Value.S(role) &&
                        region.N(role+"_since",-1)==pair.Value.N(role+"_since_month")*30*Day,
                        "disagrees with world "+pair.Key+" "+role);
                }
            }
            if(!pair.Key.StartsWith("site/",StringComparison.Ordinal))continue;
            sites++;
            var point=rows[pair.Key];
            var group=pair.Value.S("group");
            Check(point.S("group")==group && point.S("controller")=="" && point.S("collector")=="" &&
                point.S("legal_polity")=="" && !point.Numbers.ContainsKey("people"),"site acquired authority or residents");
            if(group=="")
            {
                sea++;
                Check(point.Refs.Count==0,"ungrouped point acquired a region");
            }
            else Check(point.Refs.Single()=="region/"+group && rows.ContainsKey(point.Refs[0]),"bad group link");
        }
        var expected=world.State.Jurisdictions.Keys.Select(id=>"region/"+id).ToHashSet(StringComparer.Ordinal);
        Check(expected.Count>0 && regions==expected.Count && sites>regions && sea>0 &&
              expected.SetEquals(rows.Keys.Where(k=>k.StartsWith("region/",StringComparison.Ordinal))) &&
              sites==rows.Keys.Count(k=>k.StartsWith("site/",StringComparison.Ordinal)),"incomplete reference coverage");
        Console.WriteLine($"PASS {regions} regions, {sites} sites, {sea} unassigned points at second {world.ElapsedSeconds}");
    }

    static void OpeningsAndLabels()
    {
        foreach(int year in new[]{1627,1640})
        {
            var options=new WorldOptions{StartYear=year,Seed=year};
            var world=Game.OpenWorld(options);
            var first=world.ReadPlaceHistory(0);
            VerifyAll(world,first);
            var northwest=first.Rows["region/shaanxi_frontier"];
            Check(northwest.S("legal_polity")=="ming" &&
                northwest.S("controller")==(year==1627?"ming":"northwest"),"wrong opening offices");
            Reject<ArgumentOutOfRangeException>(()=>world.ReadPlaceHistory(-1));
            Reject<ArgumentOutOfRangeException>(()=>world.ReadPlaceHistory(1));
            if(year==1627)continue;

            world.AdvanceToSecond(Day+43201);
            var playback=new WorldPlayback(world);
            playback.Resume();
            playback.Pause();
            var now=world.ElapsedSeconds;
            Check(playback.Tick(TimeSpan.FromHours(8))==0 && world.ElapsedSeconds==now,"pause advanced clock");
            string saved=world.Save();
            var route=Dump(world.ReadSiteRoute("songjiang","suzhou"));
            var names=new PlaceNames();
            const string site="site/songjiang",region="region/songjiang";
            names.Add(region,now,"二名","scenario/2");
            names.Add(site,Day,"同名","scenario/1");
            names.Add(region,Day,"同名","scenario/1");
            names.Add(region,now+1,"将来名","scenario/3");
            Reject<ArgumentException>(()=>names.Add(region,Day,"冲突","scenario/4"));
            var then=world.ReadPlaceHistory(Day-1,names);
            Check(Dump(then)==Dump(world.ReadPlaceHistory(Day-1)),"anticipated names");
            var renamed=world.ReadPlaceHistory(now,names);
            Check(PlaceNames.Find(renamed,"松江府").Single()==region &&
                PlaceNames.Find(renamed,"松江").Single()==site &&
                PlaceNames.Find(renamed,"同名").SequenceEqual(new[]{region,site}) &&
                PlaceNames.Find(renamed,"将来名").Count==0 && renamed.Rows[region].S("label")=="二名" &&
                renamed.Rows["former_name/"+region+"/"+Day].N("until")==now,
                "lost a name, conflated homonyms or revealed a future label");
            renamed.Rows[site].Text.Clear();
            renamed.Rows[region].Refs.Clear();
            Check(saved==world.Save() && route==Dump(world.ReadSiteRoute("songjiang","suzhou")) &&
                Dump(first)==Dump(world.ReadPlaceHistory(0)),"observer mutated the world or shared atlas");
            var restored=Game.Restore(saved);
            Check(restored.ElapsedSeconds==now &&
                Dump(restored.ReadPlaceHistory(now,names))==Dump(world.ReadPlaceHistory(now,names)),"P2 restore");
            Reject<ArgumentOutOfRangeException>(()=>restored.ReadPlaceHistory(now+1));
            var direct=Game.OpenWorld(options);
            direct.AdvanceTo(2);
            restored.AdvanceTo(2);
            Check(direct.StateHash()==restored.StateHash(),"observation changed the causal chain");
            Console.WriteLine("PASS interrupted P2, pause, label periods, homonyms, direct vs restored, no future reads");
        }
    }

    static void Unsupported()
    {
        foreach(string domain in new[]{"polities","history"})
        {
            var forged=Scenario(domain);
            try {forged.AdvanceTo(30);}
            catch(InvalidOperationException ex) when(ex.Message=="Unmatched jurisdiction decision")
            {
                Check(forged.State.Batches.Count==0,"invalid jurisdiction was committed");
                continue;
            }
            throw new InvalidOperationException("Unsupported jurisdiction from "+domain+" entered committed facts");
        }
        Console.WriteLine("PASS surplus and foreign decisions rejected at publication");
    }

    static void DistantSeat()
    {
        var world=Scenario();
        var silver=world.Conservation().N("silver");
        var seat=world.ReadWorldMap().Rows["seat/northwest"].S("opening_seat");
        Check(world.ReadMapRoute(seat,District).N("service_days")>30,"expected a route longer than the levy period");
        world.AdvanceTo(360);
        const string key="region/"+District;
        var now=world.ReadPlaceHistory(360*Day).Rows[key];
        Check(world.ReadPlaceHistory(150*Day-1).Rows[key].S("collector")=="ming" &&
            world.ReadPlaceHistory(150*Day).Rows[key].S("collector")=="northwest" &&
            now.S("collector")=="northwest" && now.S("controller")=="ming" && now.S("legal_polity")=="ming",
            "distant relief should grant only fiscal authority");
        var state=world.State;
        Check(state.FlowPools.Values.Any(p=>p.Kind=="relief" && p.Status=="settled" && p.SettledMonth==3 &&
                p.Origin=="treasury:northwest" && p.Destination==District && p.Silver==6) &&
            !state.FlowPools.Values.Any(p=>p.Kind=="tax" && p.Origin==District &&
                p.Destination=="treasury:northwest" && p.Silver>0) &&
            world.Conservation().N("silver")==silver,"distant relief, expired order or custody");
        Console.WriteLine("PASS distant seat, M5 fiscal commission without administrative control through M12");
    }

    static void Handover()
    {
        var world=Scenario(nearby:true);
        var silver=world.Conservation().N("silver");
        const long fiscal=120*Day,control=360*Day;
        const string key="region/"+District;
        world.AdvanceToSecond(fiscal-1);
        var prior=world.ReadPlaceHistory(fiscal-1);
        Check(prior.Rows[key].S("collector")=="ming","collector changed before close");
        Reject<ArgumentOutOfRangeException>(()=>world.ReadPlaceHistory(fiscal));
        world.AdvanceToSecond(fiscal);
        var divided=world.ReadPlaceHistory(fiscal);
        Check(divided.Rows[key].S("collector")=="northwest" && divided.Rows[key].S("controller")=="ming" &&
            divided.Rows["term/songjiang/collector/0"].N("until")==fiscal &&
            !divided.Rows["term/songjiang/controller/0"].Numbers.ContainsKey("until"),"fiscal authority became control");
        world.AdvanceToSecond(fiscal+1);
        world=Scenario(save:world.Save(),nearby:true);
        Check(world.ElapsedSeconds==fiscal+1 && Dump(world.ReadPlaceHistory(fiscal-1))==Dump(prior),
            "checkpoint lost fiscal boundary");
        world.AdvanceToSecond(control+1);
        var history=world.ReadPlaceHistory(control+1);
        VerifyAll(world,history);
        Check(Dump(prior)==Dump(world.ReadPlaceHistory(fiscal-1)) &&
            Dump(divided)==Dump(world.ReadPlaceHistory(fiscal)) &&
            world.ReadPlaceHistory(control-1).Rows[key].S("controller")=="ming","future transition leaked into earlier cut");
        var current=world.ReadPlaceHistory(control);
        Check(current.Rows["site/shanghai"].Refs.Single()==key && current.Rows[key].S("legal_polity")=="ming" &&
            current.Rows[key].S("controller")=="northwest" && current.Rows[key].S("collector")=="northwest" &&
            current.Rows["term/songjiang/controller/0"].N("until")==control,"unproven title or stale control");
        var state=world.State;
        foreach(var (role,month,kind) in new[]{("collector",4,"relief"),("controller",12,"tax")})
        {
            var term=current.Rows["term/songjiang/"+role+"/"+(month*30*Day)];
            var b=state.Batches[month];
            var fact=b.Facts["polities"].Single(f=>f.Subject==District && f.Topic==term.S("topic"));
            Check(term.S("batch")==b.Id && term.S("basis")==fact.Basis && term.Refs.SequenceEqual(fact.Refs) &&
                term.Refs.Any(id=>state.FlowPools.TryGetValue(id,out var p) && p.Kind==kind && p.Silver>0 &&
                    p.Status=="settled" && p.SettledMonth<month && (kind=="relief"
                        ?p.Origin=="treasury:northwest" && p.Destination==District
                        :p.Origin==District && p.Destination=="treasury:northwest" && p.StartMonth>=4)),
                "missing settled evidence "+kind);
            term.Refs.Clear();
        }
        Check(world.Conservation().N("silver")==silver && Dump(history)==Dump(world.ReadPlaceHistory(control+1)),"mutated archived evidence");
        Console.WriteLine("PASS M4 fiscal commission from settled relief, M12 administration from settled taxes, legal title retained");
    }

    public static void Main()
    {
        OpeningsAndLabels();
        Unsupported();
        Handover();
        DistantSeat();
    }
}
