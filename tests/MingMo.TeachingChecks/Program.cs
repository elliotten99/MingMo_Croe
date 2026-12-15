using MingMo.Core;
using MingMo.Core.Continuity;

internal static class Program
{
    const string Region = "suzhou", Key = "teaching/" + Region;
    const int Day = World.SecondsPerDay;
    static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }
    static Fact Social(World world) => world.State.Batches[world.Day / 30].Facts["environment"]
        .Single(f => f.Topic == "region_social_settled" && f.Subject == Region);
    static Record Read(World world) => world.ReadWorldTime().Rows[Key];

    static void Opening()
    {
        var world = Game.OpenNew(new WorldOptions(), Game.WorldBaseline);
        world.AdvanceTo(30);
        var first = Social(world);
        Check(first.N("enrolled") > 0 && first.N("students") == 0 && first.N("teachers") == 0 &&
            first.N("teaching_student_days") == 0 && first.N("training_completed") == 0,
            "An admission retroactively booked its first month");
        Check(Read(world).N("active") == first.N("enrolled") && Read(world).N("pending") == 0,
            "Admitted cohort or certificate missing");
        long start = 30L * Day;
        world.AdvanceToSecond(start + 8*3600 - 1);
        Check(Read(world).N("students") == 0 && Read(world).N("elapsed") == 0, "Anticipated attendance");
        world.AdvanceToSecond(start + 12*3600);
        var noon = Read(world);
        Check(noon.N("students") == first.N("enrolled") && noon.N("teachers") > 0 &&
            noon.N("elapsed") == 4*3600, "Missing joint attendance");
        world.AdvanceToSecond(start + 13*3600 - 1);
        Check(Read(world).N("elapsed") == noon.N("elapsed"), "Break counted as class");
        world.AdvanceToSecond(start + 13*3600 + 17);
        var restored = Game.Restore(world.Save());
        Check(Read(restored).N("elapsed") == 4*3600 + 17, "Interrupted class was restarted");
        world.AdvanceToSecond(start + 17*3600 - 1);
        Check(Read(world).N("remaining") == 1, "Last second disappeared");
        world.AdvanceTo(31);
        var receipt = world.ReadWorldDay().Rows[Key];
        Check(receipt.N("month_student_days") == first.N("enrolled") && receipt.N("month_teacher_days") == 1,
            "Shift not posted exactly once");
        restored.AdvanceTo(90);
        world.AdvanceTo(90);
        Check(world.StateHash() == restored.StateHash() && Social(world).N("training_completed") == 0 &&
            Social(world).N("new_qualifications") == 0, "Legacy month or restore accelerated graduation");
        Console.WriteLine("PASS real admission, attendance, lunch, last second and restoration");
        world.AdvanceTo(120);
        var delayed = world.ReadWorldDay().Rows[Key];
        Check(delayed.N("active") == first.N("enrolled") && delayed.N("credit_days") > 0 &&
            delayed.N("credit_days") < 90 * first.N("enrolled") && delayed.N("month_held_days") > 0 &&
            delayed.N("completed") == 0, "Lost shifts did not postpone assessment");
        // Food and work vary with the other regions. Follow the first class
        // through its actual holds, retaining its exact original curriculum.
        long earned = delayed.N("credit_days"), required = 90 * first.N("enrolled");
        int review = 120;
        while (earned < required && review < 300)
        {
            review += 30;
            world.AdvanceTo(review - 1);
            var ready = Read(world);
            Check(ready.N("pending") == 0 && ready.N("certified") == 0 &&
                (ready.N("ready") == first.N("enrolled")) == (ready.N("credit_days") == required),
                "Course completion bypassed legal review");
            world.AdvanceTo(review);
            var status = world.ReadWorldDay().Rows[Key];
            earned += status.N("month_student_days");
            Check(earned <= required && status.N("certified") == 0, "Excess attendance or premature licence");
            if (earned < required)
                Check(status.N("credit_days") == earned && status.N("pending") == 0 &&
                    status.N("completed") == 0, "Held pupils lost credit or completed early");
        }
        var due = world.ReadWorldDay().Rows[Key];
        Check(earned == required && due.N("completed") == first.N("enrolled") &&
            due.N("pending") == due.N("completed"), "Review did not match attendance");
        world.AdvanceTo(review + 29);
        Check(Read(world).N("review_day") == review && Read(world).N("completed") == first.N("enrolled") &&
            Read(world).N("certified") == 0, "Credential changed between reviews");
        world.AdvanceTo(review + 30);
        var certified = world.ReadWorldDay().Rows[Key];
        Check(certified.N("certified") == due.N("completed") && certified.N("pending") == 0 &&
            Social(world).N("new_qualifications") == certified.N("certified"), "Missing legal review");
        Console.WriteLine($"PASS {delayed.N("credit_days")} initial student-days, " +
            $"{earned - delayed.N("credit_days")} makeup student-days, review day {review}, " +
            $"{certified.N("certified")} licences on day {review + 30}");
        world.AdvanceTo(360);
        var state = world.State;
        long taught = 0, paused = 0, carried = 0;
        foreach (var batch in state.Batches.Values)
        {
            foreach (var social in batch.Facts["environment"].Where(f => f.Topic == "region_social_settled"))
            {
                long students = social.N("teaching_student_days"), teachers = social.N("teaching_teacher_days");
                Check(social.N("teaching_days") == 30 && students + teachers + social.N("kin_days") + social.N("house_work_days") ==
                    social.N("teaching_available_days") && students <= 4 * teachers &&
                    social.N("productive_workers") <= social.N("house_work_limit"),
                    "A class reused working hours or lacked a teacher");
                taught += students;
                paused += social.N("teaching_held_days");
            }
            if (!batch.Facts.TryGetValue("migration_progress", out var progress)) continue;
            foreach (var record in progress.Where(r => r.S("kind") == "training"))
            {
                long credit = record.N("attended_days", -1), total = record.N("curriculum_days");
                Check(credit >= 0 && credit < total && record.N("count") > 0 &&
                    record.N("remaining") == (total - credit + 29) / 30 &&
                    (credit == 0 || record.N("last_lesson_day") >= record.N("started_month") * 30 + credit), "Departure lost course progress");
                carried += credit * record.N("count");
            }
        }
        Check(taught > 0 && paused > 0 && carried > 0 && state.Batches[review / 30 + 2].Facts["environment"].Single(f =>
            f.Topic == "region_social_settled" && f.Subject == Region).N("new_qualifications") == 0,
            "No actual classes or a certificate was redeemed twice");
        Console.WriteLine($"PASS 19 regions, 12 months, student-days {taught}, held {paused}, carried {carried}");
    }

    static void Limits()
    {
        var region = new RegionSpec { Numbers = { ["training_slots"] = 3, ["students_per_teacher"] = 2 } };
        var prior = new Record { Numbers = { ["day"] = 30 } };
        var roster = new Record { Text = { ["id"] = "school" }, Numbers = {
            ["count"] = 3, ["curriculum_days"] = 60, ["attended_days"] = 0,
            ["started_month"] = 1, ["remaining"] = 2 } };
        var local = new Record { Numbers = { ["day"] = 31, ["house_training_open"] = 1,
            ["house_full_fit"] = 20, ["house_work_cap"] = 18, ["house_occupied"] = 1,
            ["house_care_hold"] = 1, ["house_qualified_present"] = 6,
            ["canal_today"] = 1, ["public_today"] = 1, ["service_today"] = 1 } };
        Record Proposal() => TeachingClock.Plan(31, region, prior, local, 20, new[] { roster });
        var shared = Proposal();
        Check(shared.N("students") == 2 && shared.N("teachers") == 1 && shared.N("held") == 1 &&
            shared.N("work_cap") == 15 && local.N("house_work_cap") == 18,
            "Claimed a reserved worker or failed the class-size limit");
        local.Numbers["house_qualified_present"] = 5;
        var absent = Proposal();
        Check(absent.N("students") == 0 && absent.N("work_cap") == 18 && absent.S("reason") == "no_teacher",
            "An assigned professional simultaneously taught");
        local.Numbers["house_qualified_present"] = 6;
        region.Numbers["training_slots"] = 0;
        Check(Proposal().N("students") == 0, "Intent without seats created attendance");
        region.Numbers["training_slots"] = 3;
        local.Numbers["house_training_open"] = 0;
        Check(Proposal().N("students") == 0, "Absentees received credit");
        var rows = TeachingClock.Credit(roster, 3, 2, 31).ToArray();
        Check(rows.Length == 2 && rows.Sum(c => c.N("count")) == 3 &&
            rows.Single(c => c.N("attended_days") == 1).N("count") == 2 &&
            rows.Single(c => c.N("attended_days") == 0).N("count") == 1, "An absent pupil inherited a lesson");
        bool duplicate = false;
        try { TeachingClock.Credit(rows[0], 2, 2, 31).ToArray(); }
        catch (InvalidOperationException) { duplicate = true; }
        Check(duplicate && TeachingClock.Credit(rows[0], 2, 2, 33).Single().N("attended_days") == 2,
            "A repeated or interrupted lesson fabricated extra attendance");
        roster.Numbers["count"] = 1;
        var surviving = TeachingClock.Credit(roster, 3, 2, 31).Single();
        Check(surviving.N("attended_days") == 0 && surviving.N("count") == 1,
            "Lost participants granted a replacement credit");
        bool rejected = false;
        try { TeachingClock.Credit(roster, 1, 1, 30).ToArray(); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "Same-day enrolment was allowed to attend a prior class");
        Console.WriteLine("PASS teacher intersection, competing work, absent seats, interruption and subgroup exits");
    }

    static void Main()
    {
        Limits();
        Opening();
    }
}
