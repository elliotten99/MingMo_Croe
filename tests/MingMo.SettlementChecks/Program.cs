using MingMo.Core;
using MingMo.Core.Continuity;

internal static class SettlementChecks
{
    const string Id = "songjiang";
    const long Day = World.SecondsPerDay, Shift = 28800;
    static readonly string[] Places = { "rural", "market", "town" };
    static void Check(bool ok, string issue)
    {
        if (!ok) throw new InvalidOperationException(issue);
    }

    static Record District(DomainState view, string id = Id) =>
        view.Rows.TryGetValue("settlement/" + id, out var r) ? r :
            throw new InvalidOperationException("No persistent housing partition in " + id);
    static Record District(World w, string id = Id) => District(w.ReadWorldDay(), id);
    static Record Local(World w) => w.ReadWorldDay().Rows["local/" + Id];

    static void Balance(World w)
    {
        var frame = w.ReadWorldDay();
        var state = w.State;
        var sites = frame.Rows.Where(p => p.Key.StartsWith("settlement/", StringComparison.Ordinal));
        Check(sites.Count() == 19, "Need one partition per aggregate");
        long residents = 0, inbound = 0;
        foreach (var (key, row) in sites)
        {
            string id = key.Substring("settlement/".Length);
            var asset = state.Assets[id + "/housing"];
            long used = Places.Sum(p => row.N("occupied/" + p));
            long seats = Places.Sum(p => row.N("places/" + p));
            long unhoused = row.N("kin_hosted") + row.N("service_hosted") + row.N("uncovered");
            Check(row.N("people") == state.Accounts[id].People && row.N("day") == w.Day &&
                row.N("capacity") == seats && seats == asset.UsableCapacity && row.S("basis") == asset.Basis &&
                row.N("people") == used + unhoused && used == Math.Min(row.N("people"), seats) &&
                row.N("vacant") == seats - used && row.N("unplaced") == unhoused &&
                Places.All(p => row.N("occupied/" + p) >= 0 && row.N("occupied/" + p) <= row.N("places/" + p)),
                "People or places duplicated in " + id);
            Check(row.N("reserved") + row.N("available") + row.N("held") == row.N("vacant") &&
                row.N("incoming_wait") + row.N("reserved") == row.N("inbound"), "Housing offered twice");
            var local = frame.Rows["local/" + id];
            long shifts = local.N("prod_prep") + local.N("prod_farm") + local.N("prod_industry") +
                local.N("diet_workers") + local.N("public_today") + local.N("canal_today") +
                local.N("service_today") + local.N("moving_today");
            Check(shifts <= local.N("house_work_cap") && row.N("shift_days") * Shift ==
                row.N("person_seconds") + row.N("weather_seconds") + row.N("idle_seconds") &&
                row.N("person_seconds") == row.N("moves") * 2 * Shift + row.N("progress") + row.N("abandoned_seconds"),
                "Unreconciled move time in " + id);
            residents += used + unhoused;
            inbound += row.N("inbound");
        }
        Check(residents + inbound == w.Conservation().N("people"), "Passenger duplicated or omitted");
    }

