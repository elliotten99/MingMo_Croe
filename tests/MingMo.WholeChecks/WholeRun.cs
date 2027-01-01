using MingMo.Core;
using MingMo.Core.Continuity;

static partial class WholeChecks
{
    static void VerifyStock(WorldState state, Record original)
    {
        var rows = state.Domains[World.DayFrame].Rows;
        var pending = state.FlowPools.Values.Where(x => x.Status == "in_transit").ToArray();
        var accounts = state.Accounts.Values;
        long Held(string prefix, string field) => rows.Where(x =>
            x.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(x => x.Value.N(field));
        // The offer holds the deposit and pack only until departure. A travelling
        // crew keeps copies of the quote as well as its actual remaining balances.
        long wages = Held("work_offer/", "escrow") + Held("outstation/", "held")
            + Held("outstation/", "post_held") + Held("member/", "savings");
        long food = Held("work_offer/", "pack") + Held("outstation/", "stock");
        long cash = accounts.Sum(a => a.Silver + a.N("employment_locked_silver") + a.N("v5/food_relief_silver"))
            + pending.Sum(x => x.Silver) + Held("due/", "held") + Held("canal/", "wage_held")
            + Held("trade/offer/", "bond") + Held("trade/post/", "escrow") + Held("granary/order/", "escrow")
            + Held("foreign/order/", "escrow") + wages;
        long grain = accounts.Sum(a => a.Grain + a.N("v5/food_relief_grain")) + pending.Sum(p => p.Grain) + food;
        long people = accounts.Sum(a => a.People) + pending.Sum(p => p.People);
        Check(original.N("silver") == cash, $"Silver custody {cash}");
        Check(original.N("people") + accounts.Sum(a => a.Births-a.Deaths) == people, "Population custody");
        Check(original.N("grain") + accounts.Sum(a => a.Produced-a.Consumed) == grain,
              $"Grain custody {grain}");
        // Provisions are a subset of Account.Consumed, but a separate
        // receipt alongside household meals on monthly settlement.
        // Packed crew meals, like migrant rations, are physical uses outside
        // the resident household meal settlement.
        long net = -accounts.Sum(a => a.N("escort_grain_eaten"));
        foreach (var batch in state.Batches.Values)
        {
            Check(batch.Facts.TryGetValue("diet", out var meals) && batch.Regions.Count > 0 &&
                meals.Count == batch.Regions.Count && meals.Select(f => f.Subject).ToHashSet(StringComparer.Ordinal)
                    .SetEquals(batch.Regions.Keys), "Missing local food accounts");
            foreach (var m in meals)
            {
                Check(m.Basis == batch.Id && batch.Regions.ContainsKey(m.Subject) &&
                      m.N("fresh_eaten") + m.N("salted_eaten") == m.N("fish_eaten") &&
                      m.N("fish_eaten") + m.N("livestock_eaten") == m.N("food_eaten") &&
                      m.N("food_eaten") <= batch.Regions[m.Subject].Consumed,
                      "Physical food disagrees with dietary equivalents");
            }
            if (batch.Facts.TryGetValue("passage_food", out var journeys))
                net -= journeys.Where(f => f.Topic == "passage_rations").Sum(f => f.N("passage_period_used"));
            net += batch.Regions.Values.Sum(r => r.Produced-r.Consumed)
                + batch.Industry.Values.Sum(i => i.FoodDelivered)
                + meals.Sum(m => m.N("food_eaten")) - batch.Provisions.Sum(p => p.Grain);
        }
        Check(original.N("grain")+net == grain, "Batch reconciliation");
        Check(state.Interventions.Count == 0 && state.Jurisdictions.Count > 0 &&
            state.Assets.Count == 4 * state.Jurisdictions.Count, "Unexpected intervention or assets");
        foreach (var asset in state.Assets.Values)
            Check(asset.Opening + asset.NewCompleted == asset.Sound + asset.Damaged + asset.Destroyed +
                asset.Repairing + asset.Rebuilding && asset.UsableCapacity >= 0, "Building balance");
        foreach (var site in state.Jurisdictions.Keys)
        {
            Check(state.Accounts[RepairProcurement.Escrow(site)].Location == site, "Repair account " + site);
            foreach (string family in new[] { "housing", "public_service", "granary", "waterworks" })
                Check(state.Assets[site + "/" + family].Basis.Length > 0, "Missing building source " + site);
        }
        Console.WriteLine($"D{state.Day} assets={state.Assets.Count} people={people} grain={grain} silver={cash} serviceSilver={wages} serviceGrain={food} pending={pending.Length}");
    }

    static void VerifyEvidence(WorldState state)
    {
        var facts = state.Batches.Values.SelectMany(b => b.Facts.Values.SelectMany(f => f)).ToArray();
        foreach (var batch in state.Batches.Values)
        {
            var ledger = batch.Facts.Values.SelectMany(f => f).ToArray();
            var housing = ledger.Where(f => f.Topic == "regional_shelter_balance").ToArray();
            Check(batch.Regions.Count > 0 && housing.Length == batch.Regions.Count &&
                housing.Select(f => f.Subject).ToHashSet(StringComparer.Ordinal).SetEquals(batch.Regions.Keys),
                "Missing regional shelter register");
            foreach (var f in housing)
                Check(f.N("ordinary_housed") + f.N("kin_hosted") + f.N("service_hosted") +
                    f.N("unsheltered") + f.N("other_shortfall") == f.N("people") &&
                    f.N("ordinary_housed") <= f.N("housing_capacity"), "Housing partition");
            foreach (var f in ledger.Where(f => f.Topic == "resident_group_mobility_choice"))
                Check(f.N("demand") == f.N("retain_local") + f.N("wait_for_pending_food") + f.N("search"),
                    "Mobility decision partition");
            var offers = ledger.Where(f => f.Topic == "cabinet_opportunity_rank").ToArray();
            foreach (var group in offers.GroupBy(f => f.Subject))
                Check(group.Sum(f => f.N("authorized")) <= group.Max(f => f.N("budget_before")),
                    "Cabinet double allocation");
            foreach (var f in offers)
            {
                Check(f.N("authorized") <= f.N("budget_before"), "Cabinet exceeds budget");
                foreach (string id in f.Refs)
                {
                    var proof = state.SignalPools[id];
                    Check(proof.Status == "received" && proof.ReceivedMonth < batch.Month &&
                        proof.Recipient == "polity:" + f.Subject, "Undelivered cabinet basis");
                }
            }
            Check(ledger.Count(f => f.Topic == "production_attributed") ==
                ledger.Count(f => f.Topic == "private_wage_settled"), "Missing production receipt");
            foreach (var f in ledger.Where(f => f.Topic == "production_attributed"))
            {
                var pay = ledger.Single(x => x.Topic == "private_wage_settled" && x.Subject == f.Subject);
                Check(f.Refs.Contains(pay.Basis) && f.N("paid_silver") == pay.N("paid_silver") &&
                    f.N("output_units") == pay.N("output_units") &&
                    f.N("output_units") <= batch.Industry[f.Subject].YarnProduced, "Unpaid production");
            }
            foreach (var r in batch.Regions.Values)
                Check(r.ResidentGroups["qualified"] == r.QualifiedWorkers &&
                    r.ResidentGroups["qualified"] >= 0 && r.ResidentGroups["qualification_unknown"] >= 0,
                    "Qualification census");
            foreach (var id in batch.PostedFlows)
            {
                var p = state.FlowPools[id];
                if (p.Kind == "migration") Check(p.People == p.PeopleGroups.Values.Sum(), "Migration groups");
            }
        }
        foreach (var topic in new[] { "cabinet_opportunity_rank", "private_wage_settled", "production_attributed",
                 "regional_shelter_balance", "resident_group_mobility_choice", "public_material_owner_decision",
                 "asset_project_started", "asset_project_completed", "local_recovery_completed" })
            Console.WriteLine($"{topic}={facts.Count(f => f.Topic == topic)}");
        Console.WriteLine(string.Join(" ", state.FlowPools.Values.GroupBy(k => k.Kind)
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key + "=" + g.Count())));
    }

