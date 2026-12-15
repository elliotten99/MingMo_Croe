using System.Reflection;
using MingMo.Core;

internal static class IncomeContinuityChecks
{
    private const string Buyer = "jianghuai";
    private const string Other = "nanjing";
    private const string Due = "merchandise/cotton_outlay/";
    private static int checks;

    private static void Check(bool value, string why)
    {
        if (!value) throw new InvalidOperationException(why);
        checks++;
    }

    private static void Post(World world, string name, params object[] args)
    {
        try { typeof(World).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(world, args); }
        catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException)
        { throw e.InnerException; }
    }

    // Only the dispatch and payment timing are fixtures. Dispatch classification,
    // historical cost allocation and net proceeds use the production ledger.
    private sealed class Ledger
    {
        internal readonly World W;
        internal readonly WorldState S;
        internal Account Owner => S.Accounts[Buyer];
        internal long Earned => Owner.Numbers.Where(x => x.Key.StartsWith("cotton_proceeds/", StringComparison.Ordinal)).Sum(x => x.Value);
        internal long Owed => Owner.Numbers.Where(x => x.Key.StartsWith(Due, StringComparison.Ordinal)).Sum(x => x.Value);
        private readonly Dictionary<string,long> costs = new();
        internal Ledger(bool earned = true)
        {
            var o = new WorldOptions { StartYear = 1640, Seed = 0 };
            if (!earned) o.Parameters["earned_livelihood"] = new Record { Numbers = { ["enabled"] = 0 } };
            W = Game.OpenNew(o, Game.EmploymentBaseline);
            S = W.State;
        }

        internal Batch Month(int month)
        {
            if (!S.Batches.TryGetValue(month, out var b))
                S.Batches[month] = b = new Batch { Month = month, Id = "income-check/" + month };
            return b;
        }

        internal void Purchase(string lot, int month, long price, long earmarked = 0, long spent = 0)
        {
            var b = Month(month);
            var p = new FlowPool { Id = lot, StartMonth = month, BatchId = b.Id, Kind = "fiber_trade",
                Origin = Other, Destination = Buyer, Silver = price, Fiber = 1 };
            S.FlowPools.Add(lot, p);
            b.PostedFlows.Add(lot);
            Owner.Silver -= price;
            S.Accounts[Other].Fiber--;
            Post(W, "RecordSale", S, b, p, 1L, price, earmarked, spent);
            long paid = price - earmarked - spent;
            if (paid > 0) costs[Buyer] = costs.GetValueOrDefault(Buyer) + paid;
        }

        internal void Remit(string sale, int month, long price)
        {
            var start = Month(1);
            var goods = new FlowPool { Id = sale, StartMonth = 1, BatchId = start.Id, Kind = "fiber_trade",
                Origin = Buyer, Destination = Other, Silver = price, Fiber = 1, Status = "settled", SettledMonth = 2 };
            S.FlowPools.Add(sale, goods);
            // This is an original crop, sold before buying replacement stock.
            Post(W, "RecordSale", S, start, goods, 1L, price, 0L, price);
            string id = "remit/" + sale;
            string note = $"stat/{month}/region%3Ananjing/region%3Ajianghuai/fiber_paid/";
            if (!S.SignalPools.ContainsKey(note)) S.SignalPools[note] = new Observation { Id = note, SourceMonth = month };
            S.SignalPools[note].Values.Refs.Add(id);
            var payment = new FlowPool { Id = id, Kind = "payment", Origin = Other, Destination = Buyer,
                Silver = price, UnderlyingFiber = 1, Basis = sale, Status = "settled", SettledMonth = month };
            S.FlowPools.Add(id, payment);
            Month(month).SettledFlows.Add(id);
            Owner.Silver += price;
        }

        internal void Close(int month)
        {
            Post(W, "CottonProceeds", S, Month(month), costs);
            costs.Clear();
        }
    }

    public static void Run()
    {
        checks = 0;
        foreach (bool earned in new[] { true, false })
        {
            Ledger Close(int due)
            {
                var t = new Ledger(earned);
                t.Purchase("cotton-1", 3, 4);
                if (due > 3) t.Close(3);
                t.Remit("original-sale", due, 7);
                t.Close(due);
                return t;
            }
            var same = Close(3);
            var late = Close(4);
            Check(same.Owner.Silver == late.Owner.Silver, "different closing cash");
            Check(same.Earned == 3 && late.Earned == same.Earned,
                $"same 7 silver payment against 4 cost changed at cutoff {same.Earned}/{late.Earned}");
            Check(same.Owed == 0 && late.Owed == 0, "stale recovered outlay");
        }
        var q = new Ledger();
        long initial = q.Owner.Silver;
        q.Purchase("older", 3, 5, 2, 1);
        q.Close(3);
        Check(q.Owed == 2, "double charge of restricted or previously spent funds");
        q.Purchase("later", 4, 3);
        q.Remit("sale-a", 4, 4);
        q.Close(4);
        Check(q.Owner.N(Due+"older") == 0 && q.Owner.N(Due+"later") == 1 && q.Earned == 0, "oldest cost first");
        q.Close(5);
        Check(q.Owed == 1 && q.Earned == 0, "no receipt, no recovery");
        q.Remit("sale-b", 6, 3);
        q.Close(6);
        Check(q.Owed == 0 && q.Earned == 2, "partial recovery never spent twice");
        Check(q.Owner.Silver == initial - 1, "historical cost should not change real silver");
        var legs = q.S.Batches.Values.SelectMany(x => x.Facts.GetValueOrDefault("settlement") ?? new List<Fact>())
            .Where(f => f.Topic == "cotton_outlay_applied").ToList();
        Check(legs.Count == 3 && legs.Sum(f => f.N("applied_silver")) == 5, "missing per-shipment offset");
        Check(legs.Select(f => f.Basis).Distinct().Count() == 3, "duplicate cost allocation");
        var duplicate = new Ledger();
        duplicate.Purchase("duplicate", 3, 1);
        duplicate.Remit("same-sale", 3, 2);
        duplicate.Month(3).SettledFlows.Add("remit/same-sale");
        bool rejected = false;
        try { duplicate.Close(3); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected && duplicate.Earned == 0 && duplicate.Owed == 1, "duplicate remittance posted");
        Console.WriteLine($"PASS employment-income checks={checks} same=3 delayed=3 recovered=5 remaining=0 net=2");
    }
}
