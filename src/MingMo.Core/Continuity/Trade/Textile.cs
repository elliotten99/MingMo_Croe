using System;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    /// <summary>Mutually exclusive stocks. Units is the legacy cloth read projection.</summary>
    public readonly struct ClothStock
    {
        public long Coarse { get; }
        public long Fine { get; }
        public long Named { get; }
        public long Units => checked(Coarse + Fine + Named);

        public ClothStock(long coarse, long fine, long named)
        {
            if (coarse < 0 || fine < 0 || named < 0) throw new ArgumentException("Negative cloth stock");
            Coarse = coarse;
            Fine = fine;
            Named = named;
            _ = Units;
        }

        public ClothStock Add(ClothStock other) => new ClothStock(checked(Coarse + other.Coarse),
            checked(Fine + other.Fine), checked(Named + other.Named));

        private ClothStock Take(long count, out ClothStock remaining)
        {
            long coarse = Math.Min(count, Coarse);
            long fine = Math.Min(count - coarse, Fine);
            long named = Math.Min(count - coarse - fine, Named);
            remaining = new ClothStock(Coarse - coarse, Fine - fine, Named - named);
            return new ClothStock(coarse, fine, named);
        }

        // For fungible commitments only. Specific encumbered lots are excluded
        // by World before this call. Only the old, unencumbered residue may sell.
        public (ClothStock Household, ClothStock PublicPending, ClothStock Committed, ClothStock ForSale)
            Reserve(long need, long publicAllowance, long committed)
        {
            TradeRules.NonNegative(need, publicAllowance, committed);
            if (committed > Units) throw new ArgumentException("Insufficient stock for old commitments");
            var held = Take(committed, out var free);
            var used = free.Take(need, out var afterUse);
            var pending = afterUse.Take(publicAllowance, out var forSale);
            return (used, pending, held, forSale);
        }
    }

    public readonly struct WeavingPlan
    {
        public ClothStock Output { get; }
        public long Coarse => Output.Coarse;
        public long Fine => Output.Fine;
        public long Named => Output.Named;
        public long Units => Output.Units;
        public long CottonUsed { get; }
        public long BastUsed { get; }
        public long UnknownUsed => Units - CottonUsed - BastUsed;
        public long LaborUsed => checked(Units + Fine + Named);

        internal WeavingPlan(ClothStock output, long cotton, long bast)
        {
            Output = output;
            CottonUsed = cotton;
            BastUsed = bast;
        }
    }

    public static partial class TradeRules
    {
        internal static void NonNegative(params long[] values)
        {
            foreach (long x in values) if (x < 0) throw new ArgumentException("Expected nonnegative quantity");
        }

        internal static void BasisPoints(long bp)
        {
            if (bp < 0 || bp > 10000) throw new ArgumentOutOfRangeException(nameof(bp));
        }

        // Aggregate the beneficiary population before rounding. Assign the
        // resulting quota once when World partitions the beneficiaries.
        public static long Need(long people, long peoplePerUnit = 160)
        {
            if (people < 0 || peoplePerUnit <= 0) throw new ArgumentException("Invalid demand scale");
            return people == 0 ? 0 : (people - 1) / peoplePerUnit + 1;
        }

        public static (long OwnedUsed, long OutputUsed, long TransfersUsed, long Unmet, long ToOrder)
            Demand(long need, long owned, long ownOutput, long transfers, long onOrder)
        {
            NonNegative(need, owned, ownOutput, transfers, onOrder);
            long own = Math.Min(owned, need);
            long made = Math.Min(ownOutput, need - own);
            long aid = Math.Min(transfers, need - own - made);
            long unmet = need - own - made - aid;
            return (own, made, aid, unmet, Math.Max(0, unmet - onOrder));
        }

        public static long ArrivalUse(long arrived, long registered, long covered, bool accepted, bool sameBeneficiary)
        {
            NonNegative(arrived, registered, covered);
            return accepted && sameBeneficiary ? Math.Min(arrived, Math.Max(0, registered - covered)) : 0;
        }

        public static long OptionalBudget(long cash, long obligations, long reserve, long unmet, long shareBp, long stressBp)
        {
            NonNegative(cash, obligations, reserve, unmet);
            BasisPoints(shareBp);
            BasisPoints(stressBp);
            if (unmet > 0 || cash - obligations <= reserve) return 0;
            return (long)((BigInteger)(cash - obligations - reserve) * shareBp / 10000 * stressBp / 10000);
        }

        // As in Nonfarm.Process, each spinning slot converts one old fibre unit.
        // World supplies only slots and labor left after prior commitments.
        public static (long Cotton, long Bast, long LaborUsed) Spin(long cottonFiber, long bastFiber,
            long slots, long labor, long bastWater)
        {
            NonNegative(cottonFiber, bastFiber, slots, labor, bastWater);
            const int bastLabor = 1 + IndustryCapacity.ExtraBastSpinningLabor;
            long cotton = Math.Min(cottonFiber, Math.Min(slots, labor));
            long bast = Math.Min(Math.Min(bastFiber, bastWater), Math.Min(slots - cotton, (labor - cotton) / bastLabor));
            return (cotton, bast, cotton + bastLabor * bast);
        }

        // Supply only opening yarn. The fine trial uses a second worker.
        // Qualified means that the specific site, process and inspection passed.
        public static WeavingPlan Weave(long cottonYarn, long bastYarn, long unknownYarn, long frames,
            long labor, long target, long fineLimit, bool qualified)
        {
            NonNegative(cottonYarn, bastYarn, unknownYarn, frames, labor, target, fineLimit);
            long available = Math.Min(Math.Min(frames, target), checked(cottonYarn + bastYarn + unknownYarn));
            long upgraded = Math.Min(available, Math.Min(fineLimit, labor / 2));
            long units = Math.Min(available, labor - upgraded);
            long cotton = Math.Min(cottonYarn, units);
            long named = qualified ? Math.Min(upgraded, cotton) : 0;
            return new WeavingPlan(new ClothStock(units - upgraded, upgraded - named, named),
                cotton, Math.Min(bastYarn, units - cotton));
        }
    }
}
