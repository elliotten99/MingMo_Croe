using MingMo.Core;
using MingMo.Core.Continuity;

internal static class Coupling
{
    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static void Reject(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("accepted incompatible water handoff");
    }

    static readonly WorldOptions Options = new()
    {
        Seed = 34, Parameters = { ["world_baseline"] = new Record { Text = { ["version"] = "daily-world-v5" } } }
    };

    static Opening Fixture()
    {
        var o = new Opening();
        foreach (string key in new[] { "max_hunger_labor_loss_bp", "birth_rate_bp", "base_death_rate_bp",
                     "hunger_death_rate_bp", "weather_variation_bp" }) o.NaturePolicy.Numbers[key] = 0;
        o.Basins.Add("river", new BasinSpec
        {
            Id = "river", OpeningWater = 10, ReleaseCapacity = 10, StorageCapacity = 50,
            RechargeByMonth = Enumerable.Repeat(0L, 12).ToList(), Numbers = { ["downstream_capacity"] = 0 }
        });
        o.Regions.Add("south", new RegionSpec
        {
            Id = "south", Basin = "river", People = 100, Grain = 300, WaterNeed = 10,
            SoilCapacity = 10, YieldPerMonth = 100, NeedPerMonth = 20,
            GrowingMonths = [1, 2], HarvestMonths = [1, 2],
            YieldByMonthBp = Enumerable.Repeat(10000, 12).ToList(), Numbers = { ["irrigation_asset_units"] = 10 }
        });
        return o;
    }

    static WorldState Start(Opening o)
    {
        var state = new WorldState();
        state.Domains.Add("day_frame", new DomainState());
        state.Domains.Add("environment", EnvironmentRules.Initial(o));
        foreach (var (id, r) in o.Regions)
            state.Accounts.Add(id, new Account { Id = id, People = r.People, Grain = r.Grain });
        return state;
    }

    static Record Step(Opening o, WorldState state, long damage)
    {
        state.Domains["day_frame"].Row("local/south").Numbers["canal_damage"] = damage;
        var next = new DomainState();
        var before = state.Domains["environment"];
        var water = before.Rows["basin/river"].N("water");
        state.Domains["environment"] = WaterClock.Plan(state.Day + 1, o, Options, state, next);
        Check(before.Rows["basin/river"].N("water") == water, "changed opening water");
        state.Domains["day_frame"] = next;
        state.Day++;
        return next.Rows["local/south"];
    }

    // Isolate the water boundary with a finite, unchanged household window.
    // The optional two-year panel instead runs the complete World.
    static DomainState Households(Opening o)
    {
        var households = new DomainState();
        foreach (var (id, r) in o.Regions)
        {
            // This fixture fixes the population, with no sick or mobile
            // residents. Supply all mandatory cut evidence without bypassing
            // the V5 environment checks in the production path.
            households.Rows["vital/" + id] = new Record { Numbers =
            {
                ["opening_people"]=r.People, ["month_days"]=30, ["month_births"]=0, ["month_deaths"]=0,
                ["month_exposed"]=30*r.People, ["month_eligible"]=30*r.People
            }};
            households.Rows["household/" + id] = new Record { Numbers =
            {
                ["house_month_days"]=30, ["house_training_days"]=0, ["house_health_points"]=300000,
                ["house_formation_days"]=0, ["house_move_days"]=0, ["house_care_days"]=0,
                ["house_canal_days"]=0, ["house_work_days"]=30*r.People, ["house_work_limit"]=r.People,
                ["teaching_days"]=30, ["teaching_open_days"]=0, ["teaching_available_days"]=30*r.People,
                ["teaching_student_days"]=0, ["teaching_teacher_days"]=0,
                ["kin_offered"]=30*r.People, ["kin_days"]=0, ["kin_opening"]=0, ["kin_progress"]=0,
                ["kin_formation"]=0, ["kin_care"]=0, ["kin_paired_shifts"]=0, ["kin_requested"]=0,
                ["kin_answers"]=0, ["kin_accepted"]=0, ["kin_handoffs"]=0, ["kin_self_care"]=0,
                ["kin_returned"]=0, ["kin_missed"]=0, ["kin_unmet"]=0, ["kin_formed"]=0, ["kin_discarded"]=0,
                ["treatment_days"]=30, ["treatment_worker_days"]=0, ["treatment_qualified_days"]=0,
                ["treatment_completed"]=0, ["treatment_prior_medicated"]=0, ["treatment_patient_days"]=0,
                ["treatment_waiting"]=0
            }};
        }
        return households;
    }

