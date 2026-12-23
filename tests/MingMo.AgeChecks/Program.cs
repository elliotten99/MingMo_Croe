using MingMo.Core;
using MingMo.Core.Continuity;

internal static class AgeChecks
{
    const string From = "suzhou", To = "songjiang";

    static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    static IEnumerable<Record> Ages(WorldState state, string id = From) =>
        state.Domains["environment"].Rows.Where(p => p.Key.StartsWith("social_age/" + id + "/", StringComparison.Ordinal))
            .Select(p => p.Value);
    static Record Family(WorldState state, string id = From) => state.Domains["environment"].Rows["social/" + id];
    static Record Vital(WorldState state, string id = From) => state.Domains[World.DayFrame].Rows["vital/" + id];

    static World Start(int months, int share = 0, int birth = 0, Action<Opening> setup = null,
        int travel = 0, bool tagged = true, string save = null, int passengers = 2, int report = 0)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        if (!tagged) options.Parameters["qualification_transport"].Numbers["enabled"] = 0;
        if (travel > 0) options.Parameters["age_check"] = new Record { Numbers = { ["travellers"] = passengers } };
        if (report != 0) options.Parameters["age_check"].Numbers["report"] = report;
        // This controlled fixture supplies its own travel times.
        options.Parameters["v5/atlas"].Numbers["enabled"]=0;
        var opening = Geography.Create(options);
        opening.NaturePolicy.Numbers["base_death_rate_bp"] = 0;
        opening.NaturePolicy.Numbers["hunger_death_rate_bp"] = 0;
        opening.NaturePolicy.Numbers["birth_rate_bp"] = birth;
        var r = opening.Regions[From];
        r.Numbers["maturity_months"] = months;
        r.Numbers["dependent_share_bp"] = share;
        r.Numbers["care_need_bp"] = 0;
        if (travel > 0) opening.Routes[From + ">" + To].TravelDays = travel;
        setup?.Invoke(opening);
        var rules = new DomainRule[] {
            new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new("history","history/1",History.Initial,History.Plan),
            new("polities","polities/2",Polities.Initial,Polities.Plan),
            new("economy","economy/1",Economy.Initial,travel > 0 ? Order : Economy.Plan),
            new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        };
        return save == null ? new World(opening, options, rules) : World.Load(save, opening, options, rules);
    }

    static DomainPlan Order(MonthInput input)
    {
        var plan = new DomainPlan { State = input.State };
        long report = input.Options.Parameters["age_check"].N("report");
        if (report != 0)
        {
            // The local offer stays identical. An unrelated entry changes
            // only its enclosing batch and hence the actual receipt chain.
            if (input.Month == 1)
            {
                plan.State.Rows.Add("other_market", new Record { Numbers = { ["forecast"] = report } });
                plan.Signals.Add(new Signal { Sender = "region:" + To, Recipient = "region:" + From,
                    Topic = "regional_offer", Values = { Text = { ["region"] = To },
                        Numbers = { ["as_of"] = 1, ["unit_price"] = 1, ["grain"] = 2 } } });
            }
            if (input.Month >= 3 && input.Month <= 5)
            {
                var (origin, destination) = input.Month == 4 ? (To, From) : (From, To);
                plan.Flows.Add(new FlowProposal { Kind = "migration", Origin = origin, Destination = destination,
                    People = input.Month == 3 ? 8 : input.Month == 4 ? 5 : 2, Purpose = "household_move",
                    Basis = input.Month == 3 ? input.Observations("region:" + From, "regional_offer").Single().BatchId : "local",
                    Route = { origin + ">" + destination } });
            }
            return plan;
        }
        if (input.Month == 1)
            plan.Flows.Add(new FlowProposal { Kind = "migration", Origin = From, Destination = To,
                People = input.Options.Parameters["age_check"].N("travellers"), Purpose = "household_move", Basis = "age_control", Route = { From + ">" + To } });
        return plan;
    }

    static void FullTerm()
    {
        var w = Start(216, birth: 10000);
        w.AdvanceTo(1);
        var c = Ages(w.State).Single();
        var birthday = new DateTime(1640, 1, 1);
        long day = (new DateTime(1658, 1, 1) - birthday).Days + 1;
        Check(c.N("birth_day") == 1 && c.N("mature_day") == day && c.N("due_month") == (day - 1) / 30 + 1 &&
            Vital(w.State).N("next_maturity") == day, $"Birth day 1 due on {day}, got {c.N("mature_day")}");
        Console.WriteLine($"PASS D1 to D{day} spans 18 Gregorian years without simulating the intervening days");
    }

    static void Calendar()
    {
        var o = new Opening { StartYear = 1640, StartMonth = 1 };
        int Day(int y, int m, int d) => (int)(HistoricalCalendar.ToElapsedSeconds(o,
            new DateTime(y, m, d)) / World.SecondsPerDay) + 1;
        var leap = CohortDate.Birth(o, Day(1640, 2, 29), 216);
        Check(leap.FirstDay == leap.MatureDay && leap.MatureDay == Day(1658, 2, 28) &&
            CohortDate.Birth(o, 31, 2).MatureDay == Day(1640, 3, 31) &&
            CohortDate.Birth(o, 31, 1).MatureDay == Day(1640, 2, 29), "Month-end or leap-day drift");
        var february = CohortDate.OpeningBand(o, 2, 216);
        Check(february.FirstDay == 32 && february.MatureDay == 59, "Invented a February 29 birth in 1622");
        var late = new Opening { StartYear = 1644, StartMonth = 12 };
        Check(CohortDate.Birth(late, 1, 2).MatureDay == 63 &&
            CohortDate.Birth(late, 31, 2).MatureDay == 90, "Ignored a non-January epoch");
        Console.WriteLine("PASS civil month arithmetic, leap day, non-January epoch, shorter source month");
    }

    static void OpeningAndBirth()
    {
        var w = Start(3, 600);
        var bands = Ages(w.State).OrderBy(c => c.N("opening_age_band")).ToList();
        Check(bands.Select(c => c.N("first_maturity_day")).SequenceEqual(new long[] { 1, 32, 61 }) &&
            bands.Select(c => c.N("mature_day")).SequenceEqual(new long[] { 31, 60, 91 }) &&
            bands.Select(c => c.N("due_month")).SequenceEqual(new long[] { 2, 2, 4 }) &&
            bands.All(c => !c.Numbers.ContainsKey("birth_day") && c.S("age_basis") == "synthetic_uniform_opening"),
            "Opening age bands fabricated birthdays or substituted accounting months");
        w.AdvanceTo(30);
        Check(Vital(w.State).N("next_maturity") == 31 && Family(w.State).N("pending_adults") == 0,
            "Early age admission at the accounting boundary");
        w.AdvanceToSecond(31L * World.SecondsPerDay - 1);
        Check(Family(w.State).N("pending_adults") == 0, "Admitted during final shift");
        var restored = Start(3, 600, save: w.Save());
        w.AdvanceTo(31);
        Check(Vital(w.State).N("matured") == 4 && Family(w.State).N("dependents") == 9 &&
            w.ReadWorldDay().Rows["kin/" + From].N("requested") == 0, "Same-day double use of an adult");
        w.AdvanceTo(32);
        Check(Vital(w.State).N("dependents") == 9 && Vital(w.State).N("matured") == 0,
            "Did not carry actual age into next exposure");
        w.AdvanceTo(60);
        restored.AdvanceTo(60);
        var state = w.State;
        Check(w.StateHash() == restored.StateHash() && Family(state).N("dependents") == 5 &&
            Vital(state).N("month_matured") == 8 && Vital(state).N("next_maturity") == 91 &&
            state.Batches[2].Facts["environment"].Single(f => f.Subject == From &&
                f.Topic == "region_social_settled").N("matured") == 8, "Lost or repeated an age group at review");

        var born = Start(1, birth: 10000);
        born.AdvanceTo(31);
        var age = Ages(born.State).Single(c => c.N("birth_day") == 1);
        Check(age.N("mature_day") == 32 && age.N("first_maturity_day") == 32 &&
            Vital(born.State).N("matured") == 0, "A January birth reached February too early");
        born.AdvanceTo(32);
        Check(Vital(born.State).N("matured") == age.N("count") &&
            !Ages(born.State).Any(c => c.N("birth_day") == 1), "Missing civil birthday");
        Console.WriteLine("PASS opening windows, intra-day replay, actual day of birth and review closure");
    }

    static void MoveLate()
    {
        var w = Start(1, 10000, travel: 4);
        w.AdvanceTo(30);
        var s = w.State;
        var flow = s.FlowPools.Values.Single(t => t.Kind == "migration");
        var proof = s.Batches[1].Facts["migration_progress"].Single(f => f.S("ticket") == flow.Id);
        Check(proof.N("count") == 2 && proof.N("mature_day") == 31 &&
            !proof.Numbers.ContainsKey("birth_day"), "Journey lost opening evidence");
        Record Progress() => w.ReadWorldTime().Rows["route/freight/" + flow.Id];
        Check(Progress().N("age_dependents") == 2 && Progress().N("age_ambiguous") == 2 &&
            Progress().N("age_matured_aboard") == 0 && Progress().N("age_unreported") == 0,
            "A still-open birth window was treated as proven maturity");
        w.AdvanceToSecond(31L * World.SecondsPerDay - 1);
        Check(Progress().N("age_matured_aboard") == 0, "Granted age before day's end");
        w.AdvanceTo(33);
        Check(Progress().N("age_matured_aboard") == 2 && Progress().N("age_dependents") == 0 &&
            Progress().N("age_ambiguous") == 0, "Age stopped during the journey");
        Check(w.State.FlowPools[flow.Id].Status == "in_transit" && Family(w.State).N("pending_adults") == 228 &&
            w.State.Accounts[To].MigrationIn == 0, "A traveller was still at home or admitted early");
        long prior = Family(w.State, To).N("pending_adults");
        var restored = Start(1, 10000, travel: 4, save: w.Save());
        w.AdvanceTo(34);
        s = w.State;
        Check(w.ReadWorldTime().Rows["vital/" + To].N("arrival_matured") == 2 &&
            Vital(s, To).N("arrival_matured") == 2 && Vital(s, To).N("matured") == 0 &&
            Family(s, To).N("pending_adults") == prior + 2 && s.Accounts[To].MigrationIn == 2 &&
            !Ages(s, To).Any(c => c.S("id").StartsWith("arrival/")), "Restarted age clock on delayed reception");
        w.AdvanceTo(35);
        restored.AdvanceTo(35);
        Check(Vital(w.State, To).N("arrival_matured") == 0 && restored.StateHash() == w.StateHash(),
            "Repeated maturity after arriving");
        Console.WriteLine("PASS arrival after upper bound, no local or in-transit double count");
    }

    static void MoveDated()
    {
        // All opening adults are qualified. This controlled order moves
        // both adults and part of the observed, unqualified birth queue.
        var w = Start(2, birth: 10000, travel: 4, passengers: 12, setup: o => {
            o.Regions[From].People = 24;
            o.Regions[From].Numbers["initial_qualified_bp"] = 10000;
            o.Regions[To].Numbers["maturity_months"] = 216;
        });
        w.AdvanceTo(30);
        var sent = w.State;
        var proof = sent.Batches[1].Facts["migration_progress"].Where(f => f.S("kind") == "dependent" &&
            f.Subject == From).ToList();
        var trip = w.ReadWorldTime().Rows.Single(p => p.Key.StartsWith("route/freight/") &&
            p.Value.S("kind") == "migration").Value;
        Check(trip.N("age_dated") == proof.Sum(f => f.N("count")) &&
            trip.N("age_departed_adults") + trip.N("age_dependents") == 12 && trip.N("age_unreported") == 0,
            "Unreported traveller or fabricated date");
        Check(proof.Count > 0 && proof.All(f => f.N("birth_day") > 0 && f.N("maturity_months") == 2),
            "Fixture did not carry any dated birth");
        w.AdvanceTo(34);
        var arrived = w.State;
        foreach (var child in proof)
        {
            var local = Ages(arrived, To).Single(c => c.S("id") == "arrival/" + child.S("transfer"));
            foreach (var key in new[] { "count", "birth_day", "mature_day", "maturity_months", "first_maturity_day" })
                Check(local.N(key) == child.N(key), "Host replaced original " + key);
        }
        int due = (int)proof.Min(f => f.N("mature_day"));
        w.AdvanceTo(due - 1);
        var opening = w.State;
        Check(Ages(opening, To).Count(c => c.S("id").StartsWith("arrival/")) == proof.Count,
            "Travellers left childhood too early");
        w.AdvanceTo(due);
        var closed = w.State;
        Check(Vital(closed, To).N("matured") == proof.Where(f => f.N("mature_day") == due).Sum(f => f.N("count")) &&
            !Ages(closed, To).Any(c => c.N("mature_day") <= due), "Host failed to honour original due date");
        Console.WriteLine("PASS original birthday and maturity travelled together across different local thresholds");
    }

    static void MoveUnknown()
    {
        void Host(Opening opening)
        {
            opening.Regions[To].Numbers["dependent_share_bp"] = 10000;
            opening.Regions[To].Numbers["maturity_months"] = 1;
        }
        var w = Start(1, 10000, setup: Host, travel: 4, tagged: false);
        w.AdvanceTo(31);
        var trip = w.ReadWorldTime().Rows.Single(p => p.Key.StartsWith("route/freight/") &&
            p.Value.S("kind") == "migration").Value;
        Check(trip.N("age_unreported") == 2 && trip.N("age_departed_adults") == 0 &&
            trip.N("age_matured_aboard") == 0, "Assigned ages to an untagged ticket");
        w.AdvanceTo(34);
        var c = Ages(w.State, To).Single(a => a.S("age_basis") == "unknown_arrival_conservative_wait");
        Check(!c.Numbers.ContainsKey("birth_day") && c.N("age_arrival_day") == 34 &&
            c.N("first_maturity_day") == 35 && c.N("mature_day") == 63 && c.N("count") == 2,
            "Untagged arrival invented birthday or counted from month-end");
        w.AdvanceTo(62);
        Check(Ages(w.State, To).Any(a => a.S("id") == c.S("id")), "Unknown ages exited before upper bound");
        w.AdvanceTo(63);
        Check(Vital(w.State, To).N("matured") == 2, "Conservative age release missing");
        Console.WriteLine("PASS unknown ages retain receipt-based range and release at the calendar upper bound");
    }

    // Probe a single loss in a detached copy of the actual received census.
    // The world runs below still perform the three physical moves in full.
    static IEnumerable<int> Mortality(WorldState world)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var read = typeof(SocietyRules).GetMethod("ReadVitalCensus", flags)!;
        var close = typeof(SocietyRules).GetMethod("AdvanceVitalDay", flags)!;
        var source = (SocietyState)read.Invoke(null, new object[] { world.Domains["environment"], To })!;
        for (long seed = 0; seed < 24; seed++)
        {
            var census = source.Copy();
            var row = new Record { Numbers = { ["qualified"] = census.Qualified, ["deaths"] = 1 } };
            close.Invoke(null, new object[] { census, row, To, 95, seed, 216, null });
            Check(row.N("dependent_deaths") == 1, "Lost the mortality sample");
            yield return source.DependentCohorts.Single(c => census.DependentCohorts.All(x => x.Id != c.Id)).DueMonth;
        }
    }

    // Split the same received roster between two admitted grants. Reverse
    // physical ticket order without changing the grants or the journey.
    static string Split(WorldState detached, bool reverse)
    {
        var record = typeof(World).Assembly.GetType("MingMo.Core.MigrationProgress")!
            .GetMethod("Record", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var batch = new Batch { Month = 4 };
        string basis = detached.Batches[1].Id;
        foreach (var grant in new[] { "first", "second" })
        {
            string id = ((grant == "first") == reverse ? "b/" : "a/") + basis;
            var trip = new FlowPool { Id = id, Origin = To, Destination = From, Kind = "migration", People = 3,
                Purpose = "household_move", Authorization = grant, Basis = basis, StartMonth = 4, DueMonth = 5,
                Route = { To + ">" + From }, PeopleGroups = { ["qualification_unknown"] = 3 } };
            detached.FlowPools.Add(id, trip);
            batch.PostedFlows.Add(id);
        }
        record.Invoke(null, new object[] { detached, batch, true });
        var rows = batch.Facts["migration_progress"];
        Check(rows.Count == 6 && rows.Select(r => r.S("id")).Distinct().Count() == 6 &&
            rows.GroupBy(r => r.S("ticket")).Count(g => g.Sum(r => r.N("count")) == 3) == 2,
            "Two distinct grants lost or repeated a passenger");
        return string.Join(",", rows.Select(r => detached.FlowPools[r.S("ticket")].Authorization +
            "/" + r.N("opening_age_band")).Order(StringComparer.Ordinal));
    }

    static void LocalSelection()
    {
        World Run(int report, string save = null) => Start(216, 10000, travel: 4, report: report, save: save, setup: o => {
            o.Regions[From].People = 8;
            o.Regions[To].Numbers["dependent_share_bp"] = 10000;
            o.Regions[To].Numbers["maturity_months"] = 216;
            o.Regions[To].People = 1;
            o.Routes[To + ">" + From].TravelDays = 4;
        });
        var a = Run(1);
        var b = Run(2);
        a.AdvanceTo(94);
        b.AdvanceTo(94);
        var left = a.State;
        var right = b.State;
        Check(left.Batches[1].Id != right.Batches[1].Id, "Expected independent receipt histories");
        var resume = Run(1, a.Save());
        a.AdvanceTo(154);
        b.AdvanceTo(154);
        resume.AdvanceTo(154);
        Check(a.StateHash() == resume.StateHash(), "Repeated movement changed after reload");
        var results = new List<string>();
        foreach (var w in new[] { a, b })
        {
            var s = w.State;
            var lineage = new HashSet<string>();
            var path = new List<string>();
            foreach (int month in new[] { 3, 4, 5 })
            {
                var trip = s.Batches[month].PostedFlows.Select(id => s.FlowPools[id]).Single(t => t.Kind == "migration");
                var rows = s.Batches[month].Facts["migration_progress"];
                Check(trip.Status == "settled" && (month != 3 || trip.Basis == s.Batches[1].Id) &&
                    rows.Sum(r => r.N("count")) == trip.People &&
                    rows.All(r => r.S("kind") == "dependent" && r.S("ticket") == trip.Id &&
                        r.Basis == r.S("transfer") && r.Refs.Single() == trip.Id &&
                        (month == 3 || lineage.Contains(r.S("id")))), "Broken age transfer lineage");
                lineage = rows.Select(r => "arrival/" + r.Basis).ToHashSet();
                Check(lineage.Count == rows.Count, "Repeated age transfer");
                path.Add(string.Join(",", rows.Select(r => r.N("opening_age_band")).Order()));
            }
            results.Add(string.Join(" -> ", path));
        }
        var deaths = Mortality(left).SequenceEqual(Mortality(right));
        Check(results[0] == results[1] && deaths, "Remote forecast changed local departures " +
            string.Join(" vs ", results) + ", mortality equal " + deaths);
        Check(Split(left, false) == Split(right, true), "Receipt order changed allocation across grants");
        Console.WriteLine("PASS mortality, split journeys, recurring local migration, lineage and save replay");
    }

    static void WardSelection()
    {
        var plan = typeof(World).Assembly.GetType("MingMo.Core.Continuity.KinClock")!
            .GetMethod("Plan", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        foreach (bool reverse in new[] { false, true })
        {
            var family = new Record { Numbers = { ["observed_people"] = 5, ["dependents"] = 2,
                ["pending_adults"] = 2, ["household_units"] = 1 } };
            var local = new Record { Numbers = { ["day"] = 1, ["opened_people"] = 5,
                ["house_work_cap"] = 1, ["house_formation_open"] = 1 } };
            var env = new DomainState();
            var cases = new List<Record>();
            // Equal maturity. Swap actual receipt order, keeping each local
            // lineage attached to its own physical cohort.
            Record Ward(string id, string order) => new Record { Numbers = { ["count"] = 1, ["mature_day"] = 90 },
                Text = { ["id"] = id, ["age_order"] = order } };
            var first = Ward(reverse ? "arrival/z" : "arrival/a", "arrival/first");
            var second = Ward(reverse ? "arrival/a" : "arrival/z", "arrival/second");
            env.Rows.Add("social_age/" + To + "/0000000000", second);
            env.Rows.Add("social_age/" + To + "/0000000001", first);
            plan.Invoke(null, new object[] { 1, To, new Record(), family, local, 5L, 0L, cases, env, null });
            Check(cases.Single().S("ward") == first.S("id"), "Care attached to the wrong physical age cohort");
        }
        Console.WriteLine("PASS same maturity, stable ward choice, original custody");
    }

    static void ValidateLocalOrder()
    {
        var census = SocietyRules.InitialState(2, new SocietyProfile { DependentShareBp = 10000, MaturityMonths = 2 });
        var child = census.DependentCohorts[1];
        child.Id = "arrival/receipt";
        var field = typeof(DependentCohort).GetField("ArrivalOrder",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        // Absence preserves the existing fallback. Explicit blanks and
        // collisions with a native cohort must fail before any allocation.
        SocietyRules.ValidateState(census);
        foreach (var invalid in new[] { "", "  ", census.DependentCohorts[0].Id })
        {
            field.SetValue(child, invalid);
            try { SocietyRules.ValidateState(census); }
            catch (ArgumentException) { continue; }
            throw new InvalidOperationException("Accepted blank or colliding dependent order [" + invalid + "]");
        }
        field.SetValue(child, "arrival/local");
        SocietyRules.ValidateState(census);
        Console.WriteLine("PASS absent, blank, conflicting and distinct local age orders");
    }

    static void Legacy()
    {
        foreach (string mode in new[] { Game.LegacyBaseline, Game.CurrentBaseline, Game.QualificationBaseline, Game.EmploymentBaseline })
        {
            var w = Game.OpenNew(new WorldOptions(), mode);
            foreach (int d in new[] { 1, 30, 61 })
            {
                w.AdvanceTo(d);
                Console.WriteLine($"{mode}/{d} {w.StateHash()}");
            }
        }
    }

    static void Main(string[] args)
    {
        if (args.Contains("legacy")) { Legacy(); return; }
        WardSelection();
        ValidateLocalOrder();
        if (args.Contains("order")) return;
        LocalSelection();
        if (args.Contains("local")) return;
        MoveDated();
        if (args.Contains("dated")) return;
        FullTerm();
        Calendar();
        OpeningAndBirth();
        MoveLate();
        MoveUnknown();
    }
}