    // Synthetic orders only. All freight, work, food, housing, weather,
    // migration, inspections and vital events run through World.
    static World Open(bool jobs = true, bool weather = false, bool consent = true, int passengers = 0,
        long? closeAt = null, string saved = null, bool damage = false, bool calls = false)
    {
        var o = Game.PrepareNewOptions(new WorldOptions { HistoryEnabled = false }, Game.WorldBaseline);
        o.Parameters["building_assets"] = new Record { Numbers = { ["enabled"] = 1 } };
        if (!consent) o.Parameters["v5/settlements"] = new Record { Numbers = { ["moves"] = 0 } };
        if (weather) o.Parameters["v5/weather/crossing"] = new Record {
            Text = { ["region"] = Id, ["kind"] = "gale" },
            Numbers = { ["from"] = (damage ? 67 : 37) * Day + 36017, ["until"] = (damage ? 87 : 38) * Day + 17 * 3600, ["rain_per_hour"] = 0 }
        };
        if (closeAt.HasValue) o.Parameters.Add("v5/closure/migration", new Record
            { Text = { ["corridor"] = "songjiang:suzhou" }, Numbers = { ["from"] = closeAt.Value, ["until"] = 60 * Day } });
        var opening = Geography.Create(o);
        foreach (var k in new[] { "base_death_rate_bp", "hunger_death_rate_bp", "birth_rate_bp" })
            opening.NaturePolicy.Numbers[k] = 0;
        if (calls || damage)
            foreach (var id in opening.Regions.Keys)
                o.Parameters["v5/trade/" + id] = new Record { Numbers = { ["spending_limit"] = 0 } };
        var site = opening.Regions[Id];
        site.Grain = 6000;
        opening.Regions["suzhou"].Grain = 6000;
        if (damage)
        {
            foreach (var family in new[] { "waterworks", "public_service", "granary" })
                site.Numbers["asset/" + family + "/exposure_bp"] = 0;
            site.Numbers["asset/housing/exposure_bp"] = 1000;
            site.Numbers["asset/housing/destroy_resistance_bp"] = 10000;
        }
        OpeningEvidence.Apply(opening);
        DomainPlan Market(MonthInput i)
        {
            var p = new DomainPlan { State = i.State };
            if (passengers > 0 && i.Month == 1)
                p.Flows.Add(new FlowProposal { Kind = "migration", Origin = "suzhou", Destination = Id,
                    Purpose = "household_move", Basis = "qa/family", People = passengers, Route = { "suzhou>songjiang" } });
            if (calls && i.Month <= 2)
                p.Signals.Add(new Signal { Sender = "region:suzhou", Recipient = "region:songjiang", Topic = "regional_offer",
                    Values = { Text = { ["region"] = "suzhou" }, Numbers = { ["as_of"] = i.Month, ["unit_price"] = 1, ["grain"] = 2 } } });
            if (calls && (i.Month == 3 || i.Month == 4))
            {
                var offer = i.Known.Values.Where(n => n.Topic == "regional_offer").OrderBy(n => n.SourceMonth).Last();
                p.Flows.Add(new FlowProposal { Kind = "trade", Origin = "suzhou", Destination = Id,
                    Purpose = "market", Basis = "offer", Authorization = offer.Id, Grain = 2, Silver = 2,
                    Route = { "suzhou>songjiang" } });
            }
            return damage ? Economy.Plan(i) : p;
        }
        DomainPlan Shop(MonthInput i)
        {
            var plan = Nonfarm.Plan(i);
            if (calls || damage) plan.Flows.RemoveAll(f => f.Kind == "fiber_trade");
            var request = plan.Facts.Single(x => x.Subject == Id && x.Topic == "nonfarm_labor_requested");
            request.Numbers["workers"] = plan.State.Rows[Id].Numbers["labor_requested"] = jobs && i.Month == (damage ? 2 : 1) ? 2 : 0;
            return plan;
        }
        DomainPlan Loss(MonthInput i)
        {
            var plan = History.Plan(i);
            if (damage && i.Month == 1) plan.Modifiers.Add(new Modifier { Key = "test/loss", Target = Id,
                Channel = "infrastructure_shock_bp", Source = "qa/physical", Value = 10000, StartMonth = 2, EndMonth = 2 });
            return plan;
        }
        var rules = new DomainRule[] {
            new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new("nonfarm","textiles/2",Nonfarm.Initial,Shop),
            new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new("history","history/1",History.Initial,Loss),
            new("polities","polities/2",Polities.Initial,Polities.Plan),
            new("economy","economy/1",Economy.Initial,Market),
            new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        };
        foreach (var rule in rules)
            rule.ImplementationId = SourceIdentity.Sha256 + $"/settlement-check/{jobs}/{passengers}/{damage}/{calls}";
        return saved == null ? new World(opening, o, rules) : World.Load(saved, opening, o, rules);
    }

    static void Work()
    {
        var w = Open(weather: true);
        var clear = Open();
        var no = Open(consent: false);
        var idle = Open(jobs: false);
        long town = District(w).N("occupied/town");
        foreach (var world in new[] { w, clear, no, idle }) world.AdvanceTo(37);
        Check(District(w).N("moves") == 0 && District(w).N("town_active") == 1 &&
            District(idle).N("town_active") == 0, "Unworked requests counted or no jobs after a week");
        w.CommitDayPhase(38, "P1", w.DayPhaseToken());
        Check(District(w.ReadWorldTime()).N("held") == 0, "Disclosed reservation before attendance");
        foreach (var world in new[] { w, clear }) world.AdvanceToSecond(37 * Day + 36016);
        var before = District(w.ReadWorldTime());
        var same = District(clear.ReadWorldTime());
        Check(before.N("progress") == 7216 && before.Numbers.SequenceEqual(same.Numbers) &&
            before.Text.SequenceEqual(same.Text), "Disclosed future interruption");
        w.AdvanceToSecond(37 * Day + 55800);
        var halfway = w.ReadWorldTime();
        Check(District(halfway).N("progress") == 7217 && District(halfway).N("held") == 1 &&
            District(halfway).N("open_seconds") == 23400 && District(halfway).N("observed_through") == 37 &&
            halfway.Rows["labour/" + Id].N("moving_seconds") == 7217, "Worked during storm or lost partial hour");
        var copy = Open(weather: true, saved: w.Save());
        foreach (var world in new[] { w, clear, no, idle }) world.AdvanceTo(38);
        Check(Local(w).N("moving_today") == 1 && Local(no).N("moving_today") == 0 &&
            Local(w).N("prod_farm") + 1 == Local(no).N("prod_farm") && District(no).S("decision") == "declined",
            "No actual opportunity cost or refusal");
        foreach (var world in new[] { w, clear, no, idle }) { world.AdvanceTo(39); Balance(world); }
        Check(District(clear).N("occupied/town") == town + 1 && District(idle).N("moves") == 0 &&
            District(w).N("progress") == 7217 && District(w).N("occupied/town") == town,
            "Failed to distinguish storm, opportunity and control");
        w.AdvanceToSecond(40 * Day + 15 * 3600 - 17);
        var finished = District(w.ReadWorldTime());
        Check(finished.N("progress") == 2 * Shift && finished.N("moves") == 0 &&
            finished.N("occupied/town") == town, "Unverified transfer before close");
        w.AdvanceTo(41);
        copy.AdvanceTo(41);
        Check(District(w).N("occupied/town") == town + 1 && District(w).N("moves") == 1 &&
            w.StateHash() == copy.StateHash(), "Interrupted work replay or final seat incorrect");
        Balance(w);
        Console.WriteLine("PASS two-shift transfer, interrupted at 7217 s, gale delay and worker displaced from farming");
    }

