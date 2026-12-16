using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    public enum TradeStatus { NoDemand, NoSurplus, CannotPay, Unauthorized, NoOffer, NoReference, Filled }

    /// <summary>One immutable parent price version. Returns reverse the original payment
    /// in World. They never rewind Delivered or reprice a later buyer.</summary>
    public sealed class TradeLot
    {
        public long Units { get; }
        public long Cost { get; }
        public long TotalAsk { get; }
        public long Delivered { get; }
        public bool Retail { get; }

        public TradeLot(long units, long cost, long totalAsk, long delivered = 0, bool retail = true)
        {
            if (units <= 0 || cost < 0 || totalAsk <= 0 || delivered < 0 || delivered > units ||
                (!retail && delivered != 0 && delivered != units))
                throw new ArgumentException("Invalid lot or parent cursor");
            Units = units;
            Cost = cost;
            TotalAsk = totalAsk;
            Delivered = delivered;
            Retail = retail;
        }

        internal long Portion(long total, long count)
        {
            long Prefix(long k) => (long)(((BigInteger)total * k + Units - 1) / Units);
            return Prefix(Delivered + count) - Prefix(Delivered);
        }
    }

    /// <summary>One holder's consolidated authorization, with fees outside the goods price.
    /// Marginal starts at the next item of the existing demand window.</summary>
    public sealed class TradeBuyer
    {
        public string Holder { get; }
        public long Cash { get; }
        public long Authorized { get; }
        public long MaxGoods { get; }
        public long Fees { get; }
        public IReadOnlyList<TradePrice> Marginal { get; }
        public bool JointRounding { get; }
        public bool PerItem { get; }
        public bool AllowPartial { get; }

        public TradeBuyer(string holder, long cash, long authorized, long maxGoods, long fees,
            IEnumerable<TradePrice> marginal, bool jointRounding = false, bool perItem = false, bool allowPartial = false)
        {
            if (string.IsNullOrWhiteSpace(holder) || cash < 0 || authorized < 0 || maxGoods < 0 || fees < 0)
                throw new ArgumentException("Invalid buyer or authorization");
            Holder = holder;
            Cash = cash;
            Authorized = authorized;
            MaxGoods = maxGoods;
            Fees = fees;
            Marginal = Array.AsReadOnly(marginal.ToArray());
            if (Marginal.Any(p => p < default(TradePrice))) throw new ArgumentException("Negative willingness");
            JointRounding = jointRounding;
            PerItem = perItem;
            AllowPartial = allowPartial;
        }

        internal long GoodsLimit(int count)
        {
            long funds = Math.Min(Cash, Authorized);
            if (funds <= Fees) return 0;
            var value = default(TradePrice);
            for (int i = 0; i < count; i++)
            {
                var next = Marginal[i];
                if (PerItem)
                {
                    if (next < new TradePrice(1)) return 0;
                    next = new TradePrice(next.Numerator / next.Denominator, BigInteger.One);
                }
                value += next;
            }
            long gross = value >= new TradePrice(funds) ? funds : value.Floor();
            return Math.Min(MaxGoods, Math.Max(0, gross - Fees));
        }
    }

    public sealed class TradeSettlement
    {
        public TradeStatus Status { get; }
        public long Units { get; }
        public long Cost { get; }
        public long Price { get; }
        public IReadOnlyDictionary<string, long> Payments { get; }
        public TradeLot Remainder { get; }

        internal TradeSettlement(TradeLot parent, TradeStatus status, long units = 0,
            SortedDictionary<string, long> payments = null)
        {
            Status = status;
            Units = units;
            Payments = new ReadOnlyDictionary<string, long>(payments ?? new SortedDictionary<string, long>(StringComparer.Ordinal));
            Cost = parent.Portion(parent.Cost, units);
            Price = parent.Portion(parent.TotalAsk, units);
            Remainder = units == 0 ? parent : new TradeLot(parent.Units, parent.Cost, parent.TotalAsk,
                parent.Delivered + units, parent.Retail);
        }
    }

    public static partial class TradeRules
    {
        public static TradeSettlement Settle(TradeLot lot, IEnumerable<TradeBuyer> buyers)
            => PriceGroup(lot, buyers.ToDictionary(b => b.Holder, StringComparer.Ordinal), null, null);

        // Only an agreed subset may be delivered. The original escrow of each buyer
        // still binds even if a different permutation of the rounding would clear.
        public static TradeSettlement SettleShort(TradeLot lot, IEnumerable<TradeBuyer> buyers,
            IReadOnlyDictionary<string, int> accepted)
        {
            var orders = buyers.ToDictionary(b => b.Holder, StringComparer.Ordinal);
            if (accepted == null) throw new ArgumentNullException(nameof(accepted));
            var subset = accepted.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            if (subset.Count != orders.Count || subset.Any(p => !orders.ContainsKey(p.Key) ||
                p.Value < 0 || p.Value > orders[p.Key].Marginal.Count))
                throw new ArgumentException("Short delivery must name every original buyer exactly once");
            if (subset.Any(p => p.Value < orders[p.Key].Marginal.Count && !orders[p.Key].AllowPartial))
                return new TradeSettlement(lot, TradeStatus.Unauthorized);
            var signed = PriceGroup(lot, orders, null, null);
            return signed.Status != TradeStatus.Filled ? signed : PriceGroup(lot, orders, subset, signed.Payments);
        }

        private static TradeSettlement PriceGroup(TradeLot lot, Dictionary<string, TradeBuyer> buyers,
            Dictionary<string, int> accepted, IReadOnlyDictionary<string, long> escrow)
        {
            TradeSettlement Refuse(TradeStatus status) => new TradeSettlement(lot, status);
            var group = buyers.Values.Select(b => (Buyer: b, Count: accepted?[b.Holder] ?? b.Marginal.Count))
                .Where(x => x.Count > 0).ToArray();
            long quantity = group.Sum(x => (long)x.Count);
            if (quantity == 0) return Refuse(TradeStatus.NoDemand);
            if (quantity > lot.Units - lot.Delivered) return Refuse(TradeStatus.NoSurplus);
            if (!lot.Retail && quantity != lot.Units) return Refuse(TradeStatus.CannotPay);
            if (group.Length > 1 && group.Any(x => !x.Buyer.JointRounding)) return Refuse(TradeStatus.Unauthorized);

            long total = lot.Portion(lot.TotalAsk, quantity);
            var amounts = new SortedDictionary<string, long>(StringComparer.Ordinal);
            var candidates = new List<(string Holder, long Remainder)>();
            long outstanding = total;
            foreach (var part in group)
            {
                var buyer = part.Buyer;
                long limit = buyer.GoodsLimit(part.Count);
                if (escrow != null) limit = Math.Min(limit, escrow[buyer.Holder]);
                var share = (BigInteger)total * part.Count;
                long floor = (long)(share / quantity);
                long remainder = (long)(share % quantity);
                // Permission to round a share never implies authority to subsidize
                // another buyer beyond that share's ceiling or give goods away.
                long minimum = buyer.PerItem ? part.Count : 1;
                long payment = Math.Max(floor, minimum);
                if (payment > limit || payment > outstanding ||
                    (payment > floor && (remainder == 0 || payment - floor > 1)))
                    return Refuse(TradeStatus.CannotPay);
                amounts.Add(buyer.Holder, payment);
                outstanding -= payment;
                if (payment == floor && remainder > 0 && payment < limit)
                    candidates.Add((buyer.Holder, remainder));
            }
            if (outstanding > candidates.Count) return Refuse(TradeStatus.CannotPay);
            foreach (var candidate in candidates.OrderByDescending(x => x.Remainder)
                .ThenBy(x => x.Holder, StringComparer.Ordinal).Take((int)outstanding))
                amounts[candidate.Holder]++;
            return new TradeSettlement(lot, TradeStatus.Filled, quantity, amounts);
        }
    }
}
