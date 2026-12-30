using MingMo.Core;
using MingMo.Core.Continuity;

internal static class PersonAgencyChecks
{
    const string Site = "suzhou";
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // Short opening age bands and no demographic losses isolate decisions
    // while keeping the ordinary census, reservations and close procedure.
    static World Start(long independence = 1, long resolve = 0, long risk = 1, long partnerRisk = 1,
        int? service = null, string save = null, int hesitation = 0, int partnerCare = 0, int partnerTrust = 1,
        bool primaryCarer = false)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        options.Parameters[$"v5/initiative/{Site}/initiator/1"] = new Record {
            Numbers = { ["independence"] = independence, ["resolve"] = resolve, ["hesitation"] = hesitation,
                ["partner_trust"] = partnerTrust, ["primary_carer"] = primaryCarer ? 1 : 0 }
        };
        options.Parameters[$"v5/hearth/{Site}/initiator/1"] = new Record { Numbers = { ["risk"] = risk } };
        options.Parameters[$"v5/hearth/{Site}/partner/1"] = new Record { Numbers = { ["risk"] = partnerRisk, ["care"] = partnerCare } };
        var o = Geography.Create(options);
        foreach (string key in new[] { "base_death_rate_bp", "hunger_death_rate_bp", "birth_rate_bp" })
            o.NaturePolicy.Numbers[key] = 0;
        var r = o.Regions[Site];
        r.Numbers["maturity_months"] = 3;
        r.Numbers["dependent_share_bp"] = 600;
        r.Numbers["care_need_bp"] = 0;
        if (service.HasValue)
        {
            r.People = 9;
            r.Numbers["dependent_share_bp"] = 5000;
            r.Numbers["maturity_months"] = 2;
            r.Numbers["initial_qualified_bp"] = 10000;
            r.Numbers["qualified_service_slots"] = service.Value;
            r.Numbers["care_need_bp"] = 2000;
            r.Numbers["training_slots"] = 0;
        }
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

    static Record At(World world, int day)
    {
        world.AdvanceTo(day);
        return First(world.ReadWorldDay());
    }

