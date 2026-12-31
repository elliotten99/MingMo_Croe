using System;
using System.Linq;
using MingMo.People.Agency.Living;

static class ChoiceChecks
{
    public static void Run(Action<bool, string> check)
    {
        var watch = new[] { new Offer(1, 3, 7), new Offer(2, 2, 4), new Offer(3, 2, 4) };
        var noTie = Choice.Decide(0, watch);
        check(noTie.First == null && noTie.Reason == "undetermined", "no arbitrary order of two signals");
        var underway = new[] { new Offer(1, 3, 7, true), new Offer(2, 2, 4, true), watch[2] };
        check(Choice.Decide(0, underway.Reverse()).First == 2, "only compatible activity already started");
        check(Choice.Decide(0, watch.Select(x => new Offer(x.Key, 2, 5))).First == null,
            "pairwise fit does not prove a group");

        var prepare = new[] { new Offer(5, 2, 9), new Offer(6, 2, 4, 5),
            new Offer(7, 2, 6, 5), new Offer(8, 3, 9) };
        check(Choice.Decide(0, prepare).First == 5 && Choice.Decide(0, prepare.Reverse()).First == 5,
            "one preparation used twice, latest permissible opening");
        check(Choice.Decide(0, prepare.Skip(1)).Reason == "unknown_preparation",
            "unknown first step is not free");
        check(Choice.Decide(0, new[] { new Offer(3, 1, 5, 4), new Offer(4, 1, 5, 3) }).First == null,
            "circular preparation");
        check(Choice.Decide(long.MaxValue - 1, new[] { new Offer(4, 2, long.MaxValue) }).First == null,
            "deadline cannot wrap");

        var pair = new[] { new Offer(1, 2, 3), new Offer(2, 2, 3) };
        var permit = new Ground(10, 7, 1, 2, 11, true);
        var approval = new ChoiceEvidence(11, 7, 1, 2, 0, 1, true);
        var proof = new[] { approval };
        check(Choice.Decide(0, pair, new[] { permit }, 7).First == null, "number without receipt");
        foreach (var wrong in new[]
        {
            new ChoiceEvidence(11, 8, 1, 2, 0, 1, true),
            new ChoiceEvidence(11, 7, 2, 1, 0, 1, true),
            new ChoiceEvidence(11, 7, 1, 2, 1, 2, true),
            new ChoiceEvidence(11, 7, 1, 2, 0, 1),
            new ChoiceEvidence(11, 7, 1, 2, 0, 1, true, recognized: false),
            new ChoiceEvidence(11, 7, 1, 2, 0, 1, true, revoked: true)
        })
            check(Choice.Decide(0, pair, new[] { permit }, 7, new[] { wrong }).First == null,
                "foreign, mismatched, future, unheard or revoked");
        var opposite = new Ground(12, 7, 2, 1, 13, true);
        check(Choice.Decide(0, pair, new[] { permit, opposite }, 7,
            new[] { approval, new ChoiceEvidence(13, 7, 2, 1, 0, 2, true) }).First == null,
            "reciprocal concessions cannot decide");
        check(Choice.Decide(0, pair, new[] { permit }, 8, proof).First == null, "another person's concession");
        check(Choice.Decide(0, pair, new[] { new Ground(10, 7, 1, 2, 11) }, 7, new[] { new ChoiceEvidence(11, 7, 1, 2, 0, 1) }).First == null,
            "preference cannot waive a loss");
        var risk = Choice.Decide(0, pair, new[] { permit }, 7, proof);
        check(risk.First == 1 && risk.AtRisk.SequenceEqual(new long[] { 2 }), "specific risk named");
        check(Choice.Decide(0, pair.Append(new Offer(3, 2, 3)), new[] { permit }, 7, proof).First == null,
            "unrelated loss cannot ride on an exception");

        var either = new[] { new Offer(1, 1, 4), new Offer(2, 1, 4, true) };
        var root = new Ground(1, 7, 0, 0, 44);
        var objection = new Ground(2, 7, 1, 2, 0).DependingOn(1);
        var attack = new Ground(3, 7, 0, 0, 45, false, 1);
        var answer = new Ground(4, 7, 0, 0, 46, false, 3);
        var known = new long[] { 44, 45, 46 }.Select(i => new ChoiceEvidence(i, 7, 0, 0, 0, 1)).ToArray();
        var rejected = Choice.Decide(0, either, new[] { objection, attack, root }, 7, known);
        check(rejected.Grounds[2] == Standing.Defeated && rejected.First == 2, "lost necessary support");
        var restored = Choice.Decide(0, either, new[] { objection, attack, root, answer }, 7, known);
        check(restored.Grounds[2] == Standing.Supported && restored.First == 1, "defence reaches dependent");
        var cycle = new[] { new Ground(1, 7, 0, 0, 0).DependingOn(2), objection.Fatal() };
        var open = Choice.Decide(0, either, cycle, 7);
        check(open.Grounds.Values.All(v => v == Standing.Unresolved) && open.First != 2,
            "fatal unresolved objection blocks an otherwise ongoing act");
        check(Choice.Decide(0, either, new[] { objection }, 7).Grounds[2] == Standing.Defeated,
            "missing dependency invalidates claim");
        check(Choice.Decide(0, either, new[] { new Ground(1, 7, 1, 2, 0) }, 7).First == 2,
            "an assertion does not ground itself");

        var chain = Enumerable.Range(2, 10000)
            .Select(i => new Ground(i, 7, 0, 0, 0).DependingOn(i - 1)).Prepend(root).ToArray();
        foreach (var order in new[] { chain, chain.Reverse().ToArray() })
        {
            var supported = Choice.Decide(1, either, order, 7, known);
            check(supported.Grounds.Values.All(v => v == Standing.Supported), "long necessary chain");
            var expired = Choice.Decide(2, either, order, 7, known);
            check(expired.Grounds.Values.All(v => v == Standing.Defeated), "expired receipt invalidates whole chain");
        }
        var changed = new[] { answer, attack, root, new Ground(5, 7, 1, 2, 0).DependingOn(1) };
        var withdrawn = Choice.Decide(0, either, changed, 7, known.Take(2));
        check(!withdrawn.Grounds.ContainsKey(2) && withdrawn.Grounds[5] == Standing.Defeated &&
            withdrawn.Grounds[1] == Standing.Defeated && restored.Grounds[2] == Standing.Supported,
            "withdrawal reaches new dependent without mutating old verdict");
    }
}
