using MingMo.Core;

internal static class HealthChecks
{
    const string Coast = "southeast", From = "suzhou", To = "songjiang";
    const int Hour = 3600, Day = World.SecondsPerDay;

    static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    static Record Health(World w, string id)
    {
        Check(w.ReadWorldDay().Rows.TryGetValue("health/" + id, out var row), "Missing closed health history");
        return row;
    }

    static World Start(bool storm = false, bool slots = true, bool move = false,
        int death = 0, string save = null, int need = 0, bool crowded = false, bool unknown = false, bool second = false)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        if (second) options.Parameters["health_move"] = new Record { Numbers = { ["month"] = 2 } };
        if (unknown) options.Parameters["qualification_transport"].Numbers["enabled"] = 0;
        if (storm) options.Parameters.Add("v5/weather/health", new Record {
            Text = { ["region"] = Coast, ["kind"] = "rain" },
            Numbers = { ["from"] = 18 * Hour, ["until"] = 20 * Hour, ["rain_per_hour"] = 3600 }
        });
        if (crowded) options.Parameters["building_assets"] = new Record { Numbers = { ["enabled"] = 1 } };
        // This controlled fixture supplies its own travel times.
        options.Parameters["v5/atlas"].Numbers["enabled"]=0;
        var opening = Geography.Create(options);
        opening.NaturePolicy.Numbers["base_death_rate_bp"] = death;
        opening.NaturePolicy.Numbers["hunger_death_rate_bp"] = 0;
        opening.NaturePolicy.Numbers["birth_rate_bp"] = 0;
        foreach (string id in new[] { From, To, Coast })
        {
            var r = opening.Regions[id];
            r.Numbers["dependent_share_bp"] = 0;
            r.Numbers["care_need_bp"] = id == From ? need : 0;
            r.Numbers["care_slots"] = slots ? 2 : 0;
            r.Numbers["medicine_care_slots"] = 0;
        }
        if (unknown)
        {
            opening.Regions[To].Numbers["dependent_share_bp"] = 10000;
            opening.Regions[To].Numbers["maturity_months"] = 1;
        }
        if (crowded) opening.Regions[From].Numbers["asset/housing/opening"] = 1;
        if (move) opening.Routes[From + ">" + To].TravelDays = 4;
        var rules = new DomainRule[] {
            new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new("history","history/1",History.Initial,History.Plan),
            new("polities","polities/2",Polities.Initial,Polities.Plan),
            new("economy","economy/1",Economy.Initial,move ? Order : Economy.Plan),
            new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        };
        return save == null ? new World(opening, options, rules) : World.Load(save, opening, options, rules);
    }

    static DomainPlan Order(MonthInput input)
    {
        var plan = new DomainPlan { State = input.State };
        if (input.Month == (input.Options.Parameters.TryGetValue("health_move", out var p) ? p.N("month") : 1))
            plan.Flows.Add(new FlowProposal { Kind = "migration", Origin = From, Destination = To,
                People = 2, Purpose = "household_move", Basis = "health_control", Route = { From + ">" + To } });
        return plan;
    }

    static void Main(string[] args)
    {
        if (args.Contains("old"))
        {
            foreach (string profile in new[] { Game.LegacyBaseline, Game.CurrentBaseline,
                Game.QualificationBaseline, Game.EmploymentBaseline })
            {
                var old = Game.OpenNew(new WorldOptions(), profile);
                foreach (int day in new[] { 1, 30, 61 })
                {
                    old.AdvanceTo(day);
                    Check(!old.State.Domains.ContainsKey(World.DayFrame), "Old profile acquired V5 history");
                    Console.WriteLine($"{profile} {day} {old.StateHash()}");
                }
            }
            return;
        }
        ExposureAndRecovery();
        Unattended();
        InTransit();
        UnknownAge();
        LightInTransit();
        Crowding();
        Deaths();
    }

    static Record Treatment(World w, string id) => w.ReadWorldDay().Rows["treatment/" + id];
    static Record Local(World w, string id) => w.ReadWorldDay().Rows["local/" + id];

    static void ExposureAndRecovery()
    {
        var w = Start(storm: true);
        var control = Start();
        w.AdvanceToSecond(21 * Hour - 1);
        Check(!w.ReadWorldTime().Rows.ContainsKey("health/" + Coast) &&
            !w.ReadWorldDay().Rows.ContainsKey("health/" + Coast), "Published a future exposure");
        w.AdvanceTo(1);
        control.AdvanceTo(1);
        var h = Health(w, Coast);
        Check(h.N("new_flood") > 0 && h.N("new_flood") == Local(w, Coast).N("flood_exposure_water") &&
            h.N("exposed") == h.N("adults") && h.N("onset") == 1 && h.N("waiting") == 1 &&
            Treatment(w, Coast).N("served") == 0 && Treatment(w, Coast).N("work_cap") == Treatment(control, Coast).N("work_cap") &&
            Health(control, Coast).N("onset") == 0 && Health(w, From).N("onset") == 0,
            "No observed exposure, same-day use, remote or unearned effect");
        w.AdvanceTo(2);
        control.AdvanceTo(2);
        Check(Health(w, Coast).N("new_flood") == 0 && Health(w, Coast).N("exposed") == 0 &&
            Health(w, Coast).N("household") == 1 && Treatment(w, Coast).N("work_cap") + 2 ==
            Treatment(control, Coast).N("work_cap") &&
            Local(w, Coast).N("eaten") == Local(control, Coast).N("eaten"), "Reused spill or caregiver");

        w.AdvanceTo(30);
        var fact = w.State.Batches[1].Facts["health"].Single(f => f.Subject == Coast);
        Check(fact.N("month_onset") == 1 && fact.N("month_household") == 29 &&
            fact.N("month_new_flood") == h.N("new_flood") && fact.N("month_completed") == 0 &&
            fact.N("waiting") == 1, "Lost or repeated an unfinished course");
        w.AdvanceToSecond(30L * Day + 16 * Hour);
        Check(w.ReadWorldTime().Rows["treatment/" + Coast].N("completed") == 1 &&
            w.ReadWorldTime().Rows["health/" + Coast].N("light") == 0, "Future release leaked at service close");
        var copy = Start(storm:true, save:w.Save());
        w.AdvanceTo(31);
        Check(Health(w, Coast).N("completed") == 1 && Health(w, Coast).N("rested") == 0 &&
            Health(w, Coast).N("light") == 1, "Completion also recovered by rest");
        for (int day = 32; day <= 34; day++)
        {
            w.AdvanceTo(day);
            var a = Local(w, Coast);
            Check(a.N("house_light_only") == 1 && a.N("house_waiting_present") == 0 &&
                a.N("house_care_pool") == a.N("house_full_limit") + 1 &&
                Treatment(w, Coast).N("work_cap") == a.N("house_full_limit"), "Full duty too soon");
        }
        long held = Treatment(w, Coast).N("work_cap");
        w.AdvanceTo(35);
        copy.AdvanceTo(35);
        Check(Treatment(w, Coast).N("work_cap") == held + 1 && w.StateHash() == copy.StateHash(),
            "Full duty did not reopen or restore diverged");
        Console.WriteLine($"PASS new flood {h.N("new_flood")}, D1 restriction, D31 completion, D32–34 light only, D35 full, restore");
    }

    static void Unattended()
    {
        var w = Start(storm: true, slots: false);
        w.AdvanceTo(60);
        var h = Health(w, Coast);
        var t = Treatment(w, Coast);
        Check(h.N("waiting") == 1 && h.N("month_unattended") == 30 &&
            h.N("month_rested") == 0 && t.N("month_served") == 0 && t.N("month_worker_days") == 0 &&
            t.N("month_completed") == 0 && t.N("month_issued") == 0, "Missing seat yielded a completion");
        w.AdvanceTo(61);
        h = Health(w, Coast);
        t = Treatment(w, Coast);
        Check(h.N("rested") == 1 && h.N("completed") == 0 && h.N("light") == 1 &&
            t.N("waiting") == 0 && t.N("progress") == 0 && t.N("supported") == 0,
            "Rest did not release a place, or created an attended receipt");
        w.AdvanceTo(64);
        long last = Treatment(w, Coast).N("work_cap");
        w.AdvanceTo(65);
        Check(Health(w, Coast).N("light") == 0 && Treatment(w, Coast).N("work_cap") == last + 1,
            "No return to full work without a slot");
        Console.WriteLine("PASS zero seats, 60 unassisted rest days, D61 rest discharge, D65 full, no false aid");
    }

    static Record Ticket(World w) => w.ReadWorldDay().Rows.Single(p =>
        p.Key.StartsWith("freight/", StringComparison.Ordinal) && p.Value.S("kind") == "migration").Value;

    static void InTransit()
    {
        var w = Start(move:true, need:10000);
        w.AdvanceTo(30);
        long shifts = Ticket(w).N("health_shifts");
        Check(Ticket(w).N("health_waiting") == 2 && shifts > 0 && Health(w, From).N("cases_out") == 2 &&
            Health(w, From).N("shifts_out") == shifts && Health(w, To).N("waiting") == 0,
            "Missing physical case transfer");
        w.AdvanceTo(33);
        Check(Health(w, To).N("waiting") == 0 && Ticket(w).N("health_shifts") == shifts,
            "Receiving or serving before handover");
        var copy = Start(move:true, need:10000, save:w.Save());
        w.AdvanceTo(34);
        var q = Treatment(w, To);
        Check(q.N("received") == 2 && q.N("received_shifts") == shifts && q.N("progress") == shifts &&
            q.N("served") == 0 && q.N("admitted") == 0 && Health(w, To).N("unattended") == 0,
            "Arrival fabricated a missed day, incidence or service");
        var visits = w.ReadWorldTime().Rows.Where(p => p.Key.StartsWith("treatment/" + To + "/")).ToArray();
        Check(visits.Sum(v => v.Value.N("people")) == 2 &&
            visits.All(v => v.Value.N("away_seconds") == 4L * Day), "Travel became local recovery time");
        w.AdvanceTo(35);
        Check(Treatment(w, To).N("received") == 0 && Treatment(w, To).N("served") == 2 &&
            Treatment(w, To).N("progress") == shifts + 2, "Repeated or lost progress after arrival");
        w.AdvanceTo(60);
        copy.AdvanceTo(60);
        Check(w.StateHash() == copy.StateHash() && Health(w, To).N("month_cases_in") == 2 &&
            Health(w, To).N("month_completed") == 0 && Health(w, To).N("month_rested") == 2 &&
            Health(w, To).N("month_rested_shifts") == shifts + Treatment(w, To).N("month_served") &&
            Health(w, To).N("waiting") == 0 && Health(w, To).N("light") == 0,
            "Cross-month service conservation or replay failed");
        Console.WriteLine($"PASS D30–34 carry 2 cases with {shifts} served shifts, no en-route credit, D35 resume, D60 balance");
    }

    static void UnknownAge()
    {
        var w = Start(move:true, need:10000, slots:false, unknown:true);
        w.AdvanceTo(34);
        Check(Health(w, To).N("provisional") == 2 && Treatment(w, To).N("received") == 0 &&
            Treatment(w, To).N("waiting") == 0, "Unverified arrivals took adult places");
        w.AdvanceTo(62);
        Check(Health(w, To).N("provisional") == 2 && Treatment(w, To).N("served") == 0,
            "Provisional residents disappeared or drew a service");
        var copy = Start(move:true, need:10000, slots:false, unknown:true, save:w.Save());
        w.AdvanceTo(63);
        Check(w.ReadWorldDay().Rows["vital/"+To].N("matured") == 2 &&
            Health(w, To).N("provisional") == 0 && Treatment(w, To).N("received") == 2 &&
            Treatment(w, To).N("waiting") == 2, "Did not release with the actual dependent cohort");
        w.AdvanceTo(65);
        copy.AdvanceTo(65);
        Check(Health(w, To).N("rested") == 2 && Health(w, To).N("light") == 2 &&
            w.StateHash() == copy.StateHash(), "Four days of travel became resident rest or prior rest vanished");
        Console.WriteLine("PASS unverified arrival D34 held through D62, D63 age confirmation, D65 rest with no travel credit");
    }

    static void LightInTransit()
    {
        var w = Start(move:true, need:45, second:true);
        w.AdvanceTo(60);
        var ticket = Ticket(w);
        Check(ticket.N("health_light") == 1 && ticket.N("health_waiting") == 1 &&
            Health(w, From).N("light_out") == 1 && Health(w, From).N("light") == 0,
            "Lost or duplicated a recovering passenger");
        w.AdvanceTo(64);
        Check(Health(w, To).N("light_in") == 1 && Health(w, To).N("light") == 1 &&
            Local(w, To).N("house_light_only") == 0, "Arrival backdated a light-only reservation");
        w.AdvanceTo(65);
        Check(Local(w, To).N("house_light_only") == 1 && Health(w, To).N("released") == 0,
            "Travel shortened recovery");
        w.AdvanceTo(66);
        Check(Local(w, To).N("house_light_only") == 1 && Health(w, To).N("released") == 1,
            "Host reset a partially rebuilt capacity");
        Console.WriteLine("PASS one pending and one recovering passenger, two remaining light days preserved");
    }

    static void Crowding()
    {
        var w = Start(crowded:true);
        w.AdvanceTo(3);
        var h = Health(w, From);
        Check(h.N("places") == 4 && h.N("sheltered") == 4 && h.N("crowded") == h.N("people") - 4 &&
            h.N("flood_share") == 0 && h.N("crowd_share") == h.N("exposed") &&
            h.N("month_onset") > 0 && Health(w, To).N("month_onset") == 0,
            "Ignored known shelter or invented loss for another site");
        Check(h.N("waiting_open") == h.N("household") + h.N("public") + h.N("unattended") &&
            h.N("household") == Local(w, From).N("house_care_hold") &&
            h.N("waiting") + h.N("light") + h.N("unrestricted") == h.N("closed_adults"),
            "Double use of a place, patient or worker");
        Console.WriteLine("PASS known shelter and local crowding, disjoint workers, patients and public relief");
    }

    static void Deaths()
    {
        var w = Start(death:10000, need:10000);
        w.AdvanceTo(3);
        var h = Health(w, From);
        var v = w.ReadWorldDay().Rows["vital/" + From];
        Check(h.N("cases_lost") > 0 && h.N("cases_lost") <= v.N("deaths") - v.N("dependent_deaths") &&
            h.N("adult_deaths") == v.N("deaths") && h.N("closed_adults") == w.State.Accounts[From].People &&
            h.N("month_onset") == h.N("month_cases_lost") + h.N("waiting") && h.N("released") == 0,
            "Deaths repeated, transferred or mistaken for recovery");
        Console.WriteLine("PASS losses reconcile only to actual adult deaths");
    }
}
