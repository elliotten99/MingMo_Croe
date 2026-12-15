using MingMo.Core;
internal static class Program
{
    const string Id = "jianghuai";
    static void Check(bool ok,string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    static World WithPhysicalStock(WorldOptions options)
    {
        var prepared = Game.PrepareNewOptions(options, Game.WorldBaseline);
        var opening = Geography.Create(prepared);
        long total = opening.Regions.Values.Sum(r => r.Grain);
        // Reallocate one reference month before opening. No new grain,
        // fictional relief arrival or free delivery during the simulation.
        long reserve = opening.Regions[Id].NeedPerMonth;
        opening.Regions["middle_yangtze"].Grain -= reserve;
        opening.Regions[Id].Grain += reserve;
        Check(total == opening.Regions.Values.Sum(r => r.Grain), "opening grain changed");
        var rules = new[] {
            new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("history","history/1",History.Initial,History.Plan),
            new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan),
            new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan),
            new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        };
        foreach (var rule in rules) rule.ImplementationId = SourceIdentity.Sha256;
        return new World(opening, prepared, rules);
    }

    static (long Meals, long Work, long Harvest) Panel(int through, bool relief, bool reserve, int days)
    {
        var options = new WorldOptions { StartYear = 1627, Shock = true, Relief = relief };
        options.Parameters["panel/huai_v1"] = new Record { Numbers = { ["stored"]=0, ["through_year"]=through } };
        var world = reserve ? WithPhysicalStock(options) : Game.OpenNew(options, Game.WorldBaseline);
        int firstShort = 0, partial = 0, full = 0, missed = 0, lastFed = 0;
        (long Meals, long Work, long Harvest) firstHarvest = default;
        for (int day = 1; day <= days; day++)
        {
            world.AdvanceTo(day);
            var meal = world.ReadDailyHouseholdRation(Id);
            if (meal.N("need") > 0)
            {
                if (meal.N("shortfall") > 0 && firstShort == 0) firstShort = day;
                if (meal.N("consumed") > 0) lastFed = day;
                if (meal.N("consumed") == 0) missed++;
                else if (meal.N("shortfall") > 0) partial++;
                else full++;
            }
            if (day % 30 != 0) continue;
            var state = world.State;
            var batch = state.Batches[day / 30];
            var local = state.Domains[World.DayFrame].Rows["local/" + Id];
            var residents = state.Accounts[Id];
            var reg = batch.Regions[Id];
            Fact Find(string topic) => batch.Facts["environment"].Single(f => f.Topic == topic && f.Subject == Id);
            var s = Find("region_social_settled");
            var p = Find("group_pressure");
            var a = Find("industrial_labor");
            long received = batch.SettledFlows.Select(i=>state.FlowPools[i]).Where(t=>t.Destination==Id).Sum(t=>t.Grain);
            long sent = batch.PostedFlows.Select(i=>state.FlowPools[i]).Where(t=>t.Origin==Id).Sum(t=>t.Grain);
            Console.WriteLine($"M{day/30} {reg.Consumed}/{reg.Need} meal={full},{partial},{missed} store={residents.Grain} crop={reg.Produced} in={received} out={sent} pop={residents.People} adult={s.N("working_age")} load={s.N("house_health_points")/30} cap={s.N("house_work_limit")} end={local.N("house_work_cap")} sick={s.N("care_need")} wait={s.N("care_waiting")} hold={s.N("house_care_days")/30} care={s.N("care_workers")} debt={p.N("nutrition_debt_bp")} infirm={p.N("infirm")} pub={s.N("public_labor_used")} svc={s.N("service_workers")+s.N("qualified_service_workers")} land={a.N("land_labor_used")} nonfarm={reg.NonfarmWorkers} farm={reg.AbleWorkers}");
            Check(s.N("house_missed_days") == missed && s.N("house_full_days") <= s.N("house_light_days") &&
                s.N("house_work_days") <= s.N("house_full_days"), "missing exposure or duplicate shift");
            if (missed > 0) Check(s.N("house_unfed_milli_days") > 0, "month end lost exposure");
            if (day == 180) firstHarvest = (reg.Consumed, reg.AbleWorkers, reg.Produced);
            full = partial = missed = 0;
        }
        Console.WriteLine($"through={through} relief={relief} reserve={reserve} first shortage D{firstShort} last fed D{lastFed}");
        return firstHarvest;
    }

    static void Exposure()
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        var opening = Geography.Create(options);
        var closed = Game.Open(options).State;
        var old = closed.Domains[World.DayFrame].Rows["local/" + Id];
        Record Offer(long need, long eaten, long load)
        {
            old.Numbers["need"] = need;
            old.Numbers["eaten"] = eaten;
            old.Numbers["house_health_load"] = Math.Min(10000, load);
            old.Numbers["house_debt_milli"] = load;
            var plan = new DomainState();
            foreach (var region in opening.Regions.Keys) plan.Row("local/" + region);
            MingMo.Core.Continuity.HouseholdClock.Plan(1, opening, options, closed, plan);
            return plan.Rows["local/" + Id];
        }
        var exhausted = Offer(2, 0, 29000);
        Check(exhausted.N("house_work_cap") == 0 && exhausted.N("house_light_fit") == 0,
            "indefinite labour floor without food");
        var strained = Offer(2, 0, 16000);
        Check(strained.N("house_work_cap") == 0 && strained.N("house_light_fit") > 0,
            "no distinction between lighter and full shifts");
        var supported = Offer(2, 2, 17500);
        Check(supported.N("house_work_cap") > strained.N("house_work_cap") &&
            supported.N("house_work_cap") <= supported.N("house_light_fit"),
            "fresh meal cannot support any heavier work under equal outstanding debt");
        var partial = Offer(2, 1, 1000);
        Check(partial.N("house_debt_milli") == 1250 && partial.N("house_adult_fed_min") == 69 &&
            partial.N("house_adult_fed_max") == 138, "half a regional ration invented individual coverage");
        Check(Offer(0,0,1000).N("house_debt_milli") == 1000, "zero need fabricated recovery");
        Check(Offer(2,2,30000).N("house_debt_milli") == 29500, "one meal erased long hardship");
        Check(Offer(2,0,0).N("house_work_cap") == Offer(2,2,0).N("house_work_cap"), "instant disability");
        Console.WriteLine("PASS exposure, burden, lighter shifts and recovery");
    }

    static void Main(string[] args)
    {
        Exposure();
        if (args.Contains("unit")) return;
        int year = args.Contains("1628") ? 1628 : 1627;
        var early = Panel(year, false, false, 180);
        var stocked = Panel(year, false, true, 180);
        Check(stocked.Meals > early.Meals && stocked.Work > early.Work && stocked.Harvest > early.Harvest,
            "available food failed to change exposure, farm labour and actual harvest");
        var baseline = Panel(year, true, false, 720);
        Console.WriteLine($"M6 meals/work/harvest without relief {early}, with initial grain {stocked}, relief enabled {baseline}");
    }
}
