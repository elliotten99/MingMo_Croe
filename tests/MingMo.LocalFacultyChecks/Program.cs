using MingMo.Core;
using MingMo.Core.Continuity;

internal static class Program
{
    const string Region = "nanjing", Key = "teaching/" + Region, Desk = "administration/" + Region;
    const long Day = World.SecondsPerDay, Hour = 3600;
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static World Fixture(bool whole = false, bool disabled = false, long risk = 1, string save = null,
        bool stale = false, bool experiment = false)
    {
        var options = whole ? WholeWorld.Prepare(new WorldOptions()) :
            Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        options.Parameters["v5/opening/carry"] = new Record {
            Text = { ["basis"] = "synthetic_prior_cycle" }, Numbers = { ["yield_bp"] = 10000 } };
        if (disabled) options.Parameters["v5/autonomy"] = new Record { Numbers = { ["enabled"] = 0 } };
        options.Parameters["v5/member/nanjing/clerk/1"] = new Record {
            Text = { ["id"] = "lin" }, Numbers = { ["risk"] = risk } };
        if (experiment) options.Parameters["v5/faculty"] = new Record {
            Text = { ["basis"] = "synthetic_office_release", ["region"] = Region },
            Numbers = { ["first_day"] = 32, ["last_day"] = 32 } };
        var opening = Geography.Create(options);
        foreach (string id in new[] { Region, "central_plains", "steppe" })
            opening.Regions[id].Numbers["initial_qualified_bp"] = 200;
        DomainPlan Report(MonthInput input)
        {
            var result = PublicWorks.Plan(input);
            if (stale) result.State.Rows["selection/" + Region].Numbers["controller_since"] = -1;
            return result;
        }
        var rules = new[] {
            new DomainRule("environment","1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("public","1",PublicWorks.Initial,Report){ImplementationId=stale?"stale":"live"},
            new DomainRule("land","1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","1",Nonfarm.Initial,Nonfarm.Plan),
            new DomainRule("history","1",History.Initial,History.Plan),
            new DomainRule("polities","1",Polities.Initial,Polities.Plan),
            new DomainRule("economy","1",Economy.Initial,Economy.Plan) };
        return save == null ? new World(opening,options,rules) : World.Load(save,opening,options,rules);
    }


    const string Decision = "judgment/nanjing/faculty";

    static void Replay()
    {
        var w = Fixture(whole:true);
        w.AdvanceTo(30);
        var prior = w.ReadWorldDay().Rows;
        Check(prior[Key].N("active")==4 && prior[Key].N("credit_days")==0 && !prior.ContainsKey(Decision),
            "Admitted students were counted before their first day");
        w.AdvanceToSecond(30*Day + 12*Hour);
        var live = w.ReadWorldTime().Rows[Key];
        Check(live.N("office_seconds")==4*Hour && live.N("credit_days")==0 &&
            live.S("faculty_actor")=="local/lin" && !w.ReadWorldDay().Rows.ContainsKey(Decision),
            "No local teacher at lunch or premature credit");
        var restored = Fixture(whole:true,save:w.Save());
        restored.AdvanceTo(32);
        w.AdvanceTo(31);
        var rows = w.ReadWorldDay().Rows;
        Check(rows[Key].N("office_teacher")==1 && rows[Desk].N("faculty_today")==1 &&
            rows[Key].N("faculty_credited")==4 && rows[Key].N("credit_days")==4 &&
            rows[Key].N("office_seconds")==8*Hour && rows[Key].S("faculty_actor")=="local/lin",
            "No local teacher with registered pupils and a spare office shift");
        var who = rows[rows[Key].S("faculty_seat")];
        var vote = rows[Decision];
        Check(who.N("worked_day")==31 && who.N("completed_seconds")==8*Hour && who.N("earned")==0 &&
            who.N("helped")==1 && who.S("tenure")!="" && who.S("region")==Region &&
            vote.S("actor")==who.S("id") && vote.S("choice")=="teach" && vote.N("known_day")==30 &&
            vote.S("reason:retain")=="lower_score" && vote.N("waiting")==4 &&
            rows[Key].S("office_mode")=="local" && vote.S("permit")!="" && vote.Refs.Contains(vote.S("permit")) &&
            vote.N("benefit")==4 && vote.N("cost")==1 && vote.N("risk")==1 &&
            rows[Key].N("attend/"+vote.S("target"))==4 && vote.N("credited")==4,
            "Decision not backed by a local class or by completed work");
        Check(rows["teaching/central_plains"].N("office_teacher")==1 &&
            rows["teaching/central_plains"].S("faculty_actor")!=who.S("id") &&
            rows["teaching/steppe"].N("held")>0 && rows["administration/steppe"].N("free")==0 &&
            rows["teaching/steppe"].N("office_teacher")==0, "Shared a teacher or invented a spare shift");
        w.AdvanceTo(32);
        var next = w.ReadWorldDay().Rows;
        Check(w.StateHash()==restored.StateHash() && next[Key].N("credit_days")==8 &&
            next[who.S("seat")].N("completed_seconds")==16*Hour &&
            next[Decision].N("score:teach")>vote.N("score:teach"), "Replay or feedback broke");
        Console.WriteLine("PASS whole V5 D31 local shifts, lunch replay and D32 feedback");
    }

    static void Holds()
    {
        var cautious = Fixture(risk:100);
        cautious.AdvanceTo(31);
        var r = cautious.ReadWorldDay().Rows;
        Check(r[Decision].S("choice")=="retain" && r[Key].N("office_teacher")==0 &&
            r[Key].N("credit_days")==0 && r[Desk].N("faculty_today")==0 &&
            r[r[Key].S("faculty_seat")].N("completed_seconds")==0,
            "A cautious holder could not retain a free shift");
        var expired = Fixture(stale:true);
        expired.AdvanceTo(31);
        r = expired.ReadWorldDay().Rows;
        Check(r[Key].N("held")==4 && !r.ContainsKey(Decision) && r[Desk].N("faculty_today")==0 &&
            r[Key].S("faculty_hold")=="authority", "Stale tenure used a shift");
        var commanded = Fixture(risk:100,experiment:true);
        for (int d=31;d<=33;d++)
        {
            commanded.AdvanceTo(d);
            r = commanded.ReadWorldDay().Rows;
            Check(!r.ContainsKey(Decision) && r[Desk].N("faculty_today")== (d==32?1:0) &&
                (d!=32 || r[Key].S("office_mode")=="experiment") &&
                r["teaching/central_plains"].N("office_teacher")==0, "Experiment lost exclusivity");
        }
        Console.WriteLine("PASS personal refusal, stale tenure, exclusive release");
    }

    static void Compare(bool disabled)
    {
        var w = Fixture(disabled:disabled);
        var start = w.Conservation();
        // A busy desk cannot lend every advertised shift. At the fifth
        // close the class is still short of its ninety actual teaching days.
        w.AdvanceTo(150);
        var earlier = w.ReadWorldDay().Rows;
        long taught = w.State.Batches.Values.SelectMany(b=>b.Facts["environment"])
            .Where(f=>f.Topic=="region_social_settled" && f.Subject==Region)
            .Sum(f=>f.N("teaching_office_days"));
        Check((disabled ? taught==0 : taught>0 && taught<90) &&
            earlier[Key].N("active")==4 && earlier[Key].N("credit_days")==4*taught &&
            earlier[Key].N("completed")==0 && earlier[Key].N("pending")==0 &&
            earlier[Desk].N("faculty_today")==0, "Partial teaching was posted as a complete course");

        // Attendance may finish between reviews. It earns credit, not an
        // early qualification or a second loan from the office.
        w.AdvanceTo(179);
        var waiting = w.ReadWorldDay().Rows[Key];
        Check(waiting.N("credit_days")== (disabled?0:360) && waiting.N("ready")== (disabled?0:4) &&
            waiting.N("pending")==0 && waiting.N("completed")==0, "Credit and review were conflated");
        w.AdvanceTo(180);
        var rows = w.ReadWorldDay().Rows;
        Check(rows[Key].N("completed")== (disabled?0:4) && rows[Key].N("pending")== (disabled?0:4) &&
            rows[Desk].N("faculty_today")==0, "Unexpected course completion or month-end shift");
        var reports = w.State.Batches.Values.SelectMany(b=>b.Facts["environment"])
            .Where(f=>f.Topic=="region_social_settled").ToArray();
        var local = reports.Where(f=>f.Subject==Region).ToArray();
        Check(local.Sum(f=>f.N("teaching_office_days"))==(disabled?0:90) &&
            local.Sum(f=>f.N("teaching_student_days"))==(disabled?0:360), "Missing student or office days");
        var end = w.Conservation();
        Check(end.N("people")+end.N("deaths")-end.N("births")==start.N("people") &&
            end.N("grain")+end.N("consumed")-end.N("produced")==start.N("grain") &&
            end.N("silver")==start.N("silver"), "Local release broke world conservation");
        Console.WriteLine($"PASS controlled D150 office days {taught}, D180 disabled={disabled}, local completion {rows[Key].N("completed")}, " +
            $"global office days {reports.Sum(f=>f.N("teaching_office_days"))}, student days {reports.Sum(f=>f.N("teaching_student_days"))}, " +
            $"household work days {reports.Sum(f=>f.N("house_work_days"))}, grain produced {end.N("produced")}, people {end.N("people")}");
    }

    static void Main(string[] args)
    {
        if (args.Contains("default"))
        {
            foreach (var w in new[] { Game.OpenNew(new WorldOptions(),Game.WorldBaseline), Game.OpenWorld(new WorldOptions()) })
            {
                w.AdvanceTo(150);
                var totals = w.State.Batches.Values.SelectMany(b=>b.Facts["environment"])
                    .Where(f=>f.Topic=="region_social_settled").ToArray();
                Console.WriteLine($"D150 unmodified opening, regions {totals.Select(f=>f.Subject).Distinct().Count()}, " +
                    $"office days {totals.Sum(f=>f.N("teaching_office_days"))}, student days {totals.Sum(f=>f.N("teaching_student_days"))}");
            }
            return;
        }
        Replay();
        Holds();
        Compare(false);
        Compare(true);
    }
}
