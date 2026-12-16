using MingMo.Core;

internal static class Program
{
    private const int Hour = 3600, Day = World.SecondsPerDay, Work = 8 * Hour;
    private const string Site = "southeast";

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static Record Event(long from, long until, long rate = 1, string kind = "rain", string region = Site) =>
        new() { Text = { ["region"] = region, ["kind"] = kind },
            Numbers = { ["from"] = from, ["until"] = until, ["rain_per_hour"] = rate } };

    private static World Open(params (string Source, Record Storm)[] weather)
    {
        var options = new WorldOptions();
        foreach (var item in weather) options.Parameters.Add("v5/weather/" + item.Source, item.Storm);
        return Game.OpenNew(options, Game.WorldBaseline);
    }

    private static Record Local(World world, string id = Site) => world.ReadWorldDay().Rows["local/" + id];

    private static void Prefix()
    {
        int start = 10 * Hour + 17, stop = 14 * Hour;
        var normal = Open();
        var w = Open(("first", Event(start, 13 * Hour + 1)), ("second", Event(11 * Hour, stop, 2, "gale")));
        var token = w.CommitDayPhase(1, "P1", w.DayPhaseToken()).ResultToken;
        Check(!w.ReadWorldTime().Rows.ContainsKey("weather/first"), "P1 forecast");
        w.AdvanceToSecond(start - 1);
        Check(!w.ReadWorldTime().Rows.ContainsKey("weather/first"), "early notice");
        normal.AdvanceToSecond(start - 1);
        var clean = normal.ReadWorldTime().Rows["labour/" + Site];
        var notYet = w.ReadWorldTime().Rows["labour/" + Site];
        Check(clean.Numbers.SequenceEqual(notYet.Numbers) && clean.Text.SequenceEqual(notYet.Text),
            "exposed future storm via active shift");
        w.AdvanceToSecond(start);
        Check(w.ReadWorldTime().Rows.TryGetValue("weather/first", out var first) &&
            first.N("elapsed") == 0 && !first.Numbers.ContainsKey("until") &&
            !w.ReadWorldTime().Rows.ContainsKey("weather/second"), "missing onset or leaking future interruption");
        w.AdvanceToSecond(12 * Hour + 123);
        var view = w.ReadWorldTime().Rows["exposure/work/" + Site];
        var live = w.ReadWorldTime().Rows["labour/" + Site];
        Check(live.N("farm")>0 && live.N("farm_seconds")==live.N("farm")*(2 * Hour + 17) &&
            live.N("weather_idle_seconds")>0, "central and regional time diverged");
        Check(view.N("farm_lost") == 2 * Hour - 17 && view.N("industry_lost") == Hour &&
            view.N("farm_stopped") == 0 && view.N("industry_stopped") == 0,
            "double-counted overlapping holds or lunch");
        w = Game.Restore(w.Save());
        w.AdvanceToSecond(stop);
        Check(w.ReadWorldTime().Rows["weather/second"].S("state") == "ended", "still active at right endpoint");
        w.AdvanceTo(1);
        normal.AdvanceTo(1);
        var r = Local(w);
        Check(r.N("prod_farm") > 0 && r.N("prod_farm") == Local(normal).N("prod_farm") &&
            r.N("prod_industry") == Local(normal).N("prod_industry"), "weather retroactively changed the roster");
        Check(r.N("prod_farm_days") * Work + r.N("prod_farm_remainder") ==
            r.N("prod_farm") * (Work - 3 * Hour + 17), "farm work before interruption was erased");
        Check(r.N("weather_rain") == 6 && r.N("weather_remainder") == Hour - 17,
            "overlapping readings of the same local rainfall were counted twice");
        string hash = w.StateHash();
        w.CommitDayPhase(1, "P2", token);
        Check(w.StateHash() == hash, "P2 retry double debit");
    }

