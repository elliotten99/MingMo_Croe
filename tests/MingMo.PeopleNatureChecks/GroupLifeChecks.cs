using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class GroupLifeChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void CheckGuard()
    {
        const string region = "fixture";
        var row = new Fact { Topic = CommittedGroupLife.RegionTopic, Subject = region, Basis = "fixture:cut" };
        row.Numbers["month"] = 1;
        row.Numbers["births"] = 0;
        row.Numbers["deaths"] = 0;
        row.Numbers["migration_in"] = 1;
        row.Numbers["migration_out"] = 0;
        var account = new Account { People = 10 };
        var first = PopulationPressure.Advance(region, 1, PopulationPressure.Initial(10),
            account, null, null, null).State;
        try
        {
            PopulationPressure.Advance(region, 2, first, account, null, null, null, row);
        }
        catch (ArgumentException e) when (e.Message == "Life postings disagree with the real resident account")
        {
            Check(first.N("observed_people") == 10 && first.N("month") == 1, "A rejected input altered the cutoff.");
            Console.WriteLine("Conflicting migration receipt rejected; population and prior cutoff unchanged.");
            return;
        }
        throw new InvalidOperationException("Unsettled population entered local pressure.");
    }

    internal static void Run(bool requireWorldConsumer = false)
    {
        var world = Game.Open(new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false });
        GroupLifeEvent? birth = null, death = null, arrival = null;
        for (int month = 1; month <= 9 && (birth == null || death == null || arrival == null); month++)
        {
            world.AdvanceTo(month * 30);
            var state = world.State;
            var batch = state.Batches[month];
            foreach (var region in batch.Regions.Keys)
            {
                var events = CommittedGroupLife.Read(batch, region, state.FlowPools);
                Check(events.Select(x => x.Id).Distinct().Count() == events.Count, "Duplicate event IDs.");
                birth ??= events.FirstOrDefault(x => x.Kind == GroupLifeKind.Birth);
                death ??= events.FirstOrDefault(x => x.Kind == GroupLifeKind.CensusDeath);
                if (arrival != null) continue;
                arrival = events.FirstOrDefault(x => x.Kind == GroupLifeKind.Arrival);
                if (arrival == null) continue;
                var ticket = state.FlowPools[arrival.Source];
                var departure = CommittedGroupLife.Read(state.Batches[ticket.StartMonth], ticket.Origin, state.FlowPools)
                    .Single(x => x.Kind == GroupLifeKind.Departure && x.Source == ticket.Id);
                Check(departure.People == arrival.People && departure.Day < arrival.Day &&
                    departure.Id != arrival.Id && departure.Region != arrival.Region,
                    "Departure and arrival must settle the same people at different cutoffs.");
                Console.WriteLine($"native migration D{departure.Day}->{arrival.Day} {departure.Region}->{arrival.Region} {arrival.People} {ticket.Id}");
                if (requireWorldConsumer)
                {
                    Fact Pressure(Batch cutoff, string place) => cutoff.Facts["environment"].Single(f =>
                        f.Topic == "group_pressure" && f.Subject == place);
                    var source = Pressure(batch, ticket.Origin);
                    Check(source.Refs.Contains(departure.Id) && source.N("actual_migration_out") >= departure.People,
                        "The next cutoff did not read the committed departure.");
                    Console.WriteLine($"source {source.Subject} M{month} read {source.N("actual_migration_out")} out / {source.N("actual_migration_in")} in; backlog {source.N("livelihood_backlog")}, pressure {source.N("migration_pressure")}");
                    var marketChoices = batch.Facts["economy"].Where(f =>
                        f.Topic == "regional_migration_admission" && f.S("origin") == ticket.Origin).ToArray();
                    long newDepartures = CommittedGroupLife.Read(batch, ticket.Origin, state.FlowPools)
                        .Where(e => e.Kind == GroupLifeKind.Departure).Sum(e => e.People);
                    Console.WriteLine($"M{month} {ticket.Origin} requested {marketChoices.Sum(f => f.N("requested"))}, " +
                        $"host allocated {marketChoices.Sum(f => f.N("offered"))}, actually departed {newDepartures}");
                    world.AdvanceTo((month + 1) * 30);
                    var destination = Pressure(world.State.Batches[month + 1], ticket.Destination);
                    Check(destination.Refs.Contains(arrival.Id) && destination.N("actual_migration_in") >= arrival.People &&
                        destination.N("newcomers_unassessed") >= arrival.People,
                        "The next destination cutoff did not read the settled arrivals as newcomers.");
                    Console.WriteLine($"destination {destination.Subject} M{month + 1} read {destination.N("actual_migration_in")} actual / {destination.N("newcomers_unassessed")} unassessed");
                }

            }
        }
        Check(birth != null && death != null && arrival != null, "Missing ordinary case through M9.");
        Console.WriteLine($"native births {birth!.People} {birth.Source}, anonymous deaths {death!.People} {death.Source}");
        var nextSocial = world.State.Batches[birth.Day / 30 + 1].Facts["environment"].Single(f =>
            f.Topic == "region_social_settled" && f.Subject == birth.Region);
        Check(nextSocial.N("births") == birth.People && nextSocial.N("working_age") + nextSocial.N("dependents") ==
            nextSocial.N("people"), "Actual births did not reach existing regional dependency accounting.");
        Console.WriteLine($"native next social D{nextSocial.N("day")}, births observed {nextSocial.N("births")}, dependents {nextSocial.N("dependents")}, household food need {nextSocial.N("household_food_need")}");


        var adult = new ResidentPlacement("fixture:adult", "fixture:home", birth.Region, "", true, 0);
        var proof = new Fact { Topic = "resident_birth_care_committed", Subject = "fixture:child", Basis = "fixture:assignment" };
        proof.Numbers["day"] = birth.Day;
        proof.Numbers["people"] = 1;
        proof.Text["region"] = birth.Region;
        proof.Text["household"] = adult.Household;
        proof.Text["caregiver"] = adult.Person;
        proof.Text["birth"] = birth.Id;
        proof.Refs.Add(birth.Id);
        Check(CommittedGroupLife.ReadBirthCareHousehold(birth, adult, "fixture:coverage", proof) == null,
            "Birth and shared household label alone implied care responsibility.");
        proof.Refs.Add("fixture:coverage");
        Check(CommittedGroupLife.ReadBirthCareHousehold(birth, adult, "fixture:coverage", proof) == adult.Household,
            "Same committed coverage was ignored.");
        var traveling = new ResidentPlacement(adult.Person, adult.Household, birth.Region, "fixture:ticket", true, 0);
        Check(CommittedGroupLife.ReadBirthCareHousehold(birth, traveling, "fixture:coverage", proof) == null,
            "A traveler was counted as a local caregiver.");

        var profile = new SocietyProfile { MaturityMonths = 2 };
        var cfg = new RegionEnvironmentDefinition { Society = profile, ReferencePeople = 10, NeedPerMonth = 10 };
        var first = SocietyRules.PlanMonth("fixture", 1, cfg, SocietyRules.InitialState(10, profile),
            new PopulationSnapshot { People = 10 }, 10);
        var afterBirth = new PopulationSnapshot { People = 11, Births = 1 };
        var second = SocietyRules.PlanMonth("fixture", 2, cfg, first.State, afterBirth, 11);
        var third = SocietyRules.PlanMonth("fixture", 3, cfg, second.State, afterBirth, 11);
        Check(second.Audit.HouseholdFoodNeed == 1 && second.Audit.ProductiveWorkers == 10 &&
            second.Audit.Matured == 0 && third.Audit.Matured == 1 && third.Audit.ProductiveWorkers == 11,
            "Birth became labor before the original dependency duration.");
        Console.WriteLine($"synthetic short maturity food {second.Audit.HouseholdFoodNeed}; work {first.Audit.ProductiveWorkers}/{second.Audit.ProductiveWorkers}/{third.Audit.ProductiveWorkers}");
    }
}
