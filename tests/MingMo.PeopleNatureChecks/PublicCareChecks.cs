using MingMo.Core;

internal static class PublicCareChecks
{
    private static void Check(bool matches, string message)
    {
        if (!matches) throw new InvalidOperationException(message);
    }

    internal static void Run(bool daily = false)
    {
        var options = new WorldOptions { StartYear = 1644, Seed = 0, Shock = false, HistoryEnabled = false };
        if (daily) options = Game.PrepareNewOptions(options);
        string? witness = null;
        string? witnessedRegion = null;
        long witnessedWorkers = 0;
        DomainPlan Observe(MonthInput input)
        {
            var actual = EnvironmentRules.Plan(input);
            if (witness != null) return actual;
            var used = actual.Facts.FirstOrDefault(f => f.Topic == "region_social_settled" &&
                f.N("prior_public_care_completed") > 0 && f.N("external_care_completed") > 0);
            if (used == null) return actual;

            if (daily) Check(input.DailyHouseholdRations.ContainsKey(used.Subject),
                "Ordinary daily resident consumption was not posted");
            var previous = input.PreviousFacts["public"];
            var source = previous.Single(f => f.Topic == "local_recovery_completed" && f.Subject == used.Subject);
            Fact Social(DomainPlan plan) => plan.Facts.Single(f =>
                f.Topic == "region_social_settled" && f.Subject == used.Subject);
            DomainPlan Alter(IEnumerable<Fact> completions)
            {
                try
                {
                    input.PreviousFacts["public"] = completions.ToList();
                    return EnvironmentRules.Plan(input);
                }
                finally { input.PreviousFacts["public"] = previous; }
            }

            var omittedPlan = Alter(previous.Where(f => f != source));
            var omitted = Social(omittedPlan);
            var unsupported = new Fact { Topic = source.Topic, Subject = source.Subject, Basis = source.Basis };
            foreach (var p in source.Text) unsupported.Text.Add(p.Key, p.Value);
            foreach (var p in source.Numbers) unsupported.Numbers.Add(p.Key, p.Value);
            unsupported.Refs.AddRange(source.Refs);
            unsupported.Numbers["workers_used"] = source.N("workers_used") - 1;
            var withheld = Social(Alter(previous.Select(f => f == source ? unsupported : f)));
            Check(omitted.N("external_care_completed") == 0 && withheld.N("external_care_completed") == 0 &&
                withheld.N("prior_public_care_completed") == 0,
                "A report without corresponding shared work cannot count as delivered care");
            Check(used.N("external_care_completed") <= source.N("care_units") &&
                used.N("prior_public_care_work_used") == source.N("workers_used"),
                "Residents affected and work cannot exceed the actual prior service");
            Check(used.Refs.Contains($"local_recovery_completed/{used.Subject}/{input.Month - 1}") &&
                used.Refs.Contains($"region_social_settled/{used.Subject}/{input.Month - 2}"),
                "The cross-domain read preserves the act and physical shift");
            Check(used.N("people") == omitted.N("people") && used.N("births") == omitted.N("births") &&
                used.N("deaths") == omitted.N("deaths") && used.N("migration_in") == omitted.N("migration_in") &&
                used.N("migration_out") == omitted.N("migration_out"),
                "Reading care cannot relabel settled demographic moves");
            Check(withheld.N("productive_workers") == omitted.N("productive_workers") &&
                withheld.N("care_waiting") == omitted.N("care_waiting"),
                "Failed work leaves later health and labor at the no-service result");
            witnessedRegion = used.Subject;
            witnessedWorkers = used.N("productive_workers");
            witness = $"actual region={used.Subject} work=M{source.N("labor_month")} close=M{source.N("as_of")} " +
                $"read=M{input.Month} shared work={used.N("prior_public_care_work_used")} " +
                $"care={used.N("external_care_completed")}/{omitted.N("external_care_completed")} " +
                $"productive work={used.N("productive_workers")}/{omitted.N("productive_workers")} " +
                $"agricultural work={actual.Regions[used.Subject].AbleWorkers}/{omittedPlan.Regions[used.Subject].AbleWorkers} " +
                $"waiting={used.N("care_waiting")}/{omitted.N("care_waiting")} " +
                $"grant sessions={source.N("grant_sessions")} cloth={source.N("cloth_used")}";
            return actual;
        }

        DomainRule Rule(string id, string version, Func<Opening, DomainState> initial,
            Func<MonthInput, DomainPlan> plan) =>
            new(id, version, initial, plan) { ImplementationId = SourceIdentity.Sha256 };
        var rules = new[]
        {
            Rule("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            Rule("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            Rule("environment","environment/1",EnvironmentRules.Initial,Observe),
            Rule("history","history/1",History.Initial,History.Plan),
            Rule("polities","polities/2",Polities.Initial,Polities.Plan),
            Rule("economy","economy/1",Economy.Initial,Economy.Plan),
            Rule("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        };
        var world = new World(Geography.Create(options), options, rules);
        for (int month = 1; month <= 18 && ((!daily && month <= 10) || witness == null); month++)
            world.AdvanceTo(month * 30);
        Check(witness != null, "No ordinary case met the fixed evidence window");

        if (daily)
        {
            var committed = world.State.Batches[world.State.Month].Facts["environment"].Single(f =>
                f.Topic == "region_social_settled" && f.N("external_care_completed") > 0 &&
                f.N("prior_public_care_completed") > 0 && f.Subject == witnessedRegion);
            Check(committed.N("productive_workers") == witnessedWorkers, "Ordinary World did not commit the observed labor");
            Console.WriteLine($"Daily baseline D{world.State.Day} {witness}");
            return;
        }
        var state = world.State;
        var transit = state.FlowPools.Values.Where(f => f.Kind == "migration" &&
            f.Origin == "southwest" && f.Destination == "sichuan" && f.Status == "settled" && f.SettledMonth == 9).ToArray();
        var social = state.Batches[10].Facts["environment"].Single(f =>
            f.Topic == "region_social_settled" && f.Subject == "sichuan");
        var care = state.Batches[9].Facts["public"].Where(f =>
            f.Topic == "local_recovery_completed" && f.Subject == "sichuan").Sum(f => f.N("care_units"));
        Console.WriteLine(witness);
        Console.WriteLine($"Sichuan M9 native arrivals from southwest={transit.Sum(f => f.People)}, " +
            $"M10 aggregate intake={social.N("migration_in")}, prior actual care={care}, " +
            $"regional productive workers={social.N("productive_workers")}; no household membership inferred");
    }
}