    static DomainPlan Close(Opening o, WorldState state)
    {
        var month = state.Month + 1;
        var offset = o.StartMonth + month - 2;
        var result = EnvironmentRules.Plan(new MonthInput
        {
            Day = state.Day, Month = month, MonthOfYear = offset % 12 + 1, Year = o.StartYear + offset / 12,
            State = state.Domains["environment"], Options = Options, Opening = o, Seed = Options.Seed,
            Accounts = state.Accounts, Modifiers = state.Modifiers, Environment = Households(o)
        });
        state.Domains["environment"] = result.State;
        state.Month = month;
        return result;
    }

    static void GeographyRun()
    {
        // Use the real census, school, care and building schedules. A manually
        // incremented day would omit retirement of maturing resident cohorts.
        var world=Game.OpenNew(new WorldOptions{Seed=Options.Seed}, Game.WorldBaseline);
        for (int month=1;month<=6;month++)
        {
            long used=0;
            for(int date=1;date<=30;date++)
            {
                world.AdvanceTo((month-1)*30+date);
                var daily=world.ReadWorldDay().Rows.Where(r=>r.Key.StartsWith("local/",StringComparison.Ordinal)).ToList();
                Check(daily.Count==19,"missing territory");
                used+=daily.Sum(r=>r.Value.N("water_used"));
            }
            var state=world.State;
            Check(state.Batches[month].Land.Count>=19 && state.Batches[month].Regions.Count==19,"national land settlement");
            Check(state.Domains["environment"].Rows["water/"+month].N("crop_use")==used && used>0,"national crop debit");
        }
        Check(world.State.Domains["environment"].Rows["water_basin/1/middle_yellow"].N("incoming")>0,
              "actual tributary never arrived");
        Console.WriteLine("PASS daily opening geography and six land/environment settlements");
    }

    public static void Panel(int through)
    {
        var options = new WorldOptions { StartYear = 1627, Shock = true };
        options.Parameters["panel/huai_v1"] = new Record { Numbers = { ["stored"]=0, ["through_year"]=through } };
        var world = Game.OpenNew(options, Game.WorldBaseline);
        foreach (int day in new[] { 180, 420, 720 })
        {
            world.AdvanceTo(day);
            var state = world.State;
            var region = state.Domains["environment"].Rows["region/jianghuai"];
            var accounts = state.Accounts["jianghuai"];
            var crops = state.Batches.Values.SelectMany(b => b.Facts["environment"])
                .Where(f => f.Topic=="region_environment_settled" && f.Subject=="jianghuai").ToArray();
            Check(crops.Length == day / 30, "missing crop settlement");
            if (day == 720)
            {
                foreach (var harvest in crops.Where(f => f.N("harvest") == 1))
                {
                    int month = checked((int)harvest.N("month"));
                    var batch = state.Batches[month];
                    var labor = batch.Facts["environment"].Single(f => f.Subject == "jianghuai" && f.Topic == "industrial_labor");
                    Console.WriteLine($"through={through} month={month} land={batch.Land["jianghuai"].N("grain_land_units")}" +
                        $" farm_workers={labor.N("agricultural_workers")} water={harvest.N("crop_water_used")}/{harvest.N("crop_water_need")}" +
                        $" production={harvest.N("production")}");
                }
            }
            Console.WriteLine($"through={through} day={day} ice={region.N("frozen_water")} soil={region.N("soil_water")}" +
                $" used={crops.Sum(f=>f.N("water_used"))}/{crops.Sum(f=>f.N("water_need"))}" +
                $" harvests={string.Join(",", crops.Where(f=>f.N("harvest")==1).Select(f=>f.N("production")))}" +
                $" eaten={accounts.Consumed} grain={accounts.Grain} people={accounts.People}");
        }
    }

