using MingMo.Core;
using System.Reflection;

static void Check(bool condition, string why)
{
    if (!condition) throw new InvalidOperationException(why);
}

static World Open(bool whole, bool decisions, int? risk = null, string region = "songjiang")
{
    var options = new WorldOptions { StartYear = 1627 };
    if (risk.HasValue) options.Parameters[$"v5/member/{region}/cultivator/1"] = new Record {
        Text = { ["id"]="spare-shift-holder" }, Numbers = { ["risk"]=risk.Value }
    };
    if (!decisions) options.Parameters["v5/autonomy"] = new Record { Numbers = { ["enabled"] = 0 } };
    return whole ? Game.OpenWorld(options) : Game.OpenNew(options, Game.WorldBaseline);
}

// Compare isolated proposals at the same close, varying only the verified
// household payment signal. HouseholdChecks tests delivery into that signal.
static void PaidPresence(World world)
{
    var closed = world.State;
    var plan = typeof(World).GetMethod("PlanProductionDay", BindingFlags.NonPublic | BindingFlags.Instance)
        .CreateDelegate<Action<int,WorldState,DomainState>>(world);
    Record At(long paid)
    {
        var frame = new DomainState();
        foreach (string key in closed.Domains[World.DayFrame].Rows.Keys.Where(k => k.StartsWith("local/")))
            frame.Row(key).Numbers["day"] = 31;
        var home = frame.Rows["local/central_plains"];
        home.Numbers["house_work_cap"] = 100;
        home.Numbers["harvest_need"] = 200;
        home.Numbers["harvest_gap"] = 150;
        home.Numbers["house_paid_present"] = paid;
        plan(31, closed, frame);
        return home;
    }
    var unknown = At(0);
    var known = At(1);
    Check(known.N("prod_industry") == unknown.N("prod_industry") + 1 &&
        known.N("prod_farm") == unknown.N("prod_farm") - 1, "known local payment had no effect on willingness");
}

// The global autonomy switch also changes household meals. Keep these active
// on both sides and vary only the same cultivator's aversion to workshop risk.
static void WeavingCost(bool whole, WorldState natural, WorldState disabled)
{
    const string site = "central_plains";
    var weave = Open(whole, true, 0, site);
    var tend = Open(whole, true, 1, site);
    weave.AdvanceTo(31);
    tend.AdvanceTo(31);
    var a = weave.ReadWorldDay().Rows;
    var b = tend.ReadWorldDay().Rows;
    var take = a["field_choice/" + site];
    var skip = b["field_choice/" + site];
    Check(take.S("actor") == "local/spare-shift-holder" && take.S("actor") == skip.S("actor") &&
        take.S("task") == "weave" && skip.S("task") == "weave" &&
        take.S("choice") == "workshop" && skip.S("choice") == "field" &&
        take.N("score:workshop") == skip.N("score:workshop") + 1,
        "risk did not change the same holder's weaving decision");
    foreach (string key in new[] { "score:field", "workshop_before", "paid_present", "harvest_gap",
        "harvest_need", "cloth_unmet", "farm_short_days", "unfilled_days" })
        Check(take.N(key) == skip.N(key), "different D31 conditions: " + key);
    var early = a["local/" + site];
    var late = b["local/" + site];
    Check(early.N("prod_wip/01/weave") == 1 && late.N("prod_wip/01/weave") == 0 &&
        early.N("prod_industry") == late.N("prod_industry") + 1 &&
        early.N("prod_farm") + 1 == late.N("prod_farm"), "missing D31 shift exchange");

    weave.AdvanceTo(60);
    tend.AdvanceTo(60);
    var start = weave.State;
    var delay = tend.State;
    Record Local(WorldState s) => s.Domains[World.DayFrame].Rows["local/" + site];
    var ready = Local(start);
    Check(ready.N("prod_ready/weave") == 1 && ready.N("prod_wip/29/weave") == 0 &&
        start.Batches[2].Industry[site].ClothProduced == 1 && start.Batches[2].Industry[site].YarnUsed == 1,
        "D31 start did not convert one yarn into one cloth");
    foreach (var state in new[] { delay, natural })
    {
        var row = Local(state);
        var work = state.Batches[2].Industry[site];
        Check(row.N("prod_industry_days") + 1 == ready.N("prod_industry_days") &&
            row.N("prod_wip/29/weave") == 1 && row.N("prod_ready/weave") == 0 &&
            work.ClothProduced == 0 && work.YarnUsed == 0, "delayed cloth was lost or posted early");
    }
    long Cloth(WorldState s) => s.Batches[2].Industry.Values.Sum(i => i.ClothProduced);
    foreach (var (id, work) in start.Batches[2].Industry)
        Check(work.ClothProduced == delay.Batches[2].Industry[id].ClothProduced + (id == site ? 1 : 0),
            "unexpected cloth change in " + id);
    Check(Cloth(start) == Cloth(delay) + 1, "isolated weaving cost was not one cloth");
    Console.WriteLine($"PASS whole={whole} D60 cloth risk 0->1={Cloth(start)}->{Cloth(delay)}, " +
        $"natural={Cloth(natural)}, autonomy off={Cloth(disabled)}, central_plains delayed 29/30");
}

