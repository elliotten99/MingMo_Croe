using MingMo.Core;
using MingMo.Core.Continuity;

internal static class Program
{
    const string Id = "suzhou", Key = "treatment/" + Id;
    const int Day = World.SecondsPerDay, Start = 8 * 3600, End = 16 * 3600;
    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static Record Queue(World world) => world.ReadWorldDay().Rows[Key];
    static Record Time(World world) => world.ReadWorldTime().Rows[Key];

    static void Duration()
    {
        var world = Game.OpenNew(new WorldOptions(), Game.WorldBaseline);
        world.AdvanceTo(14);
        Check(world.ReadWorldDay().Rows.ContainsKey(Key), "Missing daily service queue");
        Check(Queue(world).N("waiting") == 0, "Incidence rounded up before enough resident-days");
        world.AdvanceTo(15);
        Check(Queue(world).N("waiting") == 1 && Queue(world).N("served") == 0,
            "New arrivals claimed a past shift");
        world.AdvanceToSecond(15 * Day + Start - 1);
        Check(Time(world).N("active") == 0 && Time(world).N("awaiting_first_shift") == 1 &&
            Time(world).N("shift_elapsed") == 0, "Future care visible");
        world.AdvanceToSecond(15 * Day + Start + 121);
        Check(Time(world).N("active") == 1 && Time(world).N("in_course") == 1 && Time(world).N("shift_elapsed") == 121 &&
            Time(world).N("completed") == 0, "Time failed to follow an active service");
        var resumed = Game.Restore(world.Save());
        Check(Time(resumed).N("shift_elapsed") == 121, "Restore lost partial shift");
        resumed.AdvanceTo(30);
        var report = resumed.State.Batches[1].Facts["environment"].Single(f =>
            f.Topic == "region_social_settled" && f.Subject == Id);
        Check(report.N("care_completed") == 0 && report.N("care_waiting") == 2 &&
            report.N("treatment_worker_days") == 16, "Month closed unfinished service or replayed labour");
        world.AdvanceToSecond(44 * Day + End - 1);
        Check(Time(world).N("completed") == 0, "Premature completion");
        world.AdvanceToSecond(44 * Day + End);
        Check(Time(world).N("completed") == 1 && Time(world).N("active") == 0, "No completion at real shift end");
        world.AdvanceTo(46);
        resumed.AdvanceTo(46);
        Check(resumed.StateHash() == world.StateHash(), "Paused path changed the queue");
        Check(world.ReadWorldDay().Rows["local/" + Id].N("house_waiting_present") == Queue(world).N("opening"),
            "Next day reread stale waiting list");
        Console.WriteLine("PASS daily incidence, actual service time, cross-month carry, release and resume");
    }

    // The detached allocation uses the same limits as World. One new case
    // is due after the first day's exposure. Turn off future incidence.
    static void Availability()
    {
        var region = new RegionSpec { Numbers = { ["care_slots"] = 1, ["care_labor_per_slot"] = 2,
            ["medicine_care_slots"] = 1, ["care_need_bp"] = 10000 } };
        Record Next(Record old, long workers = 2, long skill = 4, long stock = 1, long aid = 0, long relief = 0)
        {
            long waiting = old.N("waiting");
            var proposal = new Record { Numbers = {
                ["day"] = old.N("day") + 1, ["house_waiting_present"] = waiting,
                ["house_care_hold"] = Math.Min(workers, 2 * waiting), ["house_care_pool"] = 30 - waiting,
                ["house_full_fit"] = 30, ["house_light_fit"] = 30, ["house_occupied"] = waiting,
                ["house_qualified_present"] = skill, ["public_today"] = relief, ["public_care_today"] = relief } };
            return TreatmentClock.Plan(checked((int)old.N("day") + 1), region, old, proposal, 30, 0, stock, aid);
        }
        var home = new Record { Numbers = {
            ["day"]=1, ["house_care_pool"]=9, ["house_qualified_present"]=10,
            ["house_occupied"]=1, ["journey_workers"]=1, ["house_light_fit"]=9,
            ["house_full_fit"]=9, ["house_present_light"]=9, ["house_present_full"]=9 } };
        var eligible = TreatmentClock.Plan(1,region,new Record(),home,10,0,1,0);
        Check(eligible.N("eligible")==9,"the absent worker also cost a present caregiver");
        var first = Next(new Record());
        region.Numbers["care_need_bp"] = 0;
        Check(first.N("waiting") == 1 && first.N("served") == 0, "Incorrect daily arrivals");
        Check(Next(first, workers: 0).N("served") == 0, "No available caregiver");
        region.Numbers["care_slots"] = 0;
        var blocked = Next(first, aid: 1, relief: 2);
        Check(blocked.N("unserved") == 1 && blocked.N("served") == 0 && blocked.N("issued") == 0 &&
            blocked.N("work_cap") == 29, "Unstaffed or absent seat created treatment or lost a workday");
        region.Numbers["care_slots"] = 1;
        var noStock = Next(first, stock: 0);
        var noSkill = Next(first, skill: 0);
        var uncertain = Next(first, skill: 2);
        foreach (var row in new[] { noStock, noSkill, uncertain })
            Check(row.N("served") == 1 && row.N("workers") == 2 && row.N("qualified_workers") == 0 &&
                row.N("issued") == 0 && row.N("work_cap") == 27, "Ordinary care was lost or called medical");
        var course = Next(first);
        Check(course.N("issued") == 1 && course.N("progress") == 1 && course.N("qualified_workers") == 2,
            "Qualified service lacks its opening debit");
        for (int i = 0; i < 8; i++) course = Next(course, stock: 0);
        for (int i = 0; i < 6; i++) course = Next(course, skill: 0, aid: 1, relief: 2);
        Check(course.N("progress") == 9 && course.N("unserved") == 1 && course.N("workers") == 0,
            "Lost prior work or credited missing qualified shifts");
        for (int i = 0; i < 20; i++) course = Next(course, stock: 0);
        Check(course.N("progress") == 29 && course.N("completed") == 0 && course.N("month_issued") == 0,
            "Premature or double-paid course");
        course = Next(course);
        Check(course.N("medicated") == 1 && course.N("completed") == 1 && course.N("waiting") == 0 &&
            course.N("issued") == 0 && course.N("assisted") == 0, "A course did not close exactly once");

        var unstaffed = Next(first, stock: 0, aid: 1);
        var unfunded = Next(first, stock: 0, relief: 2);
        var delivered = Next(first, stock: 0, aid: 1, relief: 2);
        Check(unstaffed.N("workers") == 2 && unfunded.N("workers") == 2 &&
            delivered.N("workers") == 0 && delivered.N("aid") == 1 && delivered.N("served") == 1 &&
            delivered.N("work_cap") == unstaffed.N("work_cap") + 2,
            "Public help did not replace exactly the concurrent household shift");
        for (int i = 0; i < 29; i++) delivered = Next(delivered, stock: 0);
        Check(delivered.N("assisted") == 1 && delivered.N("completed") == 1 &&
            Next(delivered, aid: 1, relief: 2).N("aid") == 0, "Assistance counted the same case twice");
        Console.WriteLine("PASS no slot, no worker, no stock, uncertain skill, six missed shifts and exact handover");
    }

