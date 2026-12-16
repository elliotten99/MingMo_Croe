using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class VitalChecks
{
    const string Site = "suzhou";
    static void Check(bool pass, string why)
    {
        if (!pass) throw new InvalidOperationException(why);
    }

    // Real World with an explicitly synthetic rate stress, retaining the domain planners.
    static World Stress(int birth = 0, int death = 0, int hungry = 0, Action<Opening> configure = null,
        WorldOptions request = null)
    {
        var options = Game.PrepareNewOptions(request ?? new WorldOptions(), Game.WorldBaseline);
        var opening = Geography.Create(options);
        opening.NaturePolicy.Numbers["birth_rate_bp"] = birth;
        opening.NaturePolicy.Numbers["base_death_rate_bp"] = death;
        opening.NaturePolicy.Numbers["hunger_death_rate_bp"] = hungry;
        configure?.Invoke(opening);
        return new World(opening, options, new DomainRule[] {
            new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new("history","history/1",History.Initial,History.Plan),
            new("polities","polities/2",Polities.Initial,Polities.Plan),
            new("economy","economy/1",Economy.Initial,Economy.Plan),
            new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        });
    }

    static Record Vital(WorldState s, string region = Site) => s.Domains[World.DayFrame].Rows["vital/" + region];
    static Record Social(WorldState s, string region = Site) => s.Domains["environment"].Rows["social/" + region];

    static void FirstDay()
    {
        var w = Stress(death: 10000);
        var p1 = w.CommitDayPhase(1, "P1", w.DayPhaseToken());
        Check(w.State.Accounts[Site].People == 230 && w.State.Accounts[Site].Deaths == 0, "P1 wrote a death");
        w.CommitDayPhase(1, "P2", p1.ResultToken);
        var s = w.State;
        Check(s.Accounts[Site].Deaths == 7 && s.Accounts[Site].People == 223, "230 exposed / 30 must close seven today");
        Check(Vital(s).N("death_remainder") == 2000000000 && Vital(s).N("exposed") == 230,
            "lost exact fractional exposure");
        Check(Social(s).N("observed_people") == 223 && Social(s).N("seen_deaths") == 7,
            "social census held deceased residents");
        w.AdvanceTo(2);
        s = w.State;
        Check(s.Accounts[Site].Deaths == 15 && s.Accounts[Site].People == 215,
            "second day lost carry or counted deaths twice");
        Check(s.Domains[World.DayFrame].Rows["local/" + Site].N("house_work_cap") <=
            223 - Vital(s).N("dependents"), "dead worker filled a second day");
        Check(Vital(s).N("exposed") == 223, "previous deaths remained at risk");
    }

    static void Rations()
    {
        var hungry = Stress(hungry: 10000, configure: o => o.Regions[Site].Grain = 0);
        var fed = Stress(hungry: 10000);
        hungry.AdvanceTo(1);
        Check(hungry.State.Accounts[Site].Deaths == 0, "anticipated today's missing ration");
        hungry.AdvanceTo(2);
        fed.AdvanceTo(2);
        Check(hungry.State.Accounts[Site].Deaths > 0 && fed.State.Accounts[Site].Deaths == 0,
            "missed food did not change tomorrow's actual mortality");
    }

    static void Births()
    {
        var w = Stress(birth: 10000);
        w.AdvanceTo(1);
        var s = w.State;
        // 58 aggregate households can account for at most 116 paired adults.
        Check(s.Accounts[Site].Births == 3 && s.Accounts[Site].People == 233 &&
            Social(s).N("dependents") == 55, "family exposure or live cohort missing");
        w.AdvanceTo(2);
        Check(Vital(w.State).N("exposed") == 233 && Vital(w.State).N("eligible") < 116,
            "newborn exposed on birth day or no recovery interval");
        var children = Stress(birth: 10000, configure: o => o.Regions[Site].Numbers["dependent_share_bp"] = 10000);
        children.AdvanceTo(2);
        Check(children.State.Accounts[Site].Births == 0, "all-child group assigned births");
    }

    static void Boundary()
    {
        var w = Stress(birth: 1000, death: 1000);
        var atStart = w.State;
        for (int month = 1; month <= 2; month++)
        {
            long days = 0;
            var events = new List<(int Day, long Births, long Deaths)>();
            for (int day = month * 30 - 29; day <= month * 30; day++)
            {
                w.AdvanceTo(day);
                var now = w.State;
                var row = Vital(now);
                days += row.N("exposed");
                events.Add((day, row.N("births"), row.N("deaths")));
            }
            var s = w.State;
            var end = s.Accounts[Site];
            var start = atStart.Accounts[Site];
            var batch = s.Batches[month];
            var r = batch.Regions[Site];
            Check(r.Births == end.Births - start.Births && r.Deaths == end.Deaths - start.Deaths &&
                r.Births == events.Sum(e => e.Births) && r.Deaths == events.Sum(e => e.Deaths),
                "month repeated or replaced daily life changes");
            var facts = batch.Facts["environment"].Where(f => f.Subject == Site).ToArray();
            var audit = facts.Single(f => f.Topic == "resident_exposure_settled");
            Check(audit.N("month_exposed") == days && audit.N("month_days") == 30, "wrong person-days");
            Check(audit.N("month_initial_death_remainder") + 10000000L * days ==
                3000000000L * r.Deaths + audit.N("death_remainder"), "unreconciled exposure integral");
            var life = CommittedGroupLife.Read(batch, Site, s.FlowPools);
            foreach (var date in events)
                Check(life.Where(e => e.Day == date.Day && e.Kind == GroupLifeKind.Birth).Sum(e => e.People) == date.Births &&
                    life.Where(e => e.Day == date.Day && e.Kind == GroupLifeKind.CensusDeath).Sum(e => e.People) == date.Deaths,
                    "life reader redated a real event");
            Check(r.ResidentGroups.Values.Sum() == Social(s).N("observed_people") + Vital(s).N("outgoing") -
                Vital(s).N("incoming"), "qualification census ignored deaths or transfers");
            _ = w.ReadRegionPopulation(Site, month);
            atStart = s;
        }
    }

    static void ZeroAndAge()
    {
        var quiet = Stress();
        quiet.AdvanceTo(60);
        Check(quiet.State.Accounts.Values.All(a => a.Births == 0 && a.Deaths == 0), "invented a zero-rate event");
        var w = Stress(birth: 10000, configure: o => {
            var numbers = o.Regions[Site].Numbers;
            numbers["maturity_months"] = 1;
            numbers["dependent_share_bp"] = 0;
        });
        w.AdvanceTo(30);
        var s = w.State;
        Check(s.Accounts[Site].Births > 0 && Social(s).N("dependents") == s.Accounts[Site].Births,
            "rounded birth date down to prior month");
        w.AdvanceTo(31);
        Check(Vital(w.State).N("matured") == 0, "a January birth matured before February");
        w.AdvanceTo(32);
        Check(Vital(w.State).N("matured") == 3, "lost within-month age progress");
    }

    static WorldOptions Extreme(WorldOptions options = null)
    {
        options ??= new WorldOptions();
        options.Parameters["v5/vital/sole_food"] = new Record {
            Numbers = { ["enabled"] = 1 }, Text = { ["assumption"] = "synthetic_no_other_food" }
        };
        return options;
    }

    // This control compares uninterrupted staple deprivation and recovery
    // from a specific harvest. A neighbouring purchase would end it earlier.
    static WorldOptions IsolatedFood(bool severe = true)
    {
        var options = severe ? Extreme() : new WorldOptions();
        options.Parameters["economy"] = new Record { Numbers = { ["trade_enabled"] = 0 } };
        return options;
    }

    static void ProlongedShortage()
    {
        var normal = Stress(hungry: 65, request: IsolatedFood(false), configure: o => o.Regions[Site].Grain = 0);
        normal.AdvanceTo(25);
        Check(Vital(normal.State).N("death_rate_units") == 650000 && normal.State.Accounts[Site].Deaths == 1,
            "an aggregate staple gap silently became an assumption of no other food");
        var interrupted = Stress(hungry: 65, request: IsolatedFood(), configure: o => o.Regions[Site].Grain = 20);
        var sustained = Stress(hungry: 65, request: IsolatedFood(), configure: o => o.Regions[Site].Grain = 0);
        var quiet = Stress(request: IsolatedFood(), configure: o => o.Regions[Site].Grain = 0);
        interrupted.AdvanceTo(25);
        sustained.AdvanceTo(25);
        quiet.AdvanceTo(25);
        Check(quiet.State.Accounts[Site].Deaths == 0, "zero hunger risk caused famine deaths");
        Check(sustained.State.Accounts[Site].Deaths > interrupted.State.Accounts[Site].Deaths,
            "identical losses despite prolonged starvation");
        var empty = Stress(hungry: 10000, request: IsolatedFood(), configure: o => o.Regions[Site].Grain = 0);
        empty.AdvanceTo(29);
        Check(empty.State.Accounts[Site].People == 0 && empty.State.Accounts[Site].Deaths == 230,
            "severe synthetic mortality failed to exhaust a resident cohort exactly once");
        empty.AdvanceTo(31);
        Check(empty.State.Accounts[Site].Deaths == 230 && Vital(empty.State).N("deaths") == 0,
            "empty area created a further casualty");
    }

    static void Recovery()
    {
        // Early harvest with real work and land. Food recovered on day 30
        // can first affect the day-31 ration and the day-32 risk.
        var w = Stress(hungry: 65, request: IsolatedFood(), configure: o => {
            var site = o.Regions[Site];
            site.Grain = 20;
            site.HarvestMonths.Add(1);
            site.YieldByMonthBp[0] = 10000;
        });
        w.AdvanceTo(31);
        var s = w.State;
        var ration = w.ReadDailyHouseholdRation(Site);
        Check(s.Batches[1].Regions[Site].Produced > 0 && ration.N("need") > 0 && ration.N("shortfall") == 0,
            "recovery control failed to feed residents");
        var peak = Vital(s).N("death_rate_units");
        w.AdvanceTo(32);
        var first = Vital(w.State).N("death_rate_units");
        w.AdvanceTo(45);
        var later = Vital(w.State).N("death_rate_units");
        Check(peak > first && first > later && first > 0, "recovery ignored nutritional debt or cleared it at once");
    }

    static void Duration(bool extreme)
    {
        var options = new WorldOptions { StartYear = 1627, HistoryEnabled = true, Shock = true };
        options.Parameters["panel/huai_v1"] = new Record { Numbers = { ["through_year"] = 1628, ["stored"] = 0 } };
        var w = Game.OpenNew(extreme ? Extreme(options) : options, Game.WorldBaseline);
        var original = w.State.Accounts.Values.Sum(a => a.People);
        for (int m = 1; m <= 24; m++)
        {
            w.AdvanceTo(30 * m);
            var totals = w.Conservation();
            Check(totals.N("people") + totals.N("deaths") - totals.N("births") == original,
                "world population not conserved during prolonged shortage");
            Console.WriteLine($"M{m} people={totals.N("people")} births={totals.N("births")} deaths={totals.N("deaths")}");
        }
        w.AdvanceTo(721);
        Check(Game.Restore(w.Save()).StateHash() == w.StateHash(), "failed to reload long exposure");
    }

    static void Identity()
    {
        var request = new WorldOptions();
        request.Parameters["qualification_transport"] = new Record { Numbers = { ["enabled"] = 0 } };
        request.Parameters[World.SyntheticResidentCoveragePrefix + "slot"] = new Record {
            Text = { ["source"] = "synthetic_opening", ["household"] = "family", ["region"] = Site,
                ["presence"] = "opening", ["contact"] = "local" },
            Numbers = { ["slot"] = 0 }
        };
        var w = Stress(death: 1000, request: request);
        w.AdvanceTo(1);
        w.ChangeResidentCoverage("slot", "bind", 1, 0, true);
        w.AdvanceTo(2);
        Check(w.ReadResidentCoverage("slot").S("authority") == "residence_unresolved",
            "anonymous loss assigned a named casualty or left the identity free to act");
        w.AdvanceTo(3);
        Check(w.ReadDetailedResidentRation("slot") == null, "unresolved resident claimed a new meal");
    }

    static void Membership()
    {
        var composition = new Record { Numbers = { ["enabled"] = 1 } };
        foreach (var id in Geography.Create(new WorldOptions()).Regions.Keys)
            composition.Numbers["initial_clerical/" + id] = 3;
        var request = new WorldOptions();
        request.Parameters.Add("population_composition", composition);
        var w = Stress(death: 10000, request: request);
        w.AdvanceTo(30);
        var b = w.State.Batches[1];
        var groups = b.Regions[Site].ResidentGroups;
        var mortality = b.Facts["environment"].Single(f => f.Subject == Site && f.Topic == "resident_mortality_settled");
        Check(groups["clerical"] + mortality.N("deaths/clerical") == 3 &&
            groups["other_qualified"] + mortality.N("deaths/other_qualified") == 23,
            "death did not withdraw the same certified group exactly once");
        Check(groups.Keys.Sum(k => mortality.N("deaths/" + k)) == b.Regions[Site].Deaths,
            "group exits exceeded the common census");

        var one = Stress(birth: 10000, death: 10000, configure: opening => opening.Regions[Site].People = 1);
        one.AdvanceTo(29);
        Check(one.State.Accounts[Site].People == 1 && one.State.Accounts[Site].Births == 0,
            "one resident formed a pair or was rounded out too early");
        one.AdvanceTo(31);
        Check(one.State.Accounts[Site].People == 0 && one.State.Accounts[Site].Deaths == 1 &&
            one.State.Accounts[Site].AbleWorkers == 0 && Vital(one.State).N("exposed") == 0,
            "empty census supplied workers or risk");

        var young = Stress(birth: 10000, configure: o => {
            var numbers = o.Regions[Site].Numbers;
            numbers["maturity_months"] = 1;
            numbers["dependent_share_bp"] = 10000;
        });
        young.AdvanceTo(31);
        var s = young.State;
        Check(Social(s).N("pending_adults") > 0 && Vital(s).N("eligible") == 0 && s.Accounts[Site].Births == 0,
            "maturity alone proved household formation");
    }

    static void Replay()
    {
        var w = Game.OpenNew(new WorldOptions(), Game.WorldBaseline);
        w.AdvanceTo(117);
        var p1 = w.CommitDayPhase(118, "P1", w.DayPhaseToken());
        var restored = Game.Restore(w.Save());
        var p2 = restored.CommitDayPhase(118, "P2", p1.ResultToken);
        Check(restored.CommitDayPhase(118, "P2", p1.ResultToken).ResultToken == p2.ResultToken,
            "resubmission repeated a life event");
        w.AdvanceTo(125);
        restored.AdvanceTo(125);
        Check(w.StateHash() == restored.StateHash(), "checkpoint lost age, status, exposure carry or event history");
    }

    static void Migration()
    {
        var w = Game.OpenNew(new WorldOptions(), Game.WorldBaseline);
        long original = w.State.Accounts.Values.Sum(a => a.People);
        w.AdvanceTo(300);
        var s = w.State;
        long travelling = s.FlowPools.Values.Where(p => p.Status == "in_transit").Sum(p => p.People);
        Check(s.Accounts.Values.Sum(a => a.People - a.Births + a.Deaths) + travelling == original,
            "world residents plus travellers not conserved");
        var trips = s.FlowPools.Values.Where(p => p.Kind == "migration").ToArray();
        Check(trips.Any(p => p.Status == "settled"), "test did not reach physical migration");
        foreach (var region in s.Jurisdictions.Keys)
        {
            var a = s.Accounts[region];
            Check(a.MigrationOut == trips.Where(p => p.Origin == region).Sum(p => p.People) &&
                a.MigrationIn == trips.Where(p => p.Destination == region && p.Status == "settled").Sum(p => p.People),
                "invalid transfer counter");
            var social = Social(s, region);
            Check(social.N("observed_people") == a.People && social.N("qualified") == a.QualifiedWorkers &&
                social.N("seen_migration_out") == a.MigrationOut && social.N("seen_migration_in") == a.MigrationIn,
                "the living census diverged from physical movements");
            for (int m = 1; m <= s.Month; m++)
            {
                var batch = s.Batches[m];
                var events = CommittedGroupLife.Read(batch, region, s.FlowPools);
                long moved = events.Sum(e => e.Kind == GroupLifeKind.Departure || e.Kind == GroupLifeKind.CensusDeath
                    ? -e.People : e.Kind == GroupLifeKind.Birth || e.Kind == GroupLifeKind.Arrival ? e.People : 0);
                long next = m == s.Month ? a.People : s.Batches[m + 1].OpeningBalances[region].People;
                Check(batch.OpeningBalances[region].People + moved == next, "broken population continuity between reports");
                _ = w.ReadRegionPopulation(region, m);
            }
        }
        // Detached counterfactual: compare identical settled tickets at
        // the day just before a loss and at the day of that loss.
        var landed = trips.First(t => t.Status == "settled");
        var receipt = s.Batches[landed.SettledMonth];
        var incoming = receipt.SettledFlows.Select(id => s.FlowPools[id]).Where(t => t.Kind == "migration");
        receipt.Facts["freight"] = incoming.Select(t => new Fact { Topic = "freight_progress",
            Subject = t.Destination, Basis = t.Id, Numbers = { ["arrived_day"] = receipt.CutoffExclusive } }).ToList();
        var route = receipt.Facts["freight"].Single(f => f.Basis == landed.Id);
        var atClose = ResidentArrivalPresence.Read(s, landed.Id, receipt.Month);
        Check(atClose.Lower == landed.People, "a loss before arrival removed an absent person");
        route.Numbers["arrived_day"] = receipt.CutoffExclusive - 2;
        receipt.Facts["environment"].Add(new Fact { Topic = "resident_vital_day", Subject = landed.Destination,
            Numbers = { ["day"] = receipt.CutoffExclusive - 1, ["deaths"] = 1, ["exposed"] = 100 } });
        var before = ResidentArrivalPresence.Read(s, landed.Id, receipt.Month);
        Check(before.Lower < atClose.Lower, "ignored a mortality exposure after the physical arrival");
        Console.WriteLine($"PASS ten months, {trips.Length} trips, {travelling} still travelling");
    }

    static void Main(string[] args)
    {
        if (args.Length > 0)
        {
            if (args[0] == "migration") Migration();
            else if (args[0] == "starvation") ProlongedShortage();
            else if (args[0] == "recovery") Recovery();
            else if (args[0] == "duration") Duration(false);
            else if (args[0] == "duration-extreme") Duration(true);
            else if (args[0] == "identity") Identity();
            else if (args[0] == "membership") Membership();
            else if (args[0] == "age") ZeroAndAge();
            else if (args[0] == "replay") Replay();
            else throw new ArgumentException();
            return;
        }
        FirstDay();
        Rations();
        Births();
        Boundary();
        ZeroAndAge();
        ProlongedShortage();
        Recovery();
        Identity();
        Membership();
        Replay();
        Migration();
        Console.WriteLine("PASS day exposure, carry, mortality, families and closed rations");
    }
}
