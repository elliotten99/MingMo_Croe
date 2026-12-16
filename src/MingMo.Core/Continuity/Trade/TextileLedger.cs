using System;

namespace MingMo.Core.Continuity
{
    /// <summary>Grade and input projections of the regional account. Nonfarm
    /// proposes them in plan.State. Only World may post the physical totals.</summary>
    internal static class TextileLedger
    {
        internal const string Prefix = "v5/textile/";

        internal static bool? Qualified(WorldOptions options, string region)
        {
            // A negative control suppresses signing, an absent probe leaves
            // ordinary local learning in charge. Neither adds inventory or skill.
            if (!options.Parameters.TryGetValue(Prefix + region, out var site)) return null;
            if (site == null || site.Numbers.Count != 1 || site.Text.Count != 1 || site.Refs.Count != 0 ||
                site.N("qualified",-1) < 0 || site.N("qualified") > 1 ||
                site.S("locality") != "synthetic_probe")
                throw new ArgumentException("Invalid synthetic inspection site");
            return site.N("qualified") == 1;
        }

        private static long Stock(Record row, string key)
        {
            long amount = row.N(key);
            if (amount < 0) throw new InvalidOperationException("Negative projected stock: " + key);
            return amount;
        }

        private static ClothStock ReadCloth(Record row, string prefix) => new ClothStock(
            Stock(row, prefix+"coarse"), Stock(row, prefix+"fine"), Stock(row, prefix+"named"));

        private static void Describe(Record row, string prefix, ClothStock cloth, long unknown)
        {
            row.Numbers[prefix+"unknown"] = unknown;
            row.Numbers[prefix+"coarse"] = cloth.Coarse;
            row.Numbers[prefix+"fine"] = cloth.Fine;
            row.Numbers[prefix+"named"] = cloth.Named;
        }

        // A shortfall of unknown origin may have removed any of the graded
        // units. An unexplained addition does not qualify for a grade either.
        private static ClothStock OpeningCloth(Record previous, Account account)
        {
            var grades = ReadCloth(previous, "v5/cloth/");
            return checked(grades.Units + Stock(previous, "v5/cloth/unknown")) > account.Cloth
                ? default : grades;
        }

