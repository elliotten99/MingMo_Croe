using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    public enum ReferenceKind { Sale, Quote, Opening, Gift }

    /// <summary>One locally comparable generic observation. World supplies
    /// observations for the same address, use, unit and delivery terms only.</summary>
    public sealed class TradeReference
    {
        public string Id { get; }
        public ReferenceKind Kind { get; }
        public TradePrice Price { get; }
        public long Units { get; }
        public long Received { get; }
        public long Expires { get; }

        public TradeReference(string id, ReferenceKind kind, TradePrice price, long units, long received, long expires)
        {
            if (string.IsNullOrWhiteSpace(id) || units <= 0 || received < 0 || expires < 0 ||
                !Enum.IsDefined(typeof(ReferenceKind), kind) || price < default(TradePrice) ||
                (kind != ReferenceKind.Gift && price == default(TradePrice)))
                throw new ArgumentException("Invalid reference");
            Id = id;
            Kind = kind;
            Price = price;
            Units = units;
            Received = received;
            Expires = expires;
        }
    }

    /// <summary>World binds Source to the original use fact, not to a relay.
    /// Replays preserve the date of use and cannot renew the review.</summary>
    public sealed class TradeReview
    {
        public string Source { get; }
        public string Address { get; }
        public string Item { get; }
        public long Used { get; }
        public long Received { get; }
        public long ScoreBp { get; }
        public int Revision { get; }

        public TradeReview(string source, string address, string item, long used, long received, long scoreBp, int revision = 0)
        {
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(address) ||
                string.IsNullOrWhiteSpace(item) || used < 0 || received < used || revision < 0)
                throw new ArgumentException("Invalid review");
            Source = source;
            Address = address;
            Item = item;
            Used = used;
            Received = received;
            ScoreBp = scoreBp;
            Revision = revision;
        }
    }

    /// <summary>One active firm offer for the item at this market. Delivered
    /// price includes the buyer's fees. Eligibility is checked before ranking.</summary>
    public sealed class TradeOption
    {
        public string Item { get; }
        public TradePrice Delivered { get; }
        public TradePrice? Willing { get; }
        public long Utility { get; }
        public long Surplus { get; }

        public TradeOption(string item, TradePrice delivered, TradePrice? willing, long utility, long surplus)
        {
            if (string.IsNullOrWhiteSpace(item) || delivered <= default(TradePrice) ||
                willing < default(TradePrice) || surplus < 0) throw new ArgumentException("Invalid market option");
            Item = item;
            Delivered = delivered;
            Willing = willing;
            Utility = utility;
            Surplus = surplus;
        }
    }

    public static partial class TradeRules
    {
        public static TradePrice? Reference(IEnumerable<TradeReference> observations, long window)
        {
            NonNegative(window);
            var visible = observations.Where(x => x.Received < window && x.Expires >= window &&
                x.Kind != ReferenceKind.Gift).GroupBy(x => x.Id, StringComparer.Ordinal).Select(g =>
                {
                    var first = g.First();
                    if (g.Any(x => x.Price != first.Price || x.Units != first.Units || x.Kind != first.Kind ||
                        x.Expires != first.Expires)) throw new ArgumentException("Conflicting price source: " + g.Key);
                    return first;
                }).ToArray();
            var sales = visible.Where(x => x.Kind == ReferenceKind.Sale).OrderBy(x => x.Price).ToArray();
            if (sales.Length > 0)
            {
                var weight = sales.Aggregate(BigInteger.Zero, (sum, x) => sum + x.Units);
                foreach (var x in sales)
                {
                    weight -= 2 * (BigInteger)x.Units;
                    if (weight <= 0) return x.Price;
                }
            }
            var quotes = visible.Where(x => x.Kind == ReferenceKind.Quote).ToArray();
            var starts = visible.Where(x => x.Kind == ReferenceKind.Opening).ToArray();
            if (quotes.Length > 1 || starts.Length > 1) throw new ArgumentException("Multiple active reference prices");
            return (quotes.FirstOrDefault() ?? starts.FirstOrDefault())?.Price;
        }

        public static long KnownReviews(IEnumerable<TradeReview> reviews, string address, string item,
            long window, bool recognized, long decayInterval, long retainedBp, long capBp)
        {
            NonNegative(window, capBp);
            BasisPoints(retainedBp);
            if (decayInterval <= 0) throw new ArgumentOutOfRangeException(nameof(decayInterval));
            if (!recognized) return 0;
            var sum = BigInteger.Zero;
            foreach (var source in reviews.Where(x => x.Address == address && x.Item == item &&
                x.Received < window).GroupBy(x => x.Source, StringComparer.Ordinal))
            {
                var latest = source.OrderByDescending(x => x.Revision).First();
                if (source.Any(x => x.Used != latest.Used ||
                    (x.Revision == latest.Revision && x.ScoreBp != latest.ScoreBp)))
                    throw new ArgumentException("Conflicting use report: " + source.Key);
                long elapsed = (window - latest.Used) / decayInterval;
                var score = (BigInteger)latest.ScoreBp;
                if (retainedBp != 10000)
                    while (elapsed-- > 0 && !score.IsZero) score = score * retainedBp / 10000;
                sum += score;
            }
            return (long)BigInteger.Max(-capBp, BigInteger.Min(sum, capBp));
        }

        public static TradePrice Willingness(TradePrice reference, long functionalBp, long statusBp,
            long functionalWeightBp, long statusWeightBp, long affinityBp, long knownBp, long riskBp, long capBp)
        {
            if (reference <= default(TradePrice)) throw new ArgumentOutOfRangeException(nameof(reference));
            NonNegative(functionalWeightBp, statusWeightBp, riskBp, capBp);
            var differential = (BigInteger)functionalBp * functionalWeightBp / 10000 +
                (BigInteger)statusBp * statusWeightBp / 10000 + affinityBp + knownBp - riskBp;
            var premium = BigInteger.Max(0, BigInteger.Min(differential, capBp));
            return reference * new TradePrice(10000 + premium, new BigInteger(10000));
        }

        public static IReadOnlyList<TradePrice> Marginal(TradePrice first, long decayBp, int alreadyTaken, int count)
        {
            BasisPoints(decayBp);
            NonNegative(alreadyTaken, count);
            if (first < default(TradePrice)) throw new ArgumentOutOfRangeException(nameof(first));
            var ratio = new TradePrice(10000 - decayBp, 10000);
            var next = first;
            for (int i = 0; i < alreadyTaken; i++) next *= ratio;
            var prices = new TradePrice[count];
            for (int i = 0; i < count; i++)
            {
                prices[i] = next;
                next *= ratio;
            }
            return Array.AsReadOnly(prices);
        }

        public static (TradeStatus Status, string Item) Choose(IEnumerable<TradeOption> options, long demand, long budget)
        {
            NonNegative(demand, budget);
            var active = options.ToDictionary(x => x.Item, StringComparer.Ordinal);
            if (demand == 0) return (TradeStatus.NoDemand, null);
            if (active.Count == 0) return (TradeStatus.NoOffer, null);
            var stock = active.Values.Where(x => x.Surplus > 0).ToArray();
            if (stock.Length == 0) return (TradeStatus.NoSurplus, null);
            if (stock.All(x => !x.Willing.HasValue)) return (TradeStatus.NoReference, null);
            var chosen = stock.Where(x => x.Willing >= x.Delivered && new TradePrice(budget) >= x.Delivered)
                .OrderByDescending(x => x.Willing.Value - x.Delivered).ThenByDescending(x => x.Utility)
                .ThenBy(x => x.Item, StringComparer.Ordinal).FirstOrDefault();
            // This is a preference only. Integer affordability is checked by Settle.
            return chosen == null ? (TradeStatus.CannotPay, null) : (TradeStatus.Filled, chosen.Item);
        }

        public static TradePrice Ask(long cost, int step, long markupBp = 2500, long stepBp = 1250)
        {
            if (cost <= 0) throw new ArgumentOutOfRangeException(nameof(cost));
            NonNegative(step, markupBp, stepBp);
            return new TradePrice(cost * ((BigInteger)10000 + markupBp + (BigInteger)step * stepBp), 10000);
        }

        // Inputs are observations delivered to the pricing party about one
        // closed offer version. Missing replies are never counted as refusals.
        public static int NextStep(int step, bool soldOut, bool paymentReceived, bool acceptanceReceived,
            bool excessReported, bool allReplied, int maxStep = 3)
        {
            if (step < 0 || step > maxStep) throw new ArgumentOutOfRangeException(nameof(step));
            if (soldOut && paymentReceived && acceptanceReceived && excessReported && step < maxStep) return step + 1;
            if (!soldOut && allReplied && !excessReported && step > 0) return step - 1;
            return step;
        }
    }
}
