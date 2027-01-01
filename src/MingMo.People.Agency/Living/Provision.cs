using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed class Prefix
    {
        internal Prefix(long at, long low, long high, long retained)
        {
            At = at;
            Low = low;
            High = high;
            Shortfall = checked(Math.Max(0, retained - low));
        }

        public long At { get; }
        // Signed balances after needs. Negative means unmet demand, never stock.
        public long Low { get; }
        public long High { get; }
        public long Shortfall { get; }
    }

    public sealed class Projection
    {
        internal Projection(long stock, List<Prefix> prefixes)
        {
            Stock = stock;
            Prefixes = prefixes.AsReadOnly();
            FirstGap = prefixes.FirstOrDefault(p => p.Shortfall > 0);
            RequiredNow = checked(stock + (FirstGap?.Shortfall ?? 0));
        }

        public long Stock { get; }
        public IReadOnlyList<Prefix> Prefixes { get; }
        public Prefix FirstGap { get; }
        public long RequiredNow { get; }
    }

    // A resident's knowledge of one personal share at one place. Needs, actual
    // movements, outstanding claims and hypothetical inflows have separate lives.
    public sealed partial class Provision
    {
        public long Person { get; }
        public long Place { get; }
        public string Property { get; }
        public long Retained { get; }
        public long Initial { get; }

        private readonly Dictionary<long, (long At, long Amount)> needs =
            new Dictionary<long, (long, long)>();
        private readonly Dictionary<long, long> claims = new Dictionary<long, long>();
        private readonly Dictionary<long, (long Claim, long At, long Amount)> received =
            new Dictionary<long, (long, long, long)>();
        private readonly Dictionary<long, (long Need, long At, long Amount)> spent =
            new Dictionary<long, (long, long, long)>();
        private readonly Dictionary<(string Case, long Source), (long Claim, long At, long Min, long Max)> expected =
            new Dictionary<(string, long), (long, long, long, long)>();

        public Provision(long person, long place, string property, long initial, long retained)
        {
            if (person <= 0 || place <= 0 || initial < 0 || retained < 0)
                throw new ArgumentOutOfRangeException();
            Person = person;
            Place = place;
            Property = Operation.Text(property);
            Initial = initial;
            Retained = retained;
        }

        public Provision Copy()
        {
            var copy = new Provision(Person, Place, Property, Initial, Retained);
            foreach (var n in needs) copy.needs.Add(n.Key, n.Value);
            foreach (var c in claims) copy.claims.Add(c.Key, c.Value);
            foreach (var r in received) copy.received.Add(r.Key, r.Value);
            foreach (var s in spent) copy.spent.Add(s.Key, s.Value);
            foreach (var e in expected) copy.expected.Add(e.Key, e.Value);
            return copy;
        }

        private static void Validate(long id, long at, long amount)
        {
            if (id <= 0 || at < 0 || amount <= 0) throw new ArgumentOutOfRangeException();
        }

        public void Need(long id, long at, long amount)
        {
            Validate(id, at, amount);
            needs.Add(id, (at, amount));
        }

        public void Claim(long id, long amount)
        {
            Validate(id, 0, amount);
            claims.Add(id, amount);
        }

        public long Due(long claim) => DueAt(claim, long.MaxValue);

        private long DueAt(long claim, long now) =>
            checked(claims[claim] - received.Values.Where(r => r.Claim == claim && r.At <= now).Sum(r => r.Amount));

        public bool Receive(long id, long claim, long who, long where, long at, long amount)
        {
            Validate(id, at, amount);
            if (who != Person || where != Place || received.ContainsKey(id)) return false;
            if (claim != 0 && (!claims.ContainsKey(claim) || amount > Due(claim))) return false;
            received.Add(id, (claim, at, amount));
            return true;
        }

        public bool Use(long id, long need, long at, long amount)
        {
            Validate(id, at, amount);
            if (spent.ContainsKey(id)) return false;
            if (need != 0 && (!needs.TryGetValue(need, out var n) ||
                amount > checked(n.Amount - spent.Values.Where(s => s.Need == need).Sum(s => s.Amount))))
                return false;
            // A newly learned earlier use must not make any actual balance negative.
            if (StockAt(at) < amount || spent.Values.Any(s => s.At > at && StockAt(s.At) < amount))
                return false;
            spent.Add(id, (need, at, amount));
            return true;
        }

        private long StockAt(long at) => checked(Initial +
            received.Values.Where(r => r.At <= at).Sum(r => r.Amount) -
            spent.Values.Where(s => s.At <= at).Sum(s => s.Amount));

        // One source (for example a tool offered for sale) supplies at most one
        // possible return per case. A receipt of that source replaces the estimate.
        public bool Expect(string hypothesis, long id, long claim, long who, long where,
            long at, long min, long max)
        {
            Operation.Text(hypothesis);
            Validate(id, at, max);
            if (min < 0 || min > max) throw new ArgumentOutOfRangeException(nameof(min));
            if (who != Person || where != Place || (claim != 0 && !claims.ContainsKey(claim)) ||
                expected.ContainsKey((hypothesis, id))) return false;
            expected.Add((hypothesis, id), (claim, at, min, max));
            return true;
        }

        public Projection Forecast(long now, string hypothesis = "")
        {
            if (now < 0) throw new ArgumentOutOfRangeException(nameof(now));
            long stock = StockAt(now);
            var events = new SortedDictionary<long, (long Low, long High)> { [now] = (0, 0) };
            foreach (var n in needs)
            {
                long left = checked(n.Value.Amount -
                    spent.Values.Where(s => s.Need == n.Key && s.At <= now).Sum(s => s.Amount));
                if (left == 0) continue;
                long at = Math.Max(now, n.Value.At);
                events.TryGetValue(at, out var change);
                events[at] = (checked(change.Low - left), checked(change.High - left));
            }

            // Every prefix independently caps both bounds by the remaining claim.
            // Same-second arrivals are available at the instant of need.
            var remaining = new Dictionary<long, (long Low, long High)>();
            foreach (var e in expected.Where(x => x.Key.Case == hypothesis && x.Value.At > now)
                .OrderBy(x => x.Value.At))
            {
                if (received.TryGetValue(e.Key.Source, out var receipt) && receipt.At <= now) continue;
                var (claim, at, low, high) = e.Value;
                if (claim != 0)
                {
                    if (!remaining.TryGetValue(claim, out var left))
                    {
                        long due = DueAt(claim, now);
                        left = (due, due);
                    }
                    low = Math.Min(low, left.Low);
                    high = Math.Min(high, left.High);
                    remaining[claim] = (checked(left.Low - low), checked(left.High - high));
                }
                events.TryGetValue(at, out var change);
                events[at] = (checked(change.Low + low), checked(change.High + high));
            }

            var result = new List<Prefix>();
            long lower = stock, upper = stock;
            foreach (var step in events)
            {
                lower = checked(lower + step.Value.Low);
                upper = checked(upper + step.Value.High);
                result.Add(new Prefix(step.Key, lower, upper, Retained));
            }
            return new Projection(stock, result);
        }
    }
}