        internal static long Plan(MonthInput input, Account balance, Record previous, Record local,
            IndustrySettlement work, long laborLeft, long household, long allowance, Fact publicDelivery)
        {
            long cotton = Stock(previous, "v5/yarn/cotton");
            long bast = Stock(previous, "v5/yarn/bast");
            if (checked(cotton + bast + Stock(previous, "v5/yarn/unknown")) > balance.Yarn)
                cotton = bast = 0;
            long unknown = balance.Yarn - cotton - bast;
            bool? probe = Qualified(input.Options, balance.Id);
            // A successful prior weave supplies the ordinary trial experience.
            // The site still needs traced cotton, actual demand and a spare worker.
            bool skilled = previous.N("v5/weaving_experience") == 1;
            input.Environment.Rows.TryGetValue("production/" + balance.Id, out var training);
            long opened = input.Day - CraftRules.Period;
            bool Available(string key) => training != null && training.N(key) > 0 && training.N(key) <= opened;
            bool lead = Available("craft_heard");
            bool sample = Available("craft_sample") && training.S("craft_sample_lot") != "";
            // A finished local piece must already have reached a household
            // or returned an acceptance receipt before a later run may sign.
            bool qualified = probe ?? (skilled && Available("craft_verified") &&
                CraftRules.EarlierLot(training.S("craft_verified_lot"),balance.Id,training.N("craft_verified")));
            long trial = (qualified || skilled || lead || sample) && cotton > 0 && laborLeft > 0 ? 1 : 0;
            var woven = TradeRules.Weave(cotton, bast, unknown, work.ClothProduced,
                checked(work.ClothProduced + laborLeft), work.ClothProduced, trial, qualified);
            if (woven.Units != work.ClothProduced || work.YarnUsed != woven.Units)
                throw new InvalidOperationException("Weaving exceeds the shared textile plan");
            long finishing = woven.LaborUsed - woven.Units;
            work.WorkersUsed = checked(work.WorkersUsed + finishing);
            // A joint ballot is conditional on a second complete worker.
            // If there is no room the independent finisher keeps the job.
            bool guided = finishing == 1 && training?.N("craft_pair") == 1 &&
                training.N("prod_ready/guide") == 1 && work.WorkersUsed < balance.NonfarmWorkers;
            if (guided)
            {
                work.WorkersUsed++;
                local.Numbers["v5/guidance_labor"] = 1;
            }
            local.Numbers["v5/finishing_labor"] = finishing;
            local.Numbers["v5/weaving_experience"] = skilled || woven.Units > 0 ? 1 : 0;
            // A report alone permits an experiment. An untrained first
            // attempt without a sample spends the same yarn and finishing
            // shift but leaves only a usable ordinary piece.
            bool failed = finishing > 0 && ((!qualified && !skilled && !sample) ||
                (!guided && training?.N("craft_rusty") == 1));
            local.Numbers["v5/cotton_opening"] = cotton;
            local.Numbers["v5/cotton_used"] = woven.CottonUsed;
            if (finishing > 0)
            {
                local.Text["v5/finish_basis"] = probe == true ? "inspection_probe" :
                    skilled ? "prior_weave" : sample ? "sample" : "heard_only";
                if (qualified && !probe.HasValue)
                {
                    local.Text["v5/verified_lot"] = training.S("craft_verified_lot");
                    local.Numbers["v5/verified_day"] = training.N("craft_verified");
                }
                if (local.S("v5/finish_basis") == "sample")
                    local.Text["v5/sample_lot"] = training.S("craft_sample_lot");
            }
            var output = failed ? new ClothStock(woven.Units, 0, 0) : woven.Output;
            Describe(local, "v5/woven/", output, 0);

            // ReservePrivateWork already withdrew this cotton from the planning
            // view. MergePaidOutput will add it to the World settlement once.
            long paid = balance.N("contracted_spinning_frames");
            TradeRules.NonNegative(paid);
            long nextCotton = checked(cotton - woven.CottonUsed + work.FiberUsed + paid);
            local.Numbers["v5/yarn/cotton"] = nextCotton;
            local.Numbers["v5/yarn/bast"] = checked(bast - woven.BastUsed + work.BastFiberUsed);
            local.Numbers["v5/yarn/unknown"] = unknown - woven.UnknownUsed;

            var opening = OpeningCloth(previous, balance);
            long old = balance.Cloth - opening.Units;
            long homeOld = Math.Min(household, old);
            long publicOld = Math.Min(allowance, old - homeOld);
            var use = opening.Reserve(household - homeOld, allowance - publicOld, 0);
            long remainingOld = old - homeOld - publicOld;
            Describe(local, "v5/home/", use.Household, homeOld);
            Describe(local, "v5/public/", use.PublicPending, publicOld);
            if (publicDelivery != null) Describe(publicDelivery, "v5/public/", use.PublicPending, publicOld);
            Describe(local, "v5/sale/", use.ForSale, remainingOld);
            Describe(local, "v5/cloth/", use.ForSale.Add(output), remainingOld);
            if (checked(homeOld + publicOld + use.Household.Units + use.PublicPending.Units) != work.ClothUsed)
                throw new InvalidOperationException("Inconsistent graded issue");
            if (nextCotton <= 0 || (probe != true && local.N("v5/weaving_experience") == 0)) return 0;
            return training != null && training.Numbers.ContainsKey("craft_pair") && !guided &&
                (output.Fine + output.Named > 0 || training.N("craft_pair") == 1) ? 2 : 1;
        }

        // Companion to a World account transfer. Never promote this period's
        // arrivals to sale stock. Debit only a known, free opening lot.
        internal static void Transfer(Record local, string grade, long delta)
        {
            if (grade != "unknown" && grade != "coarse" && grade != "fine" && grade != "named")
                throw new ArgumentException("Unknown textile grade");
            long closing = checked(Stock(local, "v5/cloth/"+grade) + delta);
            long available = checked(Stock(local, "v5/sale/"+grade) + Math.Min(0, delta));
            if (available < 0 || closing < available)
                throw new InvalidOperationException("Insufficient opening stock for textile sale");
            local.Numbers["v5/cloth/"+grade] = closing;
            local.Numbers["v5/sale/"+grade] = available;
        }

        internal static void Validate(Record local, Account account)
        {
            long cloth = checked(ReadCloth(local, "v5/cloth/").Units + Stock(local, "v5/cloth/unknown"));
            long yarn = checked(Stock(local, "v5/yarn/cotton") + Stock(local, "v5/yarn/bast")
                + Stock(local, "v5/yarn/unknown"));
            if (cloth != account.Cloth || yarn != account.Yarn)
                throw new InvalidOperationException("Textile projection differs from the regional account: " + account.Id);
            foreach (string grade in new[] { "unknown", "coarse", "fine", "named" })
                if (Stock(local, "v5/sale/"+grade) > Stock(local, "v5/cloth/"+grade))
                    throw new InvalidOperationException("Sale exceeds closing grade stock");
        }
    }
}
