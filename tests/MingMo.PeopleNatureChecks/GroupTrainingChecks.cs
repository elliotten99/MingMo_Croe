using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class GroupTrainingChecks
{
    private const string Region = "test_region";
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static Fact CommittedAdmission()
    {
        var fact = new Fact { Topic = GroupTrainingAdmission.Topic, Subject = Region, Basis = "admission/1" };
        fact.Text["region"] = Region;
        fact.Text["group"] = "group:local_work";
        fact.Text["provider"] = "office:local_training";
        fact.Text["offer"] = "offer/1";
        fact.Text["group_acceptance"] = "accept/1";
        fact.Text["authority"] = "permit/1";
        fact.Refs.AddRange(new[] { "offer/1", "accept/1", "permit/1" });
        fact.Numbers["as_of"] = 1;
        fact.Numbers["start_month"] = 2;
        fact.Numbers["offered"] = 3;
        fact.Numbers["accepted"] = 2;
        fact.Numbers["seats"] = 2;
        return fact;
    }

    public static void Run()
    {
        var profile = new SocietyProfile { InitialQualifiedBp = 2000, TrainingSlots = 4,
            TrainingMonths = 2, StudentsPerTeacher = 2, QualifiedServiceSlots = 1 };
        var config = new RegionEnvironmentDefinition { ReferencePeople = 20, NeedPerMonth = 10, Society = profile };
        var original = SocietyRules.InitialState(20, profile);
        var account = new PopulationSnapshot { People = 20 };
        var first = SocietyRules.PlanGroupTrainingMonth(Region, 1, config, original, account, 20, null!, 0);
        Check(first.Audit.Enrolled == 0, "No received consent must not start a course.");
        Check(SocietyRules.PlanMonth(Region, 1, config, original, account, 20).Audit.Enrolled == 4,
            "The existing default path must keep its prior recruitment.");

        var evidence = CommittedAdmission();
        var admission = GroupTrainingAdmission.Read(evidence, Region, 2);
        Check(admission?.Seats == 2, "Valid scope did not expose two authorized seats.");
        Check(GroupTrainingAdmission.Read(evidence, Region, 3) == null &&
            GroupTrainingAdmission.Read(evidence, "elsewhere", 2) == null, "Stale or other-region terms were reused.");
        var invalid = CommittedAdmission();
        invalid.Refs.Remove("accept/1");
        Check(GroupTrainingAdmission.Read(invalid, Region, 2) == null, "An offer alone was accepted.");
        invalid = CommittedAdmission();
        invalid.Numbers["seats"] = 3;
        Check(GroupTrainingAdmission.Read(invalid, Region, 2) == null, "Intake exceeded the accepted terms.");

        var no = SocietyRules.PlanGroupTrainingMonth(Region, 2, config, first.State, account, 20, null!, 0);
        var yes = SocietyRules.PlanGroupTrainingMonth(Region, 2, config, first.State, account, 20, admission!, 3);
        var unavailableLearners = SocietyRules.PlanGroupTrainingMonth(Region, 2, config, first.State, account, 20,
            admission!, 0);
        var noHours = SocietyRules.PlanGroupTrainingMonth(Region, 2, config, first.State,
            new PopulationSnapshot { People = 20, PublicLaborDue = 20 }, 20, admission!, 2);
        Check(yes.Audit.Enrolled == 2 && yes.Audit.Students == 2 && yes.Audit.Teachers == 1 &&
            yes.State.Training.Single().Id.Contains("admission%2F1", StringComparison.Ordinal),
            "Admission created no linked performance or exceeded its scope.");
        Check(yes.Audit.ProductiveWorkers + 3 == no.Audit.ProductiveWorkers && no.Audit.Enrolled == 0 &&
            noHours.Audit.PublicLaborUsed == 20 && noHours.Audit.Enrolled == 0 &&
            unavailableLearners.Audit.Enrolled == 0, "Teaching did not share real hours or required no actual learners.");
        var third = SocietyRules.PlanGroupTrainingMonth(Region, 3, config, yes.State, account, 20, null!, 0);
        var fourth = SocietyRules.PlanGroupTrainingMonth(Region, 4, config, third.State, account, 20, null!, 0);
        var thirdNo = SocietyRules.PlanGroupTrainingMonth(Region, 3, config, no.State, account, 20, null!, 0);
        var fourthNo = SocietyRules.PlanGroupTrainingMonth(Region, 4, config, thirdNo.State, account, 20, null!, 0);
        Check(yes.Audit.NewQualifications == 0 && third.Audit.NewQualifications == 0 &&
            third.Audit.TrainingCompleted == 2 && third.Audit.Enrolled == 0 &&
            fourth.Audit.NewQualifications == 2 && fourth.Audit.QualifiedProductive == fourthNo.Audit.QualifiedProductive + 2,
            "Completed terms did not wait for the next qualified worker allocation.");
        Check(first.State.LastMonth == 1 && first.State.Training.Count == 0, "Planning mutated the common cutoff state.");
        Console.WriteLine($"M2 enrollment {yes.Audit.Enrolled}/{no.Audit.Enrolled}, studied/taught {yes.Audit.Students}/{yes.Audit.Teachers}, "
            + $"productive {yes.Audit.ProductiveWorkers}/{no.Audit.ProductiveWorkers}; true work blocked {noHours.Audit.Enrolled}, "
            + $"M3 completed {third.Audit.TrainingCompleted}, M4 qualified productively {fourth.Audit.QualifiedProductive}/{fourthNo.Audit.QualifiedProductive}");
    }
}
