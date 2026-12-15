using MingMo.Core;

internal static class WarningChecks
{
    const string Source = "sichuan", Target = "middle_yangtze";
    const long Day = World.SecondsPerDay, Hour = 3600;
    const string Bag = "warning/post/1/" + Source + "/" + Target;
    const string Work = "warning/work/" + Target;

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static Record Row(World w, string key) => w.ReadWorldDay().Rows[key];
    static Record Health(World w) => Row(w, "health/" + Target);
    static Record Local(World w) => Row(w, "local/" + Target);
    static Record Places(World w) => Row(w, "settlement/" + Target);

    // Synthetic stress case. One day journey, one outdoor shift per refuge,
    // and a later local rain pulse independent of the upstream observation.
    static World Open(bool enabled = true, bool late = false, bool rain = true, bool stopped = false,
        int spare = 160, int start = 1, int inbound = 0, string save = null, bool upstream = true, bool crew = true, bool road = true)
    {
        var o = Game.PrepareNewOptions(new WorldOptions { HistoryEnabled = false }, Game.WorldBaseline);
        o.Parameters["building_assets"] = new Record { Numbers = { ["enabled"] = 1 } };
        if (!enabled) o.Parameters["v5/warning"] = new Record { Numbers = { ["enabled"] = 0 } };
        void Pulse(string id, long at, long duration, long rate)
        {
            o.Parameters["v5/weather/" + id + rate] = new Record {
                Text = { ["region"] = id, ["kind"] = rate > 0 ? "rain" : "gale" },
                Numbers = { ["from"] = at, ["until"] = at + duration, ["rain_per_hour"] = rate } };
        }
        if (upstream) Pulse(Source, (start - 1) * Day + 18 * Hour, Hour, 3600);
        if (rain) Pulse(Target, (start + 2) * Day + 18 * Hour, Hour, 3600);
        if (stopped) Pulse(Target, (start + 1) * Day + 16 * Hour, 1, 0);
        if (late) o.Parameters["v5/closure/late"] = new Record {
            Text = { ["corridor"] = Target + ":" + Source },
            Numbers = { ["from"] = start * Day + 1, ["until"] = (start + 1) * Day + 1 } };
        if (!road) o.BlockedRoutes.AddRange(new[] { Source + ">xian", Source + ">southwest", Source + ">" + Target });
        // This controlled fixture supplies its own travel times.
        o.Parameters["v5/atlas"].Numbers["enabled"]=0;
        var opening = Geography.Create(o);
        opening.Routes[Source + ">" + Target].TravelDays = 1;
        foreach (string key in new[] { "base_death_rate_bp", "hunger_death_rate_bp", "birth_rate_bp" })
            opening.NaturePolicy.Numbers[key] = 0;
        var site = opening.Regions[Target];
        site.Numbers["asset/housing/opening"] = (site.People + spare) / 4;
        site.Numbers["dependent_share_bp"] = crew ? 0 : 10000;
        site.Numbers["care_need_bp"] = 0;
        OpeningEvidence.Apply(opening);
        DomainPlan Market(MonthInput i)
        {
            var plan = new DomainPlan { State = i.State };
            if (inbound > 0 && i.Month == 1)
                plan.Flows.Add(new FlowProposal { Kind = "migration", Origin = "nanjing", Destination = Target,
                    Purpose = "household_move", Basis = "qa/warning", People = inbound, Route = { "nanjing>" + Target } });
            return plan;
        }
        var rules = new DomainRule[] {
            new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new("history","history/1",History.Initial,History.Plan),
            new("polities","polities/2",Polities.Initial,Polities.Plan),
            new("economy","economy/1",Economy.Initial,Market),
            new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        };
        foreach (var r in rules) r.ImplementationId = SourceIdentity.Sha256 + "/warning-check/" + inbound;
        return save == null ? new World(opening, o, rules) : World.Load(save, opening, o, rules);
    }

