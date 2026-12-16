using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class HouseholdCareAttributionChecks
{
    internal static void Run()
    {
        const string region = "north_china", cutoff = "controlled/month/8/society/north_china";
        const string driverCustody = "controlled/carer-presence", childCustody = "controlled/dependent-presence";
        var caregiver = new ResidentPlacement("controlled/carer", "controlled/home", region, "", true, 236);
        var dependent = new ResidentPlacement("controlled/dependent", caregiver.Household, region, "", true, 236);
        var report = new Fact { Topic = "region_social_settled", Subject = region };
        foreach (string key in new[] { "people", "dependents", "working_age", "household_units", "care_need",
                     "care_waiting", "care_completed", "external_care_completed", "care_workers", "medicine_used",
                     "medicine_care_workers", "productive_workers", "productive_units", "qualified",
                     "qualified_productive", "clerical_service_workers", "public_labor_used", "household_food_need" })
            report.Numbers[key] = 0;
        report.Numbers["month"] = 8;
        report.Numbers["day"] = 240;
        report.Numbers["care_workers"] = 3;
        report.Numbers["medicine_care_workers"] = 2;
        report.Numbers["external_care_completed"] = 4;
        var settled = CommittedSociety.Read(cutoff, report);
        Fact Evidence(string topic, string id, string illness) => new()
        {
            Topic = topic, Subject = caregiver.Person, Basis = id,
            Text = { ["household"] = caregiver.Household, ["region"] = region, ["dependent"] = illness },
            Numbers = { ["worker_months"] = 1 }
        };
        var right = Evidence(HouseholdCareAttribution.AuthorizedTopic, "controlled/authority", dependent.Person);
        right.Numbers["day"] = 237;
        right.Numbers["through_day"] = 240;
        right.Refs.AddRange(new[] { driverCustody, childCustody });
        var done = Evidence(HouseholdCareAttribution.PerformedTopic, "controlled/completed", dependent.Person);
        done.Numbers["day"] = 240;
        done.Text["authorization"] = right.Basis;
        done.Text["cutoff"] = cutoff;
        done.Refs.AddRange(new[] { right.Basis, cutoff });

        HouseholdCareAttribution? Check(Fact committedLifeDuty, Fact? completedDuty, long prior = 0,
            ResidentPlacement? currentDependent = null, long priorForCaregiver = 0) => HouseholdCareAttribution.Read(settled,
                caregiver, currentDependent ?? dependent, driverCustody, childCustody, committedLifeDuty, completedDuty,
                prior, priorForCaregiver);

        var outcome = Check(right, done);
        var competing = Evidence(HouseholdCareAttribution.PerformedTopic, "controlled/competing-case", dependent.Person);
        competing.Numbers["day"] = 240;
        competing.Text["authorization"] = right.Basis;
        competing.Text["cutoff"] = cutoff;
        competing.Refs.AddRange(new[] { right.Basis, cutoff });
        if (settled.OrdinaryCareWorkerMonths != 1 || outcome?.WorkerMonths != 1 || outcome.UnattributedWorkerMonths != 0 ||
            outcome.Source != cutoff || Check(right, competing, 1) != null || report.N("care_workers") != 3 ||
            Check(right, null) != null)
            throw new InvalidOperationException("One settled ordinary worker-month duplicated or was funded by medicine/public work.");
        right.Numbers["day"] = 240;
        if (Check(right, done) != null) throw new InvalidOperationException("After-the-fact authorization was accepted.");
        right.Numbers["day"] = 237;
        right.Numbers["through_day"] = 239;
        if (Check(right, done) != null) throw new InvalidOperationException("Expired authorization was accepted.");
        right.Numbers["through_day"] = 240;
        done.Numbers["day"] = 241;
        if (Check(right, done) != null) throw new InvalidOperationException("Another day's work was attributed to this month.");
        done.Numbers["day"] = 240;
        var onRoad = new ResidentPlacement(dependent.Person, dependent.Household, region, "real-ticket", true, 239);
        if (Check(right, done, currentDependent: onRoad) != null)
            throw new InvalidOperationException("Missing same-household presence confirmed a completed local duty.");
        report.Numbers["care_workers"] = 4;
        settled = CommittedSociety.Read(cutoff, report);
        var secondDependent = new ResidentPlacement("controlled/another-dependent", caregiver.Household, region, "", true,
            dependent.LastChangedDay);
        var secondRight = Evidence(HouseholdCareAttribution.AuthorizedTopic, "controlled/another-duty", secondDependent.Person);
        secondRight.Numbers["day"] = 237;
        secondRight.Numbers["through_day"] = 240;
        secondRight.Refs.AddRange(new[] { driverCustody, "controlled/second-dependent-presence" });
        var secondAction = Evidence(HouseholdCareAttribution.PerformedTopic, "controlled/another-action", secondDependent.Person);
        secondAction.Numbers["day"] = 240;
        secondAction.Text["authorization"] = secondRight.Basis;
        secondAction.Text["cutoff"] = cutoff;
        secondAction.Refs.AddRange(new[] { secondRight.Basis, cutoff });
        HouseholdCareAttribution? Second(long priorForCaregiver) => HouseholdCareAttribution.Read(settled, caregiver,
            secondDependent, driverCustody, "controlled/second-dependent-presence", secondRight, secondAction, 1,
            priorForCaregiver);
        if (Second(0)?.WorkerMonths != 1 || Second(1) != null)
            throw new InvalidOperationException("A second valid duty bypassed the same caregiver's committed monthly bound.");
        right.Numbers["worker_months"] = 2;
        done.Numbers["worker_months"] = 2;
        if (Check(right, done) != null)
            throw new InvalidOperationException("One caregiver took two worker-months from a larger regional pool.");
        Console.WriteLine("Controlled ordinary pool of 2: previously used carer cannot claim another legitimate duty, and a single two-worker-month receipt is rejected.");
        Console.WriteLine("Controlled settled social pool: care 3 minus 2 medical = 1 ordinary worker-month; external care 4 stays separate. Exactly one bounded attribution; no second pool debit or late/expired authority.");
    }
}
