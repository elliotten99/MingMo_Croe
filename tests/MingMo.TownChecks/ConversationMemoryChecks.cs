using MingMo.People.Agency.Living;

static class ConversationMemoryChecks
{
    static Listener Local(long person)
    {
        var listener = new Listener(person);
        listener.Recognize("东窗", 7);
        listener.Recognize("西窗", 8);
        listener.Learn("补漏", true, true, 3);
        return listener;
    }

    static Saying Answer(Listener listener, long id, long at)
    {
        var ask = new Utterance(id, 2, 1, at, Saying.Ask, 7, "东窗", "补漏");
        return listener.Decide(listener.Hear(ask), at + 3, at + 6).Kind;
    }

    public static void Run(Action<bool,string> check)
    {
        FirstApproach(check);
        var owner = Local(1);
        owner.Remember(2, "补漏", true);
        owner.Remember(3, "补漏", true);
        owner.Remember(2, "糊纸", true);
        var ask = new Utterance(1, 1, 2, 0, Saying.Ask, 7, "东窗", "补漏");
        var no = new Utterance(2, 2, 1, 3, Saying.Refuse, 7, "东窗", "补漏", reference: 1);
        owner.RememberOwn(ask);
        var missed = owner.Copy();
        var fragment = missed.Hear(no, 2);
        missed.RememberHeard(fragment);
        missed.RememberHeard(missed.Hear(no));
        check(!fragment.Complete && !fragment.Kind.HasValue && missed.WouldAsk(2, "补漏"), "a missed refusal stays unknown");
        owner.RememberHeard(owner.Hear(no));
        check(!owner.WouldAsk(2, "补漏") && owner.WouldAsk(3, "补漏") && owner.WouldAsk(2, "糊纸") &&
            Answer(owner, 3, 6) == Saying.Accept, "refusal affects only the matching direction, person and action");

        // A request can name a deadline without the answer repeating it.
        var retry = new Utterance(4, 1, 2, 10, Saying.Ask, 7, "东窗", "补漏", due: 18);
        var yes = new Utterance(5, 2, 1, 14, Saying.Accept, 7, "东窗", "补漏", reference: 4);
        owner.RememberOwn(retry);
        var unheard = owner.Copy();
        unheard.RememberHeard(unheard.Hear(yes, 1));
        var heard = owner.Hear(yes);
        owner.RememberHeard(heard);
        unheard.RememberHeard(heard);
        unheard.WitnessWork(10, 20, 2, 7, "补漏");
        check(!unheard.WouldAsk(2, "补漏") && unheard.ExpectedFrom(2, 7).Count == 0,
            "work and another listener's record cannot restore a missing phrase");
        owner.WitnessWork(6, 17, 2, 7, "补漏");
        owner.WitnessWork(7, 19, 3, 7, "补漏");
        owner.WitnessWork(8, 19, 2, 8, "补漏");
        owner.WitnessWork(9, 19, 2, 7, "糊纸");
        check(!owner.WouldAsk(2, "补漏") && owner.ExpectedFrom(2, 7).SequenceEqual(new[]{"补漏"}) &&
            owner.ExpectedFrom(3, 7).Count == 0 && owner.ExpectedFrom(2, 8).Count == 0,
            "only subsequent work by the named helper on the expected object can count");
        var absent = owner.Copy();
        owner.WitnessWork(10, 20, 2, 7, "补漏");
        owner.RememberOwn(retry);
        owner.RememberHeard(heard);
        owner.RememberOwn(ask);
        owner.RememberHeard(owner.Hear(no));
        check(owner.WouldAsk(2, "补漏") && !absent.WouldAsk(2, "补漏") &&
            owner.ExpectedFrom(2, 7).Count == 0 && absent.ExpectedFrom(2, 7).Count == 1,
            "witnessed delivery changes the next request without lending sight or reopening old words");

        var question = new Utterance(6, 1, 2, 22, Saying.Clarify, 7, "东窗", "补漏", reference: 3);
        var decline = new Utterance(7, 2, 1, 25, Saying.Refuse, 7, "东窗", "补漏", reference: 6);
        owner.RememberOwn(question);
        var partial = owner.Copy();
        partial.RememberHeard(partial.Hear(decline, 0));
        owner.RememberHeard(owner.Hear(decline));
        check(owner.WouldAsk(2, "补漏") && Answer(owner, 8, 28) == Saying.Refuse &&
            Answer(partial, 8, 28) == Saying.Accept, "only the helper hearing the clarification changes their answer");
        var again = new Utterance(9, 1, 2, 31, Saying.Clarify, 7, "东窗", "补漏", reference: 8);
        owner.RememberOwn(again);
        owner.RememberHeard(owner.Hear(new Utterance(10, 3, 1, 34, Saying.Confirm, 7, "东窗", "补漏", reference: 9)));
        owner.RememberHeard(owner.Hear(new Utterance(11, 2, 1, 37, Saying.Confirm, 8, "西窗", "补漏", reference: 9)));
        owner.RememberHeard(owner.Hear(new Utterance(12, 2, 3, 40, Saying.Confirm, 7, "东窗", "补漏", reference: 9)));
        check(Answer(owner, 13, 43) == Saying.Refuse, "different speaker, interpretation and addressee do not confirm");
        owner.RememberHeard(owner.Hear(new Utterance(14, 2, 1, 46, Saying.Confirm, 7, "东窗", "补漏", reference: 9)));
        check(Answer(owner, 15, 49) == Saying.Accept, "a fresh confirmation can change a later answer");

        var terms = Local(1);
        terms.Remember(2, "补漏", false);
        terms.RememberOwn(ask);
        var timed = new Utterance(2, 2, 1, 3, Saying.Accept, 7, "东窗", "补漏", due: 10, reference: 1);
        terms.RememberHeard(terms.Hear(timed));
        var late = terms.Copy();
        terms.WitnessWork(1, 10, 2, 7, "补漏");
        late.WitnessWork(1, 11, 2, 7, "补漏");
        check(terms.WouldAsk(2, "补漏") && !late.WouldAsk(2, "补漏") &&
            Answer(terms, 3, 12) == Saying.Refuse, "explicit deadline is inclusive and delivery changes only seeking help");
        terms.RememberOwn(new Utterance(4, 1, 2, 16, Saying.Ask, 7, "东窗", "补漏"));
        terms.RememberHeard(terms.Hear(new Utterance(5, 2, 1, 19, Saying.Accept, 7, "东窗", "补漏", reference: 4)));
        terms.WitnessWork(1, 23, 2, 7, "补漏");
        check(terms.ExpectedFrom(2, 7).Count == 1, "the same work cannot settle another request");
        terms.WitnessWork(2, 24, 2, 7, "补漏");
        check(terms.ExpectedFrom(2, 7).Count == 0, "new work can settle the fresh request");
    }