    static void Main()
    {
        var w = Open();
        var initial = w.Conservation();
        w.AdvanceToSecond(21 * Hour - 1);
        Check(!w.ReadWorldTime().Rows.ContainsKey(Bag), "Future upstream spill visible");
        w.AdvanceTo(1);
        Check(w.ReadWorldDay().Rows.ContainsKey(Bag), "No notice for observed upstream overflow");
        var bag = Row(w, Bag);
        Check(bag.N("spill") == Row(w, "health/" + Source).N("new_flood") && bag.N("spill") > 0 &&
            bag.N("observed_at") == 21 * Hour && bag.N("sent_at") == Day &&
            bag.N("delivered_at") == 0 && !w.ReadWorldDay().Rows.ContainsKey(Work), "Unobserved or immediate warning");
        w.AdvanceToSecond(2 * Day - 1);
        Check(w.ReadWorldTime().Rows[Bag].N("remaining") == 1, "Postal clock");
        var restored = Open(save:w.Save());
        w.AdvanceTo(2);
        Check(Row(w, Bag).N("delivered_at") == 2 * Day && !w.ReadWorldDay().Rows.ContainsKey(Work), "Early response");
        w.AdvanceToSecond(2 * Day + 17 * Hour - 1);
        var clock = w.ReadWorldTime().Rows;
        var progress = clock[Work];
        long crew = progress.N("workers");
        Check(crew > 0 && progress.N("worked") == crew * (8 * Hour - 1) && progress.N("finished_at") == 0 &&
            clock["settlement/" + Target].N("warning_preparing") == crew &&
            clock["labour/" + Target].N("warning_workers") == crew, "Place, personnel or unfinished second lost");
        var partial = Open(save:w.Save());
        w.AdvanceTo(3);
        Check(Row(w, Work).N("finished_at") == 2 * Day + 17 * Hour && Places(w).N("warning_held") == crew &&
            Places(w).N("available") + Places(w).N("reserved") + Places(w).N("held") + crew == Places(w).N("vacant"),
            "Places held twice");
        var held = Open(save:w.Save());
        w.AdvanceTo(4);
        var late = Open(late:true);
        var silent = Open(enabled:false);
        var blocked = Open(stopped:true);
        var falseAlarm = Open(rain:false);
        var full = Open(spare:0);
        var absent = Open(upstream:false);
        foreach (var branch in new[] { late, silent, blocked, falseAlarm, full, absent }) branch.AdvanceTo(3);
        Check(Row(late, Bag).N("stopped") == Day && Row(late, Bag).N("delivered_at") == 3 * Day &&
            !silent.ReadWorldDay().Rows.ContainsKey(Bag) && !absent.ReadWorldDay().Rows.ContainsKey(Bag),
            "Late or absent observation");
        Check(Row(blocked, Work).N("stopped") == crew && Places(blocked).N("warning_held") == 0 &&
            Row(full, Work).N("workers") == 0, "Free protection");
        Check(Local(silent).N("prod_farm") - Local(falseAlarm).N("prod_farm") == crew &&
            Places(falseAlarm).N("warning_held") == crew, "No opportunity cost on a false alarm");
        foreach (var branch in new[] { late, silent, blocked, falseAlarm, full, absent }) branch.AdvanceTo(4);
        var h = Health(w);
        Check(h.N("new_flood") == Health(silent).N("new_flood") && h.N("new_flood") > 0 &&
            h.N("exposed") + crew == Health(silent).N("exposed") && h.N("onset") < Health(silent).N("onset") &&
            Health(falseAlarm).N("exposed") == 0 && Places(w).N("warning_held") == 0, "Wrong contact window or health debit");
        foreach (var branch in new[] { late, blocked, full, absent })
            Check(Health(branch).N("exposed") == Health(silent).N("exposed"), "Retroactive or unearned protection");
        Check(w.State.Domains["environment"].Rows["water_totals"].Numbers.SequenceEqual(
            silent.State.Domains["environment"].Rows["water_totals"].Numbers), "Water changed by notification");
        Console.WriteLine($"PASS spill={bag.N("spill")}, workers={crew}, exposed={h.N("exposed")}/{Health(silent).N("exposed")}, onset={h.N("onset")}/{Health(silent).N("onset")}");
        w.AdvanceTo(5);
        late.AdvanceTo(5);
        Check(Health(late).N("new_flood") == 0 && Health(late).N("waiting") > Health(w).N("waiting"), "Late reversal");
        foreach (var branch in new[] { restored, partial, held })
        {
            branch.AdvanceTo(5);
            Check(w.StateHash() == branch.StateHash(), "Checkpoint changed warning");
        }
        var total = w.Conservation();
        Check(total.N("people") == initial.N("people") &&
            total.N("grain") + total.N("consumed") - total.N("produced") == initial.N("grain"), "People or grain imbalance");
        Console.WriteLine("PASS late, silent, no witness, false alarm, one second lost, no room, conservation and three restores");
        var unstaffed = Open(crew:false);
        unstaffed.AdvanceTo(3);
        Check(Row(unstaffed, Work).S("decision") == "no_crew" && Places(unstaffed).N("warning_held") == 0,
            "Invented a worker");
        var disconnected = Open(road:false);
        disconnected.AdvanceTo(1);
        Check(Row(disconnected, Bag).S("state") == "undeliverable", "Teleported mail");
        disconnected.AdvanceTo(4);
        Check(Health(disconnected).N("exposed") == Health(silent).N("exposed"), "Protected with no road");
        Console.WriteLine("PASS no crew and no road");
        var cut = Open(start:28, spare:4, inbound:4);
        cut.AdvanceTo(30);
        Check(Row(cut, Work).N("workers") > 0 && Places(cut).N("reserved") == 4 &&
            Places(cut).N("warning_held") == 0, "Inbound reservation not honoured at handover");
        var reload = Open(start:28, spare:4, inbound:4, save:cut.Save());
        cut.AdvanceTo(31);
        reload.AdvanceTo(31);
        Check(Health(cut).N("exposed") == Health(cut).N("eligible") && Health(cut).N("exposed") > 0 &&
            cut.StateHash() == reload.StateHash(), "Lost occupied places or cross-month replay");
        Console.WriteLine("PASS D30 inbound priority, D31 exposure and restore");
    }
}