    private static void Boundaries()
    {
        var w = Open(("lunch", Event(12 * Hour, 13 * Hour, 0, "gale")),
            ("after", Event(17 * Hour, 20 * Hour, 0, "gale")),
            ("late", Event(21 * Hour - 1, Day + 8 * Hour + 1)));
        w.AdvanceToSecond(21 * Hour - 1);
        Check(w.ReadWorldTime().Rows["exposure/work/" + Site].N("rain_remainder") == 0,
            "rain credited at onset");
        w.AdvanceToSecond(21 * Hour);
        var first = w.ReadWorldTime().Rows["exposure/work/" + Site];
        Check(first.N("rain_posted") == 0 && first.N("rain_remainder") == 1 &&
            first.N("farm_lost") == 0 && first.N("industry_lost") == 0, "cutoff reassigned work or rain");
        w.AdvanceTo(1);
        Check(Local(w).N("prod_farm_days") == Local(w).N("prod_farm"), "nonwork weather reduced work");
        w = Game.Restore(w.Save());
        var dawn = w.ReadWorldTime().Rows["exposure/work/" + Site];
        Check(dawn.N("rain_pending") == 3 && dawn.N("rain_remainder") == 1 && dawn.N("rain_posted") == 0,
            "rain after the cutoff was lost or available early");
        w.AdvanceToSecond(Day + 8 * Hour + 1);
        var end = w.ReadWorldTime().Rows["exposure/work/" + Site];
        Check(end.N("farm_lost") == 1 && end.N("farm_stopped") == 0 && end.N("industry_lost") == 0,
            "wrong right endpoint or indoor rain delay");
        w.AdvanceTo(2);
        var control = Open();
        control.AdvanceTo(2);
        var r = Local(w);
        Check(r.N("weather_rain") == 11 && r.N("weather_remainder") == 2 &&
            r.N("basin_recharge") - Local(control).N("basin_recharge") == 11, "cross-day gauge mismatch");
        Check(Local(w, "xian").N("basin_recharge") == Local(control, "xian").N("basin_recharge") &&
            Local(w, "xian").N("weather_farm_lost") == 0, "one district closed a remote basin");
        Check(r.N("prod_farm_days") * Work + r.N("prod_farm_remainder") ==
            Local(control).N("prod_farm_days") * Work - r.N("prod_farm"), "one-second loss rounded to a full shift");
        WaterBalance(w);
        Console.WriteLine("PASS local timing, overlap, lunch, post-close rain and cross-day fractions");
    }

    private static void WaterBalance(World w)
    {
        var env = w.State.Domains["environment"].Rows;
        var t = env["water_totals"];
        var water = env.TryGetValue("daily_water", out var daily) ? daily : env["water/" + w.Day / 30];
        Check(t.N("initial_water") + t.N("recharge") == water.N("closing_water") + t.N("crop_use") +
            t.N("evaporation") + t.N("pressure_loss") + t.N("spill") + t.N("processing_use"),
            "water conservation failed");
    }

    private static void CheckStocks(World w, Record start)
    {
        var end = w.Conservation();
        Check(end.N("silver") == start.N("silver"), "currency imbalance");
        foreach (string key in new[] { "cloth", "yarn", "fiber" })
            Check(end.N(key) + end.N(key + "_used") == start.N(key) + end.N(key + "_produced"),
                "stock imbalance for " + key);
    }

