using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class WorkIntersectionChecks
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Reject(Action invalid)
    {
        try { invalid(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Unproved coverage accepted.");
    }

    public static void Run()
    {
        const string work = "case/a";
        const int day = 49;
        var census = new RegionSettlement { ResidentGroups = { ["clerical"] = 4, ["other_residents"] = 4 } };
        var prior = PeopleNatureGroups.FromResidents("sample", "opening", 8, census);
        string Skill(ResidentProjection view) => view.Slices.Single(s => s.Labels["qualification"] == "clerical" &&
            !s.Labels.ContainsKey("shift_use")).Key;
        // Durable authority is distinct from a shift slot, even when labels expire.
        var basis = PeopleNatureGroups.Refine(prior, prior.Revision, Skill(prior), "right/1", "right", "a", 4).Projection;
        var other = basis.Slices.Single(s => !s.Labels.ContainsKey("right"));
        basis = PeopleNatureGroups.Refine(basis, basis.Revision, other.Key, "right/2", "right", "b", 2).Projection;
        var window = ResidentShiftIntersection.Open(basis, work, day);
        ResidentShiftIntersection Apply(ResidentShiftIntersection w, string key, ShiftEvidence e, long n, string proof)
            => w.WithEvidence(w.ProjectionAt(day), key, proof, work, day, e, n);
        foreach (var kind in new[] { ShiftEvidence.PublicDuty, ShiftEvidence.CareDuty, ShiftEvidence.Free })
            window = Apply(window, Skill(window.ProjectionAt(day)), kind, kind == ShiftEvidence.Free ? 2 : 1, "event/" + kind);
        string Key(ShiftEvidence e) => window.ProjectionAt(day).Slices.Single(s =>
            s.Labels.TryGetValue("shift_use", out var v) && v == e.ToString()).Key;
        string free = Key(ShiftEvidence.Free), duty = Key(ShiftEvidence.PublicDuty), care = Key(ShiftEvidence.CareDuty);
        var together = Apply(window, free, ShiftEvidence.Received, 2, "delivery/free");
        var separate = Apply(Apply(window, duty, ShiftEvidence.Received, 1, "delivery/duty"),
            care, ShiftEvidence.Received, 1, "delivery/care");
        foreach (var w in new[] { together, separate })
        {
            var rows = w.ProjectionAt(day).Slices;
            Require(rows.Sum(s => s.People) == 8 &&
                rows.Where(s => s.Labels.ContainsKey("shift_seen")).Sum(s => s.People) == 2 &&
                rows.Where(s => s.Labels["qualification"] == "clerical").Sum(s => s.People) == 4 &&
                rows.Where(s => s.Labels.TryGetValue("shift_use", out var u) && u == "Free").Sum(s => s.People) == 2,
                "The margins changed.");
            Require(ReferenceEquals(w.ProjectionAt(day + 1), basis) && w.Confirmed(day + 1, work, "clerical") == 0 &&
                w.Confirmed(day, "case/b", "clerical") == 0, "Expired shift changed rights or leaked to another case.");
        }
        Require(together.Confirmed(day, work, "clerical") == 2 && separate.Confirmed(day, work, "clerical") == 0 &&
            window.Confirmed(day, work, "clerical") == 0, "Marginal counts were mistaken for an intersection.");
        Reject(() => Apply(window, duty, ShiftEvidence.CareDuty, 1, "double"));
        Reject(() => Apply(together, care, ShiftEvidence.Received, 1, "delivery/free"));
        Reject(() => window.WithEvidence(basis, free, "old", work, day, ShiftEvidence.Received, 1));
        Console.WriteLine("Controlled: 8 residents, 4 clerical, 2 free, 2 delivered. Joint 2 vs 0; overlapping duties, reused evidence and stale cut rejected. Durable source retained.");

        const string region = "sample";
        var choice = new Fact { Topic = "private_wage_labor_available", Subject = region, Basis = "choice/3" };
        var pay = new Fact { Topic = "private_wage_settled", Subject = region, Basis = "pay/3" };
        foreach (var row in new[] { choice, pay })
        {
            row.Numbers["as_of"] = 3;
            row.Text["worker_group"] = WageLivelihoodRules.Group;
            row.Text["task"] = WageLivelihoodRules.Task;
        }
        choice.Numbers["nonfarm_workers"] = 7;
        choice.Numbers["trial_workers"] = 2;
        choice.Numbers["renewal_willing_lower_bound"] = 3;
        choice.Numbers["workers"] = 5;
        choice.Numbers["source_paid_month"] = 2;
        choice.Numbers["source_worked_hours"] = choice.Numbers["source_paid_silver"] = 4;
        choice.Numbers["feedback_enabled"] = 1;
        choice.Numbers["all_resident_exits_since_pay"] = 1;
        choice.Numbers["paid_workers_remaining_lower_bound"] = 3;
        choice.Refs.Add("pay/2");
        pay.Text["recipient"] = WageGroupCustody.HolderId(region);
        pay.Text["employer"] = region;
        pay.Numbers["unit_wage"] = 1;
        pay.Refs.Add(choice.Basis);
        pay.Numbers["worked_hours"] = pay.Numbers["paid_silver"] = pay.Numbers["fiber_used"] = pay.Numbers["output_units"] = 2;
        Require(WageWorkIntersection.Read(region, 3, 7, choice, 0, 5).Total == 0 &&
            WageWorkIntersection.Read(region, 3, 7, choice, 5, 4).Total == 1 &&
            WageWorkIntersection.Read(region, 3, 7, choice, 5, 5) == (2L, 2L, 2L, 0L, 0L),
            "A missing notice, prior payroll or unlocated worker became a free shift.");
        Reject(() => WageWorkIntersection.Read(region, 3, 7, choice, 5, 5, 1));
        Reject(() => WageWorkIntersection.ReadCleared(region, 3, 7, choice, pay, 5, 4));
        Reject(() => WageWorkIntersection.ReadCleared(region, 3, 7, choice, pay, 1, 5));
        var paid = WageWorkIntersection.ReadCleared(region, 3, 7, choice, pay, 5, 5);
        Require(paid.Slices.Single(s => s.Labels.ContainsKey("pay_basis")).Labels["choice"] == "trial" &&
            paid.Slices.Single(s => s.Labels.TryGetValue("choice", out var v) && v == "renewal").People == 3,
            "Trial-only clearance paid a renewal or erased its intent.");
        choice.Text["prior_work_cohort"] = "group/2";
        choice.Text["payment_receipt"] = "mail/2";
        choice.Text["prior_shift"] = "shift/2";
        Require(WageWorkIntersection.Read(region, 3, 7, choice, 5, 5).Total == 2 &&
            WageWorkIntersection.Read(region, 3, 7, choice, 5, 5, 1).Total == 3,
            "A receipt alone granted a renewal, or a proved free renewal was lost.");
        Console.WriteLine("Controlled: trial 2 + renewal 3, proved shift 2; offer missing 0, one uncertain duty 1, one evidenced free renewer 3. Paid trial only.");
    }
}