    static void Arrivals()
    {
        // Monthly orders hire at the close. A closure at that instant
        // blocks departure; a second later it strands an admitted party.
        const long departure = 30 * Day;
        var blocked = Open(passengers: 4, closeAt: departure);
        var w = Open(passengers: 4, closeAt: departure + 1);
        var opening = w.Conservation();
        long source = District(w, "suzhou").N("people");
        void Reconcile(World world, int left)
        {
            Balance(world);
            var total = world.Conservation();
            Check(District(world, "suzhou").N("people") == source - left &&
                total.N("people") == opening.N("people") && total.N("silver") == opening.N("silver") &&
                total.N("grain") + total.N("consumed") - total.N("produced") == opening.N("grain"),
                "Unbalanced migration at day " + world.Day);
        }
        long people = District(w).N("people");
        blocked.AdvanceTo(30);
        var denied = District(blocked);
        Check(denied.N("people") == people && denied.N("inbound") == 0 && denied.N("reserved") == 0 &&
            denied.N("available") == 3, "Closed origin accepted a booking");
        Reconcile(blocked, 0);
        w.AdvanceTo(30);
        var atPort = District(w);
        Check(atPort.N("inbound") == 3 && atPort.N("reserved") == 3 && atPort.N("available") == 0 &&
            atPort.N("people") == people, "Admission beyond three free seats or premature arrival");
        Reconcile(w, 3);
        w.AdvanceTo(38);
        Check(District(w).S("decision") == "reserved_or_full" && Local(w).N("moving_today") == 0,
            "Booked a local move over incoming claim");
        w.AdvanceTo(61);
        Reconcile(w, 3);
        Check(District(w).N("inbound") == 3 && District(w).N("arrived") == 0, "Closure ignored");
        var p1 = w.CommitDayPhase(62, "P1", w.DayPhaseToken());
        w = Open(passengers: 4, closeAt: departure + 1, saved: w.Save());
        w.CommitDayPhase(62, "P2", p1.ResultToken);
        string hash = w.StateHash();
        w.CommitDayPhase(62, "P2", p1.ResultToken);
        Check(w.StateHash() == hash && District(w).N("people") == people + 3 && District(w).N("arrived") == 3 &&
            District(w).N("reserved") == 0 && District(w).N("vacant") == 0, "Missing or duplicate household entry");
        Reconcile(w, 3);
        Console.WriteLine("PASS limited 4 requests to 3 pending seats, closed corridor, delayed arrival day 62 and P2 retry");
    }

    static void Damage()
    {
        var w = Open(weather: true, damage: true);
        // The month-two exposure is posted against stock on the next
        // asset opening. A refused move must not anticipate that loss.
        w.AdvanceTo(89);
        var before = District(w);
        Check(before.N("held") == 1 && before.N("progress") == Shift + 7217, "Missing collision");
        w.AdvanceTo(90);
        var after = District(w);
        var board = w.State.Domains["economy"].Rows["shelter/" + Id];
        Console.WriteLine($"D90 housing {before.N("people")} -> {after.N("people")} offline={after.N("offline")} temporary={after.N("kin_hosted")}/{board.N("kin_hosted")} moved={after.N("moves")} cancelled={after.N("abandoned_seconds")} held={after.N("held")} remaining={after.N("progress")}");
        Check(after.N("people") == before.N("people") && after.N("offline") > 3 &&
            after.N("kin_hosted") > 0 && after.N("kin_hosted") == board.N("kin_hosted") &&
            after.N("moves") == 0 && after.N("abandoned_seconds") == 2 * Shift &&
            after.N("held") == 0, "Premature move, refunded work or extra temporary beds");
        Balance(w);
        w.AdvanceTo(150);
        Check(District(w).N("kin_hosted") == 0, "Temporary hosting became permanent");
        Balance(w);
        Console.WriteLine($"PASS lost {after.N("offline")} places during handover, {after.N("kin_hosted")} temporary guests, expired at day 150");
    }