    static void PartialIce()
    {
        // Seven frozen units thaw to five at the start of a warm month.
        // With five liquid and ten mostly unit-sized demands the accessible
        // share is five, independent of how daily uptake rounds.
        var o = Fixture();
        o.Basins["river"].OpeningWater = 0;
        o.Regions["south"].OpeningSoilWater = 10;
        var state = Start(o);
        var soil = state.Domains["environment"].Rows["region/south"];
        soil.Numbers["frozen_water"] = 7;
        soil.Numbers["soil_water"] = 3;
        long need = 0, used = 0;
        for (int i = 1; i <= 30; i++)
        {
            var today = Step(o, state, 0);
            need += today.N("water_need");
            used += today.N("water_used");
            Check(today.N("water_used") <= today.N("water_need") && used == need / 2 &&
                  today.N("soil_water") == 5 - used, $"partial ice D{i} used {used}, expected {need / 2}");
        }
        Check(used == 5 && Close(o, state).Regions["south"].WaterPercent == 50, "partial ice harvest exposure");

        // A fractional root limit may continue only within the same crop.
        // The thaw leaves 4/10 and then 6/10 of the soil accessible.
        foreach (bool harvest in new[] { false, true })
        {
            o.Regions["south"].WaterNeed = 1;
            o.Regions["south"].Numbers["irrigation_asset_units"] = 1;
            o.Regions["south"].HarvestMonths = harvest ? [1, 2] : [2];
            state = Start(o);
            soil = state.Domains["environment"].Rows["region/south"];
            soil.Numbers["frozen_water"] = 8;
            soil.Numbers["soil_water"] = 2;
            for (int day = 1; day <= 60; day++)
            {
                var frame = Step(o, state, 0);
                Check(frame.N("water_used") == (day == 60 && !harvest ? 1 : 0), "root remainder crossed harvest or vanished");
                if (day % 30 == 0) Close(o, state);
            }
        }
    }

    static void DryStart()
    {
        var o = Fixture();
        o.Regions["south"].OpeningSoilWater = 8;
        var state = Start(o);
        var stock = state.Domains["environment"].Rows["region/south"];
        stock.Numbers["frozen_water"] = 8;
        stock.Numbers["soil_water"] = 0;
        state.Modifiers.Add(new Modifier { Target = "south", StartMonth = 1, EndMonth = 1,
            Channel = "freeze_water_bp", Value = 1, Source = "cold" });
        // No liquid until day 13. A dry day's unmet need cannot entitle
        // tomorrow's crop to extra water. The gate opens once on day 12.
        long supported = 0, use = 0;
        for (int d = 1; d <= 30; d++)
        {
            var local = Step(o, state, d == 12 ? 0 : 10);
            if (d >= 13) supported += local.N("water_need");
            use += local.N("water_used");
            Check(use == supported / 5 && local.N("water_sent") == (d == 12 ? 2 : 0),
                "unsupported fractional use or gate overdraw");
        }
        Check(use == 1 && Close(o, state).State.Rows["water/1"].N("crop_use") == 1, "dry opening custody");
    }

    static void ColdExposure()
    {
        // The declared period rate applies to opening stock and actual
        // deliveries once each, even if irrigation is delayed until day 15.
        var o = Fixture();
        o.Regions["south"].GrowingMonths = [];
        o.Regions["south"].OpeningSoilWater = 5;
        var state = Start(o);
        state.Modifiers.Add(new Modifier { Target = "south", StartMonth = 1, EndMonth = 1,
            Channel = "freeze_water_bp", Value = 5000, Source = "cold" });
        for (int d = 1; d <= 30; d++)
        {
            var frame = Step(o, state, d == 15 ? 0 : 10);
            Check(frame.N("frozen_water") == (d <= 15 ? 2 : 5), $"repeated freezing on D{d}");
            Check(frame.N("water_used") == 0 && frame.N("water_sent") == (d == 15 ? 5 : 0), "off-season use or gate leak");
        }
        var result = Close(o, state);
        Check(result.State.Rows["water_soil/1/south"].N("frozen") == 5, "duplicate ice on close");
    }

