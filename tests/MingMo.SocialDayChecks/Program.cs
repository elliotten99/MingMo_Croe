using MingMo.Core;
using MingMo.Core.Continuity;
using MingMo.Core.People.Nature;

internal static class Program
{
    static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    static Record Local(WorldState state, string id) => state.Domains[World.DayFrame].Rows["local/" + id];

    static Fact Social(Batch batch, string id) => batch.Facts["environment"]
        .Single(f => f.Topic == "region_social_settled" && f.Subject == id);

    // Count accepted hands on their booking day, including stopped shifts.
    // An unfilled offer or a later day away is not another local booking.
    sealed class ShiftAudit
    {
        int day;
        public readonly Dictionary<(int Month, string Region), long> Days = new();

        public void AdvanceTo(World world, int through)
        {
            while (day < through)
            {
                day++;
                if (world.Day < day) world.AdvanceTo(day);
                Check(world.Day == day, "missed a day in the landing shift audit");
                var rows = world.ReadWorldDay().Rows;
                foreach (var (key, local) in rows)
                {
                    if (!key.StartsWith("local/", StringComparison.Ordinal)) continue;
                    string id = key["local/".Length..];
                    long hands = rows.TryGetValue("work_shift/" + id, out var shift) ? shift.N("hands") : 0;
                    Check(hands == local.N("initiative_workers"), $"landing hands {id} D{day}");
                    var index = ((day - 1) / 30 + 1, id);
                    Days[index] = Days.GetValueOrDefault(index) + hands;
                }
            }
        }
    }

    static void Integrated()
    {
        var world = Game.OpenNew(new WorldOptions(), Game.WorldBaseline);
        var shifts = new ShiftAudit();
        shifts.AdvanceTo(world, 29);
        Check(Local(world.State, "suzhou").N("house_month_days") == 29, "missing daily household window");
        var reservation = world.CommitDayPhase(30, "P1", world.DayPhaseToken());
        Check(Local(world.State, "suzhou").N("house_month_days") == 29, "early monthly publication");
        var restored = Game.Restore(world.Save());
        world.CommitDayPhase(30, "P2", reservation.ResultToken);
        restored.CommitDayPhase(30, "P2", reservation.ResultToken);
        Check(restored.StateHash() == world.StateHash(), "changed social settlement after P1 restore");
        shifts.AdvanceTo(world, 31);
        Check(Local(world.State, "suzhou").N("house_month_days") == 1, "new month carried closed days");
        shifts.AdvanceTo(world, 360);
        CheckYear(world.State, shifts, controlled: false);
    }