    static void Main()
    {
        var willing = Start();
        var guarded = Start(independence: 0);
        var bid = At(willing, 32);
        var stay = At(guarded, 32);
        Check(bid.S("initiator_goal") == "own_hearth" && bid.N("asked") == 32 &&
            bid.S("work/initiator/0000000032") == "request" &&
            stay.S("initiator_goal") == "keep_household" && stay.N("asked") == 0 &&
            stay.S("initiator_choice") == "wait" && stay.S("initiator_stage") == "dismissed" &&
            Kin(willing.ReadWorldDay()).N("formation") == Kin(guarded.ReadWorldDay()).N("formation") + 1,
            "A motive must determine whether to approach and spend a visit");
        Console.WriteLine("PASS D32 independent household vs staying, one shift difference");

        var carer = At(Start(primaryCarer: true), 32);
        Check(carer.S("initiator_goal") == "own_hearth" && carer.S("initiator_basis") == "care_first" &&
            carer.N("asked") == 0, "A self-imposed care duty must be distinct from disinterest");
        var delayed = Start(resolve: 16, hesitation: 1);
        var thought = At(delayed, 32);
        Check(thought.S("initiator_stage") == "considering" && thought.N("asked") == 0 &&
            thought.S("initiator_goal") == "own_hearth" && thought.N("care_agreed") == 0,
            "Persistence forced a start or manufactured a promise");
        var enquiry = At(delayed, 33);
        Check(enquiry.N("asked") == 33 && enquiry.N("accepted") == 0 &&
            enquiry.S("initiator_stage") == "enquiring" && enquiry.N("progress") == 0,
            "Delayed enquiry became agreement or preparation");
        Console.WriteLine("PASS D32 consideration without commitment, D33 enquiry");

        var reluctant = Start(risk: 8);
        var determined = Start(resolve: 16, risk: 8);
        var back = At(reluctant, 32);
        var press = At(determined, 32);
        Check(back.N("asked") == 0 && back.S("initiator_basis") == "avoid_exposure" &&
            press.N("asked") == 32 && press.S("initiator_basis") == "accept_exposure" &&
            press.N("initiator_risk") == 8, "Aversion was ignored or forced withdrawal");
        Console.WriteLine("PASS same high risk aversion, resolve changes the approach");

        var refused = Start(partnerRisk: 10);
        var unknown = At(refused, 32);
        Check(unknown.S("initiator_intent") == bid.S("initiator_intent") &&
            unknown.S("initiator_basis") == bid.S("initiator_basis") && unknown.N("accepted") == 0,
            "Unread response leaked into initiative");
        var no = At(refused, 33);
        var yes = At(willing, 33);
        Check(no.S("outcome") == "declined" && no.N("progress") == 0 && no.N("accepted") == 0 &&
            no.S("work/initiator/0000000032") == "request" && yes.N("accepted") == 33,
            "Decision substituted for consent or reversed a paid visit");
        Console.WriteLine("PASS identical invitation before independent answer, refusal retains cost");

        var counsel = Start(partnerCare: 8);
        var insist = Start(partnerCare: 8, resolve: 4);
        foreach (var w in new[] { counsel, insist })
        {
            Check(At(w, 32).N("asked") == 32, "Partner preference known before visit");
            var answer = At(w, 33);
            Check(answer.S("partner_choice") == "wait" && answer.N("accepted") == 0 &&
                answer.S("initiator_basis") == "seek_independence", "A reply changed the prior plan");
        }
        var heed = At(counsel, 34);
        var retry = At(insist, 34);
        Check(heed.S("initiator_basis") == "heed_partner" && heed.S("action") == "wait" &&
            heed.N("partner_worked") == 33 && retry.S("initiator_basis") == "ask_again" &&
            retry.N("partner_worked") == 34 && retry.N("accepted") == 0 && retry.N("progress") == 0,
            "Delivered hesitation did not affect a later visit or became consent");
        Console.WriteLine("PASS prior partner reply, defer vs ask again without forced consent");

        // Repeated inconclusive visits cost both responders time. A carer
        // who first offered to help can withdraw independently of the pair.
        var pause = At(insist, 37);
        Check(pause.S("initiator_basis") == "heed_partner" && pause.N("unsettled_visits") == 4 &&
            pause.N("carer_worked") == 36 && pause.N("ended") == 0,
            "Repeated deferral did not change the initiator's view");
        var heard = At(counsel, 38);
        var exhausted = At(insist, 38);
        static int Visits(Record a, string role) => a.Text.Count(p =>
            p.Key.StartsWith("work/" + role + "/", StringComparison.Ordinal) && p.Value == "answer");
        foreach (string role in new[] { "carer", "partner" })
            Check(Visits(exhausted, role) == 5 && Visits(heard, role) == 3, "Wrong visit count for " + role);
        Check(exhausted.N("ended") == 38 && exhausted.S("work/carer/0000000038") == "answer" &&
            heard.S("carer/0000000033/accept") == "accept" &&
            exhausted.S("carer/0000000033/accept") == "accept" &&
            heard.S("work/carer/0000000034") == "" && exhausted.S("work/carer/0000000034") == "answer" &&
            heard.S("carer_choice") == "accept" && exhausted.S("carer_choice") == "withdraw" &&
            exhausted.S("partner_choice") == "wait" && exhausted.S("outcome") == "declined" &&
            heard.N("ended") == 0 && exhausted.N("progress") == 0 && exhausted.N("care_agreed") == 0 &&
            Kin(insist.ReadWorldDay()).N("month_answers") - Kin(counsel.ReadWorldDay()).N("month_answers") == 4,
            "An independent carer could not revise the offer after repeated visits");
        Console.WriteLine("PASS D38 repeated visits cost four extra shifts, carer independently withdraws");

        var distrust = At(Start(partnerCare: 8, partnerTrust: 0), 34);
        Check(distrust.S("initiator_basis") == "ask_again" && distrust.N("accepted") == 0 &&
            distrust.N("reply_basis_day") == 33, "Distrust may change a response, never create consent");
        var shortOne = Start(service: 3);
        var full = At(Start(service: 2), 34);
        var blocked = At(shortOne, 34);
        const string plan = "initiator/0000000034/prepare";
        Check(full.S(plan) == "prepare" && blocked.S(plan) == full.S(plan) &&
            full.N("progress") == 1 && blocked.N("progress") == 0 && blocked.N("kept") == 0 &&
            blocked.N("care_agreed") == 33 && blocked.N("last_self") == 34 &&
            blocked.S("work/initiator/0000000034") == "self" && blocked.N("filed") == 0 &&
            Kin(shortOne.ReadWorldDay()).N("formation") == 0, "Absent helper became preparation");
        var review = At(shortOne, 35);
        Check(review.S("initiator_goal") == "own_hearth" && review.S("initiator_basis") == "missed_handoff" &&
            review.S("initiator_choice") == "wait" && review.N("asked") == 32,
            "A witnessed interruption must change the method without cancelling the goal");
        Console.WriteLine("PASS D34 same plan, one worker short, self-care only, D35 reconsideration");

        var persistent = Start(service: 3, resolve: 4);
        var still = At(persistent, 35);
        Check(still.S("initiator_choice") == "prepare" && still.N("progress") == 0 &&
            still.N("care_agreed") == 33 && still.S("action") == "reconsider",
            "Determination bypassed an interrupted agreement");

        Console.WriteLine("PASS same missed handoff, persistent plan without unearned progress");
        var prepared = At(willing, 34);
        Check(prepared.N("progress") == 1 && prepared.S("initiator_basis") == "joint_agreement",
            "Missing first agreed shift");
        Check(At(willing, 35).S("initiator_basis") == "kept_handoff",
            "Attended care did not inform continuation");
        // A filing with a dependent carries the higher exposure of a
        // return obligation. Both applicants know the same terms and have
        // identical risk aversion. Change only attachment to the goal.
        var cautious = Start(independence: 2, risk: 2);
        var attached = Start(independence: 2, risk: 2, resolve: 4);
        foreach (var w in new[] { cautious, attached })
        {
            var prior = At(w, 62);
            Check(prior.N("progress") == 29 && prior.N("kept") == 29 && prior.N("care_until") >= 63 &&
                prior.S("ward") != "" && prior.N("released") == 0 && prior.N("filed") == 0,
                "Filing comparison lacks a common outstanding care duty");
        }
        var postpone = At(cautious, 63);
        var proceed = At(attached, 63);
        Check(postpone.S("initiator/0000000063/file") == "wait" && postpone.N("progress") == 29 &&
            postpone.S("work/initiator/0000000063") == "self" && postpone.N("filed") == 0 &&
            proceed.S("initiator/0000000063/file") == "file" && proceed.N("filed") == 63 &&
            proceed.N("until") > 63 && Census(attached).N("household_units") == Census(cautious).N("household_units") + 1,
            "Known return obligation forced a common choice or created an unearned filing");
        Check(At(attached, 64).S("work/initiator/0000000064") == "return", "Missing actual return shift");
        Console.WriteLine("PASS D63 higher exposure, defer vs file, D64 return shift");

        willing.AdvanceToSecond(62L * World.SecondsPerDay + 10 * 3600);
        var active = Kin(willing.ReadWorldTime());
        Check(active.N("elapsed") == 7200 && active.N("active") > 0 && active.N("formed") == 0,
            "Expected an active shift before filing");
        var replay = Start(save: willing.Save());
        long homes = Census(willing).N("household_units");
        var filed = At(willing, 63);
        replay.AdvanceTo(63);
        Check(filed.N("filed") == 63 && filed.N("progress") == 30 && filed.N("kept") == 30 &&
            filed.N("filing_consent") == 63 && Census(willing).N("household_units") == homes + 2 &&
            replay.StateHash() == willing.StateHash(), "Missing joint settlement or divergent restore");
        Console.WriteLine("PASS D63 two registered hearths, 30 paired shifts per filing, mid-shift replay");
    }
}
