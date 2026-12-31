using System;
using MingMo.People.Agency.Living;

static class ExchangeChecks
{
    public static void Run(Action<bool, string> check)
    {
        var rain = new Clause(ClauseStage.Maintain, "无雨");
        var request = new Utterance(1, 11, 22, 30, Saying.Ask, 301, "东窗", "糊纸", 100, rain);
        var worker = new Listener(22);
        worker.Recognize("东窗", 302);
        worker.Learn("糊纸", true, true, 20);
        var copy = worker.Copy();
        copy.Recognize("东窗", 999);
        var start = new Utterance(9, 11, 22, 0, Saying.Ask, 301, "东窗", "糊纸", 86401);
        check(copy.Decide(copy.Hear(start), 0, 0).Kind == Saying.Accept && copy.Hear(start).Target == 999
            && start.Text.Contains("第2日00时00分01秒"), "zero clock, independent copy and exact deadline");
        var first = worker.Hear(request.Prefix(2));
        check(first.Target == 302 && first.Action == "糊纸" && first.Due == null && first.Clause == null &&
            !first.Complete && !first.Kind.HasValue && worker.Decide(first, 32, 41) == null,
            "unfinished request cannot supply its deadline, condition or intent");
        worker.Recognize("东窗", 301);
        var heard = worker.Hear(request);
        check(heard.Target == 302 && heard.Complete && heard.Clause.Stage == ClauseStage.Maintain,
            "later recognition cannot repair the already heard referent");
        var decision = worker.Decide(heard, 35, 80);
        var spoken = decision.Say(2, 36);
        check(spoken.Target == 302 && spoken.Kind == Saying.Accept && spoken.Reference == request.Id &&
            spoken.Due == null && spoken.Clause == null && !spoken.Text.Contains("无雨"),
            "an explicit assent need not restate the request's terms or align on the object");
        check(worker.Decide(heard, 35, 81).Kind == Saying.Refuse, "personal time boundary");
        var host = new Listener(11);
        host.Recognize("东窗", 301);
        var words = decision.Say(3, 37, 98, new Clause(ClauseStage.Finish, "平整"));
        var gap = host.Hear(words.Prefix(3), 2);
        var after = host.Hear(words);
        check(gap.Due == null && !after.Complete && after.Due == null && after.Clause.Fact == "平整" &&
            after.Kind == null && after.Target == 301 && after.Parts[2] == "",
            "a lost time phrase stays lost when more is heard");
        var shortReply = decision.Say(4, 50, 98, rain, spoken: 1);
        check(!shortReply.Complete && host.Hear(shortReply).Action == null && shortReply.Parts.Count == 1,
            "an interrupted reply does not expose its action");
        var silence = host.Hear(spoken, 0, 1, 2);
        check(silence.Text == "" && silence.Target == null && silence.Action == null && silence.Kind == null,
            "no words, no terms");
        var neighbour = new Listener(33);
        neighbour.Recognize("东窗", 301);
        neighbour.Learn("糊纸", true, true, 20);
        neighbour.Remember(11, "糊纸", false);
        check(neighbour.Decide(neighbour.Hear(request), 35, 40) == null, "overhearing cannot solicit an answer");
        var another = new Utterance(5, 11, 33, 60, Saying.Ask, 301, "东窗", "糊纸");
        var refusal = neighbour.Decide(neighbour.Hear(another), 63, 66);
        var no = refusal.Say(6, 64);
        check(no.Kind == Saying.Refuse && !no.Text.Contains(refusal.Reason) &&
            worker.Decide(heard, 63, 66).Kind == Saying.Accept, "private experience stays directional");
        var correction = new Utterance(7, 11, 22, 86430, Saying.Ask, 301, "东窗", "糊纸",
            clause: new Clause(ClauseStage.Consent, "窗纸已干"), reference: 1);
        var again = worker.Hear(correction);
        check(again.Target == 301 && heard.Target == 302 && worker.Decide(again, 86435, 86438).Kind == Saying.Refuse,
            "next-day clarification preserves the old interpretation and requires local evidence");
        worker.Witness("窗纸已干");
        check(worker.Decide(again, 86436, 86439).Kind == Saying.Accept, "new evidence changes the response");
        var hint = new Utterance(8, 11, 22, 86440, Saying.Hint, 301, "东窗", "糊纸");
        check(worker.Decide(worker.Hear(hint), 86443, 86446) == null, "a complete hint remains a hint");
    }
}
