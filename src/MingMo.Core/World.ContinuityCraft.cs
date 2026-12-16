using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // These rows are evidence about the one existing graded stock and the
        // one existing postal service. They hold no cloth, money or extra work.
        private const string CraftSite = "trade/craft/site/", CraftLot = "trade/craft/lot/",
            CraftWord = "trade/craft/word/", CraftContact = "trade/craft/contact/",
            CraftSpeech = "trade/craft/speech/";

        // The window must have opened with the lead already in hand. A sample
        // handled this month cannot explain a shift that started weeks ago.
        private static void ProjectCraft(MonthInput input, DomainState plan, string id)
        {
            if (!plan.Rows.TryGetValue(CraftSite + id, out var site)) return;
            var shop = input.Environment.Rows["production/" + id];
            ProjectApprentice(input.Day, plan, id, shop);
            foreach (var key in new[] {"heard","sample","verified"})
            {
                long day = site.N(key + "_day");
                if (day > 0 && day <= input.Day - CraftRules.Period)
                {
                    shop.Numbers["craft_" + key] = day;
                    shop.Text["craft_" + key + "_lot"] = site.S(key + "_lot");
                }
            }
        }

        private void HearCraft(DomainState plan, string id, Record message, long received, string via)
        {
            if (CraftRules.Attribution(message) == "" || message.S("craft_origin") == id) return;
            var site = plan.Row(CraftSite + id);
            if (site.N("heard_day") > 0) return;
            site.Numbers["heard_day"] = received;
            site.Text["heard_lot"] = message.S("craft_lot");
            site.Text["heard_from"] = message.S("source",message.S("seller"));
            site.Text["heard_via"] = via;
            if (TradePolicy(id).N("recognizes",1) == 1) site.Text["heard_word"] = message.S("craft_word");
        }

        private void PlanCraftKnowledge(int day, DomainState plan, Record[] letters, Record[] reviews)
        {
            PlanApprentice(day, plan);
            foreach (var letter in letters.Where(p => p.N("heard_day") == day - 1))
                HearCraft(plan, letter.S("buyer"), letter, day - 1, "quote");

            foreach (var diary in TradeRows(plan,TradeBook))
            {
                foreach (string key in diary.Numbers.Keys.Where(k =>
                    k.StartsWith("known_bp/",StringComparison.Ordinal)).ToArray()) diary.Numbers.Remove(key);
                if (diary.N("known_bp") != 0) diary.Numbers["known_bp"] = 0;
            }
            var delivered = reviews.Where(r => r.N("received_day") > 0 && r.N("received_day") < day &&
                r.N("attributed") == 1 && CraftRules.Attribution(r) != "");
            foreach (var group in delivered.GroupBy(r => r.S("recipient"),StringComparer.Ordinal))
            {
                string id = group.Key;
                bool recognizes = TradePolicy(id).N("recognizes",1) == 1;
                var diary = plan.Row(TradeBook + id);
                foreach (var report in group.Where(r => r.N("received_day") == day - 1))
                {
                    HearCraft(plan, id, report, day - 1, "report");
                    if (recognizes) RememberWord(day,plan,id,report);
                }
                if (recognizes)
                    foreach (var origin in group.GroupBy(CraftRules.Attribution,StringComparer.Ordinal))
                        diary.Numbers["known_bp/" + origin.Key] =
                            CraftRules.Reputation(origin,id,origin.Key,day,recognizes);

                // Preserve a display of the latest account. Bids never use
                // this summary or another origin's report.
                var last = group.OrderByDescending(r => r.N("received_day"))
                    .ThenBy(r => r.S("version"),StringComparer.Ordinal).First();
                string key = CraftRules.Attribution(last);
                diary.Numbers["last_report_day"] = last.N("received_day");
                diary.Text["last_report_key"] = recognizes ? key : "";
                diary.Numbers["known_bp"] = diary.N("known_bp/" + key);
            }
        }

        // A local use note is not a second speaker. At the shop, a buyer's
        // matching return report closes one dialogue begun by the shop's own
        // description. Copies to third parties document hearing only.
        private static void RememberWord(int day, DomainState plan, string id, Record report)
        {
            string speaker = report.S("source");
            if (speaker == id) return;
            string key = id + "/" + CraftRules.Attribution(report);
            var word = plan.Row(CraftWord + key);
            var contact = plan.Row(CraftContact + key + "/" + speaker);
            if (word.S("description") == "")
            {
                word.Text["description"] = report.S("craft_word");
                word.Text["first_lot"] = report.S("craft_lot");
                word.Numbers["first_received"] = report.N("received_day");
            }
            if (contact.S("last_lot") == "") Add(word,"contacts",1);
            if (contact.N("last_used") >= report.N("used_day")) return;
            contact.Text["speaker"] = speaker;
            contact.Text["listener"] = id;
            contact.Text["last_lot"] = report.S("craft_lot");
            contact.Text["last_word"] = report.S("craft_word");
            contact.Numbers["last_used"] = report.N("used_day");
            contact.Numbers["last_received"] = report.N("received_day");
            if (!CraftRules.MatchingReply(report,id,word.S("description"),day)) return;
            Add(contact,"matched_uses",1);
            bool repeated = contact.S("last_match") != "" && contact.S("last_match") == report.S("recalled_lot");
            contact.Text["last_match"] = report.S("craft_lot");
            if (!repeated || contact.N("repeat_day") > 0) return;
            contact.Numbers["repeat_day"] = report.N("received_day");
            Add(word,"repeat_contacts",1);
            if (word.N("repeat_contacts") == 2)
            {
                word.Numbers["local_repeat_day"] = report.N("received_day");
                word.Text["local_usage"] = word.S("description");
            }
        }

        private static IEnumerable<Record> CraftPieces(DomainState frame, string id, string grade) =>
            TradeRows(frame,CraftLot + id + "/").Where(l => l.S("craft_grade") == grade)
                .OrderBy(l => l.N("craft_made_day"));

        private static void AttachCraft(DomainState plan, Record offer, IEnumerable<Record> copies)
        {
            if (ClothDemand.Ordinary(offer.S("grade"))) return;
            var lot = CraftPieces(plan,offer.S("seller"),offer.S("grade"))
                .FirstOrDefault(l => l.N("eligible_day") > 0);
            if (lot == null || lot.S("craft_origin") != offer.S("seller") || CraftRules.Attribution(lot) == "" ||
                !plan.Rows.Remove(CraftLot + lot.S("craft_lot")))
                throw new InvalidOperationException("Missing provenance of offered cloth");
            CraftRules.CopyEvidence(lot,offer);
            foreach (var copy in copies) CraftRules.CopyEvidence(lot,copy);
        }

        private static void ReturnCraft(DomainState plan, Record offer)
        {
            if (offer.S("craft_lot") == "") return;
            var lot = new Record();
            CraftRules.CopyEvidence(offer,lot);
            plan.Rows.Add(CraftLot + lot.S("craft_lot"),lot);
        }

        // Keep the first locally made, actually placed piece as evidence.
        // Imported cloth and reports never pass through this registration.
        private static void VerifyCraft(Record site, Record piece, long day, string via)
        {
            if (site.N("verified_day") > 0) return;
            site.Numbers["verified_day"] = day;
            site.Text["verified_lot"] = piece.S("craft_lot");
            site.Text["verified_batch"] = piece.S("craft_batch");
            site.Text["verified_via"] = via;
        }

        private static void ConfirmCraft(DomainState frame, Record letter)
        {
            if (letter.S("craft_lot") == "") return;
            // The shop learns of acceptance when the remittance arrives.
            var site = frame.Rows[CraftSite + letter.S("seller")];
            long accepted = CraftRules.Accepted(site.N("made_mask"),site.N("accepted_mask"),
                site.N("last_close"),letter.N("craft_made_day"));
            site.Numbers["accepted_mask"] = accepted;
            site.Numbers["accepted_last_six"] = CraftRules.Recent(accepted);
            site.Numbers["continuity_evidence"] = CraftRules.Recent(accepted) >= 3 ? 1 : 0;
            Add(site,"accepted_total",1);
            site.Text["last_accepted"] = letter.S("craft_lot");
            VerifyCraft(site,letter,letter.N("paid_day"),"receipt");
        }

        private void InspectCraft(int day, DomainState frame, Record item)
        {
            if (item.S("craft_lot") == "") return;
            var test = CraftRules.Inspect(item);
            item.Numbers["sound_at_dispatch"] = test.AtDispatch;
            item.Numbers["sound_on_use"] = test.OnUse;
            item.Numbers["score_bp"] = test.ScoreBp;
            item.Numbers["matched"] = test.OnUse == 10 ? 1 : 0;
            string id = item.S("buyer");
            item.Numbers["attributed"] = TradePolicy(id).N("recognizes",1);
            var site = frame.Row(CraftSite + id);
            if (site.N("sample_day") == 0 && item.N("matched") == 1)
            {
                site.Numbers["sample_day"] = day;
                site.Text["sample_lot"] = item.S("craft_lot");
                site.Text["sample_use"] = item.S("use_basis");
            }
            if (item.N("attributed") != 1 || item.N("matched") != 1) return;
            var speech = frame.Row(CraftSpeech + id + "/" + CraftRules.Attribution(item));
            if (CraftRules.Recalls(speech,item))
            {
                item.Text["recalled_lot"] = speech.S("craft_lot");
                item.Text["speaker_word"] = speech.S("craft_word");
                Add(speech,"repeats",1);
            }
            else item.Text["speaker_word"] = item.S("craft_word");
            speech.Text["speaker"] = id;
            speech.Numbers["used_day"] = day;
            CraftRules.CopyEvidence(item,speech);
        }

        private static void ReportCraft(Record item, Record notice)
        {
            CraftRules.CopyEvidence(item,notice);
            notice.Text["use_basis"] = item.S("use_basis");
            if (item.S("craft_lot") == "") return;
            notice.Text["used_for"] = item.S("used_for");
            notice.Text["speaker_word"] = item.S("speaker_word");
            notice.Text["recalled_lot"] = item.S("recalled_lot");
            foreach (string key in new[] {"score_bp","attributed","matched","sound_on_use","departed_day","accepted_day"})
                notice.Numbers[key] = item.N(key);
        }

        private void CloseCraftMonth(int day, DomainState frame, DomainState industry)
        {
            var batch = state.Batches[state.Month];
            var purchases = TradeRows(frame,TradeUse).ToArray();
            foreach (string id in opening.Regions.Keys)
            {
                var local = industry.Rows[id];
                foreach (string grade in new[] {"fine","named"})
                {
                    // Imported pieces were issued first, by ObserveClothUse.
                    // Domestic pieces leave in age order. The residue can be
                    // offered only after this close. New arrivals come later.
                    var imports = purchases.Where(p => p.S("buyer") == id && p.S("grade") == grade).ToArray();
                    long used = local.N("v5/home/" + grade) + local.N("v5/public/" + grade)
                        - imports.LongCount(p => p.N("used_day") == day);
                    long home = local.N("v5/home/" + grade) -
                        imports.LongCount(p => p.N("used_day") == day && p.S("used_for") == "home");
                    long remaining = imports.LongCount(p => p.N("used_day") == 0);
                    foreach (var lot in CraftPieces(frame,id,grade).ToArray())
                    {
                        if (used > 0)
                        {
                            frame.Rows.Remove(CraftLot + lot.S("craft_lot"));
                            var site = frame.Rows[CraftSite + id];
                            string use = home > 0 ? "home" : "public";
                            Add(site,"issued_" + use,1);
                            site.Text["last_issued_for"] = use;
                            site.Text["last_issued_lot"] = lot.S("craft_lot");
                            site.Text["last_issue_batch"] = batch.Id;
                            if (home > 0)
                            {
                                VerifyCraft(site,lot,day,"home");
                                home--;
                            }
                            used--;
                        }
                        else
                        {
                            if (lot.N("eligible_day") == 0) lot.Numbers["eligible_day"] = day;
                            remaining++;
                        }
                    }
                    if (used != 0 || remaining != local.N("v5/sale/" + grade) ||
                        remaining + local.N("v5/woven/" + grade) != local.N("v5/cloth/" + grade))
                        throw new InvalidOperationException("Unmatched grade evidence at " + id);
                }
                CloseCraftSite(day,frame,id,local,batch);
                CloseApprentice(day,frame,id,local,batch);
            }
        }

        private void CloseCraftSite(int day, DomainState frame, string id, Record local, Batch batch)
        {
            var site = frame.Row(CraftSite + id);
            var window = frame.Rows["local/" + id];
            var location = opening.Regions[id];
            long tried = local.N("v5/finishing_labor");
            long made = local.N("v5/woven/fine") + local.N("v5/woven/named");
            if (made > tried || tried > 1 || tried > window.N("prod_ready/finish") ||
                tried > window.N("prod_ready/weave") || tried > local.N("v5/cotton_used") ||
                tried > batch.Industry[id].YarnUsed || tried > location.N("textile_frames"))
                throw new InvalidOperationException("Unworked finishing trial at " + id);

            site.Numbers["last_close"] = day;
            site.Numbers["made_mask"] = CraftRules.Advance(site.N("made_mask"),made > 0);
            site.Numbers["accepted_mask"] = CraftRules.Advance(site.N("accepted_mask"),false);
            site.Numbers["made_last_six"] = CraftRules.Recent(site.N("made_mask"));
            site.Numbers["accepted_last_six"] = CraftRules.Recent(site.N("accepted_mask"));
            site.Numbers["continuity_evidence"] = site.N("accepted_last_six") >= 3 ? 1 : 0;
            site.Numbers["missed"] = made > 0 ? 0 : site.N("missed") + 1;
            if (site.N("last_success") > 0 && site.N("missed") == 2)
            {
                site.Numbers["last_interruption"] = day;
                Add(site,"interruptions",1);
            }
            if (made > 0 && site.N("interrupted") == 1) site.Numbers["resumed_day"] = day;
            site.Numbers["interrupted"] = site.N("last_success") > 0 && site.N("missed") >= 2 ? 1 : 0;
            if (tried > 0)
            {
                Add(site,"trials",1);
                site.Text["last_trial_basis"] = local.S("v5/finish_basis");
                site.Text["last_trial_batch"] = batch.Id;
                site.Numbers["last_trial"] = day;
                if (site.N("first_trial") == 0) site.Numbers["first_trial"] = day;
            }
            if (made == 0)
            {
                site.Text["result"] = tried > 0 ? "ordinary_after_trial" :
                    location.N("textile_frames") == 0 ? "no_frame" :
                    local.N("v5/cotton_opening") == 0 ? "no_cotton_yarn" :
                    window.N("prod_ready/weave") == 0 ? "no_completed_weave" :
                    window.N("prod_ready/finish") == 0 ? "no_finishing_shift" : "no_trial";
                if (tried > 0)
                {
                    Add(site,"failed_trials",1);
                    site.Text["last_failed_batch"] = batch.Id;
                }
                return;
            }

            string lotId = id + "/" + Number(day);
            var piece = new Record();
            piece.Text["craft_lot"] = lotId;
            piece.Text["craft_batch"] = batch.Id;
            piece.Text["craft_origin"] = id;
            piece.Text["craft_maker"] = "weavers/" + id;
            piece.Text["craft_method"] = CraftRules.Method;
            piece.Text["craft_grade"] = local.N("v5/woven/named") == 1 ? "named" : "fine";
            // A literal workshop description, never a historical proper name.
            piece.Text["craft_word"] = (location.Label == "" ? id : location.Label) + "织户整理棉布";
            piece.Numbers["craft_made_day"] = day;
            piece.Text["craft_basis"] = local.S("v5/finish_basis");
            piece.Text["craft_source_lot"] = local.S("v5/verified_lot",local.S("v5/sample_lot"));
            piece.Numbers["craft_verified_day"] = local.N("v5/verified_day");
            frame.Rows.Add(CraftLot + lotId,piece);
            site.Text["last_lot"] = lotId;
            site.Text["result"] = "finished";
            site.Numbers["last_success"] = day;
            if (site.N("first_success") == 0)
            {
                site.Numbers["first_success"] = day;
                site.Text["first_basis"] = site.N("failed_trials") > 0 ? "retrial" : local.S("v5/finish_basis");
                site.Text["first_lot"] = lotId;
                site.Text["first_batch"] = batch.Id;
            }
            Add(site,"qualified_total",1);
        }
    }
}
