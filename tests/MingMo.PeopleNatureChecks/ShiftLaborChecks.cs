using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class ShiftLaborChecks
{
    private static void Check(bool ok, string error)
    {
        if (!ok) throw new InvalidOperationException(error);
    }

    private static void Reject(Action operation)
    {
        try { operation(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Expected refusal of invalid coverage.");
    }

    private static ResidentProjection Bind(ResidentProjection source, Func<ResidentSlice,bool> select,
        long count, params (string Key, string Value)[] changes)
    {
        var row = source.Slices.Single(select);
        foreach (var (key, value) in changes)
        {
            source = PeopleNatureGroups.Refine(source, source.Revision, row.Key, "fixture/" + key, key, value, count).Projection;
            row = source.Slices.Single(s => s.Labels.TryGetValue(key, out var v) && v == value &&
                row.Labels.All(kv => s.Labels[kv.Key] == kv.Value));
        }
        return source;
    }

    internal static void Run()
    {
        var choice = new Fact { Topic = "private_wage_labor_available", Subject = "r", Basis = "w3" };
        choice.Text["worker_group"] = WageLivelihoodRules.Group;
        choice.Text["task"] = WageLivelihoodRules.Task;
        choice.Numbers["as_of"] = 3;
        choice.Numbers["workers"] = choice.Numbers["nonfarm_workers"] = 4;
        choice.Numbers["trial_workers"] = choice.Numbers["renewal_willing_lower_bound"] = 2;
        choice.Numbers["source_paid_month"] = choice.Numbers["source_worked_hours"] = 2;
        choice.Numbers["source_paid_silver"] = choice.Numbers["paid_workers_remaining_lower_bound"] = 2;
        choice.Numbers["feedback_enabled"] = 1;
        choice.Numbers["all_resident_exits_since_pay"] = 0;
        choice.Text["prior_work_cohort"] = "prior";
        choice.Text["prior_shift"] = "w2";
        choice.Text["payment_receipt"] = "receipt";
        choice.Refs.Add("pay2");

        ShiftLaborAllocation Read(ResidentProjection? view = null, long limit = 2) =>
            ShiftLaborAllocation.Read("r", 3, 4, choice, limit, view);
        var net = Read();
        Check(net.MatchesTrial("r", 3, 4) && !net.MatchesTrial("other", 3, 4) &&
            !net.MatchesTrial("r", 2, 4) && !net.MatchesTrial("r", 3, 2),
            "A different region, service period or net pool was charged");
        var pool = WageWorkPartition.Read("r", 3, 4, choice, null);
        bool Trial(ResidentSlice s) => s.Labels["choice"] == "trial";
        bool Renewal(ResidentSlice s) => s.Labels["choice"] == "renewal";
        var same = Bind(pool, Renewal, 2, ("shift_use","Free"), ("shift_basis","today"),
            ("prior_work_cohort","prior"), ("cohort_relation","same"), ("cohort_basis","bound"));
        var alternate = Bind(pool, Trial, 2, ("shift_use","Free"), ("shift_basis","today"),
            ("prior_work_cohort","prior"), ("cohort_relation","excluded"), ("cohort_basis","bound"));
        var mixed = Bind(same, Trial, 2, ("shift_use","Free"), ("shift_basis","today"),
            ("prior_work_cohort","prior"), ("cohort_relation","excluded"), ("cohort_basis","bound"));
        Check(Read(same).Identity == "same_cohort" && Read(same).Renewal == 2 &&
            Read(alternate).Identity == "distinct_replacement" && Read(alternate).DistinctTrial == 2 &&
            Read().Identity == "unidentified" && Read().Total == 2 && Read().Renewal == 0 &&
            Read(mixed, 4).IdentityFor(3) == "mixed" && Read(mixed, 4).IdentityFor(1) == "unidentified",
            "Unidentified paid workers acquired a past identity or a different identity.");
        var occupied = Bind(Bind(pool, Trial, 2, ("shift_use","CareDuty")), Renewal, 2, ("shift_use","PublicDuty"));
        var denied = Bind(Bind(pool, Trial, 2, ("task_eligibility","denied")), Renewal, 2, ("task_eligibility","denied"));
        Check(Read(occupied).Reason == "no_free_shift" && Read(occupied).Identity == "no_work" &&
            Read(denied).Reason == "no_qualification" && Read(same, 0).Reason == "no_response",
            "No hours, no eligibility and no reply must remain separate.");
        var one = Bind(pool, Trial, 1, ("shift_use","Free"), ("shift_basis","available"));
        one = Bind(one, s => Trial(s) && !s.Labels.ContainsKey("shift_use"), 1, ("shift_use","OtherWork"));
        Check(Read(one).Total == 1, "Other work consumed more than its own shift.");
        var paid = new Fact { Topic = "private_wage_settled", Subject = "r", Basis = "pay3" };
        paid.Text["worker_group"] = WageLivelihoodRules.Group;
        paid.Text["task"] = WageLivelihoodRules.Task;
        paid.Text["employer"] = "r";
        paid.Text["recipient"] = WageGroupCustody.HolderId("r");
        paid.Numbers["as_of"] = paid.Numbers["term_end"] = 3;
        paid.Numbers["accepted_limit"] = 2;
        paid.Numbers["worked_hours"] = paid.Numbers["unit_wage"] = paid.Numbers["paid_silver"] =
            paid.Numbers["fiber_used"] = paid.Numbers["output_units"] = 1;
        paid.Refs.Add(choice.Basis);
        Check(Read(same).ProjectPaid(paid).Slices.Single(s => s.Labels.ContainsKey("pay_basis")).Labels["choice"] == "renewal" &&
            Read(alternate).ProjectPaid(paid).Slices.Single(s => s.Labels.ContainsKey("pay_basis")).Labels["choice"] == "trial",
            "Payroll assigned to the wrong cleared pool.");
        Reject(() => Read(occupied).ProjectPaid(paid));
        paid.Numbers["term_end"] = 2;
        Reject(() => Read(same).ProjectPaid(paid));
        paid.Numbers["term_end"] = 3;
        paid.Refs.Clear();
        Reject(() => Read(alternate).ProjectPaid(paid));
        var empty = new Fact { Topic = choice.Topic, Subject = "r", Basis = "empty" };
        empty.Text["worker_group"] = WageLivelihoodRules.Group;
        empty.Text["task"] = WageLivelihoodRules.Task;
        empty.Numbers["as_of"] = 3;
        empty.Numbers["nonfarm_workers"] = empty.Numbers["workers"] = empty.Numbers["trial_workers"] =
            empty.Numbers["renewal_willing_lower_bound"] = 0;
        Check(ShiftLaborAllocation.Read("r", 3, 0, empty, 2).Reason == "no_workers", "Missing allocation.");
        empty.Numbers["nonfarm_workers"] = 4;
        Check(ShiftLaborAllocation.Read("r", 3, 4, empty, 2).Reason == "no_willing_workers", "Missing willingness.");
        choice.Numbers["trial_workers"] = 0;
        choice.Numbers["workers"] = 2;
        Check(Read().Reason == "renewal_unproved" && Read().Total == 0 && Read().IdentityFor(0) == "no_work",
            "Prior pay silently filled a new shift.");
        Console.WriteLine("Controlled: no workers, no willingness and unproven renewal separated.");
        Console.WriteLine("Controlled: same 2, excluded trial 2, anonymous trial 2, fully occupied 0, other job leaves 1; ineligible and missing reply separate. Invalid payroll refused.");

        var state = ArrivalJointPresenceChecks.Case(false);
        var ticket = state.FlowPools["fixture:a"];
        var presence = ResidentArrivalPresence.Read(state, ticket.Id, 8)!;
        var arrived = ResidentArrivalIntake.OnSettlement(state.Batches[ticket.SettledMonth], ticket);
        var bound = Bind(arrived, _ => true, 3, ("current_cutoff",presence.Cutoff), ("current_group",presence.Group),
            ("current_qualification","clerical"), ("qualification_basis","recognized"), ("shift_use","Free"),
            ("shift_day","241"), ("shift_business","filing"), ("shift_basis","office"));
        long Available(ResidentProjection? p, string business = "filing", int day = 241) =>
            ArrivalShiftCapacity.Read(presence, p, business, day, "clerical").Available;
        Check(Available(null) == 0 && Available(pool) == 0 && Available(arrived) == 0 &&
            Available(bound) == 2 && Available(bound, "other") == 0 && Available(bound, day: 242) == 0,
            "Anonymous exits, unrelated work or historical custody inflated arrival work.");
        Reject(() => Read(bound));
        Console.WriteLine("Controlled: ticket 9, anonymous loss 1, recognized and free subset 3 => safe 2; no proof, historical arrival, stale day, other case => 0.");
    }
}
