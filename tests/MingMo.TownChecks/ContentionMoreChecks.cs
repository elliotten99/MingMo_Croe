using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Living;

static class ContentionMoreChecks
{
    public static void Run(Action<bool, string> check)
    {
        void Verify(string label, long capacity, Claim[] claims, params long[] expected)
        {
            var limit = new Dictionary<long, long> { [9] = capacity };
            foreach (var order in new[] { claims, claims.Reverse().ToArray(), claims.Skip(1).Append(claims[0]).ToArray() })
            {
                var result = Contention.Resolve(order, limit);
                check(result.Count == claims.Length && claims.All(c => result[c.Id] ==
                    (expected.Contains(c.Id) ? ClaimResult.Granted : ClaimResult.Contested)), label);
            }
        }
        var a = new Claim(50, (9, 1));
        var b = new Claim(2, (9, 1));
        var c = new Claim(5, (9, 1));
        var together = new[] { a, b, c.After(50, 2) };
        Verify("two earlier users fit together", 2, together, 2, 50);
        Verify("only one place for equal earlier users", 1, together);
        Verify("same tick no precedence", 2, new[] { a, b, c });
        Verify("partial evidence leaves a competing order", 2, new[] { a, b, c.After(50) });
        Verify("cycle confers no precedence", 2, new[] { a.After(5), b.After(50), c.After(2) });
        Verify("recheck the remaining allowance at this cut", 2, together, 2, 50);
        Verify("fork then join", 3, new[] { a, b.After(50), c.After(50), new Claim(8, (9, 1)).After(2, 5) }, 2, 5, 50);
        Verify("only unique prefix fits", 2, new[] { a, b.After(50), c.After(50), new Claim(8, (9, 1)).After(2, 5) }, 50);
        Verify("no preference for smaller request", 2, new[] { a, new Claim(2, (9, 2)), c.After(50, 2) });
        Verify("joint cut across unequal branch lengths", 3, new[] { a, b, c.After(50), new Claim(8, (9, 1)).After(2, 5) }, 2, 5, 50);
        var shared = Contention.Resolve(new[] { new Claim(50, (9, 1), (1, 1)), new Claim(2, (9, 1), (1, 1)),
            c.After(50, 2) }, new Dictionary<long, long> { [9] = 2, [1] = 1 });
        check(shared.Values.All(x => x == ClaimResult.Contested), "other limit still binds every package");
        var many = Enumerable.Range(1, 1000).Select(id => new Claim(id, (9, 1))).ToArray();
        var later = new Claim(1001, (9, 1)).After(many.Select(x => x.Id).ToArray());
        var large = Contention.Resolve(many.Append(later), new Dictionary<long, long> { [9] = 1000 });
        check(many.All(x => large[x.Id] == ClaimResult.Granted) && large[1001] == ClaimResult.Contested,
            "large jointly earlier group");
    }
}