    static void FirstApproach(Action<bool, string> check)
    {
        var witness = Local(1);
        check(!witness.CanApproach(2, 7, "补漏"), "knowing the window gives no reason to approach a stranger");
        witness.WitnessAbility(2, 7, "补漏");
        witness.WitnessAbility(2, 7, "补漏");
        check(witness.SawAbility(2, 7, "补漏") && witness.CanApproach(2, 7, "补漏") &&
            !witness.WouldAsk(2, "补漏") && witness.ExpectedFrom(2, 7).Count == 0,
            "seeing a repair permits a first request without inferring reliability or a promise");
        check(!witness.CanApproach(3, 7, "补漏") && !witness.CanApproach(2, 8, "补漏") &&
            !witness.CanApproach(2, 7, "糊纸"), "the helper, object and effect must all match");
        var copy = witness.Copy();
        copy.WitnessAbility(3, 7, "补漏");
        witness.WitnessAbility(2, 8, "补漏");
        check(copy.CanApproach(2, 7, "补漏") && copy.CanApproach(3, 7, "补漏") &&
            !copy.SawAbility(2, 8, "补漏") && !witness.SawAbility(3, 7, "补漏"),
            "copies keep independent observations and repeated work gives no preference");
        witness.RememberOwn(new Utterance(1, 1, 2, 0, Saying.Ask, 7, "东窗", "补漏"));
        witness.RememberHeard(witness.Hear(new Utterance(2, 2, 1, 3, Saying.Refuse, 7, "东窗", "补漏", reference: 1)));
        witness.WitnessAbility(2, 7, "补漏");
        check(witness.SawAbility(2, 7, "补漏") && !witness.CanApproach(2, 7, "补漏") &&
            !witness.CanApproach(2, 8, "补漏"), "observing ability cannot undo a refusal");
        copy.Remember(2, "补漏", false);
        copy.Remember(3, "补漏", true);
        copy.WitnessAbility(1, 7, "补漏");
        check(!copy.SawAbility(1, 7, "补漏") && !copy.CanApproach(2, 7, "补漏") &&
            copy.CanApproach(3, 8, "补漏") && Answer(copy, 3, 6) == Saying.Refuse,
            "self is excluded and established personal experience still governs requests and replies");
    }
}
