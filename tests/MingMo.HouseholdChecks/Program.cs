using MingMo.Core;
using MingMo.Core.Continuity;
using MingMo.Core.People.Livelihood;

internal static class Program
{
    const string Region = "suzhou";
    const string Local = "local/" + Region;
    static readonly WorldOptions Options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
    static readonly Opening Opening = Geography.Create(Options);

    static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    static DomainState Propose(WorldState closed, long eaten = 2)
    {
        var frame = new DomainState();
        foreach (string id in Opening.Regions.Keys)
        {
            var row = frame.Row("local/" + id);
            row.Numbers["day"] = closed.Day + 1;
            row.Numbers["opened_people"] = closed.Accounts[id].People;
            row.Numbers["need"] = 2;
            row.Numbers["eaten"] = eaten;
        }
        HouseholdClock.Plan(closed.Day + 1, Opening, Options, closed, frame);
        Check(frame.Rows.Count == Opening.Regions.Count && frame.Rows[Local].N("eaten") == eaten,
            "decision wrote outside local proposal or changed a ration");
        return frame;
    }

    static Record Next(WorldState closed) => Propose(closed).Rows[Local];

    static void Participation(WorldState state)
    {
        // Same actual meal, same debt, same usable people. Only the
        // disposition of the missing portion differs at this decision cut.
        var prior = Propose(state, 1);
        state.Domains[World.DayFrame] = prior;
        state.Day = 1;
        var shortage = Next(state);
        prior.Rows[Local].Numbers["paced_grain"] = 1;
        var reserve = Next(state);
        Check(reserve.N("house_health_load") > 0 &&
            reserve.N("house_health_load") == shortage.N("house_health_load") &&
            reserve.N("house_work_cap") == shortage.N("house_work_cap") &&
            shortage.N("house_training_open") == 0 && reserve.N("house_training_open") == 1 &&
            shortage.N("house_formation_open") == 0 && reserve.N("house_formation_open") == 1,
            "the regional burden suppressed every fit household, or disappeared");
        state.Accounts[Region].Grain = 0;
        var empty = Next(state);
        Check(empty.N("house_training_open") == 0 && empty.N("house_formation_open") == 0,
            "earlier restraint supplied a depleted household");
        Console.WriteLine("PASS unchanged debt and actual workforce, separate food access and participation");
    }

    static void Scarcity(WorldState state)
    {
        var first = Next(state);
        var shortage = Propose(state, 0);
        Check(first.N("house_health_load") == 0 && first.N("house_training_open") == 1 &&
            first.S("house_choice") == shortage.Rows[Local].S("house_choice") &&
            first.N("house_work_cap") == shortage.Rows[Local].N("house_work_cap"),
            "P1 learned its own future or closed the school early");
        var residents = state.Accounts[Region];
        Check(residents.Grain == Opening.Regions[Region].Grain &&
            !state.Domains[World.DayFrame].Rows[Local].Numbers.ContainsKey("house_work_cap"),
            "planning changed closed custody");
        // Controlled ration histories at the same cut, without invoking a second settlement.
        state.Domains[World.DayFrame] = shortage;
        state.Day = 1;
        residents.Grain = 0;
        var single = Next(state);
        Check(single.N("house_work_cap") == first.N("house_work_cap") &&
            single.N("house_training_open") == 0 && single.S("house_choice") == "seek_food",
            "one missed ration should switch plans without instant disability");
        for (int day = 2; day <= 7; ++day)
        {
            state.Domains[World.DayFrame] = Propose(state, 0);
            state.Day = day;
        }
        var hungry = Next(state);
        Check(hungry.N("house_health_load") > single.N("house_health_load") &&
            hungry.N("house_work_cap") < single.N("house_work_cap") &&
            hungry.N("house_seek_move") == 1 && hungry.N("house_choice_day") > 2,
            "repeated hardship did not affect work and migration");
        residents.Grain = Opening.Regions[Region].Grain;
        state.Domains[World.DayFrame] = Propose(state);
        state.Day++;
        var rest = Next(state);
        Check(rest.N("house_health_load") > 0 && rest.S("house_choice") == "recover" &&
            rest.N("house_seek_move") == 0, "recovery reset at first meal");
        for (int day = 9; day <= 28; ++day)
        {
            state.Domains[World.DayFrame] = Propose(state);
            state.Day = day;
        }
        Check(Next(state).N("house_work_cap") == first.N("house_work_cap"), "never resumed work");
    }

    static Fact Social(WorldState state) => state.Batches[state.Month].Facts["environment"]
        .Single(f => f.Subject == Region && f.Topic == "region_social_settled");

