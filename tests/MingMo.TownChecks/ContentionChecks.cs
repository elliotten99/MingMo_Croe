using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Living;

static class ContentionChecks
{
    public static void Run(Action<bool, string> check)
    {
        var stock = new Dictionary<long, long> { [1] = 4, [2] = 3, [3] = 1, [4] = 1 };
        var bad = new Claim(10, (1, 2), (2, 1), (1, 3));
        var fit = new Claim(11, (1, 1), (2, 3), (1, 3));
        var single = Contention.Resolve(new[] { bad, fit, new Claim(12, (1, 1), (5, 1)) }, stock);
        check(single[10] == ClaimResult.Impossible && single[12] == ClaimResult.Impossible &&
            single[11] == ClaimResult.Granted, "impossible bundles cannot occupy another resource");
        check(stock[1] == 4 && stock[2] == 3, "choice does not charge capacity");

        var chain = new[] { new Claim(1, (1, 2)), new Claim(2, (1, 3), (2, 1)),
            new Claim(3, (2, 3), (3, 1)), new Claim(4, (4, 1)) };
        foreach (var input in new[] { chain, chain.Reverse().ToArray(), new[] { chain[2], chain[0], chain[3], chain[1] } })
        {
            var actual = Contention.Resolve(input, stock);
            check(actual[1] == ClaimResult.Contested && actual[2] == ClaimResult.Contested &&
                actual[3] == ClaimResult.Contested && actual[4] == ClaimResult.Granted,
                "overlapping disputes leave no traversal winner");
        }

        var common = new[] { new Claim(1, (3, 1), (1, 2), (1, 1)), new Claim(2, (4, 1), (1, 2)) };
        check(Contention.Resolve(common, stock).Values.All(x => x == ClaimResult.Contested),
            "child capacities cannot duplicate a shared allowance");
        var huge = new Dictionary<long, long> { [7] = long.MaxValue };
        var overflow = Contention.Resolve(new[] { new Claim(1, (7, long.MaxValue), (7, 1)),
            new Claim(2, (7, long.MaxValue)), new Claim(3, (7, 1)) }, huge);
        check(overflow[1] == ClaimResult.Impossible && overflow[2] == ClaimResult.Contested &&
            overflow[3] == ClaimResult.Contested, "overflow cannot manufacture capacity");
        var prior = new[] { new Claim(1, (1, 2)), new Claim(2, (1, 2)).After(1), new Claim(3, (1, 2)).After(2) };
        var proof = Contention.Resolve(prior.Reverse(), stock);
        check(proof[1] == ClaimResult.Granted && proof[2] == ClaimResult.Granted && proof[3] == ClaimResult.Contested,
            "only demonstrated earlier claims can displace another");
        prior[0] = prior[0].After(3);
        check(Contention.Resolve(prior, stock).Values.All(x => x == ClaimResult.Contested),
            "circular precedence cannot produce a winner");
        var group = Enumerable.Range(1, 1000).Select(id => new Claim(id, (1, 1)));
        check(Contention.Resolve(group, stock).Values.All(x => x == ClaimResult.Contested),
            "thousand simultaneous claimants");
    }
}
