using MingMo.Core;
using MingMo.Core.Continuity;

internal static class Program
{
    private const string Id = "jianghuai";
    private static readonly WorldOptions Options = Game.PrepareNewOptions(new WorldOptions {StartYear=1627},Game.WorldBaseline);
    private static readonly Opening Opening = Geography.Create(Options);
    private static int count;

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        count++;
    }

    private static Record Propose(WorldState closed, long need, long eaten)
    {
        var frame = new DomainState();
        foreach (var id in Opening.Regions.Keys)
        {
            var local = frame.Row("local/" + id);
            local.Numbers["day"] = closed.Day + 1;
            local.Numbers["opened_people"] = closed.Accounts[id].People;
            local.Numbers["need"] = need;
            local.Numbers["eaten"] = eaten;
        }
        HouseholdClock.Plan(closed.Day+1,Opening,Options,closed,frame);
        closed.Day++;
        closed.Domains[World.DayFrame] = frame;
        return frame.Rows["local/"+Id];
    }

    private static Record Partial(long eaten)
    {
        var state = Game.Open(Options).State;
        var old = state.Domains[World.DayFrame].Rows["local/"+Id];
        old.Numbers["house_health_load"] = 10000;
        old.Numbers["house_debt_milli"] = 30000;
        var spent = Propose(state,2,eaten);
        Check(spent.N("house_work_cap") == 0 && spent.N("house_light_fit") == 0,
            "thirty prior missed rations disable strenuous and light work before this issue");
        return Propose(state,2,0);
    }

    private static void Exposure()
    {
        var empty = Partial(0);
        var full = Partial(2);
        var partial = Partial(1);
        Check(partial.N("house_full_fit") > 0, "fresh partial rations disappear behind a regional average");
        Check(empty.N("house_full_fit") == 0 && full.N("house_full_fit") > partial.N("house_full_fit") &&
            partial.N("house_full_fit") <= partial.N("house_light_fit"), "actual ration limits recovery");
        Check(partial.N("house_debt_milli") == 29750 && full.N("house_debt_milli") == 29500 &&
            partial.N("house_adult_fed_min") == 69 && partial.N("house_adult_fed_max") == 138,
            "partial cover or outstanding hardship miscounted");
        Check(partial.Numbers.Where(p => p.Key.StartsWith("nutrition/",StringComparison.Ordinal))
            .Sum(p=>p.Value) == Opening.Regions[Id].People, "cohort split changed population");

        var state = Game.Open(Options).State;
        for (int i=0;i<12;i++) Propose(state,2,0);
        var first = Propose(state,2,2);
        var resting = Propose(state,0,0);
        var zero = Propose(state,2,2);
        Check(first.N("house_debt_milli") == 12000 && resting.N("house_debt_milli") == 11500 &&
            zero.N("house_debt_milli") == 11500, "a day without demand fabricated recovery");
        var well = Game.Open(Options).State;
        Propose(well,2,0);
        var once = Propose(well,2,2);
        Check(once.N("house_full_fit") > first.N("house_full_fit") && once.N("house_debt_milli") == 1000,
            "same meal erases history or a missed day causes instant disability");
        Console.WriteLine($"PASS half-ration after exhaustion full shifts none={empty.N("house_full_fit")} partial={partial.N("house_full_fit")} full={full.N("house_full_fit")}");
    }

    private static void Panel(int through)
    {
        var world = Game.Open(Options);
        var before = world.Conservation();
        for (int day=1;day<=through;day++)
        {
            world.AdvanceTo(day);
            if (day%30 != 0) continue;
            var frame = world.ReadWorldDay();
            var local = Opening.Regions.Keys.Select(id => frame.Rows["local/"+id]).ToArray();
            var a = frame.Rows["local/"+Id];
            var totals = world.Conservation();
            Check(totals.N("grain")+totals.N("consumed")-totals.N("produced")==before.N("grain") &&
                totals.N("silver")==before.N("silver") &&
                totals.N("people")+totals.N("deaths")-totals.N("births")==before.N("people"), "real custody");
            Console.WriteLine($"D{day} no_work={local.Count(l=>l.N("house_work_cap")==0)} no_light={local.Count(l=>l.N("house_light_fit")==0)} never_fed_30={local.Count(l=>l.N("house_no_food_streak")>=30)} cap={local.Sum(l=>l.N("house_work_cap"))} huai_debt={a.N("house_debt_milli")} huai_meal={a.N("eaten")}/{a.N("need")} huai_work={a.N("house_work_cap")} huai_sick={a.N("house_care_gap")} total_grain={totals.N("grain")} made={totals.N("produced")}");
        }
    }

    private static IEnumerable<DomainRule> Rules()
    {
        yield return new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan);
        yield return new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan);
        yield return new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan);
        yield return new DomainRule("history","history/1",History.Initial,History.Plan);
        yield return new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan);
        yield return new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan);
        yield return new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan);
    }

    private static void PhysicalIssue()
    {
        // Reallocate finite opening stock; no artificial issue or unpaid meal.
        var opening = Geography.Create(Options);
        var site = opening.Regions[Id];
        opening.Regions["middle_yangtze"].Grain += site.Grain - 2;
        site.Grain = 2;
        var w = new World(opening,Options,Rules());
        w.AdvanceTo(1);
        Check(w.ReadDailyHouseholdRation(Id).N("consumed") == 1, "missing first real issue");
        w.AdvanceToSecond(2L*World.SecondsPerDay-1);
        var copy = World.Load(w.Save(),opening,Options,Rules());
        Check(copy.ReadWorldDay().Rows["local/"+Id].N("nutrition_debt_total") == 0,
            "unfinished day advanced the nutrition clock");
        w.AdvanceTo(2);
        var second = w.ReadWorldDay().Rows["local/"+Id];
        Check(second.N("need") == 2 && second.N("eaten") == 1 && second.N("closing_grain") == 0 &&
            second.N("nutrition_covered") == 138 && second.N("nutrition_debt_total") == 138000 &&
            second.N("house_debt_milli") == 0, "one of two physical units did not split the exposed cohort");
        w.AdvanceTo(3);
        var third = w.ReadWorldDay().Rows["local/"+Id];
        Check(third.N("house_debt_milli") == 500 && third.N("nutrition_open_debt") == 138000,
            "a partial meal must first affect the next read cut");
        w.AdvanceTo(33);
        copy.AdvanceTo(33);
        Check(w.StateHash() == copy.StateHash(), "midday resume changed coverage, custody or exposure");
        Console.WriteLine("PASS physical partial issue and restore");
    }

    // Recount the prior close. A day's debt is tolerated, then each excess
    // milli-day costs a fraction of a shift. Round once across all adults.
    private static void CheckRoster(Record prior, Record today)
    {
        const long span = 29000;
        long adults = 0, lightLoss = 0, fullLoss = 0;
        foreach (var (key, count) in prior.Numbers)
        {
            const string prefix = "nutrition/";
            if (!key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            char kind = key[prefix.Length];
            if (kind == 'c') continue;
            Check(kind is 'a' or 'f', "unrecognized adult stratum");
            long debt = long.Parse(key.AsSpan(prefix.Length + 1), System.Globalization.CultureInfo.InvariantCulture);
            long excess = Math.Max(0, debt - 1000);
            adults += count;
            lightLoss += count * Math.Min(span, excess);
            fullLoss += count * Math.Min(span, kind == 'f' ? excess : 2 * excess);
        }
        long Fit(long loss) => adults - (loss + span - 1) / span;
        Check(adults == prior.N("nutrition_adults"), "closed adult strata disagree with census");
        Check(today.N("house_light_fit") == Fit(lightLoss), "light roster ignored prior adult strata");
        Check(today.N("house_full_fit") == Fit(fullLoss), "full roster ignored prior adult support");
    }

    private static void Maturity()
    {
        MaturityArm(false);
        MaturityArm(true);
    }

    private static void MaturityArm(bool supplied)
    {
        const string id = "suzhou";
        var opening = Geography.Create(Options);
        opening.NaturePolicy.Numbers["birth_rate_bp"] = 10000;
        opening.NaturePolicy.Numbers["base_death_rate_bp"] = 0;
        opening.NaturePolicy.Numbers["hunger_death_rate_bp"] = 0;
        opening.Regions[id].Numbers["maturity_months"] = 1;
        opening.Regions[id].Numbers["dependent_share_bp"] = 0;
        if (supplied)
        {
            const int extra = 100;
            var donor = opening.Regions["middle_yangtze"];
            long total = opening.Regions.Values.Sum(r => r.Grain);
            Check(donor.Grain >= extra, "maturity control lacks grain to reallocate");
            donor.Grain -= extra;
            opening.Regions[id].Grain += extra;
            Check(opening.Regions.Values.Sum(r => r.Grain) == total, "maturity control created grain");
        }
        var w = new World(opening,Options,Rules());
        w.AdvanceTo(30);
        var state = w.State;
        var audit = state.Batches[1].Facts["environment"].Single(f =>
            f.Subject == id && f.Topic == "region_social_settled");
        // A 1 January birth reaches one calendar month on 1 February.
        w.AdvanceTo(31);
        var prior = w.ReadWorldDay().Rows;
        Check(prior["vital/"+id].N("matured")==0,
            "made a child eligible on the old thirty-day boundary");
        w.AdvanceTo(32);
        var birthDay = w.ReadWorldDay().Rows;
        var before = birthDay["local/"+id];
        CheckRoster(prior["local/"+id], before);
        long entering = birthDay["vital/"+id].N("matured");
        Check(entering > 0 && before.N("house_light_fit") <= audit.N("working_age") &&
            before.N("nutrition_adults") == audit.N("working_age") + entering,
            "age change either delayed to month end or used before close");
        w.AdvanceTo(33);
        var after = w.ReadWorldDay().Rows["local/"+id];
        long fixedClaims = audit.N("qualified_service_workers") + audit.N("household_formation_workers");
        CheckRoster(before, after);
        long light = after.N("house_light_fit");
        Check(after.N("house_occupied") == after.N("house_waiting_present") + fixedClaims,
            "adult roster failed to retain waiting and fixed claims");
        if (supplied)
            Check(before.N("nutrition_debt_total") == 0 && light == audit.N("working_age") + entering,
                "debt-free entrants remained capped at the previous monthly count");
        else
            Check(before.N("eaten") < before.N("need") && light < before.N("nutrition_adults"),
                "original exposure no longer distinguishes fitness from adulthood");
        Console.WriteLine($"PASS supplied={supplied} D32 entrants={entering} adults={before.N("nutrition_adults")} " +
            $"D33 light={light} full={after.N("house_full_fit")} occupied={after.N("house_occupied")}");
    }

    private static void Stress()
    {
        const string site = "suzhou";
        World Compare(bool only)
        {
            var options = Game.PrepareNewOptions(new WorldOptions(),Game.WorldBaseline);
            options.Parameters["economy"] = new Record {Numbers = {["trade_enabled"]=0}};
            if (only) options.Parameters[World.SevereRationExposureOption] = new Record
                {Numbers={["enabled"]=1},Text={["assumption"]="synthetic_no_other_food"}};
            var opening = Geography.Create(options);
            opening.NaturePolicy.Numbers["birth_rate_bp"] = 0;
            opening.NaturePolicy.Numbers["base_death_rate_bp"] = 0;
            opening.NaturePolicy.Numbers["hunger_death_rate_bp"] = 65;
            opening.Regions[site].Grain = 0;
            var w = new World(opening,options,Rules());
            w.AdvanceTo(25);
            return w;
        }
        var normal = Compare(false);
        var severe = Compare(true);
        Check(normal.ReadWorldDay().Rows["vital/"+site].N("death_rate_units") == 650000 &&
            severe.State.Accounts[site].Deaths > normal.State.Accounts[site].Deaths &&
            normal.ReadWorldDay().Rows["local/"+site].N("house_full_fit") == 0,
            "staple exposure and explicit no-other-food stress conflated");
        Console.WriteLine("PASS zero stock, separate severe control");
    }

    private static void Movement()
    {
        var w = Game.Open(Options);
        var riding = new Dictionary<string,(long Count,long Debt)>();
        var previous = w.ReadWorldDay().Rows;
        int arrived=0, withDebt=0, partial=0;
        for (int day=1;day<=300;day++)
        {
            w.AdvanceTo(day);
            var rows = w.ReadWorldDay().Rows;
            foreach (var ticket in rows.Where(p=>p.Key.StartsWith("freight/",StringComparison.Ordinal) &&
                p.Value.S("kind") == "migration"))
            {
                var t = ticket.Value;
                var cargo = (t.N("nutrition_people"),t.N("nutrition_debt_total"));
                if (t.N("sent_day") == day)
                {
                    Check(cargo.Item1 > 0, "empty traveller history");
                    riding.Add(ticket.Key,cargo);
                }
                if (t.N("arrived_day") == day)
                {
                    Check(riding.Remove(ticket.Key,out var original) && original.Count == cargo.Item1 &&
                        original.Debt + t.N("passage_added") == cargo.Item2 + t.N("passage_recovered") &&
                        (t.N("passage_recovered") == 0 ||
                            rows["freight/"+t.S("passage_lead")].N("passage_eaten_total") > 0),
                        "travel manufactured a ration or discarded a liability");
                    arrived++;
                    if (cargo.Item2 > 0) withDebt++;
                }
            }
            foreach (var id in Opening.Regions.Keys)
            {
                var prior = previous["local/"+id];
                var row = rows["local/"+id];
                var vital = rows["vital/"+id];
                long adults = vital.N("exposed") - vital.N("dependents");
                Check(vital.N("exposed") == prior.N("closed_people") &&
                    row.N("nutrition_open_debt") == prior.N("nutrition_debt_total") &&
                    row.N("nutrition_people") == row.N("closed_people") &&
                    row.N("house_work_cap") <= row.N("house_full_fit") &&
                    row.N("house_full_fit") <= row.N("house_light_fit") &&
                    row.N("house_light_fit") <= adults, "early arrival or impossible shift at "+id);
                Check(row.N("nutrition_after_meal") + row.N("nutrition_debt_in") ==
                    row.N("nutrition_debt_total") + row.N("nutrition_debt_out") + vital.N("nutrition_debt_removed"),
                    "unexplained liability at "+id);
                Check(row.N("nutrition_covered") * row.N("need") + row.N("nutrition_fraction") ==
                    (row.N("opened_people")-row.N("ration_away")) * row.N("eaten"), "excess covered residents");
                if (row.N("eaten") > 0 && row.N("eaten") < row.N("need")) partial++;
            }
            previous=rows;
        }
        Check(arrived > 0 && withDebt > 0 && partial > 0, "panel lacks physical movement or partial coverage");
        Console.WriteLine($"PASS D300 arrivals={arrived} withDebt={withDebt} still travelling={riding.Count} partial days={partial}");
    }

    private static void Legacy()
    {
        foreach (string profile in new[] {Game.LegacyBaseline,Game.CurrentBaseline,Game.QualificationBaseline,Game.EmploymentBaseline})
        {
            var world = Game.OpenNew(new WorldOptions(),profile);
            world.AdvanceTo(180);
            var state = world.State;
            Check(!state.Domains.ContainsKey(World.DayFrame), "legacy daily nutrition " + profile);
            Console.WriteLine(profile + " " + state.Batches[6].Id);
        }
    }

    private static void SocialPanel()
    {
        var world=Game.OpenNew(new WorldOptions(),Game.WorldBaseline);
        world.AdvanceTo(330);
        var s=world.State;
        foreach (var batch in s.Batches.Values)
        {
            var hh=batch.Facts["environment"].Where(f=>f.Topic=="region_social_settled").ToArray();
            var formed=hh.Where(f=>f.N("new_households")>0).Select(x=>x.Subject + "/" + x.N("new_households")).ToArray();
            Console.WriteLine($"M{batch.Month} adults={hh.Sum(x=>x.N("working_age"))} mature={hh.Sum(x=>x.N("matured"))} formed={string.Join(',',formed)}");
        }
    }

    private static void CrewHistory()
    {
        var type=typeof(World).Assembly.GetType("MingMo.Core.Continuity.NutritionCohorts",true);
        var issue=type.GetMethod("IssueResidents",System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);
        object book=type.GetMethod("Opening").Invoke(null,new object[]{10L,10L,0L});
        var trip=new Record { Numbers={["hands"]=1} };
        for(int day=1;day<=3;day++)
        {
            var row=new Record { Numbers={["need"]=9,["eaten"]=9,["ration_away"]=1,
                ["ration_away_need"]=1,["ration_away_served"]=day==3 ? 1 : 0} };
            book=issue.Invoke(book,new object[]{row,day,trip});
            var away=type.GetMethod("Read").Invoke(null,new object[]{trip});
            Check((long)type.GetProperty("Debt").GetValue(book)==0 &&
                trip.N("nutrition_debt_total")== (day==3 ? 1500 : day*1000),
                "crew burden rotated onto a different resident");
            var present=((long Light,long Full))type.GetMethod("Fit").Invoke(book,null);
            Check(present.Light==9 && present.Full==9, "traveller debt reduced home capacity");
            type.GetMethod("Arrive").Invoke(book,new[]{away});
        }
    }

    private static void Main(string[] args)
    {
        if(args.Length>0 && args[0]=="social") { SocialPanel(); return; }
        if (args.Length > 0 && int.TryParse(args[0],out int days)) { Panel(days); return; }
        var tests = new Dictionary<string,Action>
        {
            ["crew"] = CrewHistory, ["exposure"] = Exposure, ["issue"] = PhysicalIssue, ["age"] = Maturity, ["stress"] = Stress,
            ["movement"] = Movement, ["legacy"] = Legacy
        };
        foreach (string key in args.Length == 0 ? tests.Keys.ToArray() : args) tests[key]();
        Console.WriteLine("PASS " + count + " nutrition checks");
    }
}