    static void Care(WorldState state)
    {
        var before = Next(state);
        var social = Social(state);
        var previous = state.Domains[World.DayFrame].Rows[Local];
        var queue = state.Domains[World.DayFrame].Rows["treatment/" + Region];
        long other = social.N("qualified_service_workers") +
            social.N("household_formation_workers");
        if (!previous.Numbers.ContainsKey("service_today")) other += social.N("service_workers");
        if (!previous.Numbers.ContainsKey("public_today")) other += social.N("public_labor_used");
        Check(before.N("house_social_day") == 30 && before.N("house_care_gap") == 0 &&
            queue.N("waiting") == 2 && queue.N("unserved") == 0 &&
            before.N("house_waiting_present") == queue.N("waiting") &&
            before.N("house_care_hold") == queue.N("waiting") &&
            before.N("house_work_cap") == social.N("working_age") - other - 2 * queue.N("waiting") &&
            before.N("house_students") == 0 && social.N("students") == 0 && social.N("enrolled") > 0,
            "charged ongoing care or schooling twice");
        previous.Numbers["house_health_load"] = 2500;
        previous.Numbers["need"] = previous.Numbers["eaten"] = 2;
        var recovering = Next(state);
        Check(recovering.N("house_health_load") > 0 && recovering.S("house_choice") == "recover",
            "month boundary erased nutritional history");
        // Two new unpaid cases after the last reported month. The old
        // social totals stay immutable and cannot supply a second shift.
        previous.Numbers["treatment_pending"] += 2;
        previous.Numbers["treatment_unserved"] += 2;
        Check(Next(state).N("house_health_load") > recovering.N("house_health_load"),
            "withdrawn care did not delay recovery");
        previous.Numbers["house_health_load"] = 0;
        var waiting = Next(state);
        Check(waiting.N("house_care_gap") == 2 && waiting.N("house_care_hold") == before.N("house_care_hold") + 2 &&
            waiting.N("house_work_cap") == before.N("house_work_cap") - 4 &&
            waiting.S("house_choice") == "care" && waiting.N("house_training_open") == 0,
            "patients and proposed relief carers still working");
        var residents = state.Accounts[Region];
        residents.MigrationOut++;
        residents.People--;
        residents.Numbers["skill_out/qualification_unknown"] = 1;
        Check(Next(state).N("house_qualified_present") == before.N("house_qualified_present"),
            "qualification-unknown departure removed an unrelated qualification");
        residents.Numbers["skill_out/qualification_unknown"] = 0;
        residents.Numbers["skill_out/qualified"] = 1;
        Check(Next(state).N("house_qualified_present") == before.N("house_qualified_present") - 1,
            "qualified departure retained a skill");
        residents.MigrationIn++;
        residents.People++;
        residents.Numbers["skill_in/qualification_unknown"] = 1;
        Check(Next(state).N("house_qualified_present") == before.N("house_qualified_present") - 1,
            "unidentified replacement created a qualification");
        residents.Numbers["skill_in/qualification_unknown"] = 0;
        residents.Numbers["skill_in/qualified"] = 1;
        Check(Next(state).N("house_qualified_present") == before.N("house_qualified_present"),
            "qualified arrival ignored");
        residents.Numbers["skill_in/qualified"] = 0;
        residents.Numbers["skill_out/qualified"] = 0;
        residents.MigrationIn--;
        residents.MigrationOut--;
        residents.MigrationOut += residents.People;
        residents.MigrationIn += residents.People;
        var replaced = Next(state);
        Check(replaced.N("house_waiting_present") == 0 && replaced.N("house_care_hold") == 0 &&
            replaced.N("house_work_cap") == 0 && replaced.N("house_qualified_present") == 0,
            "replacement residents inherited unproved care, labour or skills");
        residents.MigrationIn -= residents.People;
        residents.People = 0;
        Check(Next(state).S("house_choice") == "absent", "empty region originated a plan");
    }

