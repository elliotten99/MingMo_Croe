using MingMo.People.Agency.Living;

static class UndertakingChecks
{
    static Background Weaver(bool trained = true)
    {
        var prior = new Background(1, "weaver");
        prior.Language.Recognize("the roll", 10);
        prior.Language.Learn("wrap", true, true, 2);
        prior.Experienced("wrap", "layers", new QuantityRange(2, 3));
        if (trained) prior.Learned(new Operation(21, "wind", 2).Change(10, "layers", 1));
        prior.Learned(new Operation(22, "wind", 2).Change(11, "layers", 1));
        prior.Remember(11, "layers", 1);
        prior.ExpectTime(0, 100000);
        return prior;
    }

    // The speaker means another roll. Only the weaver's understanding is available here.
    static Utterance Ask(long id = 31, long? due = null) =>
        new Utterance(id, 2, 1, 0, Saying.Ask, 11, "the roll", "wrap", due);

    static Utterance Answer(Resident weaver, long? requested = null, long? promised = null)
    {
        var heard = weaver.Language.Hear(Ask(due: requested));
        long start = heard.At + heard.Parts.Count;
        return weaver.Language.Decide(heard, start, start + 3).Say(32, start, promised);
    }

    static void Recognition(Action<bool, string> check)
    {
        var prior = Weaver();
        prior.Experienced("protect", "layers", 2);
        prior.Experienced("protect", "layers", 2);
        prior.Experienced("cool", "heat", new QuantityRange(null, 4, includeUpper: false));
        prior.Experienced("shield", "layers", 2);
        prior.Experienced("shield", "thickness", 2);
        prior.Experienced("fit", "layers", 2);
        prior.Experienced("fit", "layers", 4);
        var witness = new Resident(prior);
        check(witness.RecognizedEffects("layers", 1, 2).SequenceEqual(new[] { "protect", "wrap" }),
            "distinct meanings survive once each, but an ambiguous word cannot borrow a convenient reading");
        check(witness.RecognizedEffects("heat", 4, 3).Single() == "cool" &&
            witness.RecognizedEffects("heat", 3, 4).Count == 0,
            "a decrease can bring a familiar result across an exclusive boundary");
        check(witness.RecognizedEffects("layers", 2, 3).Count == 0 &&
            witness.RecognizedEffects("layers", 2, 2).Count == 0 &&
            witness.RecognizedEffects("layers", 1, 4).Count == 0 &&
            witness.RecognizedEffects("Layers", 1, 2).Count == 0,
            "only a newly reached result on the exact property is recognizable");
        var novice = new Background(2, "visitor");
        novice.Language.Learn("wrap", true, true, 2);
        check(new Resident(novice).RecognizedEffects("layers", 1, 2).Count == 0,
            "knowing a phrase cannot supply a missing personal observation");
        check(witness.ObservedEffects(10, "layers", 2).Count == 0 &&
            witness.ObservedEffects(11, "thickness", 2).Count == 0,
            "neither a similar roll nor a different measurement supplies the earlier reading");
        var reversed = new Background(3, "visitor");
        reversed.Experienced("protect", "layers", 2);
        reversed.Experienced("wrap", "layers", new QuantityRange(2, 3));
        var second = new Resident(reversed);
        second.Notice(11, "layers", 1);
        var effects = witness.ObservedEffects(11, "layers", 2);
        check(effects.Count == 2 && effects.SequenceEqual(second.ObservedEffects(11, "layers", 2)) &&
            witness.ObservedEffects(11, "layers", 2).SequenceEqual(effects),
            "each person recognizes both purposes independent of teaching order without changing memory");
        witness.Notice(11, "layers", 2);
        check(witness.ObservedEffects(11, "layers", 2).Count == 0,
            "after seeing the result, a second look cannot attribute it again");
        witness.Notice(11, "layers", 1);
        check(witness.Consider(0, 1).Concerns.Count == 0,
            "recognizing another person's work creates no standing interest in the roll");
    }