    private static void Seasons()
    {
        const string shop = "songjiang";
        long from = 59L * Day + 17 * Hour - 1;
        var w = Open(("loom", Event(from, from + 1, 0, "gale", shop)));
        var crop = Open(("crop", Event(0, 29L * Day + 17 * Hour, 0, "gale")));
        var control = Open();
        var stocks = w.Conservation();
        crop.AdvanceTo(30);
        Check(Local(crop).N("prod_stopped_days") == 30 && Local(crop).N("prod_farm_days") == 0 &&
            Local(crop).N("prod_cycle_limit") == 0, "unworked early stage was credited");
        w.AdvanceToSecond(from - 1);
        Check(!w.ReadWorldTime().Rows.ContainsKey("weather/loom"), "future closing second exposed");
        w.AdvanceToSecond(from);
        var replay = Game.Restore(w.Save());
        replay.AdvanceToSecond(from + 1);
        w.AdvanceTo(60);
        replay.AdvanceTo(60);
        Check(w.StateHash() == replay.StateHash(), "reload at last possible interruption changed settlement");
        control.AdvanceTo(60);
        var textile = Local(w, shop);
        var normal = Local(control, shop);
        var done = control.State.Batches[2].Industry[shop];
        var held = w.State.Batches[2].Industry[shop];
        var field = w.State.Batches[2].Facts["environment"].Single(f => f.Topic == "field_work" && f.Subject == shop);
        Check(field.Refs.Contains("weather/loom") && field.N("weather_industry_seconds") == 1 &&
            field.N("prod_industry_remainder") == textile.N("prod_industry_remainder"), "missing field evidence");
        Check(done.ClothProduced > 0 && held.ClothProduced == 0 && held.YarnUsed == 0 &&
            textile.N("prod_wip/29~28799/weave") == done.ClothProduced, "unfinished cloth was posted or discarded");
        Check(textile.N("prod_industry") == normal.N("prod_industry") &&
            textile.N("prod_industry_days") * Work + textile.N("prod_industry_remainder") ==
            normal.N("prod_industry_days") * Work - normal.N("prod_industry"), "late gale changed prior work");
        w.AdvanceTo(61);
        Check(Local(w, shop).N("prod_ready/weave") > 0, "last second did not carry into next period");
        CheckStocks(w, stocks);
        Console.WriteLine($"PASS loom one second short kept {done.ClothProduced} pieces and their yarn through reload");
        crop.AdvanceTo(121);
        control.AdvanceTo(121);
        var quiet = control.State.Batches[4].Regions[Site];
        var wet = crop.State.Batches[4].Regions[Site];
        Check(quiet.Produced > wet.Produced && wet.Produced == 0, "later weather erased an earlier shortage");
        Check(Local(crop).N("prod_target") > Local(control).N("prod_target"), "next choice ignored depleted stocks");
        WaterBalance(crop);
        CheckStocks(crop, stocks);
        Console.WriteLine($"PASS early gale only, harvest {quiet.Produced} -> {wet.Produced}, " +
            $"next farm target {Local(control).N("prod_target")} -> {Local(crop).N("prod_target")}");
    }