    static void Calls()
    {
        var w = Open(jobs: false, calls: true);
        w.AdvanceTo(91);
        long market = District(w).N("occupied/market");
        Check(District(w).N("trade_days") == 0, "A quotation or travelling load counted as a visit");
        w.AdvanceTo(92);
        Check(District(w).N("cargo") == 1 && District(w).N("grain_received") == 2 &&
            District(w).N("trade_days") == 1 &&
            District(w).N("market_active") == 0, "A single visit created a centre");
        w.AdvanceTo(122);
        Check(District(w).N("trade_days") == 2 && District(w).N("market_active") == 1 &&
            District(w).N("occupied/market") == market, "No repeat business or immediate relocation");
        w.AdvanceTo(124);
        Check(District(w).N("occupied/market") == market + 1, "No market entry after work");
        Balance(w);
        w.AdvanceTo(154);
        Check(District(w).N("market_active") == 0 && District(w).N("occupied/market") == market + 1 &&
            District(w).N("progress") == Shift, "Exit must pay for the first shift");
        w.AdvanceTo(155);
        Check(District(w).N("market_active") == 0 && District(w).N("occupied/market") == market &&
            District(w).N("entered/rural") > 0, "Missing decline after the last actual arrival");
        Balance(w);
        Console.WriteLine("PASS two separate grain deliveries on days 92 and 122, market relocation, later rural return");
    }

    static void Long()
    {
        var w = Game.Open(WholeWorld.Prepare(new WorldOptions()));
        var opening = w.Conservation();
        Balance(w);
        long old = 0, moves = 0;
        foreach (var day in new[] { 30, 60, 120, 180, 240, 300, 359, 360, 361, 390 })
        {
            w.AdvanceTo(day);
            Balance(w);
            var sites = w.ReadWorldDay().Rows.Where(p => p.Key.StartsWith("settlement/")).Select(p => p.Value).ToArray();
            long now = sites.Sum(r => Places.Sum(p => r.N("vacant_place_days/" + p)));
            Check(now >= old && now > 0 && sites.Sum(r => r.N("moves")) >= moves, "Reset across a calendar boundary");
            old = now;
            moves = sites.Sum(r => r.N("moves"));
            if (day == 360) w = Game.Restore(w.Save());
        }
        var total = w.Conservation();
        Check(moves > 0 && total.N("people") + total.N("deaths") - total.N("births") == opening.N("people") &&
            total.N("silver") == opening.N("silver") &&
            total.N("grain") + total.N("consumed") - total.N("produced") == opening.N("grain"),
            "Vacuous transfers, duplicated population or material imbalance");
        Console.WriteLine($"PASS ordinary 19-region WholeWorld through day 390, {moves} transfers, {old} vacant place-days, balanced people/grain/silver");
    }

    static void Switches()
    {
        var options = WholeWorld.Prepare(new WorldOptions());
        options.Parameters["v5/settlements"] = new Record { Numbers = { ["enabled"] = 0 } };
        foreach (var w in new[] { Game.Open(options), Game.OpenNew(new WorldOptions(), Game.WorldBaseline) })
        {
            w.AdvanceTo(1);
            Check(!w.ReadWorldTime().Rows.ContainsKey("settlement/" + Id) &&
                !Local(w).Numbers.ContainsKey("moving_today"), "Opt-out or unmeasured capacity invented local moves");
        }
        bool refused = false;
        try
        {
            var conflict = new WorldOptions();
            conflict.Parameters["v5/settlements"] = new Record { Numbers = { ["enabled"] = 1 } };
            Game.OpenNew(conflict, Game.WorldBaseline);
        }
        catch (ArgumentException) { refused = true; }
        Check(refused, "Explicit settlement experiment without assets");
        Console.WriteLine("PASS unmeasured or disabled housing, invalid switch combination");
    }

    static void Main(string[] args)
    {
        if (args.Length == 0 || args.Contains("switches")) Switches();
        if (args.Length == 0 || args.Contains("work")) Work();
        if (args.Length == 0 || args.Contains("arrivals")) Arrivals();
        if (args.Length == 0 || args.Contains("damage")) Damage();
        if (args.Length == 0 || args.Contains("calls")) Calls();
        if (args.Length == 0 || args.Contains("long")) Long();
    }
}