    static void Run(int days)
    {
        Check(days > 0 && days % 30 == 0, "A complete number of operating periods is required");
        var options = WholeWorld.Prepare(new WorldOptions { StartYear = 1627 });
        Console.WriteLine(Json(options));
        var original = Game.OpenNew(options, Game.WorldBaseline);
        var opening = original.Conservation();
        VerifyStock(original.State, opening);
        string save = original.Save();
        var world = Game.Restore(save, out var effective);
        Check(Json(options) == Json(effective) && save == world.Save(), "Opening round trip");
        original.AdvanceTo(1);
        world.AdvanceToSecond(35999);
        var resumed = Game.Restore(world.Save());
        resumed.AdvanceTo(1);
        Check(resumed.StateHash() == original.StateHash(), "Interrupted opening diverged");
        for (int day = 1; day <= days; day++)
        {
            resumed.AdvanceTo(day);
            var t = resumed.Conservation();
            Check(t.N("silver") == opening.N("silver") &&
                t.N("people") == opening.N("people")+t.N("births")-t.N("deaths") &&
                t.N("grain") == opening.N("grain")+t.N("produced")-t.N("consumed"),
                $"D{day} declared custody");
            if (day % 30 == 0)
                Console.WriteLine($"D{day} people={t.N("people")} grain={t.N("grain")} silver={t.N("silver")}");
        }
        var state = resumed.State;
        VerifyStock(state, opening);
        VerifyEvidence(state);

        // Inject one unbacked unit in each service balance, even if the
        // selected close has no active crew. Historical quote fields on an
        // outstation are deliberately not live balances.
        var rows = state.Domains[World.DayFrame].Rows;
        void RejectExtra(string prefix, string field, string failure)
        {
            string key = prefix + "unbacked";
            rows.Add(key, new Record { Numbers = { [field] = 1 } });
            try { VerifyStock(state, opening); }
            catch (InvalidOperationException ex) when (ex.Message.StartsWith(failure, StringComparison.Ordinal))
            {
                return;
            }
            finally { rows.Remove(key); }
            throw new InvalidOperationException("Unbacked " + prefix + field + " accepted");
        }
        RejectExtra("work_offer/", "escrow", "Silver custody");
        RejectExtra("work_offer/", "pack", "Grain custody");
        RejectExtra("outstation/", "held", "Silver custody");
        RejectExtra("outstation/", "post_held", "Silver custody");
        RejectExtra("outstation/", "stock", "Grain custody");
        RejectExtra("member/", "savings", "Silver custody");
        Console.WriteLine("Rejected extra crew deposits, travel food and personal savings");

        // A tampered test snapshot must fail even though the real world
        // and its own Conservation result remain untouched.
        state.Accounts[RepairProcurement.Escrow("suzhou")].Silver++;
        try { VerifyStock(state, opening); }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("Silver custody", StringComparison.Ordinal))
        {
            Console.WriteLine("Rejected extra escrow silver in detached evidence");
            return;
        }
        throw new InvalidOperationException("Unbacked repair deposit accepted");
    }
}