foreach (bool whole in new[] { true, false })
{
    var willing = Open(whole,true,0);
    var wary = Open(whole,true,20);
    willing.AdvanceTo(31);
    wary.AdvanceTo(31);
    var prefer = willing.ReadWorldDay().Rows;
    var retain = wary.ReadWorldDay().Rows;
    var work = prefer["field_choice/songjiang"];
    var hold = retain["field_choice/songjiang"];
    Check(work.S("actor")=="local/spare-shift-holder" && work.S("actor")==hold.S("actor") &&
        work.S("choice")=="workshop" && hold.S("choice")=="field" &&
        work.N("workshop_before")==hold.N("workshop_before") && work.N("paid_present")==hold.N("paid_present") &&
        work.N("score:field")==hold.N("score:field") && work.N("score:workshop")==hold.N("score:workshop")+20 &&
        prefer["local/songjiang"].N("prod_farm")+1==retain["local/songjiang"].N("prod_farm") &&
        prefer["local/songjiang"].N("prod_industry")==retain["local/songjiang"].N("prod_industry")+1,
        "the holder's assessment did not change a real marginal shift");
    Console.WriteLine($"PASS whole={whole} holder contrast {work.S("task")} to field with unchanged demand");
    var w = Open(whole, true);
    var control = Open(whole, false);
    var before = w.Conservation();
    w.AdvanceTo(30);
    if (!whole) PaidPresence(w);
    control.AdvanceTo(31);
    w.CommitDayPhase(31, "P1", w.DayPhaseToken());
    Check(!w.State.Domains[World.DayFrame].Rows.Keys.Any(k => k.StartsWith("field_choice/")), "leaked the proposal");
    var replay = Game.Restore(w.Save());
    w.AdvanceTo(31);
    var rows = w.State.Domains[World.DayFrame].Rows;
    var plain = control.State.Domains[World.DayFrame].Rows;
    Check(!plain.Keys.Any(k => k.StartsWith("field_choice/")), "disabled decision changed the prior mechanism");
    foreach (string id in new[] { "central_plains", "songjiang" })
    {
        var now = rows["local/" + id];
        var prior = plain["local/" + id];
        Check(rows.TryGetValue("field_choice/" + id, out var intent), "No personal choice between tending and a feasible workshop shift in " + id);
        var person = rows["member/" + id + "/cultivator/1"];
        Check(person.S("id") == intent.S("actor") && person.N("worked_day") == 0 && person.N("earned") == 0,
            "decision added a worker or granted pay");
        bool field = id == "central_plains";
        int moved = field ? 1 : 0;
        string task = intent.S("task");
        Console.WriteLine($"whole={whole} D31 {id} {intent.S("choice")} {task} farm={prior.N("prod_farm")}->{now.N("prod_farm")} shop={prior.N("prod_industry")}->{now.N("prod_industry")}");
        Check(intent.S("choice") == (field ? "field" : "workshop") && (task == "weave" || task == "spin") &&
            prior.N("prod_wip/01/" + task) > 0 &&
            now.N("prod_farm") == prior.N("prod_farm") + moved && now.N("prod_farm") >= now.N("prod_target") &&
            now.N("prod_industry") == prior.N("prod_industry") - moved &&
            now.N("prod_wip/01/" + task) == prior.N("prod_wip/01/" + task) - moved,
            "a preference did not move exactly one free shift and its workpiece");
        foreach (var key in new[] { "house_work_cap", "house_care_hold", "journey_workers", "public_today", "canal_today",
            "service_today", "initiative_workers", "carrier_workers", "garden_workers", "prod_prep", "prod_target", "prod_candidate" })
            Check(now.N(key) == prior.N(key), "decision displaced " + key);
    }
    w.AdvanceTo(32);
    var next = w.State.Domains[World.DayFrame].Rows;
    Check(!next.ContainsKey("field_choice/songjiang"), "reassigned work already in progress");
    var review = next["field_choice/central_plains"];
    Check(review.N("unfilled_days") == 1 && review.S("choice") == "workshop" &&
        next["local/central_plains"].N("prod_wip/01/weave") == 1,
        "the unfilled shift did not change tomorrow's choice, or the new piece inherited work");
    replay.AdvanceTo(60);
    w.AdvanceTo(60);
    control.AdvanceTo(60);
    Check(w.StateHash() == replay.StateHash(), "P1 replay changed the closed month");
    WeavingCost(whole, w.State, control.State);
    var after = w.Conservation();
    Check(after.N("silver") == before.N("silver") &&
        after.N("grain") + after.N("consumed") - after.N("produced") == before.N("grain") &&
        after.N("cloth") + after.N("cloth_used") - after.N("cloth_produced") == before.N("cloth"),
        "unbalanced monthly settlement");
    Console.WriteLine($"PASS whole={whole} replay, protected hours, conservation");
}
