using MingMo.Core;
using MingMo.Core.People.Nature;

internal static partial class Program
{
    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static World Huai(int through)
    {
        var options = new WorldOptions { StartYear = 1627, Shock = true };
        options.Parameters["panel/huai_v1"] = new Record { Numbers = { ["stored"] = 0, ["through_year"] = through } };
        return Game.OpenNew(options, Game.WorldBaseline);
    }

    static void Panel(int through)
    {
        var w = Huai(through);
        w.AdvanceTo(630);
        const string id = "jianghuai";
        var state = w.State;
        bool displaced = false;
        foreach (var batch in state.Batches.Values)
        {
            var labor = batch.Facts["environment"].Single(f => f.Subject == id && f.Topic == "industrial_labor");
            var grain = batch.Facts["environment"].Single(f => f.Subject == id && f.Topic == "region_environment_settled");
            var stage = batch.Facts["environment"].Single(f => f.Subject == id && f.Topic == "field_work");
            long farm = labor.N("agricultural_workers"), other = labor.N("workers");
            Console.WriteLine($"through={through} month={batch.Month} grain={batch.OpeningBalances[id].Grain}" +
                $" land={batch.Land[id].N("grain_land_units")} farm={farm} other={other} requested={stage.N("requested")} effective={labor.N("requested")}" +
                $" water={grain.N("crop_water_used")}/{grain.N("crop_water_need")} harvest={grain.N("production")}" +
                $" target={stage.N("farm_target")} ceiling={stage.N("cycle_limit")}");
            displaced |= grain.N("harvest") == 1 && grain.N("crop_water_used") > 0 &&
                batch.Land[id].N("grain_land_units") > 0 && batch.OpeningBalances[id].Grain == 0 &&
                farm == 0 && other > 0;
        }
        Check(!displaced, "nonfarm request took every remaining worker from watered grain at harvest while hungry");
    }

