using MingMo.Core;
using MingMo.Core.Continuity;

internal static class Program
{
    const string Region = "nanjing", Key = "teaching/" + Region, Desk = "administration/" + Region;
    const long Day = World.SecondsPerDay, Hour = 3600;
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // Same residents and service slots. Reduce the opening qualification
    // share to reproduce a small local pool without any new qualifications.
    static World Fixture(bool release, string save = null)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        options.Parameters["v5/opening/carry"] = new Record {
            Text = { ["basis"] = "synthetic_prior_cycle" }, Numbers = { ["yield_bp"] = 10000 } };
        // Hold all local initiatives constant in both arms of the dated release experiment.
        options.Parameters["v5/autonomy"] = new Record { Numbers = { ["enabled"] = 0 } };
        if (release)
            options.Parameters["v5/faculty"] = new Record {
                Text = { ["basis"] = "synthetic_office_release", ["region"] = Region },
                Numbers = { ["first_day"] = 31, ["last_day"] = 270 } };
        var opening = Geography.Create(options);
        opening.Regions[Region].Numbers["initial_qualified_bp"] = 200;
        DomainState Vacancy(Opening initial)
        {
            var offices = PublicWorks.Initial(initial);
            offices.Rows[Region].Numbers["backlog"] = 1;
            return offices;
        }
        // Both arms request the same two sessions before graduation. Treasury,
        // atlas transport and receipt still decide whether the board can spend.
        DomainPlan Commission(MonthInput input)
        {
            var plan = PublicWorks.Plan(input);
            if (input.Month == 1)
                plan.Flows.Add(new FlowProposal { Kind = "investment", Origin = "treasury:ming",
                    Destination = Region, Priority = 22, Silver = 2, Purpose = "commission_review",
                    Basis = "controlled/commission_review", Route = { "shuntian>jianghuai", "jianghuai>nanjing" } });
            return plan;
        }
        var rules = new[] {
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",Vacancy,Commission),
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Economy.Plan) };
        return save == null ? new World(opening,options,rules) : World.Load(save,opening,options,rules);
    }

    static Record Closed(World world, string key = Key) => world.ReadWorldDay().Rows[key];

    static void Balance(World w, Record start)
    {
        var end = w.Conservation();
        Check(end.N("people") + end.N("deaths") - end.N("births") == start.N("people") &&
            end.N("grain") + end.N("consumed") - end.N("produced") == start.N("grain") &&
            end.N("silver") == start.N("silver"), "A lesson created residents, money or grain");
    }

    static void Funding(WorldState state, int spent)
    {
        var grant = state.FlowPools.Values.Single(f => f.Kind == "investment" &&
            f.Purpose == "commission_review" && f.Destination == Region);
        var board = state.Domains["public"].Rows["selection/" + Region];
        Check(grant.Origin == "treasury:ming" && grant.Basis == "controlled/commission_review" &&
            grant.StartMonth == 1 && grant.SettledMonth > 1 && grant.SettledMonth <= 7 &&
            grant.Status == "settled" && grant.Silver == 2 &&
            grant.Route.SequenceEqual(new[] { "shuntian>jianghuai", "jianghuai>nanjing" }) &&
            board.N("financed") == grant.Silver && board.N("spent") == spent &&
            board.N("credits") == grant.Silver - spent, "Unreconciled examination funding");
        Console.WriteLine($"PASS M1 grant settled M{grant.SettledMonth}, spent {spent}, credits {board.N("credits")}");
    }

    static void Admission(World w)
    {
        w.AdvanceTo(30);
        var row = Closed(w);
        Check(row.N("active") == 4 && row.N("enrolled") == 4 && row.N("credit_days") == 0 &&
            row.N("office_teacher") == 0 && w.State.Accounts[Region].QualifiedWorkers == 4,
            "Opening stock, first admission or premature credit");
    }

    static void Interrupt(World w)
    {
        const long start = 30 * Day;
        w.AdvanceToSecond(start + 8 * Hour - 1);
        Check(w.ReadWorldTime().Rows[Key].N("office_teacher") == 0, "A teacher arrived early");
        w.AdvanceToSecond(start + 12 * Hour);
        var noon = w.ReadWorldTime().Rows;
        Check(noon[Key].N("office_seconds") == 4 * Hour && noon[Desk].N("extra_person_seconds") == 4 * Hour &&
            noon[Key].S("state") == "recess" && noon[Key].N("credit_days") == 0, "Unworked hours or early credit");
        w.AdvanceToSecond(start + 13 * Hour - 1);
        var restored = Fixture(true, w.Save());
        Check(restored.ReadWorldTime().Rows[Key].N("office_seconds") == 4 * Hour &&
            Closed(restored).N("office_seconds") == 0, "Lunch charged or today's post leaked into closed view");
        restored.AdvanceToSecond(start + 17 * Hour - 1);
        Check(restored.ReadWorldTime().Rows[Key].N("remaining") == 1, "Lost final second");
        restored.AdvanceTo(32);
        w.AdvanceTo(32);
        Check(w.StateHash() == restored.StateHash() && Closed(restored).N("credit_days") == 8,
            "Replayed shift was lost or counted twice");
        Console.WriteLine("PASS D31 live noon, prior close, last second and resumed state D32");
    }

    static void Main(string[] args)
    {
        if (args.Contains("legacy"))
        {
            foreach (var profile in new[] { Game.LegacyBaseline, Game.CurrentBaseline,
                Game.QualificationBaseline, Game.EmploymentBaseline })
            {
                var sample = Game.OpenNew(new WorldOptions(), profile);
                sample.AdvanceTo(240);
                Console.WriteLine(profile + " " + sample.StateHash());
            }
            return;
        }
        var desk = new Record { Numbers = { ["day"] = 31, ["free"] = 1, ["available_clerical"] = 1 } };
        Check(OfficeShift.Reserve(desk, "faculty") && desk.N("faculty_clerical_today") == 1 &&
            !OfficeShift.Reserve(desk, "justice"), "Borrowed clerk occupied a second desk");
        desk = new Record { Numbers = { ["day"] = 31, ["free"] = 1 } };
        Check(OfficeShift.Reserve(desk, "selection") && !OfficeShift.Reserve(desk, "faculty"),
            "An examination seat could be borrowed");

        var w = Fixture(true);
        var start = w.Conservation();
        Admission(w);
        Interrupt(w);
        long shifts = 0, pupilDays = 0, unavailable = 0;
        w = Fixture(true);
        for (int day = 31; day <= 150; day++)
        {
            w.AdvanceTo(day);
            var cut = w.ReadWorldDay().Rows;
            var school = cut[Key];
            var office = cut[Desk];
            var local = cut["local/" + Region];
            long borrowed = school.N("office_teacher");
            Check(borrowed == office.N("faculty_today") && school.N("office_clerk") == office.N("faculty_clerical_today") &&
                school.N("office_seconds") == borrowed * 8 * Hour && school.N("teachers") == borrowed &&
                school.N("students") == borrowed * 4 && school.N("pre_class_cap") ==
                    local.N("house_work_cap") + local.N("kin_today") + school.N("students") &&
                office.N("extra_today") >= borrowed && office.N("extra_today") +
                    office.N("review_today") + office.N("service_today") <= office.N("free"),
                "A household, office or classroom spent one worker twice on day " + day);
            if (borrowed > 0)
                Check(day % 30 != 0 && school.S("office_source") == Desk && local.N("house_training_open") == 1 &&
                    office.N("assigned") <= local.N("house_qualified_present"), "Unavailable or ineligible teacher");
            if (school.S("reason") == "no_teacher" && day % 30 != 0)
            {
                Check(borrowed == 0 && school.N("held") == 4, "Missing teacher gave credit");
                unavailable++;
            }
            shifts += borrowed;
            pupilDays += school.N("students");
            Check(school.N("certified") == 0, "Attendance alone granted a licence");
        }
        Check(unavailable > 0 && shifts == 90 && pupilDays == 360 && Closed(w).N("completed") == 4 &&
            Closed(w).N("pending") == 4 && w.State.Accounts[Region].QualifiedWorkers == 4,
            "Incorrect course or missing hold");
        w.AdvanceTo(180);
        Check(Closed(w).N("certified") == 4 && Closed(w).N("pending") == 0 &&
            w.State.Accounts[Region].QualifiedWorkers == 8, "Certification failed");
        Console.WriteLine($"PASS {shifts} borrowed shifts and {pupilDays} pupil shifts, {unavailable} teacher holds outside close, D150 completion D180 certification");

        w.AdvanceTo(243);
        var state = w.State;
        Funding(state, 2);
        var book = state.Domains["public"].Rows;
        var board = book["selection/" + Region];
        var officer = book["appointment_case/selection/nanjing/7/0"];
        var reports = state.Batches.Values.SelectMany(b => b.Facts["environment"])
            .Where(f => f.Subject == Region && f.Topic == "region_social_settled").Take(5).ToArray();
        Check(reports.Sum(f => f.N("teaching_office_days")) == shifts &&
            reports.Sum(f => f.N("teaching_student_days")) == pupilDays, "Monthly shifts disagree with daily receipts");
        Check(board.N("financed") == 2 && board.N("spent") == 2 && board.N("appointed") == 1 &&
            officer.N("opened") == 210 && officer.N("exam_day") == 212 && officer.N("review_day") == 213 &&
            officer.N("checkin_day") == 242 && officer.N("report_day") == 243 &&
            officer.S("state") == "on_duty" && book[Region].N("backlog") == 0 &&
            state.Accounts[Region].CivilCapacityBonus == 1, "Qualification did not reach a funded, staffed post");
        Balance(w, start);

        var control = Fixture(false);
        Admission(control);
        control.AdvanceTo(31);
        Check(Closed(control).S("reason") == "no_teacher" && Closed(control, Desk).N("free") == 3 &&
            Closed(control).N("held") == 4, "Missing baseline obstruction");
        control.AdvanceTo(243);
        var baseline = control.State;
        Funding(baseline, 0);
        Check(Closed(control).N("credit_days") == 0 && baseline.Domains["public"].Rows[Region].N("backlog") == 1 &&
            baseline.Accounts[Region].CivilCapacityBonus == 0 && baseline.Accounts[Region].QualifiedWorkers == 4 &&
            baseline.Accounts[Region].QualifiedServiceWorkers < state.Accounts[Region].QualifiedServiceWorkers,
            "Unreleased control did not retain the vacancy");
        Balance(control, start);
        Console.WriteLine($"PASS D243 2 paid sessions; D210 registration D212 exam D213 review D242 arrival D243 appointment. Service roster {state.Accounts[Region].QualifiedServiceWorkers}/{baseline.Accounts[Region].QualifiedServiceWorkers}, bonus 1/0, backlog 0/1");

        var ordinary = Game.OpenNew(new WorldOptions(), Game.WorldBaseline);
        ordinary.AdvanceTo(31);
        var first = Closed(ordinary, "teaching/xian");
        Check(first.N("students") > 0 && first.N("office_teacher") == 0, "Unexpected release in default opening");
        ordinary.AdvanceTo(121);
        var last = Closed(ordinary, "teaching/xian");
        Check(last.N("held") > 0 && last.N("students") == 0 && Closed(ordinary, "local/xian").N("house_full_fit") == 0,
            "Ordinary hunger no longer interrupts school");
        Console.WriteLine($"PASS default Xian D31 {first.N("students")} attending, D121 {last.N("held")} held without full fitness");
    }
}