    public static void Run(Action<bool, string> check)
    {
        Recognition(check);
        var weaver = new Resident(Weaver());
        var reply = Answer(weaver, requested: 9);
        check(!weaver.Undertake(reply.Prefix(2)) && weaver.Consider(6, 1).Concerns.Count == 0,
            "a planned or unfinished acceptance creates no motive");
        check(weaver.Undertake(reply) && !weaver.Undertake(reply) && weaver.Consider(7, 1).Concerns.Count == 0,
            "a single undertaking invents no measurement of the named object");
        weaver.ResumeAt(1, 2, null);
        check(weaver.Consider(86400, 2).Concerns.Count == 0, "absence supplies no fact about the roll");
        weaver.ResumeAt(2, 1, null);
        weaver.Notice(10, "layers", 1);
        var work = weaver.Consider(86401, 1);
        check(work.Step?.Id == 21 && work.Concerns.Single().Object == 10 && work.ExpectedFinish == 86403,
            "the weaver remembers the local roll across days without borrowing the requested deadline");
        var outsider = new Methods();
        outsider.See(10, "layers", 1);
        outsider.Experience("wrap", "layers", new QuantityRange(2, 3));
        outsider.Learn(work.Step);
        var borrowed = work.Concerns.Single();
        check(outsider.Plans(borrowed, 10).Count == 0,
            "passing a proposal to another planner cannot transfer the speaker's motive");
        weaver.Notice(10, "layers", 3);
        weaver.Notice(10, "layers", 1);
        check(!weaver.Undertake(reply) && weaver.Consider(86404, 1).Concerns.Count == 0,
            "even another person's observed success discharges the favour permanently");

        check(outsider.Plans(borrowed, 10).Count == 0, "a retained proposal carries no lasting authority");
        outsider.Value("wrap");
        check(outsider.Plans(borrowed, 10).Count == 1, "a separate planner can still act from its own values");

        var ready = new Resident(Weaver());
        ready.Notice(10, "layers", 2);
        var redundant = Answer(ready);
        ready.Undertake(redundant);
        ready.Notice(10, "layers", 0);
        check(!ready.Undertake(redundant) && ready.Consider(7, 1).Step == null,
            "a result already witnessed at acceptance is not an instruction to maintain it");

        foreach (bool reverse in new[] { false, true })
        {
            var prior = Weaver();
            prior.Experienced("fold", reverse ? "width" : "depth", 2);
            prior.Experienced("fold", reverse ? "depth" : "width", 2);
            var mind = new Resident(prior);
            check(mind.Understands("fold") && mind.Interpretation(10, "fold") == null &&
                !mind.Understands("stretch") && mind.Interpretation(10, "stretch") == null,
                "ambiguous experience and missing experience differ, neither selects a target");
        }

        var stranger = new Resident(Weaver());
        stranger.Language.Hear(Ask(), 1);
        check(!stranger.Undertake(reply), "another listener's clear hearing cannot fill a missed phrase");

        var other = new Resident(Weaver());
        other.Language.Hear(Ask());
        Utterance Claim(long to, long target, string action) =>
            new Utterance(37, 1, to, 3, Saying.Accept, target, "the roll", action, reference: 31);
        check(!other.Undertake(Claim(3, 10, "wrap")) && !other.Undertake(Claim(2, 11, "wrap")) &&
            !other.Undertake(Claim(2, 10, "fold")) && other.Undertake(reply) &&
            !other.Undertake(Claim(2, 10, "wrap")),
            "changing the addressee, remembered referent or action cannot spend the original request");

        var late = new Resident(Weaver());
        late.Notice(10, "layers", 1);
        late.Language.Hear(Ask(due: 9));
        Utterance At(long at) => new Utterance(38, 1, 2, at, Saying.Accept, 10, "the roll", "wrap", reference: 31);
        check(!late.Undertake(At(3)) && !late.Undertake(At(long.MaxValue - 2)) && late.Undertake(At(4)) &&
            late.Consider(6, 1).Step == null && late.Consider(7, 1).Step?.Id == 21,
            "hear the last phrase before replying and speak the last phrase before acting");

        var novice = new Resident(Weaver(trained: false));
        novice.Notice(10, "layers", 1);
        novice.Undertake(Answer(novice));
        var missing = novice.Consider(6, 1);
        check(missing.Step == null && missing.Concerns.Single().Object == 10 &&
            missing.Reason == "missing_method_or_window", "a willingness to help cannot teach a missing method");

        var brief = new Resident(Weaver());
        brief.Notice(10, "layers", 1);
        brief.Undertake(Answer(brief, promised: 9));
        check(brief.Consider(7, 1).Step?.Id == 21 && brief.Consider(9, 1).Concerns.Count == 0,
            "the time agreed aloud bounds the favour without becoming a permanent interest");

        var familiar = Weaver();
        familiar.Care("wrap");
        var both = new Resident(familiar);
        both.Notice(10, "layers", 1);
        both.Undertake(Answer(both, promised: 9));
        check(both.Consider(7, 1).Concerns.Single().Object == 10 &&
            both.Consider(9, 1).Concerns.Count == 2,
            "one shared purpose costs one slot and personal interest survives the promise");

        var personal = Weaver();
        personal.Care("wrap");
        personal.Remember(10, "layers", 1);
        personal.Remember(11, "layers", 2);
        var independent = new Resident(personal);
        independent.Undertake(Answer(independent, promised: 8));
        check(independent.Consider(7, 1).Step?.Id == 21,
            "an unreachable deadline cannot suppress the weaver's original concern");

        foreach (long? later in new long?[] { 17, null })
        foreach (bool reverse in new[] { false, true })
        {
            var mind = new Resident(Weaver());
            mind.Notice(10, "layers", 1);
            var earlier = Answer(mind, promised: reverse ? later : 15);
            var next = mind.Language.Hear(new Utterance(41, 2, 1, 7, Saying.Ask, 11, "the roll", "wrap"));
            var another = mind.Language.Decide(next, 10, 13).Say(42, 10, reverse ? 15 : later);
            check(mind.Undertake(earlier) && mind.Undertake(another) &&
                mind.Consider(14, 1).Step?.Id == 21,
                "a later or open-ended promise survives an impossible deadline in either speaking order");
        }

        foreach (long? promise in new long?[] { null, 9, 10 })
        {
            var prior = Weaver();
            prior.Care("count");
            prior.Experienced("count", "marked", 1);
            prior.Remember(12, "marked", 0);
            prior.Remember(10, "layers", 1);
            prior.Learned(new Operation(23, "mark", 2).Change(12, "marked", 1));
            var mind = new Resident(prior);
            mind.Undertake(Answer(mind, requested: 9, promised: promise));
            var decision = mind.Consider(8, 1);
            check(promise == null ? decision.Step == null && decision.Reason == "undetermined"
                : decision.Step?.Id == (promise == 9 ? 23 : 21),
                "only the spoken deadline can distinguish the favour from an existing concern");
        }
    }
}