    static void RealIssues()
    {
        const string region = "middle_yangtze";
        const string key = "treatment/" + region;
        var world = Game.OpenNew(new WorldOptions(), Game.WorldBaseline);
        world.AdvanceToSecond(32L * Day + Start - 1);
        var account = world.State.Accounts[region];
        Check(account.CareMedicine > 0 && account.MedicineConsumed == 0, "Missing real inventory before issue");
        world.AdvanceToSecond(32L * Day + Start);
        var issued = world.State.Accounts[region];
        Check(issued.CareMedicine == account.CareMedicine - 1 && issued.MedicineConsumed == 1 &&
            world.ReadWorldTime().Rows[key].N("issued") == 1 &&
            world.ReadWorldTime().Rows[key].N("last_issue_at") == 32L * Day + Start &&
            world.ReadWorldTime().Rows[key].N("last_qualified_at") == 0 &&
            world.ReadWorldDay().Rows[key].N("issued") == 0, "Issue not posted exactly at shift start");
        var recovered = Game.Restore(world.Save());
        recovered.AdvanceTo(60);
        world.AdvanceTo(60);
        Check(recovered.StateHash() == world.StateHash(), "Resume duplicated medicine");
        var month = world.State.Batches[2];
        var report = month.Facts["environment"].Single(f => f.Topic == "region_social_settled" && f.Subject == region);
        Check(report.N("treatment_issued") > 0 && report.N("treatment_issued") == report.N("medicine_used") &&
            report.N("medicine_used") == world.State.Accounts[region].MedicineConsumed &&
            report.N("treatment_medicated") == 0 && month.Regions[region].MedicineUsed == 0,
            "Monthly settlement charged medicine twice or credited future service");
        world.AdvanceTo(62);
        Check(world.ReadWorldDay().Rows[key].N("medicated") == 1, "No qualified completion after 30 shifts");
        Console.WriteLine($"PASS real medicine custody, {report.N("medicine_used")} issues, no monthly redraw");
        // Compare each end-of-day stock with its predecessor. A withdrawal
        // cannot create a completion or leave work for an unrelated arrival.
        var previous = world.ReadWorldDay();
        long withdrawn = 0, aid = 0, noCredit = 0;
        for (int day = 63; day <= 180; day++)
        {
            world.AdvanceTo(day);
            var frame = world.ReadWorldDay();
            foreach (var pair in frame.Rows.Where(p => p.Key.StartsWith("treatment/", StringComparison.Ordinal)))
            {
                var row = pair.Value;
                var prior = previous.Rows[pair.Key];
                string localKey = "local/" + pair.Key.Substring("treatment/".Length);
                var local = frame.Rows[localKey];
                Check(row.N("opening") == prior.N("waiting") && row.N("opening") == local.N("house_waiting_present") &&
                    row.N("opening") + row.N("admitted") + row.N("received") == row.N("waiting") + row.N("completed") + row.N("exits") &&
                    prior.N("progress") + row.N("served") + row.N("received_shifts") == row.N("progress") + 30 * row.N("completed") +
                    row.N("withdrawn_shifts"), "Lost or inherited progress at " + pair.Key);
                Check(row.N("served") == row.N("workers") + row.N("aid") && row.N("served") <= row.N("opening") &&
                    row.N("aid") <= row.N("aid_capacity") && row.N("aid") <= local.N("public_care_today") &&
                    row.N("workers") == local.N("house_care_hold") && row.N("workers") <= local.N("house_care_offered") &&
                    row.N("work_cap") + row.N("workers") <= local.N("house_care_pool"), "Overlapping service shifts");
                withdrawn += row.N("withdrawn_shifts");
                aid += row.N("aid");
                if (row.N("aid_capacity") == 0) noCredit += local.N("public_care_today");
            }
            previous = frame;
        }
        Console.WriteLine($"PASS daily conservation through day 180, withdrawn shifts {withdrawn}, " +
            $"assisted {aid}, public shifts without verified credits {noCredit}");
    }

    static void Main()
    {
        Availability();
        Duration();
        RealIssues();
    }
}
