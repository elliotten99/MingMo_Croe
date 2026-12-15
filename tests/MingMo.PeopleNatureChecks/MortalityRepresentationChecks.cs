using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class MortalityRepresentationChecks
{
    private const string Region = "fixture";

    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    private static EnvironmentDefinition Definition(int rate, bool qualificationOnly, bool training)
    {
        var content = new EnvironmentDefinition { QualificationTransport = qualificationOnly,
            Policy = new NaturePolicy { BirthRateBp = 0, BaseDeathRateBp = rate, HungerDeathRateBp = 0,
                WeatherVariationBp = 0 } };
        content.Basins.Add("water", new BasinDefinition());
        content.Regions.Add(Region, new RegionEnvironmentDefinition {
            ReferencePeople = 3, Basin = "water", NeedPerMonth = 3,
            YieldPerHarvest = 6, HarvestMonths = new[] { 2 }, YieldByMonthBp = Enumerable.Repeat(10000, 12).ToArray(),
            Society = new SocietyProfile { CompositionEnabled = true, InitialQualifiedBp = qualificationOnly ? 5000 : 7000,
                InitialClericalQualified = qualificationOnly ? 0 : 1, TrainingSlots = training ? 1 : 0, TrainingMonths = 1 }
        });
        return content;
    }

    private static (EnvironmentPlan First, EnvironmentPlan Next) RunCase(EnvironmentDefinition content, bool detail)
    {
        // A copied display partition has no connection to the physical
        // planner. The separate World tests cover coordination and persistence.
        if (detail)
        {
            var groups = content.QualificationTransport
                ? new Dictionary<string,long> { ["qualified"] = 1, ["qualification_unknown"] = 2 }
                : new Dictionary<string,long> { ["clerical"] = 1, ["other_qualified"] = 1, ["other_residents"] = 1 };
            var projection = PeopleNatureGroups.FromResidents(Region, "fixture:physical-opening", 3,
                new RegionSettlement { ResidentGroups = new SortedDictionary<string,long>(groups) });
            var displayed = projection;
            foreach (var slice in new[] { projection.Slices.First(), projection.Slices.Last() })
                displayed = PeopleNatureGroups.Refine(displayed, displayed.Revision, slice.Key,
                    "fixture:display-selection", "display", "detailed", 1).Projection;
            Check(displayed.People == 3 && displayed.Slices.Sum(slice => slice.People) == 3 &&
                displayed.Slices.Sum(slice => slice.Labels.ContainsKey("display") ? slice.People : 0) == 2,
                "Detail no longer designates a subset of the same physical residents.");
        }

        EnvironmentPlan Assess(EnvironmentState state, PopulationSnapshot population, int month) =>
            EnvironmentRules.PlanMonth(content, state, new Dictionary<string, PopulationSnapshot> { [Region] = population },
                Array.Empty<EnvironmentalModifier>(), month, month * 30, 1640, month, 0);
        var firstPlan = Assess(EnvironmentRules.InitialState(content),
            new PopulationSnapshot { People = 3, Grain = 3, Need = 3 }, 1);
        var closure = firstPlan.Regions[Region];
        var next = Assess(firstPlan.State,
            new PopulationSnapshot { People = 3 - closure.Deaths, Deaths = closure.Deaths, Grain = 3, Need = 3 }, 2);
        return (firstPlan, next);
    }

    private static void CheckLosses(int rate, int expected, bool qualificationOnly)
    {
        var content = Definition(rate, qualificationOnly, false);
        var coarse = RunCase(content, false);
        var detailed = RunCase(content, true);
        foreach (var path in new[] { coarse, detailed })
        {
            var mortality = path.First.Facts.Single(f => f.Kind == "resident_mortality_settled");
            var buckets = path.First.Regions[Region].ResidentGroups;
            Check(mortality.Values["estimated_deaths"] == expected && mortality.Values["actual_deaths"] == expected &&
                mortality.Values["pre_death_people"] == 3 && mortality.Values["post_death_people"] == 3 - expected &&
                buckets.Keys.Sum(k => mortality.Values["deaths/" + k]) == expected, "Physical mortality was not conserved.");
            foreach (var bucket in buckets)
                Check(mortality.Values["pre_death/" + bucket.Key] ==
                      mortality.Values["deaths/" + bucket.Key] + mortality.Values["post_death/" + bucket.Key] &&
                    mortality.Values["post_death/" + bucket.Key] == bucket.Value, "Parent group losses changed custody.");
        }
        var a = coarse.Next.Regions[Region];
        var b = detailed.Next.Regions[Region];
        Check(a.Produced == b.Produced && a.AbleWorkers == b.AbleWorkers,
            "Representing the cohort changed physical labor or crop production.");
        if (expected == 3) Check(a.Produced == 0 && a.AbleWorkers == 0, "Extinct region still produced.");
        if (expected == 1)
        {
            var mortality = detailed.First.Facts.Single(f => f.Kind == "resident_mortality_settled");
            Check(mortality.Values["deaths/" + (qualificationOnly ? "qualification_unknown" : "clerical")] == 1 &&
                mortality.Values["deaths/" + (qualificationOnly ? "qualified" : "other_qualified")] == 0,
                "A parent that suffered no actual loss was conflated with a parent that did.");
        }
        Console.WriteLine($"death {expected}/3 in both representations, buckets={coarse.First.Regions[Region].ResidentGroups.Count}; next workers {a.AbleWorkers}/{b.AbleWorkers}, grain {a.Produced}/{b.Produced}");
    }

    internal static int Run()
    {
        CheckLosses(10000, 3, true);
        CheckLosses(3334, 1, true);
        CheckLosses(3334, 1, false);
        var content = Definition(0, true, true);
        foreach (bool detail in new[] { false, true })
        {
            var training = RunCase(content, detail);
            var first = training.First.Facts.Single(f => f.Kind == "region_social_settled").Values;
            var next = training.Next.Facts.Single(f => f.Kind == "region_social_settled").Values;
            Check(first["training_completed"] == 1 && first["students"] == 1 && first["teachers"] == 1 &&
                first["new_qualifications"] == 0 && next["new_qualifications"] == 1,
                "A representation change delayed training or credited unfinished qualification.");
        }
        Console.WriteLine("Both representations used one student's shift and one teacher's shift; one qualification effective next cutoff.");
        return 0;
    }
}