    private static void Invalid()
    {
        void Reject(string source, Record storm)
        {
            try { Open((source, storm)); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("accepted invalid event " + source);
        }
        Reject("", Event(1, 3));
        Reject("invalid/path", Event(1, 3));
        Reject("reverse", Event(5, 4));
        Reject("empty", Event(5, 5));
        Reject("past", Event(-1, 4));
        Reject("future", Event(1, long.MaxValue));
        Reject("missing", Event(1, 2, region: "unknown"));
        Reject("type", Event(1, 2, kind: "history"));
        Reject("rate", Event(1, 2, Hour + 1));
        Reject("negative", Event(1, 2, -1));
        Reject("dry", Event(1, 2, 0));
        var duplicate = Event(1, 2);
        duplicate.Numbers.Add("damage", 3);
        Reject("double", duplicate);
        Console.WriteLine("PASS invalid sources, intervals, targets, rates and extra damage rejected");
    }

    private static void Flood()
    {
        // An intense evening rain does not cost any work. Overflow still
        // constrains the next gate. The first transfer is already in transit.
        var storm = Open(("coast", Event(18 * Hour, 20 * Hour, 160)));
        var control = Open();
        storm.AdvanceToSecond(21 * Hour - 1);
        Check(storm.ReadWorldTime().Rows["region/" + Site].N("flood_hold") == 0, "premature damage");
        storm.AdvanceToSecond(21 * Hour);
        var first = storm.ReadWorldTime().Rows["region/" + Site];
        long hold = first.N("flood_hold"), reduced = first.N("canal_after_flood");
        Check(hold > 0 && first.N("canal_capacity") == hold + reduced && reduced > 0, "missing overflow");
        storm = Game.Restore(storm.Save());
        storm.AdvanceTo(1);
        control.AdvanceTo(1);
        var completed=Local(storm);
        Check(completed.N("prod_farm_days")==Local(control).N("prod_farm_days") &&
            completed.N("weather_farm_lost")==0, "Evening rain reversed a completed shift");
        storm.AdvanceTo(2);
        control.AdvanceTo(2);
        // The water dispatched before the storm still arrives. Day two's
        // lower attendance has to be accounted for by new cases and carers.
        var wet=Local(storm);
        var dry=Local(control);
        long cases=wet.N("house_waiting_present")-dry.N("house_waiting_present");
        long carers=wet.N("house_care_hold")-dry.N("house_care_hold");
        Check(wet.N("water_arrived")==dry.N("water_arrived") && wet.N("water_arrived")>0 &&
            wet.N("canal_capacity")==reduced, "past water reversed");
        Check(cases>0 && carers>0 && wet.N("weather_farm_lost")==0 &&
            dry.N("house_work_cap")-wet.N("house_work_cap")==cases+carers &&
            dry.N("prod_farm")-wet.N("prod_farm")==cases+carers &&
            wet.N("prod_farm_days")==completed.N("prod_farm_days")+wet.N("prod_farm") &&
            dry.N("prod_farm_days")-wet.N("prod_farm_days")==cases+carers,
            "late rain changed a past shift or lost the next day's health burden");
        storm.AdvanceTo(30);
        var facts = storm.State.Batches[1].Facts["environment"];
        var basin = facts.Single(x => x.Topic == "basin_water_settled" && x.Subject == "coast");
        var site = facts.Single(x => x.Topic == "region_environment_settled" && x.Subject == Site);
        Check(basin.Refs.Contains("weather/coast") && basin.N("weather_rain") == 320 &&
            basin.N("recharge_added") == 320 && basin.N("flood_water") > 0 &&
            site.N("infrastructure_damage") == hold && site.N("flood_damage_created") == hold,
            "missing or duplicate flood receipt");
        WaterBalance(storm);
        storm.AdvanceTo(31);
        Check(Local(storm).N("canal_capacity") == reduced && Local(storm).N("flood_hold") == 0,
            "cutoff applied the same damage twice");
        storm.AdvanceTo(40);
        control.AdvanceTo(40);
        Check(Local(storm).N("soil_water") < Local(control).N("soil_water"), "damaged canal still delivered full water");
        WaterBalance(storm);
        Console.WriteLine($"PASS night rain 320, overflow {basin.N("flood_water")}, held {hold} once, soil " +
            $"{Local(control).N("soil_water")} -> {Local(storm).N("soil_water")}");
    }

    private static void OlderProfiles()
    {
        foreach (string profile in new[] { Game.CurrentBaseline, Game.LegacyBaseline,
            Game.QualificationBaseline, Game.EmploymentBaseline })
        {
            var w = Game.OpenNew(new WorldOptions(), profile);
            w.AdvanceTo(30);
            Check(!w.State.Domains.ContainsKey("weather"), "unexpected weather ledger in " + profile);
            var options = new WorldOptions();
            options.Parameters["v5/weather/legacy"] = Event(1, 2);
            try { Game.OpenNew(options, profile); }
            catch (ArgumentException) { continue; }
            throw new InvalidOperationException("accepted a V5 weather event in " + profile);
        }
        Console.WriteLine("PASS four prior profiles keep their settlement path and reject timed weather");
    }

    private static void Main()
    {
        Invalid();
        Prefix();
        Boundaries();
        Flood();
        Seasons();
        OlderProfiles();
    }
}