    static void CheckYear(WorldState state, ShiftAudit shifts, bool controlled)
    {
        long formed = 0, discarded = 0, trained = 0, healthy = 0, booked = 0;
        foreach (var (month, batch) in state.Batches)
        foreach (var id in batch.Regions.Keys)
        {
            var f = Social(batch, id);
            long reserved = (f.N("house_canal_days") + 29) / 30;
            long hands = shifts.Days[(month, id)];
            booked += hands;
            Check(f.N("house_initiative_days") == hands, $"landing shift days {id} M{month}");
            Check(f.N("house_month_days") == 30 && f.N("house_work_limit") ==
                (f.N("house_work_days") - f.N("house_canal_days") - f.N("house_service_days") - hands) / 30 &&
                f.N("house_work_days") + f.N("kin_days") == f.N("kin_offered") &&
                f.N("productive_workers") <= f.N("house_work_limit"), $"daily net work cap {id} M{month}");
            long assigned = f.N("care_workers") + f.N("students") + f.N("teachers") +
                f.N("qualified_service_workers") + f.N("household_formation_workers") +
                f.N("service_workers") + f.N("public_labor_used") + f.N("productive_workers");
            long patients = Math.Min(f.N("working_age"), (f.N("treatment_patient_days") + 29) / 30);
            Check(assigned + reserved + patients <= f.N("working_age") &&
                f.N("treatment_worker_days") == f.N("house_care_days") &&
                f.N("treatment_served") == f.N("treatment_aid_days") + f.N("treatment_worker_days") &&
                f.N("treatment_completed") == f.N("care_completed") + f.N("external_care_completed"),
                "project or care hours used twice");
            if (batch.Industry.ContainsKey(id)) CommittedWorkCapacity.Read(batch, id);
            var filings = batch.Facts.TryGetValue("kin", out var cases)
                ? cases.Where(c => c.Subject == id && c.N("filed") > 30L * (month - 1)
                    && c.N("filed") <= 30L * month).ToArray()
                : Array.Empty<Fact>();
            Check(filings.Length == f.N("new_households") && f.N("kin_formed") == filings.Length &&
                filings.All(c => c.N("progress") == 30 && c.N("filing_consent") == c.N("filed")) &&
                f.N("kin_opening") + f.N("kin_paired_shifts") ==
                30L * filings.Length + f.N("kin_progress") + f.N("kin_discarded"),
                "monthly formation diverged from dated joint attendance and consent");
            formed += filings.Length;
            discarded += f.N("kin_discarded");
            trained += f.N("new_qualifications");
            if (id == "suzhou" && f.N("house_health_points") == 0 && f.N("treatment_unserved") == 0)
            {
                healthy++;
                // In the staggered cohort joint work can take more time than
                // the ordinary allowance. Require the entire remaining limit
                // when that makes the original 75% floor unreachable.
                long floor = (f.N("working_age") * 3 + 3) / 4;
                if (controlled && f.N("kin_days") > 0)
                    floor = Math.Min(floor, f.N("house_work_limit"));
                Check(f.N("productive_workers") >= floor, "repeated deduction in a fed labour pool");
            }
        }
        Check(healthy >= 3 && trained > 0, "year missed recovery or qualification");
        // Ordinary households may withdraw or migrate. Require observed
        // interrupted work there and completed filings in the staggered cohort.
        Check(controlled ? formed > 0 : discarded > 0, "year missed the intended household case");
        Console.WriteLine($"PASS 12 months controlled={controlled}, {formed} formations, " +
            $"{discarded} discarded shifts, {booked} landing shifts and {trained} qualifications");
    }