    static void Wage(WorldState state)
    {
        var batch = state.Batches[state.Month];
        string holder = WageGroupCustody.HolderId(Region);
        var wallet = state.Accounts[holder];
        var residents = state.Accounts[Region];
        var basis = "test/payment";
        var payment = new Fact { Topic = "private_wage_settled", Subject = Region, Basis = basis,
            Text = { ["recipient"] = holder, ["employer"] = Region, ["worker_group"] = WageLivelihoodRules.Group,
                ["task"] = WageLivelihoodRules.Task },
            Numbers = { ["as_of"] = batch.Month, ["unit_wage"] = 1, ["worked_hours"] = 1,
                ["output_units"] = 1, ["fiber_used"] = 1, ["paid_silver"] = 1, ["funding/test"] = 1 },
            Refs = { "test" } };
        batch.Facts.TryAdd("settlement", new List<Fact>());
        batch.Facts["settlement"].Add(payment);
        wallet.Silver = 1;
        wallet.Text["last_wage_basis"] = basis;
        wallet.Numbers["last_wage_hours"] = 1;
        wallet.Numbers["last_wage_month"] = batch.Month;
        wallet.Numbers["last_wage_migration_out"] = residents.MigrationOut;
        wallet.Numbers["last_wage_deaths"] = residents.Deaths;
        var notice = WagePaymentNotice.Create(batch, wallet, payment);
        string id = notice.Topic + "/" + Uri.EscapeDataString(basis);
        var receipt = new Observation { Id = id, Topic = notice.Topic, Source = notice.Sender,
            Recipient = notice.Recipient, SourceMonth = 1, BatchId = batch.Id, DueMonth = 2,
            ReceivedMonth = 2, Values = notice.Values, Status = "pending" };
        receipt.Values.Numbers["sent_day"] = 30;
        receipt.Values.Numbers["due_day"] = 31;
        receipt.Values.Numbers["received_day"] = 31;
        receipt.Values.Text["received_commit"] = "correspondence-day/" + new string('a', 64) + "/31";
        state.SignalPools.Add(id, receipt);
        var unknown = Next(state);
        Check(unknown.N("house_paid_present") == 0, "wallet alone disclosed pay");
        receipt.Status = "received";
        var seen = Next(state);
        Check(seen.N("house_paid_present") == 1 && seen.S("house_choice") == "paid_work" &&
            seen.N("house_qualified_present") == unknown.N("house_qualified_present") &&
            wallet.Silver == 1 && !seen.Text.Values.Contains(basis) && !seen.Refs.Any(),
            "receipt did not inform work or created a skill, debit or private reference");
        residents.MigrationOut++;
        residents.People--;
        Check(Next(state).N("house_paid_present") == 0 && Next(state).S("house_choice") != "paid_work",
            "uncertain presence renewed a paid shift");
    }

    static void Formation()
    {
        // Compress only Suzhou's opening age bands. Earlier cohorts can
        // attend 30 joint shifts before the third band matures in review three.
        var opening = Geography.Create(Options);
        opening.Regions[Region].Numbers["maturity_months"] = 4;
        var world = new World(opening, Options, new[] {
            new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("history","history/1",History.Initial,History.Plan),
            new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan),
            new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan),
            new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        });
        world.AdvanceTo(90);
        var report = Social(world.State);
        long matured = report.N("matured"), formed = report.N("new_households");
        Check(matured > 0 && formed > 0 && formed == report.N("kin_formed"),
            $"Suzhou review three matured {matured} and formed {formed}");
        world.AdvanceTo(91);
        var next = world.ReadWorldDay().Rows[Local];
        Check(next.N("house_social_day") == 90 && next.N("house_matured") == matured &&
            next.N("house_new_households") == formed, "missing concurrent household transitions");
    }

    static void Main(string[] args)
    {
        var world = Game.Open(Options);
        Participation(world.State);
        Scarcity(world.State);
        if (args.Contains("participation")) return;
        world.AdvanceTo(30);
        Care(world.State);
        world.AdvanceTo(31);
        Wage(world.State);
        world.AdvanceTo(90);
        Check(Social(world.State).N("training_completed") == 0 &&
            Social(world.State).N("new_qualifications") == 0, "registration was counted as a month of instruction");
        // The first class may be suspended when food, time or teachers run short.
        world.AdvanceTo(120);
        while (world.Day < 240 && world.ReadWorldDay().Rows["teaching/" + Region].N("completed") == 0)
            world.AdvanceTo(world.Day + 30);
        var state = world.State;
        var learners = Next(state);
        Check(learners.N("house_training_completed") == Social(state).N("training_completed") &&
            learners.N("house_training_completed") > 0 &&
            learners.N("house_qualified_present") == state.Accounts[Region].QualifiedWorkers,
            "apprenticeship conferred early qualification");
        world.AdvanceTo(world.Day + 30);
        state = world.State;
        var next = Next(state);
        Check(next.N("house_new_qualifications") == Social(state).N("new_qualifications") &&
            next.N("house_new_qualifications") > 0 && next.N("house_social_day") == world.Day &&
            next.N("house_new_households") == Social(state).N("new_households") &&
            next.N("house_matured") == Social(state).N("matured"),
            "missing closed family and career transitions");
        // Formation depends on the actual recovery window. Check every
        // available review in months 8-10, including the original ninth.
        for (int day = Math.Max(world.Day,240); day <= 300; day += 30)
        {
            world.AdvanceTo(day);
            state = world.State;
            var plan = Propose(state);
            var households = state.Batches[state.Month].Facts["environment"]
                .Where(f => f.Topic == "region_social_settled").ToArray();
            Check(households.Length == Opening.Regions.Count &&
                households.All(f => plan.Rows["local/" + f.Subject].N("house_new_households") == f.N("new_households") &&
                    plan.Rows["local/" + f.Subject].N("house_matured") == f.N("matured")),
                "closed household transitions at day " + day);
            bool matured = households.Sum(f => f.N("matured")) > 0;
            if (day == 270) Check(matured,"original ninth-month maturation");
        }
        Formation();
        Console.WriteLine("PASS household scarcity, recovery, care, mobility, payment, training and formation");
    }
}
