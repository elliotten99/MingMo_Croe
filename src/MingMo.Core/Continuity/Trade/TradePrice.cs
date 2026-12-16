using System;
using System.Globalization;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    /// <summary>Exact silver ratio, also used for signed differences. The default value is zero.</summary>
    public readonly struct TradePrice : IEquatable<TradePrice>, IComparable<TradePrice>
    {
        public BigInteger Numerator { get; }
        private readonly BigInteger denominator;
        public BigInteger Denominator => denominator.IsZero ? BigInteger.One : denominator;

        public TradePrice(long numerator, long denominator = 1)
            : this(new BigInteger(numerator), new BigInteger(denominator)) { }

        internal TradePrice(BigInteger numerator, BigInteger denominator)
        {
            if (denominator <= 0) throw new ArgumentOutOfRangeException(nameof(denominator));
            var gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
            Numerator = numerator / gcd;
            this.denominator = denominator / gcd;
        }

        public long Floor() => (long)(Numerator.Sign < 0
            ? (Numerator - Denominator + 1) / Denominator : Numerator / Denominator);
        public long Ceiling() => (long)(Numerator.Sign > 0
            ? (Numerator + Denominator - 1) / Denominator : Numerator / Denominator);

        public int CompareTo(TradePrice other) =>
            (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);
        public bool Equals(TradePrice other) => Numerator == other.Numerator && Denominator == other.Denominator;
        public override bool Equals(object obj) => obj is TradePrice price && Equals(price);
        public override int GetHashCode() => unchecked(Numerator.GetHashCode() * 397 ^ Denominator.GetHashCode());
        public override string ToString() => Numerator.ToString(CultureInfo.InvariantCulture) +
            (Denominator.IsOne ? "" : "/" + Denominator.ToString(CultureInfo.InvariantCulture));
        public static bool operator ==(TradePrice a, TradePrice b) => a.Equals(b);
        public static bool operator !=(TradePrice a, TradePrice b) => !a.Equals(b);
        public static bool operator <(TradePrice a, TradePrice b) => a.CompareTo(b) < 0;
        public static bool operator >(TradePrice a, TradePrice b) => a.CompareTo(b) > 0;
        public static bool operator <=(TradePrice a, TradePrice b) => a.CompareTo(b) <= 0;
        public static bool operator >=(TradePrice a, TradePrice b) => a.CompareTo(b) >= 0;
        public static TradePrice operator +(TradePrice a, TradePrice b) =>
            new TradePrice(a.Numerator * b.Denominator + b.Numerator * a.Denominator, a.Denominator * b.Denominator);
        public static TradePrice operator -(TradePrice a, TradePrice b) =>
            new TradePrice(a.Numerator * b.Denominator - b.Numerator * a.Denominator, a.Denominator * b.Denominator);
        public static TradePrice operator *(TradePrice a, TradePrice b) =>
            new TradePrice(a.Numerator * b.Numerator, a.Denominator * b.Denominator);
    }
}