    static void Seasons()
    {
        var w = Huai(1627);
        var start = w.Conservation();
        w.AdvanceTo(31);
        foreach (var row in w.State.Domains[World.DayFrame].Rows.Where(p => p.Key.StartsWith("local/")))
            Check(row.Value.N("prod_days") == 1, "missing work interval before crop or workshop settlement");
        w.AdvanceTo(179);
        var previous = w.State;
        string token = w.DayPhaseToken();
        var p1 = w.CommitDayPhase(180, "P1", token);
        Check(w.State.Day == 179 && w.State.Batches.Count == 5 &&
            previous.Accounts["jianghuai"].Grain == w.State.Accounts["jianghuai"].Grain &&
            w.CommitDayPhase(180, "P1", token).ResultToken == p1.ResultToken, "P1 leaked its harvest or changed the plan");
        var replay = Game.Restore(w.Save());
        w.AdvanceTo(180);
        var p2 = replay.CommitDayPhase(180, "P2", p1.ResultToken);
        string hash = w.StateHash();
        Check(replay.StateHash() == hash && replay.CommitDayPhase(180, "P2", p1.ResultToken).ResultToken == p2.ResultToken &&
            replay.StateHash() == hash, "cutoff retry changed the production record");
        w.AdvanceTo(270);
        replay.AdvanceTo(250);
        replay = Game.Restore(replay.Save());
        replay.AdvanceTo(270);
        Check(w.StateHash() == replay.StateHash(), "interrupted second season diverged");
        var state = w.State;
        var last = new Dictionary<string, long>();
        long agriculture = 0, regional = 0, spun = 0, woven = 0, paid = 0, constrained = 0;
        foreach (var batch in state.Batches.Values)
        foreach (var (id, v) in batch.Industry)
        {
            var f = batch.Facts["environment"].Single(n => n.Topic == "field_work" && n.Subject == id);
            var g = batch.Facts["environment"].Single(n => n.Topic == "region_environment_settled" && n.Subject == id);
            var shop = batch.Facts["nonfarm"].Single(n => n.Topic == "production_window" && n.Subject == id);
            var region = batch.Regions[id];
            var audit = CommittedWorkCapacity.Read(batch, id);
            Check(f.N("prod_days") == 30 && f.N("prod_industry_days") + f.N("prod_farm_days") +
                f.N("prod_land_days") + f.N("prod_establish_days") <= f.N("prod_net_days") &&
                f.N("prod_water_need") == g.N("water_need") && f.N("prod_water_used") == g.N("water_used"),
                "inconsistent labor or water window " + id);
            Check(f.N("requested") == f.N("excluded_window") + f.N("excluded_at_cutoff") + f.N("effective_request") &&
                f.N("effective_request") == region.NonfarmWorkers && audit.NonfarmUsed == v.WorkersUsed &&
                30 * v.WorkersUsed <= f.N("prod_industry_days") && f.N("prod_industry_days") ==
                    shop.N("prod_work_days") + shop.N("prod_candidate_days") + shop.N("prod_held_days"), "overlapping jobs " + id);
            Check(v.FiberUsed <= shop.N("prod_ready/spin") && v.BastFiberUsed <= shop.N("prod_ready/bast") &&
                v.YarnUsed <= shop.N("prod_ready/weave") && v.SectorProduced.All(k => k.Value <= shop.N("prod_ready/" + k.Key)) &&
                v.YarnProduced == v.FiberUsed + v.BastFiberUsed && v.ClothProduced == v.YarnUsed &&
                v.FiberUsed + shop.N("fiber_withheld") <= batch.OpeningBalances[id].Fiber &&
                v.YarnUsed <= batch.OpeningBalances[id].Yarn && shop.N("paid_spinning") <= v.FiberUsed,
                "paid, raw or unfinished inputs were reused " + id);
            if (f.N("active") != 0)
            {
                long limit = f.N("cycle_limit");
                long seconds = f.N("cycle_seconds", -1);
                const int monthSeconds = 30 * 8 * 3600;
                Check(seconds >= 0 && limit == seconds / monthSeconds &&
                    seconds <= f.N("farm_window_seconds") && seconds <= region.AbleWorkers * monthSeconds &&
                    (!last.TryGetValue(id, out var priorSeconds) || seconds <= priorSeconds),
                    "partial agricultural time exceeded the stage or current workforce");
                Check(limit <= region.AbleWorkers && limit <= f.N("prod_farm_days") / 30 &&
                    (!last.TryGetValue(id, out var prior) || limit <= prior / monthSeconds) &&
                    f.N("cycle_area") <= batch.Land[id].N("grain_land_units"), "later stage erased an earlier shortage");
                if (g.N("harvest") == 1)
                {
                    if (limit < region.AbleWorkers) constrained++;
                    last.Remove(id);
                }
                else last[id] = seconds;
            }
            else Check(region.Produced == 0, "off-calendar grain");
            agriculture += region.Produced;
            regional += v.SectorProduced.Values.Sum();
            spun += v.YarnProduced;
            woven += v.ClothProduced;
            paid += shop.N("paid_spinning");
        }
        var end = w.Conservation();
        Check(end.N("silver") == start.N("silver") &&
            end.N("fiber") + end.N("fiber_used") == start.N("fiber") + end.N("fiber_produced") &&
            end.N("yarn") + end.N("yarn_used") == start.N("yarn") + end.N("yarn_produced") &&
            end.N("cloth") + end.N("cloth_used") == start.N("cloth") + end.N("cloth_produced"), "material or cash imbalance");
        Check(agriculture > 0 && regional > 0 && spun > 0 && woven > 0 && constrained > 0, "vacuous seasonal checks");
        Console.WriteLine($"PASS 171 regional months with P1/P2 replay, harvest={agriculture}, sector={regional}, yarn={spun}, cloth={woven}, paid={paid}, earlier limits={constrained}");
    }

    static void Legacy()
    {
        foreach (var profile in new[] { Game.LegacyBaseline, Game.CurrentBaseline, Game.QualificationBaseline, Game.EmploymentBaseline })
        {
            var w = Game.OpenNew(new WorldOptions(), profile);
            w.AdvanceTo(180);
            var state = w.State;
            Console.WriteLine($"{profile} {state.Batches[6].Id} {w.StateHash()}");
            Check(!state.Domains.ContainsKey(World.DayFrame) &&
                !state.Batches.Values.SelectMany(b => b.Facts.Values).SelectMany(x => x)
                    .Any(f => f.Topic == "field_work" || f.Topic == "production_window"),
                "old campaign received V5 production");
        }
        Console.WriteLine("PASS no daily production in four older profiles");
    }

    static void Main(string[] args)
    {
        if (args.Length != 0 && args[0] == "panel") { Panel(int.Parse(args[1])); return; }
        if (args.Length == 0 || args.Contains("spare")) Spare();
        if (args.Length == 0 || args.Contains("history")) CropHistory();
        if (args.Length == 0 || args.Contains("renewal")) Renewal();
        if (args.Length == 0 || args.Contains("windows")) Windows();
        if (args.Length == 0 || args.Contains("stage")) StageCapacity();
        if (args.Length == 0 || args.Contains("precision")) Precision();
        if (args.Length == 0 || args.Contains("trial")) Trial();
        if (args.Length == 0 || args.Contains("legacy")) Legacy();
        if (args.Length == 0 || args.Contains("seasons")) Seasons();
    }
}
