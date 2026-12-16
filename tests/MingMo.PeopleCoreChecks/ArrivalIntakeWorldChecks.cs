using MingMo.Core;

internal static class ArrivalIntakeWorldChecks
{
    private const string Source="central_plains";
    private const string Host="middle_yangtze";
    private const string Arrival="resident_arrival_group";
    private const string Intake="resident_arrival_intake_evidence";

    internal static void Run(string evidencePrefix)
    {
        // An old archive is an option witness only. Both arms load the same
        // newly written, current-rules prefix with the unchanged scenario.
        var options=evidencePrefix==null ? Game.PrepareNewOptions(new WorldOptions {StartYear=1640,Seed=0}) :
            WorldSave.ReadOptions(File.ReadAllText(evidencePrefix));
        var ordinary=Game.Open(options);
        ordinary.AdvanceTo(150);
        var native=ordinary.Save();
        var limit=Game.Restore(native);
        Check(limit.Save()==native,"The shared intervention prefix changed on load.");
        limit.SuspendMigrationPassageForExperiment(Source+":"+Host,6,"arrival-intake-only");
        var balance=ordinary.Conservation();

        CheckBranch(ordinary,false,6,10,28,balance);
        CheckBranch(limit,true,7,5,5,balance);
    }

    internal static void RunPresence(string evidencePrefix)
    {
        var options=evidencePrefix==null ? Game.PrepareNewOptions(new WorldOptions {StartYear=1640,Seed=0}) :
            WorldSave.ReadOptions(File.ReadAllText(evidencePrefix));
        var world=Game.Open(options);
        world.AdvanceTo(240);
        var settled=world.State;
        var arrival=settled.Batches[8];
        var ticket=arrival.SettledFlows.Select(id=>settled.FlowPools[id]).Single(p=>
            p.Kind=="migration" && p.Origin=="nanjing" && p.Destination=="suzhou" && p.People==9);
        var original=ByTicket(arrival,Arrival,ticket.Id);
        Check(!Has(arrival,Intake,ticket.Id) && !original.Numbers.ContainsKey("verified_present_lower"),
            "The later presence was reported before its decision cutoff.");

        var continued=Game.Restore(world.Save());
        continued.AdvanceTo(270);
        var state=continued.State;
        var next=state.Batches[9];
        var exits=next.PostedFlows.Select(id=>state.FlowPools[id]).Where(p=>p.Kind=="migration" && p.Origin=="suzhou");
        Check(next.Regions["suzhou"].Deaths==1 && !exits.Any(),
            "The ordinary window did not post the expected unaffiliated death.");
        var intake=ByTicket(next,Intake,ticket.Id);
        Check(intake.N("people")==9 && intake.N("verified_present_lower")==8 &&
            intake.N("possible_present_upper")==9 && intake.N("attributed_departures",-1)==0 &&
            intake.N("qualification/qualification_unknown")==9 && intake.Refs.Contains(original.Basis) &&
            intake.Refs.Contains(next.Id) && intake.S("action")=="none",
            "The next-cut committed result did not distinguish the true presence interval from historical arrivals.");
        var save=continued.Save();
        continued.AdvanceTo(270);
        Check(save==continued.Save() && continued.View("region:suzhou").All(o=>o.Topic!=Arrival && o.Topic!=Intake),
            "Revisiting or the regional inbox changed the group's private arrival evidence.");
        Console.WriteLine("Nanjing to Suzhou: M8 arrived 9, M9 posted one unattributed death; presence 8–9, no action or entitlement.");
    }

    private static void CheckBranch(World world,bool restricted,int departure,long count,long hostIntake,Record balance)
    {
        int arrivedMonth=departure+1;
        world.AdvanceTo(departure*30);
        var before=world.State;
        var ticket=before.Batches[departure].PostedFlows.Select(id=>before.FlowPools[id]).Single(p=>
            p.Kind=="migration" && p.Origin==Source && p.Destination==Host && p.People==count);
        Check(ticket.Status=="in_transit" && !Has(before.Batches[departure],Arrival,ticket.Id),
            "An in-transit group was pre-labelled as arrived.");
        if(restricted)
            Check(!before.Batches[6].PostedFlows.Select(id=>before.FlowPools[id]).Any(p=>
                p.Kind=="migration" && p.Origin==Source && p.Destination==Host),
                "The one cut corridor did not stop its original departure.");

        world.AdvanceTo(arrivedMonth*30);
        var at=world.State;
        var arrivals=at.Batches[arrivedMonth];
        Check(at.FlowPools[ticket.Id].Status=="settled" && arrivals.SettledFlows.Contains(ticket.Id),
            "Missing actual original ticket settlement.");
        var arrival=ByTicket(arrivals,Arrival,ticket.Id);
        Check(arrival.Subject==Host && arrival.S("custody")=="arrived" && arrival.N("people")==count &&
            arrival.N("qualification/qualification_unknown")==count && arrival.N("projection_revision")==1 &&
            arrival.Refs.Single()==ticket.Id && !Has(arrivals,Intake,ticket.Id),
            "The committed refinement misassigned a qualification, source or timing.");
        Check(world.View("region:"+Host).All(o=>o.Topic!=Arrival && o.Topic!=Intake),
            "The arrival record was passed off as a received observation.");

        world.AdvanceTo((arrivedMonth+1)*30);
        var next=world.State.Batches[arrivedMonth+1];
        var intake=ByTicket(next,Intake,ticket.Id);
        var pressure=next.Facts["environment"].Single(f=>f.Topic=="group_pressure" && f.Subject==Host);
        Check(intake.S("assessment")=="unassessed" && intake.S("current_individual_location")=="unknown" &&
            intake.S("action")=="none" && intake.N("people")==count &&
            intake.N("historical_review_ceiling")==count && intake.Refs.Contains(arrival.Basis) &&
            intake.N("projection_revision")==2 && pressure.N("newcomers_unassessed")==hostIntake,
            "The next genuine nature cutoff did not consume the original flow evidence at the bounded scope.");
        var now=world.Conservation();
        Check(now.N("people")-balance.N("people")==now.N("births")-balance.N("births")-
            (now.N("deaths")-balance.N("deaths")) && now.N("silver")==balance.N("silver"),
            "The arrival proof wrote a separate custody or payment.");
        var completed=world.Save();
        world.AdvanceTo(next.CutoffExclusive);
        Check(world.Save()==completed,"Revisiting the same cutoff duplicated the arrival refinement.");
        Console.WriteLine($"{(restricted?"one-month closure":"ordinary")}: M{departure} posted {count}, M{arrivedMonth} arrived, M{next.Month} prior-ticket subset {count}/{hostIntake}, no placement or job.");
    }

    private static bool Has(Batch batch,string topic,string ticket) =>
        batch.Facts.TryGetValue(topic,out var rows) && rows.Any(f=>f.S("ticket")==ticket);

    private static Fact ByTicket(Batch batch,string topic,string ticket)
    {
        Check(Has(batch,topic,ticket),"No committed "+topic+" for the actual settled migration ticket.");
        return batch.Facts[topic].Single(f=>f.S("ticket")==ticket);
    }

    private static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }
}
