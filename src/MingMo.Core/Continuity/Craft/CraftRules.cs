using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // Scenario mechanics for the existing cotton finishing operation. Neither
    // a historical cloth standard nor a personal identity for a regional shop.
    public static class CraftRules
    {
        public const string Method = "cotton_finish";
        public const int Period = ProductionClock.Period;
        public const int Opportunities = 6;
        private const int Mask = (1 << Opportunities) - 1;

        // A shop has at most one finishing slot in each scheduled workshop
        // period. Skipped and failed periods age out earlier evidence too.
        public static long Advance(long mask, bool completed) => ((mask << 1) & Mask) | (completed ? 1L : 0L);

        public static int Recent(long mask)
        {
            int count = 0;
            for (long n = mask & Mask; n > 0; n >>= 1) count += (int)(n & 1);
            return count;
        }

        // An inspected delivery substantiates its own start, not the month in
        // which payment or a report happened to arrive.
        public static long Accepted(long madeMask, long acceptedMask, long lastClose, long madeDay)
        {
            if (lastClose % Period != 0 || madeDay % Period != 0 || madeDay <= 0 || madeDay > lastClose)
                throw new ArgumentException("Invalid finishing period");
            long offset = (lastClose - madeDay) / Period;
            if (offset >= Opportunities) return acceptedMask;
            long bit = 1L << (int)offset;
            if ((bit & madeMask) == 0) throw new InvalidOperationException("No matching local work");
            return acceptedMask | bit;
        }

        // Provenance is composite. A shared spelling, grade or technique
        // cannot carry another shop's reviews. The issuer is a regional group.
        private static bool Finished(Record piece) =>
            piece.S("craft_method") == Method && piece.S("craft_batch") != "" &&
            piece.S("craft_lot") != "" && piece.N("craft_made_day") > 0;

        public static string Attribution(Record piece)
        {
            string origin = piece.S("craft_origin");
            string grade = piece.S("craft_grade");
            long day = piece.N("craft_made_day");
            if (origin == "" || piece.S("craft_maker") != "weavers/" + origin || !Finished(piece) ||
                piece.S("seller",origin) != origin || piece.S("craft_word") == "" ||
                day % Period != 0 || piece.S("craft_lot") != origin + "/" + day.ToString(CultureInfo.InvariantCulture) ||
                (grade != "fine" && grade != "named") || piece.S("grade",grade) != grade) return "";
            if (grade == "named" && piece.S("craft_basis") != "inspection_probe")
            {
                long verified = piece.N("craft_verified_day");
                if (piece.S("craft_basis") != "prior_weave" || verified <= 0 || verified > day - Period ||
                    !EarlierLot(piece.S("craft_source_lot"),origin,verified)) return "";
            }
            return origin + "/" + piece.S("craft_maker") + "/" + Method;
        }

        internal static bool EarlierLot(string lot, string origin, long verified) =>
            lot.StartsWith(origin + "/",StringComparison.Ordinal) &&
            long.TryParse(lot.Substring(origin.Length+1), NumberStyles.None, CultureInfo.InvariantCulture, out long made) &&
            made > 0 && made % Period == 0 && made < verified;

        // Synthetic household test. A standard strip has ten folds. After
        // the first two storage periods one more fold per period has lost
        // its finish. Record defects on use, never on an offer or a receipt.
        // Only a defect already present at despatch is charged to the maker.
        private static long Intact(long age) => Math.Max(0, 10 - Math.Max(0, age / Period - 2));

        public static (long AtDispatch, long OnUse, long ScoreBp) Inspect(Record item)
        {
            long made = item.N("craft_made_day"), left = item.N("departed_day");
            long arrived = item.N("accepted_day"), used = item.N("used_day");
            if (!Finished(item) || item.S("used_for") != "home" || item.S("use_basis") == "" ||
                item.S("version") == "" || made >= left || left >= arrived || arrived >= used)
                return (0,0,0);
            long shipped = Intact(left - made), tested = Intact(used - made);
            return (shipped, tested, shipped < 10 ? -1000 : tested == 10 ? 1000 : 0);
        }

        // Preserve independent first-hand reports only. The latest trial by
        // one witness replaces that witness's earlier view. A forwarded copy
        // does not become a new source or postpone decay.
        public static long Reputation(IEnumerable<Record> notices, string recipient, string key, int day, bool recognizes)
        {
            if (!recognizes || string.IsNullOrEmpty(key)) return 0;
            var distinct = notices.Where(r => r.S("recipient") == recipient && r.S("source") != "" &&
                r.N("received_day") > 0 && r.N("received_day") < day && r.N("received_day") >= r.N("used_day") &&
                r.N("attributed") == 1 && Attribution(r) == key && r.S("use_basis") != "" &&
                r.N("keep_through",long.MaxValue) >= day && Inspect(r).ScoreBp == r.N("score_bp"))
                .GroupBy(r => r.S("source"), StringComparer.Ordinal)
                .Select(g => g.OrderByDescending(r => r.N("used_day"))
                    .ThenBy(r => r.S("craft_lot"), StringComparer.Ordinal).First())
                .Select(r => new TradeReview(r.S("craft_lot"),recipient,key,r.N("used_day"),
                    r.N("received_day"),r.N("score_bp")));
            return TradeRules.KnownReviews(distinct, recipient, key, day, true, Period, 8000, 2000);
        }

        // A buyer can reuse a locally matched description on a later
        // occasion. Reprinting a quote for the same piece is insufficient.
        public static bool Recalls(Record prior, Record use) =>
            use.N("attributed") == 1 && Inspect(use).OnUse == 10 &&
            prior.S("speaker") == use.S("buyer") && prior.S("speaker") != "" &&
            prior.N("used_day") > 0 && prior.N("used_day") < use.N("used_day") &&
            prior.S("craft_lot") != use.S("craft_lot") && prior.S("craft_word") == use.S("craft_word") &&
            Attribution(use) != "" && Attribution(prior) == Attribution(use);

        public static bool MatchingReply(Record report, string listener, string word, int day) =>
            report.S("recipient") == listener && report.S("craft_origin") == listener &&
            report.S("source") != listener && report.S("source") != "" && report.S("craft_word") == word &&
            report.S("speaker_word") == word && Attribution(report) != "" && report.N("attributed") == 1 &&
            report.N("received_day") >= report.N("used_day") && report.N("received_day") < day &&
            Inspect(report).OnUse == 10;

        public static long Known(Record diary, Record quote)
        {
            string key = Attribution(quote);
            return key == "" ? 0 : diary.N("known_bp/" + key);
        }

        private static readonly string[] Evidence = { "craft_lot","craft_batch","craft_origin","craft_maker",
            "craft_method","craft_word","craft_grade","craft_basis","craft_source_lot" };

        internal static bool SamePiece(Record offer, Record letter) =>
            offer.S("seller") == letter.S("seller") && offer.S("grade") == letter.S("grade") &&
            offer.N("craft_made_day") == letter.N("craft_made_day") &&
            offer.N("craft_verified_day") == letter.N("craft_verified_day") &&
            Evidence.All(key => offer.S(key) == letter.S(key)) &&
            (ClothDemand.Ordinary(offer.S("grade")) ? offer.S("craft_lot") == "" : Attribution(offer) != "");

        internal static void CopyEvidence(Record from, Record to)
        {
            if (from.S("craft_lot") == "") return;
            foreach (string key in Evidence) to.Text[key] = from.S(key);
            to.Numbers["craft_made_day"] = from.N("craft_made_day");
            to.Numbers["craft_verified_day"] = from.N("craft_verified_day");
        }
    }
}
