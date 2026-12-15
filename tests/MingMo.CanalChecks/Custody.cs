using MingMo.Core;

internal static partial class CanalChecks
{
    static World Stocked(bool pledgedElsewhere, bool interrupt)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        options.Parameters[Key] = new Record { Numbers = { ["effective_day"] = 30 } };
        var opening = Geography.Create(options);
        // Move a physical pair out of the district's opening balance.
        var goods = opening.Regions[Site].SectorStock;
        goods["timber"]--;
        goods["iron_tools"]--;
        DomainState Warehouse(Opening data)
        {
            var works = PublicWorks.Initial(data);
            foreach (var item in new[] { "tools", "building_material" })
            {
                var bins = works.Row("public_store/" + Site + "/" + item);
                bins.Refs.Add("opening-lot");
                bins.Numbers["opening-lot"] = 1;
                works.Row("recovery/" + Site).Numbers[item] = 1;
            }
            if (pledgedElsewhere)
                works.Row("repair_delivery/" + Site + "/opening-lot").Text["family"] = "granary";
            return works;
        }
        DomainPlan Office(MonthInput input)
        {
            if (interrupt) { interrupt = false; throw new IOException("Canal retry probe"); }
            return PublicWorks.Plan(input);
        }
        return new World(opening, options, new DomainRule[] {
            new("land", "1", LandTenure.Initial, LandTenure.Plan),
            new("nonfarm", "1", Nonfarm.Initial, Nonfarm.Plan),
            new("environment", "1", EnvironmentRules.Initial, EnvironmentRules.Plan),
            new("polities", "1", Polities.Initial, Polities.Plan),
            new("history", "1", History.Initial, History.Plan),
            new("economy", "1", Economy.Initial, Economy.Plan),
            new("public", "1", Warehouse, Office) { ImplementationId = "canal-test-depot" }
        });
    }

    static void Retry()
    {
        var world = Stocked(false, true);
        world.AdvanceTo(29);
        var token = world.CommitDayPhase(30, "P1", world.DayPhaseToken()).ResultToken;
        var before = world.StateHash();
        try
        {
            world.CommitDayPhase(30, "P2", token);
            throw new InvalidOperationException("Missing interruption");
        }
        catch (IOException ex) when (ex.Message == "Canal retry probe") {}
        Check(world.StateHash() == before, "P2 failure leaked a warehouse, wage or labour debit into the prior cut");
        world.CommitDayPhase(30, "P2", token);
        var reference = Stocked(false, false);
        reference.AdvanceTo(30);
        Check(reference.StateHash() == world.StateHash(), "P2 retry used the mutated reservation");
        var state = world.State;
        var facts = state.Batches[1].Facts["canal"];
        var used = facts.Single(x => x.Topic == "canal_released");
        Check(used.N("day") == 30 && facts.Single(x => x.Topic == "canal_registered").N("day") == 2 &&
            used.N("input/tools/opening-lot") == 1 && used.N("input/building_material/opening-lot") == 1 &&
            state.Domains["public"].Rows["recovery/" + Site].N("tools") == 0, "Cannot trace both lots or actual action days");
    }

    static void Earmark()
    {
        var locked = Stocked(true, false);
        locked.AdvanceTo(30);
        var state = locked.State;
        Check(Canal(state).S("reason") == "ShortStock" && Canal(state).N("released_day") == 0 &&
            state.Domains["public"].Rows["recovery/" + Site].N("tools") == 1, "Canal claimed the granary's tools");
    }

    static void Closure()
    {
        const string home = "central_plains";
        var opening = Geography.Create(Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline));
        var edge = opening.Routes.Values.Single(x => x.Origin == home && x.Destination == Site);
        string corridor = edge.Corridor.Length == 0 ? edge.Id : edge.Corridor;
        var world = New(p => { p.Text["origin"] = home; p.Numbers["effective_day"] = 27; },
            o => o.Parameters["corridor_closure/" + corridor] = new Record
                { Numbers = { ["first_month"] = 2, ["last_month"] = 2 } });
        world.AdvanceTo(60);
        var paused = Canal(world.State);
        Check(paused.N("work_stopped") == 30 && paused.N("worked_day") == 0 && paused.N("wage_held") == 1,
            "Crew crossed a closed corridor or lost its escrow");
        int arrival = 27 + edge.TravelDays + 30;
        var copy = Game.Restore(world.Save());
        copy.AdvanceTo(arrival);
        world.AdvanceTo(arrival);
        Check(Canal(copy.State).N("worked_day")==0 && Canal(copy.State).N("arrived_day")==arrival &&
            world.StateHash()==copy.StateHash(),"Arrival did not precede work");
        copy.AdvanceTo(arrival+1);
        world.AdvanceTo(arrival+1);
        Check(Canal(copy.State).N("worked_day") == arrival+1 && world.StateHash() == copy.StateHash(),
            "Reopening skipped remaining travel or forked at checkpoint");
    }
}
