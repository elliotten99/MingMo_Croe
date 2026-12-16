using MingMo.Core;

internal static partial class CanalChecks
{
    const string Site = "middle_yangtze";
    const string Key = "v5/canal/" + Site;

    static void Check(bool ok, string failure)
    {
        if (!ok) throw new InvalidOperationException(failure);
    }

    static World New(Action<Record> change = null, Action<WorldOptions> configure = null)
    {
        var probe = new Record { Numbers = { ["damage"] = 30, ["deadline_day"] = 40 } };
        change?.Invoke(probe);
        var options = new WorldOptions { Parameters = { [Key] = probe } };
        configure?.Invoke(options);
        return Game.OpenNew(options, Game.WorldBaseline);
    }

    static Record Canal(WorldState w, string id = Site) => w.Domains[World.DayFrame].Rows["canal/" + id];
    static Record Local(WorldState w, string id = Site) => w.Domains[World.DayFrame].Rows["local/" + id];

    static void Main(string[] args)
    {
        var cases = new Dictionary<string,Action> {
            ["office"] = Authority,
            ["labour"] = Care,
            ["checkpoint"] = Checkpoint, ["journey"] = Journey, ["competition"] = Competition,
            ["retry"] = Retry, ["earmark"] = Earmark, ["closure"] = Closure,
            ["season"] = Season, ["ordinary"] = Ordinary
        };
        foreach (var name in args.Length == 0 ? cases.Keys.ToArray() : args)
        {
            cases[name]();
            Console.WriteLine("PASS canal " + name);
        }
    }

    static void Authority()
    {
        var world = New(p => p.Numbers["effective_day"] = 5);
        var opened = world.State;
        Check(Local(opened).N("canal_damage") == 30, "Canal input never reached WaterClock");
        long cash = world.Conservation().N("silver");
        world.AdvanceTo(4);
        var prior = world.State;
        var entry = Canal(prior);
        Check(entry.S("stage") == "Registered" && entry.S("reason") == "NotEffective" &&
            entry.N("registered_day") == 2 && entry.S("register_grant") != "", "Deputy lost case or used future permission");
        Check(prior.Accounts[Site].SectorStock["iron_tools"] == 1 && prior.Accounts[Site].Silver == opened.Accounts[Site].Silver,
            "Registration spent the lot or pledged wage");
        world.AdvanceTo(5);
        var worked = world.State;
        var job = Canal(worked);
        Check(job.S("stage") == "Completed" && job.N("worked_day") == 5 && job.N("released_day") == 5 &&
            job.S("release_grant") != job.S("register_grant") && job.N("wage_held") == 1, "Missing release or actual work");
        Check(job.N("work_mask") == 14 && job.N("travel_mask") == 1 && Local(worked).N("canal_capacity") == 0,
            "Expected a trip followed by three consecutive work slots and no water");
        Check(worked.Accounts[Site].Silver == opened.Accounts[Site].Silver - 1 &&
            world.Conservation().N("silver") == cash && worked.Accounts[Site].SectorStock["iron_tools"] == 0 &&
            worked.Accounts[Site].SectorStock["timber"] == 1, "Lost or duplicated physical custody");
        world.AdvanceTo(6);
        var done = world.State;
        Check(Canal(done).N("inspected_day") == 6 && Canal(done).S("inspector") != job.S("releaser") &&
            Local(done).N("canal_capacity") == 0 && Local(done).N("canal_damage") == 0, "Inspection was not independent or backdated");
        Check(Canal(done).N("wage_held") == 0 && Canal(done).N("paid") == 1 &&
            world.Conservation().N("silver") == cash && Canal(done).N("reported_day") == 0, "Missing pay or premature report");
        world.AdvanceTo(7);
        var flowing = world.State;
        Check(Local(flowing).N("canal_capacity") == 30 && Local(flowing).N("water_sent") > 0 &&
            Local(flowing).N("water_arrived") == 0 && Canal(flowing).N("reported_day") == 7, "Wrong cut for reopening");
        world.AdvanceTo(8);
        Check(Local(world.State).N("water_arrived") == Local(flowing).N("water_sent") &&
            Canal(world.State).N("water_day") == 8, "Water delivery does not match the real dispatch");
    }

    static void Care()
    {
        foreach (var (key,n,reason) in new[] { ("care",1,"no_window"), ("refuse",1,"refused"),
            ("stock_limit",0,"ShortStock"), ("grant_received_day",6,"NoAuthority"), ("wage",10000,"ShortBudget") })
        {
            var world = New(p => p.Numbers[key] = n);
            world.AdvanceTo(6);
            var current = world.State;
            Check(Canal(current).S("reason") == reason && Canal(current).N("paid") == 0 &&
                Canal(current).N("worked_day") == 0 && current.Accounts[Site].SectorStock["iron_tools"] == 1 &&
                Local(current).N("canal_damage") == 30, "Incorrect failure or debit for " + key);
            if (key == "grant_received_day")
            {
                world.AdvanceTo(7);
                Check(Canal(world.State).N("worked_day") == 7, "Received grant unavailable at next legal cut");
            }
        }
        var changed = New(p => { p.Numbers["care"] = 1; p.Numbers["handover"] = 1; });
        changed.AdvanceTo(3);
        var result = Canal(changed.State);
        Check(result.N("worked_day") == 3 && result.N("care_mask") == 3 &&
            result.S("carer") != result.S("worker") && result.S("carer") != "", "No genuine care handover");
        var waiting = New(p => p.Numbers["inspect_received_day"] = 10);
        waiting.AdvanceTo(10);
        Check(Canal(waiting.State).S("stage") == "Completed" && Local(waiting.State).N("canal_damage") == 30,
            "Opening before inspection");
        waiting.AdvanceTo(11);
        Check(Canal(waiting.State).N("inspected_day") == 11, "Completed work lost before inspection");
    }

    static void Checkpoint()
    {
        var world = New(p => p.Numbers["effective_day"] = 30);
        world.AdvanceTo(29);
        var start = world.DayPhaseToken();
        var token = world.CommitDayPhase(30,"P1",start).ResultToken;
        Check(world.CommitDayPhase(30,"P1",start).ResultToken == token &&
            world.State.Accounts[Site].SectorStock["iron_tools"] == 1, "P1 leaked or doubled a kit debit");
        var restored = Game.Restore(world.Save());
        restored.CommitDayPhase(30,"P2",token);
        var hash = restored.StateHash();
        restored.CommitDayPhase(30,"P2",token);
        Check(hash == restored.StateHash() && Canal(restored.State).N("worked_day") == 30 &&
            restored.State.Batches[1].OpeningBalances[Site].SectorStock["iron_tools"] == 0, "Repeated or post-cutoff issue");
        var held = Game.Restore(restored.Save());
        held.AdvanceTo(34);
        world.AdvanceTo(34);
        Check(held.StateHash() == world.StateHash() && Canal(held.State).N("paid") == 1,
            "Held wage, report or arrival forked after save");
    }
}
