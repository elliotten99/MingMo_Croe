using System;
using System.Linq;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core.People.Livelihood
{
    public static class AddressedPayrollReceipt
    {
        // After the sole World writer posts a funded job, this reads its
        // original group delivery. A draft payroll instruction is unusable.
        public static CommittedDecisionNotice Read(WorldState state, string worldKey, string recipient,
            string receiptId, int throughMonth) =>
            ReadCommitted(state, worldKey, recipient, receiptId, throughMonth, false);

        // Daily mail and the legacy batch inbox have different delivery
        // witnesses. Both must trace back to the same actual posted payment.
        private static CommittedDecisionNotice ReadCommitted(WorldState state, string worldKey,
            string recipient, string receiptId, int throughMonth, bool byDay)
        {
            if (state == null || string.IsNullOrWhiteSpace(worldKey) || string.IsNullOrEmpty(recipient) ||
                string.IsNullOrEmpty(receiptId) || throughMonth <= 0 || throughMonth > state.Month ||
                !state.Accounts.TryGetValue(recipient, out var worker) || worker.Id != recipient ||
                !state.SignalPools.TryGetValue(receiptId, out var delivery) ||
                delivery.Id != receiptId || delivery.Topic != WageWorkDecision.OutcomeTopic || delivery.Status != "received" ||
                delivery.Recipient != "group:" + recipient || delivery.Values.S("recipient") != recipient ||
                delivery.SourceMonth <= 0 || delivery.ReceivedMonth <= delivery.SourceMonth ||
                delivery.SourceMonth > throughMonth || delivery.Values.N("valid_until") < throughMonth ||
                !state.Batches.TryGetValue(delivery.SourceMonth, out var paid) || paid.Id != delivery.BatchId ||
                !ValidBatch(paid, delivery.SourceMonth) ||
                !paid.Facts.TryGetValue("settlement", out var journal))
                return null;

            var data = delivery.Values;
            DecisionReadPoint received;
            if (CommittedDelivery.Dated(data))
            {
                long due = data.N("due_day"), day = data.N("received_day");
                string commit = data.S("received_commit");
                if (!byDay || data.N("sent_day") != paid.CutoffExclusive || due <= paid.CutoffExclusive ||
                    day < due || day > state.Day || string.IsNullOrWhiteSpace(commit) ||
                    delivery.DueMonth != (due - 1) / 30 + 1 || delivery.ReceivedMonth != (day - 1) / 30 + 1 ||
                    !CommittedDelivery.CurrentCopy(state, delivery))
                    return null;
                received = new DecisionReadPoint(worldKey, commit, (int)day, (int)day, DecisionReadPhase.DayClosed);
            }
            else
            {
                if (delivery.ReceivedMonth > throughMonth || delivery.DueMonth <= delivery.SourceMonth ||
                    delivery.DueMonth > delivery.ReceivedMonth ||
                    !state.Batches.TryGetValue(delivery.ReceivedMonth, out var inbox) ||
                    !ValidBatch(inbox, delivery.ReceivedMonth) ||
                    inbox.ReachedStatistics.Count(id => id == receiptId) != 1)
                    return null;
                received = new DecisionReadPoint(worldKey, inbox.Id, byDay ? inbox.CutoffExclusive : inbox.Month,
                    inbox.CutoffExclusive, DecisionReadPhase.DayClosed);
            }
            string business = data.S("business_key"), offer = data.S("offer"), hiringReceipt = data.S("original_offer_receipt");
            string payer = data.S("payer");
            if (business.Length == 0 || offer.Length == 0 || hiringReceipt.Length == 0 ||
                payer != delivery.Source || payer == recipient || !state.Accounts.TryGetValue(payer, out var employer) ||
                employer.Id != payer || worker.Location != employer.Location || data.N("as_of") != paid.Month ||
                data.Refs.Count != 2 || !data.Refs.Contains(business) || !data.Refs.Contains(hiringReceipt) ||
                data.S("response") != "paid" || data.N("paid_silver") <= 0 ||
                !state.SignalPools.TryGetValue(hiringReceipt, out var hiring) || hiring.Topic != AddressedWorkOffer.Topic ||
                hiring.Id != hiringReceipt || hiring.Status != "received" || hiring.Source != payer || hiring.Recipient != delivery.Recipient ||
                hiring.Values.S("offer") != offer || hiring.Values.S("business_key") != business ||
                !state.Batches.TryGetValue(hiring.SourceMonth, out var sent) || !ValidBatch(sent, hiring.SourceMonth))
                return null;
            if (CommittedDelivery.Dated(hiring.Values))
            {
                long workDay = data.N("work_day");
                if (workDay <= 1 || workDay > paid.CutoffExclusive ||
                    CommittedDelivery.TraceOffer(state, hiring, hiring.Values.S("ticket"), (int)workDay - 1) == null)
                    return null;
            }
            else if (sent.Id != hiring.BatchId || hiring.DueMonth <= hiring.SourceMonth ||
                hiring.ReceivedMonth < hiring.DueMonth || hiring.ReceivedMonth >= paid.Month ||
                !state.Batches.TryGetValue(hiring.ReceivedMonth, out var prior) ||
                !ValidBatch(prior, hiring.ReceivedMonth) ||
                prior.ReachedStatistics.Count(id => id == hiringReceipt) != 1)
                return null;

            bool SameJob(Fact f) => f.Topic == AddressedPayroll.SettlementTopic &&
                (f.Basis == business || f.S("business_key") == business || f.Refs.Contains(hiringReceipt));
            var matches = journal.Where(SameJob).Take(2).ToArray();
            if (matches.Length != 1 || matches[0].Basis != business ||
                state.Batches.Any(b => b.Key <= throughMonth && b.Key != paid.Month &&
                    b.Value.Facts.TryGetValue("settlement", out var rows) && rows.Any(SameJob))) return null;
            var posting = matches[0];
            long amount = data.N("paid_silver"), work = posting.N("worked_hours");
            string funding = posting.S("cash_receipt");
            if (work <= 0 || work > hiring.Values.N("hours") || amount % work != 0 ||
                amount / work != hiring.Values.N("unit_wage") ||
                posting.N("fiber_used") != work || posting.N("output_units") != work ||
                funding.Length == 0 || !posting.Refs.Contains(funding) || posting.N("funding/" + funding) != amount ||
                posting.Subject != worker.Location || posting.S("payer") != payer ||
                posting.S("recipient") != recipient || posting.S("business_key") != business ||
                posting.S("offer") != offer || posting.S("response") != "paid" ||
                posting.N("as_of") != paid.Month ||
                posting.N("paid_silver") != amount || !posting.Refs.Contains(hiringReceipt) ||
                !Debited(posting, "payer_silver", amount) || !Debited(posting, "margin", amount) ||
                !Credited(posting, "payee_silver", amount) ||
                !AddressedPayroll.ReadCommercialMargin(state, paid.Month - 1, posting.Subject, payer, funding,
                    posting.N("margin_before"), out _, out var operatingPayment) ||
                !posting.Refs.Contains(operatingPayment.Id) ||
                !MatchesWorkDay(sent, hiring, paid, posting, data))
                return null;

            long validity = data.N("valid_until");
            if (validity > int.MaxValue / 30) return null;
            int throughDay = (int)validity * 30;
            return new CommittedDecisionNotice(received,new DecisionNotice {
                Id = receiptId, Topic = delivery.Topic, Source = delivery.Source, Recipient = delivery.Recipient,
                SubjectId = offer, ReferenceId = business, PriorReceiptId = hiringReceipt, Response = "paid",
                Status = "received", SentDay = paid.CutoffExclusive, ReceivedDay = received.Day,
                ThroughDay = throughDay
            });
        }

        private static bool ValidBatch(Batch batch, int month) =>
            month > 0 && batch.Month == month && batch.CutoffExclusive == 30L * month && !string.IsNullOrWhiteSpace(batch.Id);

        // Work, settlement, and receipt delivery need not occur on the same
        // day. A dated shift must still be the one in the original contract.
        private static bool MatchesWorkDay(Batch sent, Observation hiring, Batch paid, Fact posting, Record data)
        {
            var terms = hiring.Values;
            var offers = sent.Facts.Values.SelectMany(rows => rows).Where(f =>
                f.Topic == AddressedWorkOffer.Topic && f.Subject == posting.Subject &&
                f.Basis == posting.S("offer")).Take(2).ToArray();
            if (!terms.Numbers.ContainsKey("work_day") && !posting.Numbers.ContainsKey("work_day") &&
                !data.Numbers.ContainsKey("work_day") && !offers.Any(f => f.Numbers.ContainsKey("work_day")))
                return true; // Legacy monthly wage.
            long day = posting.N("work_day");
            if (day <= paid.CutoffExclusive - 30 || day > paid.CutoffExclusive ||
                terms.N("work_day") != day || data.N("work_day") != day || offers.Length != 1 ||
                string.IsNullOrWhiteSpace(posting.S("intent"))) return false;
            var offer = offers[0];
            if (offer.N("work_day") != day || offer.N("as_of") != sent.Month || offer.N("valid_until") < paid.Month ||
                offer.S("task") != PrivateEmployment.Task || !terms.Refs.Contains(offer.Basis) ||
                terms.S("region") != posting.Subject || terms.S("task") != offer.S("task") ||
                terms.N("as_of") != sent.Month || terms.N("valid_until") != offer.N("valid_until") ||
                terms.N("unit_wage") != offer.N("unit_wage") || terms.N("hours") != offer.N("hours"))
                return false;
            foreach (string key in new[] { "payer", "recipient", "business_key" })
                if (terms.S(key) != posting.S(key) || offer.S(key) != posting.S(key)) return false;
            var output = paid.Facts.Values.SelectMany(rows => rows).Where(f =>
                f.Topic == AddressedPayroll.PaidWorkTopic && posting.Refs.Contains(f.Basis)).Take(2).ToArray();
            if (output.Length != 1) return false;
            var actual = output[0];
            return actual.Subject == posting.Subject && actual.N("work_day") == day && actual.N("as_of") == paid.Month &&
                actual.S("intent") == posting.S("intent") && actual.S("business_key") == posting.Basis &&
                actual.S("payer") == posting.S("payer") && actual.S("recipient") == posting.S("recipient") &&
                actual.Refs.Contains(offer.Basis) && actual.N("worked_hours") == posting.N("worked_hours") &&
                actual.N("fiber_used") == posting.N("fiber_used") && actual.N("output_units") == posting.N("output_units");
        }

        // The current day starts from the previous closed World. The monthly
        // remit has an exact date only because its original Batch committed it.
        public static CommittedDecisionNotice ReadForDay(WorldState state, string worldKey, string recipient,
            string receiptId, int actionDay)
        {
            if (state == null || actionDay <= 1 || state.Day != actionDay - 1) return null;
            var receipt = ReadCommitted(state, worldKey, recipient, receiptId, state.Month, true);
            if (receipt == null || receipt.Notice.SentDay >= receipt.Commit.Day ||
                receipt.Commit.Day >= actionDay || receipt.Notice.ThroughDay < actionDay)
                return null;

            return receipt;
        }

        static bool Debited(Fact posting, string field, long amount)
        {
            long before = posting.N(field + "_before", -1), after = posting.N(field + "_after", -1);
            return before >= after && after >= 0 && before - after == amount;
        }

        static bool Credited(Fact posting, string field, long amount)
        {
            long before = posting.N(field + "_before", -1), after = posting.N(field + "_after", -1);
            return after >= before && before >= 0 && after - before == amount;
        }
    }
}
