using MingMo.Core;

internal static class KinChecks
{
    const string Site = "suzhou";
    static void Check(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }

    static World Start(Action<Opening> change = null, bool housing = false, bool move = false, string save = null)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        if (housing) options.Parameters["building_assets"] = new Record { Numbers = { ["enabled"] = 1 } };
        var o = Geography.Create(options);
        foreach (var k in new[] { "base_death_rate_bp", "hunger_death_rate_bp", "birth_rate_bp" })
            o.NaturePolicy.Numbers[k] = 0;
        var r = o.Regions[Site];
        r.Numbers["maturity_months"] = 3;
        r.Numbers["dependent_share_bp"] = 600;
        r.Numbers["care_need_bp"] = 0;
        change?.Invoke(o);
        var rules = new DomainRule[] {
            new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new("history","history/1",History.Initial,History.Plan),
            new("polities","polities/2",Polities.Initial,Polities.Plan),
            new("economy","economy/1",Economy.Initial,move ? Move : Economy.Plan),
            new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        };
        return save == null ? new World(o, options, rules) : World.Load(save, o, options, rules);
    }

    // Only the proposal is synthetic. World and the normal freight allocator
    // determine posting, passenger composition, time in transit and arrival.
    static DomainPlan Move(MonthInput input)
    {
        var plan = new DomainPlan { State = input.State };
        if (input.Month == 2)
            plan.Flows.Add(new FlowProposal { Kind = "migration", Origin = Site, Destination = "songjiang",
                People = 1, Purpose = "household_move", Basis = "kin_exit", Route = { "suzhou>songjiang" } });
        return plan;
    }

    static Record Kin(DomainState frame, string id = Site) => frame.Rows.TryGetValue("kin/" + id, out var k)
        ? k : throw new InvalidOperationException("No dated family decision for " + id);
    static Record Local(DomainState frame, string id = Site) => frame.Rows["local/" + id];
    static Record Census(World w) => w.State.Domains["environment"].Rows["social/" + Site];
    static Fact Report(World w, int month) => w.State.Batches[month].Facts["environment"]
        .Single(f => f.Topic == "region_social_settled" && f.Subject == Site);

    static void Form()
    {
        var w = Start();
        w.AdvanceTo(31);
        Check(Census(w).N("pending_adults") == 4, "Controlled maturation");
        Check(Kin(w.ReadWorldDay()).N("pairs") == 0, "Used a new adult before the next cut");
        w.AdvanceTo(32);
        var k = Kin(w.ReadWorldDay());
        Check(k.N("requested") == 2 && k.N("accepted") == 0 && k.N("paired_shifts") == 0 &&
            Census(w).N("pending_adults") == 4, "Requests became consent or formed a home");
        w.AdvanceTo(33);
        k = Kin(w.ReadWorldDay());
        Check(k.N("accepted") == 2 && k.N("handoffs") == 0 && k.N("paired_shifts") == 0,
            "Acceptance performed care");
        Check(k.N("formation") == 4 && w.ReadWorldDay().Rows
            .Where(p => p.Key.StartsWith("kin_case/" + Site + "/"))
            .All(p => p.Value.N("care_agreed") == 33 && p.Value.N("care_until") == 73),
            "The source hearth never attended or agreed to a limited mandate");
        w.AdvanceToSecond(33L * 86400 + 8 * 3600 - 1);
        Check(Kin(w.ReadWorldTime()).N("active") == 0, "Disclosed future attendance");
        w.AdvanceToSecond(33L * 86400 + 10 * 3600);
        var mid = Kin(w.ReadWorldTime());
        Check(mid.N("active") == 6 && mid.N("elapsed") == 7200 && mid.N("handoffs") == 0 &&
            Kin(w.ReadWorldDay()).N("progress") == 0, "Missing work in progress, or early handover receipt");
        w.AdvanceTo(34);
        k = Kin(w.ReadWorldDay());
        Check(k.N("handoffs") == 2 && k.N("progress") == 2 && k.N("paired_shifts") == 2 &&
            Local(w.ReadWorldDay()).N("kin_today") == 6, "No concurrent care and preparation");
        w.AdvanceTo(60);
        Check(Report(w, 2).N("new_households") == 0 && Kin(w.ReadWorldDay()).N("progress") == 54 &&
            Census(w).N("pending_adults") == 8, "Month-end completed unfinished households");
        w.AdvanceTo(62);
        var before = Census(w);
        long eligible = w.ReadWorldDay().Rows["vital/" + Site].N("eligible");
        w.AdvanceToSecond(62L * 86400 + 17 * 3600);
        Check(Census(w).N("pending_adults") == 8 && Kin(w.ReadWorldTime()).N("paired_shifts") == 4,
            "Filed before day close, or no finished attendance");
        w.AdvanceTo(63);
        k = Kin(w.ReadWorldDay());
        var after = Census(w);
        Check(k.N("formed") == 2 && k.N("progress") == 2 && after.N("pending_adults") == 4 && after.N("household_units") ==
            before.N("household_units") + 2 && after.N("observed_people") == before.N("observed_people"),
            "Two real completions failed to release four participants");
        w.AdvanceTo(64);
        Check(w.ReadWorldDay().Rows["vital/" + Site].N("eligible") == eligible + 4 &&
            Kin(w.ReadWorldDay()).N("returned") == 2, "No following-day feedback or reciprocal care");
        w.AdvanceTo(90);
        var links = w.State.Batches[3].Facts["kin"].Where(f => f.Subject == Site && f.N("filed") == 63).ToList();
        Check(links.Count == 2 && links.All(f => f.N("return_kept") == 10 && f.N("ended") == 73 &&
            f.N("last_return") == 73 && f.N("kept") == 30 && f.S("source") != f.S("hearth") &&
            f.S("hearth").Length > 0 && f.S("outcome") == "term_closed"),
            "A completed or absent agreement kept assigning care");
        Check(Report(w, 3).N("new_households") == 2, "Month-end lost or repeated real completions");
        Console.WriteLine("PASS contact, agreement, actual care, 30 joint shifts across a month, filing and return");
    }

    static void Sheltered()
    {
        var full = Start(housing: true);
        var shortOne = Start(o => {
            var r = o.Regions[Site];
            r.Numbers["asset/housing/opening"] = r.People - 1;
            r.Numbers["asset/housing/capacity_per_unit"] = 1;
        }, true);
        full.AdvanceTo(35);
        shortOne.AdvanceTo(35);
        var a = Kin(full.ReadWorldDay());
        var b = Kin(shortOne.ReadWorldDay());
        Check(a.N("paired_shifts") == 2 && b.S("condition") == "unhoused" && b.N("pairs") == 0 &&
            b.N("formation") == 0 && b.N("care") == 0 && a.N("pending") == b.N("pending") &&
            b.N("capacity") + 1 == shortOne.State.Accounts[Site].People, "Unavailable housing did not block agreement");
        Console.WriteLine("PASS one missing resident place blocks co-residence");
    }

    static World Limited(int duty) => Start(o => {
        var r = o.Regions[Site];
        // Four dependents in two bands. The first ends on Nov 30
        // plus two months (Jan 30), leaving two real care recipients.
        r.People = 9;
        r.Numbers["dependent_share_bp"] = 5000;
        r.Numbers["maturity_months"] = 2;
        r.Numbers["initial_qualified_bp"] = 10000;
        r.Numbers["qualified_service_slots"] = duty;
        r.Numbers["care_need_bp"] = 2000;
        r.Numbers["training_slots"] = 0;
    });

    static void MissingHelper()
    {
        var full = Limited(2);
        var shortOne = Limited(3);
        full.AdvanceTo(34);
        shortOne.AdvanceTo(34);
        var a = Kin(full.ReadWorldDay());
        var b = Kin(shortOne.ReadWorldDay());
        Check(a.N("handoffs") == 1 && a.N("paired_shifts") == 1 && b.N("self_care") == 1 &&
            b.N("handoffs") == 0 && b.N("paired_shifts") == 0 && b.N("progress") == 0,
            "Only actual handover can release both applicants");
        shortOne.AdvanceTo(35);
        var frame = shortOne.ReadWorldDay();
        var agreement = frame.Rows.Single(p => p.Key.StartsWith("kin_case/" + Site + "/")).Value;
        Check(agreement.N("broken") == 1 && agreement.S("action") == "reconsider" &&
            Kin(frame).N("formation") == 0, "Missed promise did not affect next choice");
        Console.WriteLine("PASS unable to hand over, applicant stays and next invitation is deferred");
    }

    static void Exit()
    {
        var w = Start(o => o.NaturePolicy.Numbers["base_death_rate_bp"] = 30);
        w.AdvanceTo(60);
        var frame = w.ReadWorldDay();
        var ended = frame.Rows.Where(p => p.Key.StartsWith("kin_case/" + Site + "/") &&
            p.Value.S("outcome") == "adult_loss").Select(p => p.Value).ToArray();
        Check(ended.Length > 0 && ended.Sum(a => a.N("progress")) > 0 &&
            Kin(frame).N("month_discarded") == ended.Sum(a => a.N("progress")),
            "A lost participant passed consent or progress to another person");
        Check(w.State.Batches[2].Facts["kin"].Any(a => a.Subject == Site && a.S("outcome") == "adult_loss"),
            "Lost interruption history");
        Console.WriteLine("PASS adult loss interrupts a household without removing past work");
    }

    static void MoveAndResume()
    {
        var w = Start(move: true);
        w.AdvanceToSecond(59L * 86400 + 10 * 3600);
        var copy = Start(move: true, save: w.Save());
        Check(copy.StateHash() == w.StateHash() && Kin(copy.ReadWorldTime()).N("active") == 6,
            "Interrupted day lost its active family shift");
        w.AdvanceTo(60);
        var frame = w.ReadWorldDay();
        var k = Kin(frame);
        Check(frame.Rows["vital/" + Site].N("outgoing") == 1 && k.N("departure_discarded") == 27 &&
            k.N("month_discarded") == 27 && k.N("progress") == 27 && k.N("pairs") == 1 &&
            k.N("month_paired_shifts") == 54, "Departure reused, erased or duplicated preparation");
        Check(w.State.Batches[2].Facts["kin"].Count(f => f.Subject == Site && f.S("outcome") == "migration") == 1,
            "Missing or duplicated departure interruption");
        var p1 = w.CommitDayPhase(61, "P1", w.DayPhaseToken());
        var reserved = Start(move: true, save: w.Save());
        var p2 = reserved.CommitDayPhase(61, "P2", p1.ResultToken);
        Check(reserved.CommitDayPhase(61, "P2", p1.ResultToken).ResultToken == p2.ResultToken,
            "Repeated a filing on resubmission");
        w.AdvanceTo(63);
        Check(Kin(w.ReadWorldDay()).N("formed") == 1, "Newly contacted residents took the missing pair's progress");
        w.AdvanceTo(75);
        copy.AdvanceTo(75);
        reserved.AdvanceTo(75);
        var s = w.State;
        Check(copy.StateHash() == w.StateHash() && reserved.StateHash() == w.StateHash() &&
            s.Accounts["songjiang"].MigrationIn == 1 && s.Accounts[Site].MigrationOut == 1 &&
            s.Batches[2].Facts["kin"].Count(f => f.Subject == Site && f.S("outcome") == "migration") == 1 &&
            w.ReadWorldDay().Rows.Where(p => p.Key.StartsWith("kin_case/songjiang/"))
                .All(p => p.Value.S("source").StartsWith("prior_hearth/songjiang/")),
            "Replayed a receipt, lost a traveller or transferred local permissions");
        Console.WriteLine("PASS migration, active-shift resume, retry and absence of transferred consent");
    }

    static void Legacy()
    {
        foreach (string mode in new[] { Game.LegacyBaseline, Game.CurrentBaseline, Game.QualificationBaseline, Game.EmploymentBaseline })
        {
            var world = Game.OpenNew(new WorldOptions(), mode);
            foreach (int d in new[] { 1, 30, 90, 211 })
            {
                world.AdvanceTo(d);
                Console.WriteLine($"{mode}/{d} {world.StateHash()}");
            }
        }
    }

    static void Main(string[] args)
    {
        if (args.Contains("legacy")) { Legacy(); return; }
        Form();
        MoveAndResume();
        MissingHelper();
        Sheltered();
        Exit();
    }
}
