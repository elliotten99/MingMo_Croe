using System.Text.Json;
using MingMo.Core;
using MingMo.Core.Continuity;

static partial class WholeChecks
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void Reject(Action action, string reason)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Missing rejection for " + reason);
    }

    static string Json(WorldOptions options) =>
        JsonSerializer.Serialize(options, new JsonSerializerOptions { IncludeFields = true });

    static Record Set(WorldOptions o, string key, string name = "enabled", long value = 1)
    {
        if (!o.Parameters.TryGetValue(key, out var r)) o.Parameters[key] = r = new Record();
        r.Numbers[name] = value;
        return r;
    }

    static void Ordinary()
    {
        var request = new WorldOptions { StartYear = 1627 };
        var baseline = Game.PrepareNewOptions(request, Game.WorldBaseline);
        var whole = WholeWorld.Prepare(request);
        var p = whole.Parameters;
        Check(request.Parameters.Count == 0 && !baseline.Parameters.ContainsKey("building_assets") &&
            !baseline.Parameters["earned_livelihood"].Numbers.ContainsKey("production_attribution_enabled"),
            "Preset modified ordinary V5 or caller");
        Check(!baseline.Parameters.ContainsKey("v5/wear") && p.TryGetValue("v5/wear",out var wear) &&
              wear.N("enabled")==1,"linked world lacks durable household service");
        Check(p.TryGetValue("justice",out var justice) && justice.N("custody")==1,
              "named court files do not require handover in the linked world");
        var monthly=new WorldOptions{StartYear=1627};
        Set(monthly,"v5/wear","enabled",0);
        Check(WholeWorld.Prepare(monthly).Parameters["v5/wear"].N("enabled")==0,"forced wear on comparison");
        Check(Game.ReadBaseline(whole) == Game.WorldBaseline && Json(whole) == Json(WholeWorld.Prepare(whole))
            && Json(whole) == Json(WholeWorld.Prepare(baseline)), "Not idempotent");
        foreach (var k in new[] { "qualification_transport", "private_employment", "earned_livelihood",
                 "building_assets", "repair_procurement", "cabinet_opportunity", "outcome_feedback",
                 "resident_mobility_choices", World.MarketIntroductions, World.DailyHouseholdFoodOption, World.DailyPhaseCheckpointOption })
            Check(p[k].N("enabled") == 1, "Missing " + k);
        foreach (var k in new[] { "local_crowding_new_build", "marginal_local_use", "defer_uncommitted_granary",
                                  "reconfirm_expired_project" })
            Check(p["building_assets"].N(k) == 1, "Missing " + k);
        Check(p["repair_procurement"].N("material_market_feedback") == 1 &&
            p["repair_procurement"].S("mode") == "purchase" &&
            p["earned_livelihood"].N("production_attribution_enabled") == 1, "Incomplete links");
        Check(!whole.Shock && whole.BlockedRoutes.Count == 0 && !p.ContainsKey("population_composition") &&
            !p.ContainsKey("regional_office") && !p.ContainsKey("v5/opening/carry") &&
            !p.ContainsKey("panel/huai_v1") && !p.ContainsKey("land"), "Invented inputs");
        foreach (var other in new[] {Game.CurrentBaseline, Game.QualificationBaseline, Game.EmploymentBaseline})
            Reject(() => WholeWorld.Prepare(Game.PrepareNewOptions(request, other)), other);
    }

    static void Overrides()
    {
        var input = new WorldOptions { Seed = 11, StartYear = 1627, Shock = true, Relief = false };
        var experiment = Set(input, "panel/huai_v1", "through_year", 1627);
        experiment.Numbers["stored"] = 0;
        Set(input, "v5/opening/carry", "yield_bp", 7000).Text["basis"] = "synthetic_prior_cycle";
        Set(input, "building_assets", "enabled", 0);
        Set(input, "qualification_transport", "enabled", 0);
        Set(input, "private_employment", "enabled", 0);
        Set(input, "outcome_feedback", "cabinet_receipt_order", 0);
        Set(input, "repair_procurement", "funding_enabled", 0).Text["mode"] = "gift";
        Set(input, "economy", "migration_enabled", 0);
        var snapshot = Json(input);
        var prepared = WholeWorld.Prepare(input);
        Check(snapshot == Json(input), "Mutation of input");
        var p = prepared.Parameters;
        Check(!prepared.Relief && prepared.Seed == 11 && prepared.Shock &&
            !p["building_assets"].Numbers.ContainsKey("local_crowding_new_build") &&
            p["earned_livelihood"].N("production_attribution_enabled") == 0 &&
            p["outcome_feedback"].N("cabinet_receipt_order") == 0 &&
            p["repair_procurement"].N("funding_enabled", 1) == 0 &&
            p["repair_procurement"].S("mode") == "gift" &&
            p["qualification_transport"].N("enabled") == 0 &&
            (!p.TryGetValue("resident_mobility_choices", out var choice) || choice.N("enabled") == 0),
            "Explicit opt-out lost");
        var world = Game.OpenNew(prepared, Game.WorldBaseline);
        Check(world.State.Assets.Count == 0, "Opened disabled buildings");
        var saved = world.Save();
        experiment.Numbers["stored"] = 10;
        p["v5/opening/carry"].Text["basis"] = "changed";
        prepared.BlockedRoutes.Add("changed");
        Check(p["panel/huai_v1"].N("stored") == 0 && input.BlockedRoutes.Count == 0 &&
            input.Parameters["v5/opening/carry"].S("basis") == "synthetic_prior_cycle" &&
            saved == world.Save(), "Aliased scenario");
        var restored = Game.Restore(saved, out var effective);
        Check(Json(effective) == Json(WholeWorld.Prepare(effective)) && restored.Save() == saved,
            "Explicit options changed during restore");
        Set(input, "building_assets", "reconfirm_expired_project");
        Reject(() => WholeWorld.Prepare(input), "project review without asset");
        var other = new WorldOptions();
        Set(other, "earned_livelihood", "enabled", 0);
        Set(other, "earned_livelihood", "production_attribution_enabled");
        Reject(() => WholeWorld.Prepare(other), "attribution with earnings disabled");
        var suppressed = new WorldOptions();
        Set(suppressed, "building_assets", "marginal_local_use", 0);
        Set(suppressed, "earned_livelihood", "production_attribution_enabled", 0);
        Set(suppressed, "cabinet_opportunity", "enabled", 0);
        var kept = WholeWorld.Prepare(suppressed).Parameters;
        Check(kept["building_assets"].N("defer_uncommitted_granary") == 0 &&
              kept["earned_livelihood"].N("production_attribution_enabled") == 0 &&
              kept["cabinet_opportunity"].N("enabled") == 0, "Reactivated disabled link");
        Set(suppressed, "outcome_feedback", "cabinet_receipt_order");
        Reject(() => WholeWorld.Prepare(suppressed), "cabinet order without cabinet");
        var repairs = new WorldOptions();
        Set(repairs, "repair_procurement", "enabled", 0);
        var disabled = WholeWorld.Prepare(repairs);
        Check(disabled.Parameters["building_assets"].N("reconfirm_expired_project") == 0 &&
            disabled.Parameters["repair_procurement"].N("material_market_feedback") == 0, "Hidden procurement");
        Set(repairs, "repair_procurement", "material_market_feedback");
        Reject(() => WholeWorld.Prepare(repairs), "missing market");
    }

    static void Population()
    {
        var o = new WorldOptions { StartYear = 1627 };
        var census = Set(o, "population_composition");
        Reject(() => Game.OpenNew(WholeWorld.Prepare(o), Game.WorldBaseline), "missing clerks");
        // Explicit all-zero control, local to this test.
        foreach (var id in Geography.Create(new WorldOptions { StartYear = 1627 }).Regions.Keys)
            census.Numbers.Add("initial_clerical/" + id, 0);
        var result = WholeWorld.Prepare(o);
        Check(result.Parameters["qualification_transport"].N("enabled") == 0 &&
            result.Parameters["population_composition"].N("enabled") == 1 &&
            result.Parameters["regional_office"].N("in_service_clerical_training") == 0, "Invented eligibility");
        var world = Game.OpenNew(result, Game.WorldBaseline);
        var save = world.Save();
        Check(Game.Restore(save).Save() == save, "Detailed census restore");
        world.AdvanceTo(30);
        Check(world.State.Batches[1].Regions.Values.All(r => r.ResidentGroups.Count == 3 &&
            r.ResidentGroups["clerical"] == 0), "Injected clerical qualifications");
        Set(o, "qualification_transport");
        Reject(() => WholeWorld.Prepare(o), "two simultaneous migration censuses");
    }

    static void Main(string[] args)
    {
        Ordinary();
        Overrides();
        Population();
        Console.WriteLine("Checked ordinary options, opt-outs, isolation, conflicts and alternate census");
        Run(args.Length == 0 ? 180 : int.Parse(args.Single()));
    }
}
