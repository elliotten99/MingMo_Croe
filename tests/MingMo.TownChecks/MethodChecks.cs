using System;
using System.Linq;
using MingMo.People.Agency.Living;

static class MethodChecks
{
    public static void Run(Action<bool, string> check)
    {
        var m = new Methods();
        m.See(1, "loss", 1);
        m.Value("retention");
        check(m.Concerns().Count == 0, "No experienced connection to a valued effect");
        m.Experience("other", "loss", 0);
        check(m.Concerns().Count == 0, "The experienced benefit has to matter");
        m.Experience("retention", "loss", 0);
        var aim = m.Concerns().Single();
        check(aim.Object == 1 && aim.Target == 0 && m.Plans(aim, 50).Count == 0,
            "Concern can exist before a method is known");

        var actions = new[]
        {
            new Operation(1, "loosen", 2).Require(1, "loss", 1).Change(1, "opening", 1),
            new Operation(2, "thread", 3).Require(1, "opening", 1)
                .Change(2, "fiber", -2).Change(1, "fiber", 2),
            new Operation(3, "press", 4).Require(1, "fiber", 2).Change(1, "pressed", 1),
            new Operation(4, "test", 5).Require(1, "pressed", 1).Change(1, "loss", -1)
        };
        m.See(1, "opening", 0);
        m.See(1, "fiber", 0);
        m.See(1, "pressed", 0);
        m.See(3, "fiber", 2);
        foreach (var op in actions.Reverse()) m.Learn(op);
        check(!m.Plans(aim, 14).Any(), "No substitution by unrelated object");
        m.See(2, "fiber", 1);
        check(!m.Plans(aim, 14).Any(), "Material cannot go negative");
        m.See(2, "fiber", 2);
        var route = m.Plans(aim, 14).Single();
        check(route.First.Id == 1 && route.Seconds == 14 &&
            route.Steps.Select(s => s.Id).SequenceEqual(new long[] { 1, 2, 3, 4 }) &&
            m.Plans(aim, 13).Count == 0, "Exact time boundary and actual dependencies");
        foreach (var op in actions)
        {
            m.Forget(op.Id);
            check(!m.Plans(aim, long.MaxValue).Any(), "Missing operation " + op.Name);
            m.Learn(op);
        }
        m.See(1, "opening", 1);
        check(m.Plans(aim, 12).Single().First.Id == 2, "Seen progress removes an earlier step");
        m.Learn(new Operation(5, "plug", long.MaxValue).Change(1, "loss", -1));
        check(m.Plans(aim, long.MaxValue).Count == 2, "Distinct routes survive without ranking");
        m.Hide(1, "loss");
        check(!m.Plans(aim, long.MaxValue).Any() && !m.Concerns().Any(), "Hidden difference");
        m.See(1, "loss", 0);
        check(!m.Concerns().Any(), "No difference after success");

        var n = new Methods();
        n.Value("visibility");
        n.Experience("visibility", "light", 1);
        n.See(7, "light", 0);
        n.See(7, "heat", long.MaxValue);
        n.Learn(new Operation(8, "ignite", 1).Change(7, "light", 1).Change(7, "heat", 1));
        check(!n.Plans(n.Concerns().Single(), 1).Any(), "An overflowing side effect cannot wrap");
        n.See(7, "heat", 0);
        check(n.Plans(n.Concerns().Single(), 1).Single().First.Id == 8, "Positive effect direction");
    }
}