    public static void Run()
    {
        var o = Fixture();
        PartialIce();
        DryStart();
        ColdExposure();
        var legacy = Start(o);
        Reject(() => WaterClock.Plan(1, o, new WorldOptions(), legacy, new DomainState()));
        Reject(() => WaterClock.Plan(2, o, Options, legacy, new DomainState()));
        var input = new MonthInput { Day=30, Month=1, MonthOfYear=1, Year=1640, Accounts=legacy.Accounts,
            Opening=o, State=legacy.Domains["environment"] };
        Check(EnvironmentRules.Plan(input).Regions["south"].WaterPercent == 100, "legacy settlement changed");
        input.Options = Options;
        input.Environment = Households(o);
        Reject(() => EnvironmentRules.Plan(input));

        var late = Start(o);
        for (int day = 1; day < 30; day++) Check(Step(o, late, 10).N("water_sent") == 0, "closed canal released");
        var last = Step(o, late, 0);
        Check(last.N("water_due") > 0 && last.N("water_used") == 0, "repair or arrival timing");
        var result = Close(o, late);
        Check(result.Regions["south"].Produced == 0 && result.Regions["south"].WaterPercent == 0,
              "monthly settlement borrowed tomorrow's arrival");
        Check(result.State.Rows["water/1"].N("closing_water") == 10, "in-transit water lost at cutoff");
        Check(Step(o, late, 10).N("water_arrived") == last.N("water_due"), "month boundary lost arrival");
        for (int day = 32; day <= 60; day++) Step(o, late, 10);
        Check(Close(o, late).Regions["south"].Produced > 0, "delivered water did not reach harvest");

        var early = Start(o);
        long use = 0;
        for (int day = 1; day <= 30; day++) use += Step(o, early, 0).N("water_used");
        var harvest = Close(o, early);
        Check(harvest.Regions["south"].Produced > 0 && use == harvest.State.Rows["water/1"].N("crop_use")
              && use == harvest.State.Rows["water_totals"].N("crop_use")
              && use == harvest.State.Rows["region/south"].N("water_used"), "realized use was lost or doubled");

        var shared = Fixture();
        shared.Basins["river"].OpeningWater = 13;
        shared.Regions["south"].Numbers["canal_loss"] = 1;
        var process = Start(shared);
        for (int i = 0; i < 30; i++) Step(shared, process, 0);
        input.Opening = shared;
        input.State = process.Domains["environment"];
        input.Accounts = process.Accounts;
        input.Accounts["south"].BastFiber = 8;
        input.PreviousFacts["nonfarm"] = [new Fact { Subject="south", Topic="bast_processing_requested",
            Numbers={ ["water_units"]=8 } }];
        var ledger = EnvironmentRules.Plan(input).State.Rows;
        Check(ledger["water_totals"].N("processing_use") == 3 && ledger["water_totals"].N("pressure_loss") == 1
              && ledger["water/1"].N("crop_use") == 9 && ledger["water/1"].N("closing_water") == 0,
              "canal loss or processing used the same water twice");
        input.State.Rows["daily_soil/south"].Numbers["crop_use"]++;
        Reject(() => EnvironmentRules.Plan(input));

        var weather = Fixture();
        weather.Basins["river"].RechargeByMonth[0] = 12;
        var storm = Start(weather);
        storm.Modifiers.Add(new Modifier { Target = "river", StartMonth = 1, EndMonth = 1,
            Channel = "recharge_loss_bp", Value = 5000, Source = "dry" });
        storm.Modifiers.Add(new Modifier { Target = "south", StartMonth = 1, EndMonth = 1,
            Channel = "freeze_water_bp", Value = 10000, Source = "frost" });
        var pulses = new List<long>();
        for (int day = 1; day <= 30; day++) pulses.Add(Step(weather, storm, 0).N("basin_recharge"));
        var frozen = Close(weather, storm);
        Check(pulses.Sum() == 6 && pulses.Count(n => n > 0) < 10
              && frozen.State.Rows["water_totals"].N("recharge") == 6, "recharge modifiers or pulses");
        Check(frozen.State.Rows["region/south"].N("frozen_water") > 0
              && frozen.Regions["south"].WaterPercent == 0, "ice supplied a crop");
        Check(Step(weather, storm, 0).N("frozen_water") < frozen.State.Rows["region/south"].N("frozen_water"),
              "cold ended without thaw");
        GeographyRun();
        Console.WriteLine("PASS WaterClock to monthly harvest, pending transfer, recharge, ice and thaw");
    }
}
