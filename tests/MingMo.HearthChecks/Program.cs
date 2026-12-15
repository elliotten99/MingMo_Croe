using MingMo.Core;
using MingMo.Core.Continuity;

internal static class HearthChecks
{
    const string Site = "suzhou";
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // Short opening age bands and no demographic losses isolate decisions
    // while keeping the ordinary census, reservations and close procedure.
    static World Start(string role, string field, long priority, bool whole = false, bool disabled = false,
        string save = null)
    {
        var options = whole ? WholeWorld.Prepare(new WorldOptions()) :
            Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        options.Parameters[$"v5/hearth/{Site}/{role}/1"] = new Record { Numbers = { [field] = priority } };
        if (disabled) options.Parameters["v5/autonomy"] = new Record { Numbers = { ["enabled"] = 0 } };
        var o = Geography.Create(options);
        foreach (string key in new[] { "base_death_rate_bp", "hunger_death_rate_bp", "birth_rate_bp" })
            o.NaturePolicy.Numbers[key] = 0;
        var r = o.Regions[Site];
        r.Numbers["maturity_months"] = 3;
        r.Numbers["dependent_share_bp"] = 600;
        r.Numbers["care_need_bp"] = 0;
        var rules = new DomainRule[] {
            new("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new("nonfarm","textiles/2",Nonfarm.Initial,Nonfarm.Plan),
            new("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new("history","history/1",History.Initial,History.Plan),
            new("polities","polities/2",Polities.Initial,Polities.Plan),
            new("economy","economy/1",Economy.Initial,Economy.Plan),
            new("public","public/1",PublicWorks.Initial,PublicWorks.Plan)
        };
        return save == null ? new World(o, options, rules) : World.Load(save, o, options, rules);
    }

    static Record Kin(DomainState frame) => frame.Rows["kin/" + Site];
    static IEnumerable<Record> Cases(DomainState frame) => frame.Rows
        .Where(p => p.Key.StartsWith("kin_case/" + Site + "/")).Select(p => p.Value);
    static Record First(DomainState frame) => Cases(frame).Single(a => a.N("serial") == 1);
    static Record Census(World w) => w.State.Domains["environment"].Rows["social/" + Site];

    static void Reply(bool whole)
    {
        var willing = Start("partner", "risk", 1, whole);
        var refused = Start("partner", "risk", 10, whole);
        var off = Start("partner", "risk", 10, whole, true);
        foreach (var w in new[] { willing, refused, off })
        {
            w.AdvanceTo(32);
            var kin = Kin(w.ReadWorldDay());
            Check(kin.N("requested") == 2 && kin.N("accepted") == 0, "Request count or premature consent");
            w.AdvanceTo(33);
        }
        var yes = willing.ReadWorldDay();
        var no = refused.ReadWorldDay();
        var control = off.ReadWorldDay();
        Check(Kin(yes).N("accepted") == 2 && First(yes).S("partner_choice") == "accept" &&
            First(no).S("partner_choice") == "withdraw" && First(no).S("carer_choice") == "accept" &&
            First(no).N("accepted") == 0 && Kin(no).N("answers") == 4 && Kin(no).N("accepted") == 1 &&
            Kin(control).N("accepted") == 2 && Cases(control).All(a => a.S("initiator") == ""),
            "Partner refusal ignored, transferred or applied to control");
        refused.AdvanceTo(61);
        var later = refused.ReadWorldDay();
        Check(Kin(later).N("unmatched") == 2 && Kin(later).N("serial") == 4 &&
            Cases(later).All(a => a.N("serial") != 1) && Cases(later).Count() == 3 &&
            refused.State.Batches[2].Facts["kin"].Single(f => f.Subject == Site && f.N("serial") == 1)
                .S("outcome") == "declined", "Replacement inherited a profile, or refusal lost at month close");
        Console.WriteLine($"PASS whole={whole} D33 partner-only risk accepted 2/1, disabled 2; no fresh identity for rejected slots");
    }

    static void OtherParties()
    {
        var first = Start("initiator", "care", 8);
        first.AdvanceTo(32);
        var held = first.ReadWorldDay();
        Check(First(held).N("asked") == 0 && First(held).S("initiator_choice") == "wait" &&
            Kin(held).N("requested") == 1 && Kin(held).N("formation") == 1, "A retained shift became a request");
        var helper = Start("carer", "care", 8);
        helper.AdvanceTo(34);
        var frame = helper.ReadWorldDay();
        Check(First(frame).S("partner_choice") == "accept" && First(frame).S("carer_choice") == "wait" &&
            First(frame).N("care_agreed") == 0 && First(frame).N("kept") == 0 &&
            First(frame).S("carer/0000000033/accept") == "wait" && First(frame).S("carer/0000000034/accept") == "wait" &&
            Kin(frame).N("handoffs") == 1 && Kin(frame).N("answers") == 2, "A carer was conscripted or duplicated");
        Console.WriteLine("PASS initiator retains time and carer defers independently across visits");
    }

    static void Filing()
    {
        var w = Start("partner", "risk", 2);
        w.AdvanceToSecond(62L * World.SecondsPerDay + 10 * 3600);
        var before = Census(w);
        var prior = First(w.ReadWorldDay());
        Check(prior.N("progress") == 29 && prior.N("kept") == 29 && prior.N("filing_consent") == 0,
            "Missing actual attendance or premature filing");
        var restored = Start("partner", "risk", 2, save:w.Save());
        w.AdvanceTo(63);
        var frame = w.ReadWorldDay();
        var a = First(frame);
        Check(a.S("partner_choice") == "wait" && a.S("initiator/0000000063/file") == "file" &&
            a.N("progress") == 29 && a.N("last_self") == 63 && a.N("filed") == 0 &&
            a.S("work/initiator/0000000063") == "self" && a.S("work/partner/0000000063") == "" &&
            Kin(frame).N("formed") == 1 && Census(w).N("household_units") == before.N("household_units") + 1 &&
            Census(w).N("pending_adults") == before.N("pending_adults") - 2 &&
            Census(w).N("observed_people") == before.N("observed_people"), "Converted time into involuntary registration");
        w.AdvanceTo(73);
        restored.AdvanceTo(73);
        Check(w.StateHash() == restored.StateHash() && First(w.ReadWorldDay()).S("outcome") == "withdrawn" &&
            Kin(w.ReadWorldDay()).N("month_discarded") == 29, "Lost past work, duplicated a filing or changed replay");
        Console.WriteLine("PASS D63 final review after 29 actual handoffs, one self-care shift, one filing and mid-shift restore");
    }

    static void Observe(bool whole, bool autonomous, int through)
    {
        var options = new WorldOptions { StartYear = 1627 };
        if (!autonomous) options.Parameters["v5/autonomy"] = new Record { Numbers = { ["enabled"] = 0 } };
        var w = whole ? Game.OpenWorld(options) : Game.OpenNew(options, Game.WorldBaseline);
        long asked = 0, formed = 0, voted = 0, pending = 0;
        for (int day = 30; day <= through; day += 30)
        {
            w.AdvanceTo(day);
            var frame = w.ReadWorldDay();
            foreach (var p in frame.Rows.Where(p => p.Key.StartsWith("kin/")))
            {
                asked += p.Value.N("month_requested");
                formed += p.Value.N("month_formed");
                pending = Math.Max(pending, p.Value.N("pending_closed"));
            }
            voted += frame.Rows.Count(p => p.Key.StartsWith("kin_case/") && p.Value.N("asked") > day-30 &&
                p.Value.S("initiator") != "");
        }
        Console.WriteLine($"ordinary whole={whole} autonomous={autonomous} through={through} asked={asked} formed={formed} voted={voted} peak_pending={pending}");
        Check(voted == (autonomous ? asked : 0), "Missing or synthetic votes in ordinary opening");
    }

    public static void Main(string[] args)
    {
        OtherParties();
        Filing();
        Reply(false);
        Reply(true);
        foreach (bool whole in new[] { false, true })
            foreach (bool autonomous in new[] { true, false })
                Observe(whole, autonomous, args.Length == 0 ? 90 : int.Parse(args[0]));
    }
}
