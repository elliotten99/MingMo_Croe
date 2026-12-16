using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using MingMo.Core;

internal static class RecruitmentAudit
{
    static long Total(Account a, string prefix) =>
        a.Numbers.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(p => p.Value);

    static MethodInfo Reader(Type owner, string name) =>
        owner.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
        ?? throw new MissingMethodException(owner.FullName, name);

    // Read only the closed daily snapshot. No replay of older save formats,
    // extra day, new intervention, mutation of World or fabricated authority.
    public static void Run(string path, string region)
    {
        string raw = File.ReadAllText(path);
        if (!raw.StartsWith("MINGMODAY2.", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a materialized daily checkpoint.");
        World world = Game.Restore(raw);
        var options = WorldSave.ReadOptions(raw);
        var s = world.State;
        if (s.Month < 1 || s.Day != s.Month * 30 || !s.Batches.ContainsKey(s.Month))
            throw new InvalidDataException("Expected the end of a production period.");
        var input = new MonthInput { Day = s.Day + 1, Month = s.Month + 1, Options = options,
            Opening = Geography.Create(options), State = s.Domains["nonfarm"], Accounts = world.State.Accounts };
        var actual = s.Accounts[region];
        var view = input.Accounts[region];
        // Invoke the exact two World projections on detached accounts rather
        // than duplicating the rules for retained sales or loan/rent reserves.
        var cotton = Reader(typeof(World), "ProjectCottonEarnings");
        foreach (string id in input.Opening.Regions.Keys)
            cotton.Invoke(null, new object[] { s.Accounts[id], input.Accounts[id], input, s.SignalPools });
        Reader(typeof(World), "ShowEarnings").Invoke(world, new object[] { s, input, "nonfarm" });
        var current = new DomainPlan();
        PrivateEmployment.PlanRecruitment(input, current);
        var offer = current.Facts.SingleOrDefault(f => f.Subject == region);
        var valid = ((IEnumerable<Observation>)Reader(typeof(PrivateEmployment), "Earnings")
            .Invoke(null, new object[] { input, region })).Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        var funds = actual.Numbers.Where(e => e.Key.StartsWith("commercial_proceeds/", StringComparison.Ordinal)
                || e.Key.StartsWith("cotton_proceeds/", StringComparison.Ordinal))
            .Select(e => {
                string id = e.Key.Substring(e.Key.IndexOf('/') + 1);
                s.SignalPools.TryGetValue(id, out var note);
                return new { source = e.Key, remaining = e.Value, status = note?.Status, received = note?.ReceivedMonth,
                    acceptedByPlanner = valid.Contains(id), projectedForReceipt = view.N("earned_wage_receipt/" + id) };
            }).ToArray();

        // These labels explain the planner outcome; no quantities are posted.
        long cottonLeft = Total(actual, "cotton_proceeds/");
        long otherLeft = Total(actual, "commercial_proceeds/");
        long request = input.State.Rows[region].N("labor_requested");
        long frames = input.Opening.Regions[region].N("textile_frames");
        long need = actual.People == 0 ? 0 : 1 + (actual.People - 1) / 160;
        long clothGap = Math.Max(0, need - actual.Cloth);
        long yarnGap = Math.Max(0, need + clothGap - actual.Yarn);
        long budget = view.N("earned_wage_budget");
        input.Options.Parameters.TryGetValue("private_employment", out var policy);
        long stop = policy?.N("stop_new/" + region) ?? 0;
        var gates = new List<string>();
        if (policy == null || policy.N("enabled") != 1 || policy.N("payment_enabled", 1) != 1 ||
            (stop > 0 && input.Month >= stop)) gates.Add("policy");
        if (actual.People <= 0) gates.Add("no_residents");
        if (actual.Fiber <= 0) gates.Add("no_opening_fiber");
        if (frames <= 0) gates.Add("no_frames");
        if (request <= 0) gates.Add("no_labor_request");
        if (clothGap == 0 || yarnGap == 0) gates.Add("no_spinning_gap");
        if (cottonLeft + otherLeft == 0) gates.Add("no_retained_proceeds");
        else if (Total(view, "earned_wage_receipt/") == 0) gates.Add("no_projected_receipt");
        else if (budget <= 0) gates.Add("cash_protected_or_due");
        else if (!funds.Any(f => f.acceptedByPlanner && f.projectedForReceipt > 0)) gates.Add("no_eligible_sale");
        if ((offer == null) != (gates.Count > 0))
            throw new InvalidDataException("Gate explanation disagrees with production PlanRecruitment.");

        // Attribute depletion only to the granularity supported by the journal.
        // Proceeds are spent before unmarked own cash. A new purchase is not
        // a new wage receipt. Never assign an unreferenced debit to a person.
        var movement = s.Batches.Values.Select(b => {
            var before = b.OpeningBalances[region];
            var after = b.Month == s.Month ? actual : s.Batches[b.Month + 1].OpeningBalances[region];
            var journal = b.Facts.TryGetValue("settlement", out var rows) ? rows : new List<Fact>();
            var returns = journal.Where(x => x.Subject == region && x.Topic == "commodity_margin_settled");
            long start = Total(before, "cotton_proceeds/"), end = Total(after, "cotton_proceeds/");
            long earned = returns.Sum(x => x.N("original_cotton_proceeds"));
            long spent = checked(start + earned - end);
            if (spent < 0) throw new InvalidDataException("Unexplained increase in cotton proceeds.");
            return new { b.Month, start, earned, spent, end, otherNet = returns.Sum(x => x.N("net_earnings")),
                otherEnd = Total(after, "commercial_proceeds/"),
                actualWages = journal.Where(x => x.Subject == region && x.Topic == "private_wage_settled")
                    .Sum(x => x.N("paid_silver")),
                // Exclude return payments; those move silver already
                // committed at departure. Show settled payroll separately.
                ownCharges = b.PostedFlows.Select(id => s.FlowPools[id])
                    .Where(p => p.Silver > 0 && p.Origin == region &&
                        (p.Kind == "tax" || p.Kind == "rent" || p.Kind == "repayment" ||
                         p.Kind == "loan" || p.Kind == "court_collection" || p.Kind == "repair_funding"))
                    .Select(p => new { p.Kind, p.Destination, p.Silver, p.Id }),
                purchases = journal.Where(x => x.Topic == "sale_inventory_basis" && x.S("buyer") == region)
                    .Select(x => new { x.Basis, item = x.S("commodity"), price = x.N("price_paid"),
                        verifiedCost = x.N("bought_business_cost"), earmarked = x.N("working_capital") }) };
        }).ToArray();
        if (world.Save() != raw) throw new InvalidDataException("Recruitment read changed checkpoint.");
        Console.WriteLine(JsonSerializer.Serialize(new { region, closedDay = s.Day, previewDay = input.Day,
            actual.Silver, actual.WorkingCapital, actual.Fiber, actual.Yarn, actual.Cloth, frames, request, clothGap,
            yarnGap, cottonLeft, otherLeft, due = view.N("due_cash_reserve"), budget, funds, gates,
            proposedHours = offer?.N("hours") ?? 0, movement }));
    }
}