    // Controlled opening with the same World and seven production rules.
    static World Start(Action<Opening> setup, Func<MonthInput, DomainPlan> probe = null,
        bool grainTrade = true, bool allowDeferral = true)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        if (!grainTrade) options.Parameters["economy"] = new Record { Numbers = { ["trade_enabled"] = 0 } };
        if (!allowDeferral) options.Parameters[World.RationPacing] = new Record { Numbers = { ["max_defer_bp"] = 0 } };
        var opening = Geography.Create(options);
        setup(opening);
        return new World(opening, options, new[] {
            new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("environment","environment/1",EnvironmentRules.Initial,probe ?? EnvironmentRules.Plan)
                { ImplementationId = "social-day-probe", PublishesPopulationReceipts = true },
            new DomainRule("history","history/1",History.Initial,History.Plan),
            new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan),
            new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan),
            new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        });
    }

    static void Interrupted()
    {
        static void Scarcity(Opening opening)
        {
            opening.Regions["suzhou"].Grain = 58;
            opening.Regions["songjiang"].Grain = 5;
            opening.Regions["nanjing"].Numbers["care_slots"] = 0;
        }
        // Isolate the late interruption from households conserving grain
        // ahead of the next harvest. Both openings face the same import ban.
        var world = Start(Scarcity, grainTrade: false, allowDeferral: false);
        var conserving = Start(Scarcity, grainTrade: false);
        world.AdvanceTo(30);
        conserving.AdvanceTo(30);
        var state = world.State;
        var first = state.Batches[1];
        var late = Social(first, "suzhou");
        Check(Local(state, "suzhou").N("house_training_open") == 0 &&
            late.N("house_training_days") >= 20 && late.N("teaching_open_days") >= 20 &&
            late.N("enrolled") > 0 && late.N("new_qualifications") == 0 &&
            late.N("teaching_student_days") == 0 && late.N("teaching_teacher_days") == 0,
            "last-day shortage retroactively cancelled earlier participation");
        var natural = conserving.State;
        var paced = Social(natural.Batches[1], "suzhou");
        var local = Local(natural, "suzhou");
        Check(Local(state, "suzhou").N("paced_total") == 0 && local.N("paced_total") > 0 &&
            local.N("closing_grain") > Local(state, "suzhou").N("closing_grain") &&
            paced.N("house_unfed_milli_days") > late.N("house_unfed_milli_days") &&
            paced.N("house_health_points") > late.N("house_health_points") &&
            paced.N("house_full_days") < late.N("house_full_days") &&
            paced.N("house_work_days") < late.N("house_work_days"),
            "ration deferral saved no grain or escaped its cost in fitness and work");
        // A pending care gap closes today. It cannot erase earlier openings
        // or turn a new enrolment into attendance before the next month.
        Check(local.N("closing_grain") >= local.N("review_requirement") &&
            local.N("house_care_gap") > 0 && local.N("house_training_open") == 0 &&
            paced.N("house_training_days") >= 20 && paced.N("teaching_open_days") >= 20 &&
            paced.N("enrolled") > 0 && paced.N("teaching_student_days") == 0 &&
            paced.N("teaching_teacher_days") == 0 && paced.N("new_qualifications") == 0,
            "rationed households lost viable classes or credited attendance before enrolment");
        var depleted = Social(natural.Batches[1], "songjiang");
        Check(depleted.N("house_missed_days") > 0 && depleted.N("house_training_days") < 20 &&
            depleted.N("teaching_open_days") < 20 && depleted.N("enrolled") == 0,
            "actual missed meals left a full training window despite early depletion");
        var early = Social(first, "songjiang");
        Check(early.N("house_training_days") < 20 && early.N("enrolled") == 0 &&
            early.N("house_health_points") > 0 && early.N("house_move_days") >= 10 &&
            first.Regions["songjiang"].MigrationPressure > 0 && early.N("productive_workers") < early.N("working_age") / 2,
            "long shortage left training, movement or work unchanged");
        world.AdvanceTo(60);
        var second = world.State.Batches[2];
        var next = Social(second, "suzhou");
        Check(next.N("house_training_days") < 20 && next.N("enrolled") == 0 &&
            next.N("teaching_held_days") > 0 && next.N("new_qualifications") == 0 &&
            next.N("training_completed") == 0 &&
            world.ReadWorldDay().Rows["teaching/suzhou"].N("active") == late.N("enrolled"),
            "existing learners lost their place or qualified without attending");
        var care = Social(second, "nanjing");
        Check(care.N("treatment_offered_days") > 0 && care.N("house_care_days") == 0 &&
            care.N("care_waiting") > 0 && care.N("care_waiting") == care.N("treatment_unserved") &&
            care.N("enrolled") == 0 && care.N("care_completed") == 0, "held time became free treatment");
        Console.WriteLine("PASS late and early interruption, continuing students, care and movement");
    }

    // Compare individual constraints in detached month inputs. Only the
    // original plan is submitted to World. None of these probes post a job.
    static void Boundaries()
    {
        const string region = "suzhou";
        DomainPlan Probe(MonthInput input)
        {
            var actual = EnvironmentRules.Plan(input);
            var offer = input.Environment.Rows["household/" + region];
            Fact Read(DomainPlan plan) => plan.Facts.Single(f =>
                f.Topic == "region_social_settled" && f.Subject == region);
            var baseline = Read(actual);
            if (input.Month == 1)
            {
                long committed = offer.N("house_canal_days");
                long limit = offer.N("house_work_limit");
                offer.Numbers["house_canal_days"] = committed + 30;
                offer.Numbers["house_work_limit"] = limit - 1;
                var shifted = Read(EnvironmentRules.Plan(input));
                Check(shifted.N("productive_workers") == baseline.N("productive_workers") - 1 &&
                    shifted.N("students") == baseline.N("students") &&
                    shifted.N("care_workers") == baseline.N("care_workers"),
                    "an additional thirty project days must use one worker-month");
                offer.Numbers["house_canal_days"] = committed;
                offer.Numbers["house_work_limit"] = limit;
                offer.Numbers["house_training_days"] = 19;
                Check(Read(EnvironmentRules.Plan(input)).N("enrolled") == 0, "early learner entry");
                offer.Numbers["house_training_days"] = 20;
                Check(Read(EnvironmentRules.Plan(input)).N("enrolled") > 0, "missing eligible students");
                offer.Numbers["teaching_open_days"] = 19;
                Check(Read(EnvironmentRules.Plan(input)).N("enrolled") == 0,
                    "household willingness replaced a missing teaching day");
                offer.Numbers["teaching_open_days"] = baseline.N("teaching_open_days");
                offer.Numbers["house_training_days"] = baseline.N("house_training_days");
            }
            if (input.Month == 3)
            {
                long formed = baseline.N("kin_formed");
                Check(formed > 0 && formed == baseline.N("new_households") &&
                    baseline.N("kin_opening") + baseline.N("kin_paired_shifts") ==
                    30 * formed + baseline.N("kin_progress") + baseline.N("kin_discarded"),
                    "a household requires 30 jointly attended shifts");
                // A day of willingness cannot replace prior joint attendance
                // or revoke a filing. Keep the old 19/20-day comparison.
                foreach (long days in new[] { 19L, 20L })
                {
                    offer.Numbers["house_formation_days"] = days;
                    Check(Read(EnvironmentRules.Plan(input)).N("new_households") == formed,
                        "intention rewrote actual formation");
                }
                offer.Numbers["house_formation_days"] = baseline.N("house_formation_days");
                offer.Numbers["kin_paired_shifts"]--;
                bool rejected = false;
                try { EnvironmentRules.Plan(input); }
                catch (InvalidOperationException) { rejected = true; }
                Check(rejected, "a missing joint shift still completed the household");
                offer.Numbers["kin_paired_shifts"]++;
            }
            return actual;
        }
        // Stagger the maturing cohort so participating adults can finish
        // a joint filing across the month boundary, as in KinChecks.
        var world = Start(o => o.Regions[region].Numbers["maturity_months"] = 3, Probe);
        var shifts = new ShiftAudit();
        shifts.AdvanceTo(world, 90);
        Check(Social(world.State.Batches[3], region).N("new_households") > 0, "controlled maturation");
        shifts.AdvanceTo(world, 360);
        CheckYear(world.State, shifts, controlled: true);
        Console.WriteLine("PASS project sharing and sustained training and household eligibility");
    }

    static void Housing()
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        var opening = Geography.Create(options);
        var world = Game.Open(options);
        world.AdvanceTo(30);
        var closed = world.State;
        Record Decision()
        {
            var frame = new DomainState();
            foreach (var id in opening.Regions.Keys) frame.Row("local/" + id);
            HouseholdClock.Plan(31, opening, options, closed, frame);
            return frame.Rows["local/suzhou"];
        }
        var baseline = Decision();
        var report = Social(closed.Batches[1], "suzhou");
        report.Numbers["housing_work_loss"] = 4;
        report.Numbers["productive_after_housing"] = report.N("productive_workers") - 4;
        var exposed = Decision();
        Check(exposed.N("house_formation_open") == 0 && baseline.N("house_formation_open") == 1 &&
            exposed.N("house_work_cap") == baseline.N("house_work_cap"),
            "prior housing damage charged twice or ignored for formation");
        Console.WriteLine("PASS housing exposure affects formation without duplicate labour loss");
    }

    static void Main()
    {
        Housing();
        Boundaries();
        Integrated();
        Interrupted();
    }
}
